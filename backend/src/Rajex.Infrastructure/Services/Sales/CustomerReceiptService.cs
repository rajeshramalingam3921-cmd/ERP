using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record ReceiptAllocationInput(Guid SalesInvoiceId, decimal Amount);
public record CustomerReceiptInput(Guid BranchId, Guid CustomerId, DateOnly ReceiptDate, Guid DepositAccountId, decimal Amount, PaymentMode Mode,
    [MaxLength(100)] string? Reference, [MaxLength(1000)] string? Notes, [MaxLength(200)] List<ReceiptAllocationInput>? Allocations,
    decimal TdsAmount = 0, [MaxLength(20)] string? TdsSection = null);

public record ReceiptAllocationView(Guid Id, Guid SalesInvoiceId, string? InvoiceNumber, decimal Amount);
public record CustomerReceiptView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, DateOnly ReceiptDate, Guid DepositAccountId,
    decimal Amount, decimal AllocatedAmount, PaymentMode Mode, string? Reference, CustomerReceiptStatus Status, Guid? JournalId, string? Notes,
    Guid? CreatedBy, DateTimeOffset CreatedAt, IReadOnlyList<ReceiptAllocationView> Allocations, decimal TdsAmount = 0, string? TdsSection = null);

/// <summary>Money received from customers. Unallocated amounts remain on the customer's account as an advance.</summary>
public class CustomerReceiptService(RajexDbContext db, SalesSupport support, JournalService journals, SalesInvoiceService invoices, AuditWriter audit)
{
    public const string DocType = "CUSTOMER_RECEIPT";
    public const string Prefix = "RV";
    public const string Source = "CustomerReceipt";

