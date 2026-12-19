using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record AdvanceAdjustmentInput(Guid SupplierInvoiceId, decimal Amount, DateOnly AdjustmentDate, [MaxLength(500)] string? Note);
public record AdvanceAdjustmentView(Guid Id, Guid SupplierId, Guid PaymentId, string? PaymentNumber, Guid SupplierInvoiceId, string? InvoiceNumber,
    string SupplierInvoiceNumber, decimal Amount, DateOnly AdjustmentDate, string? Note, AdvanceAdjustmentStatus Status, Guid? CreatedBy, DateTimeOffset CreatedAt,
    Guid? ReversedBy, DateTimeOffset? ReversedAt, string? ReversalReason);
/// <summary>A posted payment with money not yet matched to invoices: paid on account, or more than the invoices it named.</summary>
public record OpenAdvanceView(Guid PaymentId, string? Number, Guid SupplierId, string SupplierName, DateOnly PaymentDate, decimal Amount, decimal Allocated,
    decimal Adjusted, decimal Balance);

/// <summary>
/// Supplier advances: a posted payment's unallocated balance is adjusted against posted invoices of the same supplier that arrive later.
/// Matching only, no journal (both already sit on the supplier's payables sub-ledger). Each adjustment is locked against the payment and the
/// invoice so neither side can be over-settled, and is reversed (with a reason) rather than deleted.
/// </summary>
public class SupplierAdvanceService(RajexDbContext db, PurchasingSupport support, SupplierInvoiceService invoices, AuditWriter audit)
{
    public async Task<List<OpenAdvanceView>> OpenAsync(Actor actor, Guid? supplierId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierPayments.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId && p.Status == PaymentStatus.Posted);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        if (supplierId is { } sid) q = q.Where(p => p.SupplierId == sid);
        var rows = await q.Select(p => new
        {
            p.Id, p.Number, p.SupplierId, p.PaymentDate, p.Amount,
            Allocated = p.Allocations.Sum(a => (decimal?)a.Amount) ?? 0m,
            Adjusted = db.SupplierAdvanceAdjustments.Where(a => a.PaymentId == p.Id && a.Status == AdvanceAdjustmentStatus.Active).Sum(a => (decimal?)a.Amount) ?? 0m,
        }).ToListAsync(ct);
        var open = rows.Where(r => r.Amount - r.Allocated - r.Adjusted > 0).ToList();
        var ids = open.Select(r => r.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return open.OrderBy(r => r.PaymentDate).ThenBy(r => r.Number)
            .Select(r => new OpenAdvanceView(r.Id, r.Number, r.SupplierId, names.GetValueOrDefault(r.SupplierId, ""), r.PaymentDate, r.Amount, r.Allocated, r.Adjusted,
                r.Amount - r.Allocated - r.Adjusted)).ToList();
    }

