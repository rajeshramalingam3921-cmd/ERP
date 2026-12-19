using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record SupplierBankInput([Required, MaxLength(200)] string AccountName, [Required, MaxLength(34)] string AccountNumber, [Required, MaxLength(11)] string Ifsc,
    [MaxLength(200)] string? BankName, [MaxLength(200)] string? BranchName, [MaxLength(500)] string? Note);

/// <summary>Account numbers are masked (last four digits) unless the caller holds <c>suppliers.bank</c>.</summary>
public record SupplierBankView(Guid Id, Guid SupplierId, string AccountName, string AccountNumber, bool Masked, string Ifsc, string? BankName, string? BranchName,
    SupplierBankStatus Status, string? Note, Guid? RequestedBy, DateTimeOffset RequestedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? RejectionReason);

/// <summary>
/// Supplier bank accounts under maker-checker: a user with <c>suppliers.bank</c> requests a new or changed account; a different user with
/// <c>payments.approve</c> approves it, and only then does it become the account payments go to. Every step is audited (number masked).
/// </summary>
public partial class SupplierBankService(RajexDbContext db, AuditWriter audit)
{
    [GeneratedRegex("^[A-Z]{4}0[A-Z0-9]{6}$")] private static partial Regex IfscRx();
    [GeneratedRegex("^[0-9A-Z]{6,34}$")] private static partial Regex AccountRx();

    public static string Mask(string number) => number.Length <= 4 ? new string('•', number.Length) : new string('•', number.Length - 4) + number[^4..];

    private static SupplierBankView View(SupplierBankAccount b, bool full) => new(b.Id, b.SupplierId, b.AccountName, full ? b.AccountNumber : Mask(b.AccountNumber), !full,
        b.Ifsc, b.BankName, b.BranchName, b.Status, b.Note, b.RequestedBy, b.RequestedAt, b.DecidedBy, b.DecidedAt, b.RejectionReason);

    /// <summary>The supplier's accounts, newest first: active, pending, and the history of superseded and rejected requests.</summary>
    public async Task<List<SupplierBankView>> ListAsync(Actor actor, Guid supplierId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SuppliersView);
        await SupplierAsync(actor, supplierId, ct);
        var full = actor.Has(Permissions.SuppliersBank);
        var rows = await db.SupplierBankAccounts.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && b.SupplierId == supplierId)
            .OrderByDescending(b => b.RequestedAt).ToListAsync(ct);
        return rows.Select(b => View(b, full)).ToList();
    }

    public async Task<SupplierBankView> RequestAsync(Actor actor, Guid supplierId, SupplierBankInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SuppliersBank);
        var supplier = await SupplierAsync(actor, supplierId, ct);
        var name = PurchasingSupport.Clean(input.AccountName, 200) ?? throw new BusinessRuleException("supplier_bank.name", "Enter the account holder's name.");
        var number = Regex.Replace(input.AccountNumber ?? "", @"[\s-]", "").ToUpperInvariant();
        if (!AccountRx().IsMatch(number)) throw new BusinessRuleException("supplier_bank.account_number", "The account number must be 6 to 34 letters or digits.");
        var ifsc = (input.Ifsc ?? "").Trim().ToUpperInvariant();
        if (!IfscRx().IsMatch(ifsc)) throw new BusinessRuleException("supplier_bank.ifsc", "The IFSC must be 11 characters: 4 letters, a zero, then 6 letters or digits.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM suppliers WHERE id = {supplier.Id} FOR UPDATE", ct);
        if (await db.SupplierBankAccounts.AnyAsync(b => b.SupplierId == supplier.Id && b.Status == SupplierBankStatus.Pending, ct))
            throw new BusinessRuleException("supplier_bank.pending", "A bank-account change for this supplier is already waiting for approval; approve or reject it first.");
        if (await db.SupplierBankAccounts.AnyAsync(b => b.SupplierId == supplier.Id && b.Status == SupplierBankStatus.Active && b.AccountNumber == number && b.Ifsc == ifsc, ct))
            throw new BusinessRuleException("supplier_bank.unchanged", "That is already the supplier's active account.");
        var row = new SupplierBankAccount
        {
            CompanyId = actor.CompanyId, SupplierId = supplier.Id, AccountName = name, AccountNumber = number, Ifsc = ifsc,
            BankName = PurchasingSupport.Clean(input.BankName, 200), BranchName = PurchasingSupport.Clean(input.BranchName, 200), Note = PurchasingSupport.Clean(input.Note, 500),
            Status = SupplierBankStatus.Pending, RequestedBy = actor.UserId, RequestedAt = DateTimeOffset.UtcNow,
        };
        db.SupplierBankAccounts.Add(row);
        audit.Add(actor.CompanyId, "supplier_bank.requested", nameof(Supplier), supplier.Id, new { supplier.Code, Account = Mask(number), Ifsc = ifsc });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(row, true);
    }

    public async Task<SupplierBankView> DecideAsync(Actor actor, Guid supplierId, Guid id, bool approve, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        var supplier = await SupplierAsync(actor, supplierId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM suppliers WHERE id = {supplier.Id} FOR UPDATE", ct);
        var row = await db.SupplierBankAccounts.FirstOrDefaultAsync(b => b.Id == id && b.SupplierId == supplier.Id && b.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Bank-account request not found.");
        if (row.Status != SupplierBankStatus.Pending) throw new BusinessRuleException("supplier_bank.decided", "This request has already been decided.");
        if (row.RequestedBy == actor.UserId) throw new ForbiddenException("Maker-checker: you cannot approve or reject a bank-account change you requested.");
        var now = DateTimeOffset.UtcNow;
        if (approve)
        {
            var current = await db.SupplierBankAccounts.FirstOrDefaultAsync(b => b.SupplierId == supplier.Id && b.Status == SupplierBankStatus.Active, ct);
            if (current is not null)
            {
                current.Status = SupplierBankStatus.Superseded;
                await db.SaveChangesAsync(ct); // free the one-active-account slot before the new one takes it
            }
            row.Status = SupplierBankStatus.Active;
        }
        else
        {
            row.RejectionReason = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("supplier_bank.reason", "Give the reason for rejecting the change.");
            row.Status = SupplierBankStatus.Rejected;
        }
        row.DecidedBy = actor.UserId; row.DecidedAt = now;
        audit.Add(actor.CompanyId, approve ? "supplier_bank.approved" : "supplier_bank.rejected", nameof(Supplier), supplier.Id,
            new { supplier.Code, Account = Mask(row.AccountNumber), row.Ifsc, row.RejectionReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(row, actor.Has(Permissions.SuppliersBank));
    }

    private async Task<Supplier> SupplierAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Supplier not found.");
}