    public async Task<Paged<CustomerReceiptView>> ListAsync(Actor actor, CustomerReceiptStatus? status, Guid? customerId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.CustomerReceipts.AsNoTracking().Include(p => p.Allocations).Where(p => p.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        if (status is { } s) q = q.Where(p => p.Status == s);
        if (customerId is { } cid) q = q.Where(p => p.CustomerId == cid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.ReceiptDate).ThenByDescending(p => p.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<CustomerReceiptView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<CustomerReceiptView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var p = await db.CustomerReceipts.AsNoTracking().Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Receipt not found.");
        return (await ViewsAsync([p], ct))[0];
    }

    public async Task<(CustomerReceiptView View, bool Replayed)> CreateAsync(Actor actor, CustomerReceiptInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReceiptsCreate);
        if (key is not null && await db.CustomerReceipts.AsNoTracking().Include(r => r.Allocations).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = new CustomerReceipt { CompanyId = actor.CompanyId, Status = CustomerReceiptStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, r, input, ct);
        r.Number = await support.NumberAsync(actor.CompanyId, r.BranchId, r.ReceiptDate, DocType, Prefix, ct);
        db.CustomerReceipts.Add(r);
        audit.Add(actor.CompanyId, "customer_receipt.created", nameof(CustomerReceipt), r.Id, new { r.Number, r.Amount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.CustomerReceipts.AsNoTracking().Include(x => x.Allocations).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([r], ct))[0], false);
    }

    public async Task<CustomerReceiptView> UpdateAsync(Actor actor, Guid id, CustomerReceiptInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReceiptsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != CustomerReceiptStatus.Draft) throw new BusinessRuleException("receipt.not_editable", $"A {r.Status} receipt cannot be edited.");
        if (input.BranchId != r.BranchId) throw new BusinessRuleException("receipt.branch", "The branch of a numbered receipt cannot change.");
        db.ReceiptAllocations.RemoveRange(r.Allocations);
        await db.SaveChangesAsync(ct);
        r.Allocations.Clear();
        await ApplyAsync(actor, r, input, ct);
        audit.Add(actor.CompanyId, "customer_receipt.updated", nameof(CustomerReceipt), r.Id, new { r.Amount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    /// <summary>Dr bank/cash / Cr customer receivable (party). Allocations are re-checked under invoice locks.</summary>
    public async Task<CustomerReceiptView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReceiptsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == CustomerReceiptStatus.Posted) return (await ViewsAsync([r], ct))[0];
        if (r.Status != CustomerReceiptStatus.Draft) throw new BusinessRuleException("receipt.state", $"Only drafts can be posted (current: {r.Status}).");
        var customer = await support.CustomerAsync(actor.CompanyId, r.CustomerId, requireActive: false, ct);
        await ValidateDepositAsync(actor.CompanyId, r.DepositAccountId, ct);
        await CheckAllocationsAsync(r, lockInvoices: true, ct);
        // Dr bank (cash received) + Dr TDS receivable (deducted by the customer) / Cr customer for the gross amount settled.
        var lines = new List<JournalLineInput> { new(r.DepositAccountId, r.Amount, 0, $"Received from {customer.Name}") };
        if (r.TdsAmount > 0)
            lines.Add(new(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.TdsReceivable, ct), r.TdsAmount, 0,
                $"TDS deducted by {customer.Name}{(r.TdsSection is null ? "" : " u/s " + r.TdsSection)}", null, PartyType.Customer, customer.Id));
        lines.Add(new(customer.ReceivableAccountId, 0, r.Amount + r.TdsAmount, $"Receipt {Wording.Words(r.Mode)}{(r.Reference is null ? "" : " " + r.Reference)}", null, PartyType.Customer, customer.Id));
        var j = await journals.PostSystemJournalAsync(actor, r.BranchId, r.ReceiptDate, $"Receipt from {customer.Name}", r.Number, Source, r.Id, lines, ct);
        r.JournalId = j.Id; r.Status = CustomerReceiptStatus.Posted; r.SubmittedBy = actor.UserId; r.SubmittedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "customer_receipt.posted", nameof(CustomerReceipt), r.Id, new { r.Number, r.Amount, r.TdsAmount, journal = j.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    /// <summary>Drafts are cancelled; a posted receipt (e.g. a bounced cheque) is reversed by a user with sales.approve, re-opening its invoices.</summary>
    public async Task<CustomerReceiptView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == CustomerReceiptStatus.Cancelled) return (await ViewsAsync([r], ct))[0];
        if (r.Status == CustomerReceiptStatus.Draft)
        {
            actor.Require(Permissions.ReceiptsCreate);
            r.Status = CustomerReceiptStatus.Cancelled;
            audit.Add(actor.CompanyId, "customer_receipt.cancelled", nameof(CustomerReceipt), r.Id);
        }
        else
        {
            actor.Require(Permissions.SalesApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("receipt.reason_required", "A reason is required to cancel a posted receipt.");
            if (await db.CustomerRefunds.AnyAsync(x => x.CustomerReceiptId == r.Id && x.Status != RefundStatus.Cancelled && x.Status != RefundStatus.Draft, ct))
                throw new BusinessRuleException("receipt.refunded", "Refunds are recorded against this receipt; cancel those refunds first.");
            if (r.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? r.ReceiptDate, $"Receipt {r.Number} cancelled: {reason.Trim()}", ct);
            r.Status = CustomerReceiptStatus.Cancelled;
            audit.Add(actor.CompanyId, "customer_receipt.cancelled", nameof(CustomerReceipt), r.Id, new { reason, reversed = r.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    private async Task CheckAllocationsAsync(CustomerReceipt r, bool lockInvoices, CancellationToken ct)
    {
        if (r.Allocations.Count == 0) return;
        var ids = r.Allocations.Select(a => a.SalesInvoiceId).Distinct().OrderBy(x => x).ToList();
        if (lockInvoices) foreach (var id in ids) await support.LockAsync("sales_invoices", id, ct);
        var invs = await db.SalesInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var settled = await invoices.SettlementsAsync(ids, ct);
        foreach (var a in r.Allocations)
        {
            if (!invs.TryGetValue(a.SalesInvoiceId, out var inv) || inv.CompanyId != r.CompanyId)
                throw new BusinessRuleException("receipt.invoice", "An allocated invoice was not found.");
            if (inv.CustomerId != r.CustomerId) throw new BusinessRuleException("receipt.invoice", $"Invoice {inv.Number} belongs to another customer.");
            if (inv.Status != SalesInvoiceStatus.Posted) throw new BusinessRuleException("receipt.invoice", $"Invoice {inv.Number ?? "(draft)"} is {inv.Status}; only posted invoices can be settled.");
            var outstanding = SalesInvoiceService.Outstanding(inv, settled[inv.Id]);
            if (a.Amount > outstanding)
                throw new BusinessRuleException("receipt.over_allocation", $"Invoice {inv.Number}: allocation {a.Amount:0.00} exceeds the outstanding {outstanding:0.00}.");
        }
    }

    private async Task ValidateDepositAsync(Guid companyId, Guid accountId, CancellationToken ct)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("receipt.account", "Deposit account not found.");
        if (acc.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || acc.IsGroup || !acc.IsActive)
            throw new BusinessRuleException("receipt.account", "Deposit to an active bank or cash ledger.");
    }

    private async Task ApplyAsync(Actor actor, CustomerReceipt r, CustomerReceiptInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, input.CustomerId, requireActive: false, ct);
        await ValidateDepositAsync(actor.CompanyId, input.DepositAccountId, ct);
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount || input.Amount > JournalRules.MaxLineAmount)
            throw new BusinessRuleException("receipt.amount", "Amount must be positive with at most 2 decimals.");
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("receipt.mode", "Unknown receipt mode.");
        var allocations = input.Allocations ?? [];
        if (allocations.GroupBy(a => a.SalesInvoiceId).Any(g => g.Count() > 1)) throw new BusinessRuleException("receipt.allocation", "An invoice is allocated twice.");
        foreach (var a in allocations)
            if (a.Amount <= 0 || decimal.Round(a.Amount, 2) != a.Amount) throw new BusinessRuleException("receipt.allocation", "Allocation amounts must be positive with at most 2 decimals.");
        if (input.TdsAmount < 0 || decimal.Round(input.TdsAmount, 2) != input.TdsAmount || input.TdsAmount > JournalRules.MaxLineAmount)
            throw new BusinessRuleException("receipt.tds", "TDS must be zero or positive with at most 2 decimals.");
        if (allocations.Sum(a => a.Amount) > input.Amount + input.TdsAmount)
            throw new BusinessRuleException("receipt.over_allocated", "Allocations exceed the amount received plus TDS deducted.");

        r.BranchId = input.BranchId; r.CustomerId = customer.Id; r.ReceiptDate = input.ReceiptDate; r.DepositAccountId = input.DepositAccountId;
        r.Amount = input.Amount; r.TdsAmount = input.TdsAmount; r.TdsSection = input.TdsAmount > 0 ? SalesSupport.Clean(input.TdsSection, 20)?.ToUpperInvariant() : null; r.Mode = input.Mode; r.Reference = SalesSupport.Clean(input.Reference, 100); r.Notes = SalesSupport.Clean(input.Notes, 1000);
        foreach (var a in allocations) r.Allocations.Add(new ReceiptAllocation { ReceiptId = r.Id, SalesInvoiceId = a.SalesInvoiceId, Amount = a.Amount });
        await CheckAllocationsAsync(r, lockInvoices: false, ct);
    }

    private async Task<CustomerReceipt> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("customer_receipts", id, ct);
        var r = await db.CustomerReceipts.Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Receipt not found.");
        return r;
    }

    private async Task<List<CustomerReceiptView>> ViewsAsync(IReadOnlyList<CustomerReceipt> list, CancellationToken ct)
    {
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var invIds = list.SelectMany(p => p.Allocations).Select(a => a.SalesInvoiceId).Distinct().ToList();
        var invs = await db.SalesInvoices.AsNoTracking().Where(i => invIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
        return list.Select(r => new CustomerReceiptView(r.Id, r.Number, r.BranchId, r.CustomerId, names.GetValueOrDefault(r.CustomerId, ""), r.ReceiptDate,
            r.DepositAccountId, r.Amount, r.Allocations.Sum(a => a.Amount), r.Mode, r.Reference, r.Status, r.JournalId, r.Notes, r.CreatedBy, r.CreatedAt,
            r.Allocations.Select(a => new ReceiptAllocationView(a.Id, a.SalesInvoiceId, invs.GetValueOrDefault(a.SalesInvoiceId), a.Amount)).ToList(), r.TdsAmount, r.TdsSection)).ToList();
    }
}