    public async Task<List<AdvanceAdjustmentView>> ListAsync(Actor actor, Guid? paymentId, Guid? invoiceId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierAdvanceAdjustments.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId);
        if (paymentId is { } pid) q = q.Where(a => a.PaymentId == pid);
        if (invoiceId is { } iid) q = q.Where(a => a.SupplierInvoiceId == iid);
        if (actor.BranchScope is { } scope)
            q = q.Where(a => db.SupplierPayments.Any(p => p.Id == a.PaymentId && scope.Contains(p.BranchId)));
        return await ViewsAsync(await q.OrderBy(a => a.AdjustmentDate).ThenBy(a => a.CreatedAt).ToListAsync(ct), ct);
    }

    public async Task<(AdvanceAdjustmentView View, bool Replayed)> AdjustAsync(Actor actor, Guid paymentId, AdvanceAdjustmentInput input, string? key,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        if (key is not null && await db.SupplierAdvanceAdjustments.AsNoTracking().FirstOrDefaultAsync(a => a.CompanyId == actor.CompanyId && a.IdempotencyKey == key, ct) is { } seen)
            return ((await ViewsAsync([seen], ct))[0], true);
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount)
            throw new BusinessRuleException("advance.amount", "Amount must be positive with at most 2 decimals.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Payment first, then invoice: the same order payment posting uses, so the two cannot deadlock.
        await support.LockAsync("supplier_payments", paymentId, ct);
        var p = await db.SupplierPayments.Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == paymentId && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Payment not found.");
        if (p.Status != PaymentStatus.Posted) throw new BusinessRuleException("advance.payment", $"Only posted payments can be adjusted (this one is {p.Status}).");
        await support.LockAsync("supplier_invoices", input.SupplierInvoiceId, ct);
        var inv = await db.SupplierInvoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.SupplierInvoiceId && i.CompanyId == actor.CompanyId, ct);
        if (inv is null || !actor.CanAccessBranch(inv.BranchId)) throw new NotFoundException("Supplier invoice not found.");
        if (inv.SupplierId != p.SupplierId) throw new BusinessRuleException("advance.supplier", $"Invoice {inv.Number} belongs to another supplier.");
        if (inv.Status != SupplierInvoiceStatus.Posted) throw new BusinessRuleException("advance.invoice", $"Invoice {inv.Number} is {inv.Status}; only posted invoices can be settled.");
        var earliest = inv.PostingDate > p.PaymentDate ? inv.PostingDate : p.PaymentDate;
        if (input.AdjustmentDate < earliest)
            throw new BusinessRuleException("advance.date", $"The adjustment date cannot be before {earliest:yyyy-MM-dd} (the later of the payment and the invoice).");

        var adjusted = await db.SupplierAdvanceAdjustments.Where(a => a.PaymentId == p.Id && a.Status == AdvanceAdjustmentStatus.Active).SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
        var balance = p.Amount - p.Allocations.Sum(a => a.Amount) - adjusted;
        if (input.Amount > balance)
            throw new BusinessRuleException("advance.over_payment", $"Payment {p.Number} has {balance:0.00} left to adjust; {input.Amount:0.00} was asked.");
        var paid = (await invoices.PaidAmountsAsync([inv.Id], ct)).GetValueOrDefault(inv.Id);
        var debited = (await invoices.DebitedAmountsAsync([inv.Id], ct)).GetValueOrDefault(inv.Id);
        var outstanding = inv.PayableAmount - paid - debited;
        if (input.Amount > outstanding)
            throw new BusinessRuleException("advance.over_invoice", $"Invoice {inv.Number} has {outstanding:0.00} outstanding; {input.Amount:0.00} was asked.");

        var a = new SupplierAdvanceAdjustment
        {
            CompanyId = actor.CompanyId, SupplierId = p.SupplierId, PaymentId = p.Id, SupplierInvoiceId = inv.Id, Amount = input.Amount,
            AdjustmentDate = input.AdjustmentDate, Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(), Status = AdvanceAdjustmentStatus.Active,
            IdempotencyKey = key, CreatedBy = actor.UserId, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.SupplierAdvanceAdjustments.Add(a);
        audit.Add(actor.CompanyId, "supplier_advance.adjusted", nameof(SupplierPayment), p.Id, new { payment = p.Number, invoice = inv.Number, a.Amount, date = a.AdjustmentDate });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SupplierAdvanceAdjustments.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([a], ct))[0], false);
    }

    public async Task<AdvanceAdjustmentView> ReverseAsync(Actor actor, Guid paymentId, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("advance.reason_required", "A reason is required to reverse an adjustment.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await support.LockAsync("supplier_payments", paymentId, ct);
        var a = await db.SupplierAdvanceAdjustments.FirstOrDefaultAsync(x => x.Id == id && x.PaymentId == paymentId && x.CompanyId == actor.CompanyId, ct);
        var p = a is null ? null : await db.SupplierPayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == a.PaymentId, ct);
        if (a is null || p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Adjustment not found.");
        if (a.Status == AdvanceAdjustmentStatus.Reversed) return (await ViewsAsync([a], ct))[0];
        a.Status = AdvanceAdjustmentStatus.Reversed;
        a.ReversedBy = actor.UserId;
        a.ReversedAt = DateTimeOffset.UtcNow;
        a.ReversalReason = reason.Trim();
        audit.Add(actor.CompanyId, "supplier_advance.reversed", nameof(SupplierPayment), p.Id, new { payment = p.Number, a.Amount, reason = a.ReversalReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    private async Task<List<AdvanceAdjustmentView>> ViewsAsync(IReadOnlyList<SupplierAdvanceAdjustment> list, CancellationToken ct)
    {
        var pids = list.Select(a => a.PaymentId).Distinct().ToList();
        var iids = list.Select(a => a.SupplierInvoiceId).Distinct().ToList();
        var pays = await db.SupplierPayments.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number, ct);
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => iids.Contains(i.Id))
            .Select(i => new { i.Id, i.Number, i.SupplierInvoiceNumber }).ToDictionaryAsync(i => i.Id, ct);
        return list.Select(a => new AdvanceAdjustmentView(a.Id, a.SupplierId, a.PaymentId, pays.GetValueOrDefault(a.PaymentId), a.SupplierInvoiceId,
            invs.GetValueOrDefault(a.SupplierInvoiceId)?.Number, invs.GetValueOrDefault(a.SupplierInvoiceId)?.SupplierInvoiceNumber ?? "", a.Amount, a.AdjustmentDate,
            a.Note, a.Status, a.CreatedBy, a.CreatedAt, a.ReversedBy, a.ReversedAt, a.ReversalReason)).ToList();
    }
}
