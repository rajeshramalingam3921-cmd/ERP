using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record PaymentAllocationInput(Guid SupplierInvoiceId, decimal Amount);
public record SupplierPaymentInput(Guid BranchId, Guid SupplierId, DateOnly PaymentDate, Guid PaidFromAccountId, decimal Amount, PaymentMode Mode,
    [MaxLength(100)] string? Reference, [MaxLength(1000)] string? Notes, [MaxLength(200)] List<PaymentAllocationInput>? Allocations);

public record PaymentAllocationView(Guid Id, Guid SupplierInvoiceId, string? InvoiceNumber, string SupplierInvoiceNumber, decimal Amount);
public record SupplierPaymentView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, DateOnly PaymentDate, Guid PaidFromAccountId,
    decimal Amount, decimal AllocatedAmount, PaymentMode Mode, string? Reference, PaymentStatus Status, Guid? JournalId, string? Notes, string? RejectionReason,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IReadOnlyList<PaymentAllocationView> Allocations,
    decimal AdjustedAmount = 0);

public class SupplierPaymentService(RajexDbContext db, PurchasingSupport support, JournalService journals, SupplierInvoiceService invoices, AuditWriter audit)
{
    public const string DocType = "SUPPLIER_PAYMENT";
    public const string Prefix = "PV";
    public const string Source = "SupplierPayment";

    public async Task<Paged<SupplierPaymentView>> ListAsync(Actor actor, PaymentStatus? status, Guid? supplierId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierPayments.AsNoTracking().Include(p => p.Allocations).Where(p => p.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        if (status is { } s) q = q.Where(p => p.Status == s);
        if (supplierId is { } sid) q = q.Where(p => p.SupplierId == sid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SupplierPaymentView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SupplierPaymentView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var p = await db.SupplierPayments.AsNoTracking().Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Payment not found.");
        return (await ViewsAsync([p], ct))[0];
    }

    public async Task<(SupplierPaymentView View, bool Replayed)> CreateAsync(Actor actor, SupplierPaymentInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        if (key is not null && await db.SupplierPayments.AsNoTracking().Include(r => r.Allocations).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = new SupplierPayment { CompanyId = actor.CompanyId, Status = PaymentStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, p, input, ct);
        p.Number = await support.NumberAsync(actor.CompanyId, p.BranchId, p.PaymentDate, DocType, Prefix, ct);
        db.SupplierPayments.Add(p);
        audit.Add(actor.CompanyId, "supplier_payment.created", nameof(SupplierPayment), p.Id, new { p.Number, p.Amount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SupplierPayments.AsNoTracking().Include(x => x.Allocations).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([p], ct))[0], false);
    }

    public async Task<SupplierPaymentView> UpdateAsync(Actor actor, Guid id, SupplierPaymentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status != PaymentStatus.Draft) throw new BusinessRuleException("payment.not_editable", $"A {p.Status} payment cannot be edited.");
        if (input.BranchId != p.BranchId) throw new BusinessRuleException("payment.branch", "The branch of a numbered payment cannot change.");
        db.PaymentAllocations.RemoveRange(p.Allocations);
        await db.SaveChangesAsync(ct);
        p.Allocations.Clear();
        await ApplyAsync(actor, p, input, ct);
        audit.Add(actor.CompanyId, "supplier_payment.updated", nameof(SupplierPayment), p.Id, new { p.Amount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([p], ct))[0];
    }

    /// <summary>Submits for approval, or posts directly when the company does not require payment approval.</summary>
    public async Task<SupplierPaymentView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status is PaymentStatus.PendingApproval or PaymentStatus.Posted) return (await ViewsAsync([p], ct))[0];
        if (p.Status != PaymentStatus.Draft) throw new BusinessRuleException("payment.state", $"Only drafts can be submitted (current: {p.Status}).");
        p.SubmittedBy = actor.UserId; p.SubmittedAt = DateTimeOffset.UtcNow; p.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePaymentApproval)
        {
            await CheckAllocationsAsync(p, lockInvoices: false, ct);
            p.Status = PaymentStatus.PendingApproval;
            audit.Add(actor.CompanyId, "supplier_payment.submitted", nameof(SupplierPayment), p.Id);
        }
        else await PostCoreAsync(actor, p, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([p], ct))[0];
    }

    public async Task<SupplierPaymentView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PaymentStatus.Posted && p.ApprovedBy == actor.UserId) return (await ViewsAsync([p], ct))[0];
        if (p.Status != PaymentStatus.PendingApproval) throw new BusinessRuleException("payment.state", $"Only payments awaiting approval can be approved (current: {p.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, p, "payment");
        PurchasingSupport.EnsureWithinLimit(actor, p.Amount, "Payment");
        p.ApprovedBy = actor.UserId; p.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, p, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([p], ct))[0];
    }

    public async Task<SupplierPaymentView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("payment.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status != PaymentStatus.PendingApproval) throw new BusinessRuleException("payment.state", $"Only payments awaiting approval can be rejected (current: {p.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, p, "payment");
        p.Status = PaymentStatus.Draft; p.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "supplier_payment.rejected", nameof(SupplierPayment), p.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([p], ct))[0];
    }

    /// <summary>Drafts are cancelled; a posted payment is reversed, which re-opens the invoices it settled.</summary>
    public async Task<SupplierPaymentView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PaymentStatus.Cancelled) return (await ViewsAsync([p], ct))[0];
        if (p.Status is PaymentStatus.Draft or PaymentStatus.PendingApproval)
        {
            actor.Require(Permissions.PaymentsCreate);
            p.Status = PaymentStatus.Cancelled;
            audit.Add(actor.CompanyId, "supplier_payment.cancelled", nameof(SupplierPayment), p.Id);
        }
        else
        {
            actor.Require(Permissions.PaymentsApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("payment.reason_required", "A reason is required to cancel a posted payment.");
            if (await db.SupplierAdvanceAdjustments.AnyAsync(a => a.PaymentId == p.Id && a.Status == AdvanceAdjustmentStatus.Active, ct))
                throw new BusinessRuleException("payment.advance_adjusted", "This payment's advance is adjusted against invoices; reverse those adjustments first.");
            if (p.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? p.PaymentDate, $"Payment {p.Number} cancelled: {reason.Trim()}", ct);
            p.Status = PaymentStatus.Cancelled;
            audit.Add(actor.CompanyId, "supplier_payment.cancelled", nameof(SupplierPayment), p.Id, new { reason, reversed = p.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([p], ct))[0];
    }

    /// <summary>
    /// Creates and posts one payment for an approved payment proposal, inside the caller's transaction. The proposal's approval stands
    /// for the payment's approval (recorded as its approver); allocations are re-checked against the bills' outstanding balances under lock.
    /// </summary>
    internal async Task<SupplierPayment> CreatePostedForProposalAsync(Actor actor, SupplierPaymentInput input, Guid approvedBy, DateTimeOffset approvedAt,
        string proposalNumber, CancellationToken ct)
    {
        var p = new SupplierPayment { CompanyId = actor.CompanyId, Status = PaymentStatus.Draft };
        await ApplyAsync(actor, p, input, ct);
        p.Number = await support.NumberAsync(actor.CompanyId, p.BranchId, p.PaymentDate, DocType, Prefix, ct);
        p.SubmittedBy = actor.UserId; p.SubmittedAt = DateTimeOffset.UtcNow; p.ApprovedBy = approvedBy; p.ApprovedAt = approvedAt;
        db.SupplierPayments.Add(p);
        audit.Add(actor.CompanyId, "supplier_payment.created", nameof(SupplierPayment), p.Id, new { p.Number, p.Amount, proposal = proposalNumber });
        await PostCoreAsync(actor, p, ct);
        return p;
    }

    /// <summary>Dr supplier payable (party) / Cr bank or cash. Unallocated balance stays on the supplier account as an advance.</summary>
    private async Task PostCoreAsync(Actor actor, SupplierPayment p, CancellationToken ct)
    {
        var supplier = await support.SupplierAsync(actor.CompanyId, p.SupplierId, requireActive: true, ct);
        await ValidatePaidFromAsync(actor.CompanyId, p.PaidFromAccountId, ct);
        await CheckAllocationsAsync(p, lockInvoices: true, ct);
        var lines = new List<JournalLineInput>
        {
            new(supplier.PayableAccountId, p.Amount, 0, $"Payment {Wording.Words(p.Mode)}{(p.Reference is null ? "" : " " + p.Reference)}", null, PartyType.Supplier, supplier.Id),
            new(p.PaidFromAccountId, 0, p.Amount, $"Paid to {supplier.Name}"),
        };
        var j = await journals.PostSystemJournalAsync(actor, p.BranchId, p.PaymentDate, $"Payment to {supplier.Name}", p.Number, Source, p.Id, lines, ct);
        p.JournalId = j.Id;
        p.Status = PaymentStatus.Posted;
        audit.Add(actor.CompanyId, "supplier_payment.posted", nameof(SupplierPayment), p.Id, new { p.Number, p.Amount, journal = j.Number });
    }

    /// <summary>Each allocation must fit the invoice's outstanding balance; invoice rows are locked so concurrent payments cannot over-settle.</summary>
    private async Task CheckAllocationsAsync(SupplierPayment p, bool lockInvoices, CancellationToken ct)
    {
        if (p.Allocations.Count == 0) return;
        var ids = p.Allocations.Select(a => a.SupplierInvoiceId).Distinct().OrderBy(x => x).ToList();
        if (lockInvoices) foreach (var id in ids) await support.LockAsync("supplier_invoices", id, ct);
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var paid = await invoices.PaidAmountsAsync(ids, ct);
        var debited = await invoices.DebitedAmountsAsync(ids, ct);
        foreach (var a in p.Allocations)
        {
            if (!invs.TryGetValue(a.SupplierInvoiceId, out var inv) || inv.CompanyId != p.CompanyId)
                throw new BusinessRuleException("payment.invoice", "An allocated invoice was not found.");
            if (inv.SupplierId != p.SupplierId) throw new BusinessRuleException("payment.invoice", $"Invoice {inv.Number} belongs to another supplier.");
            if (inv.Status != SupplierInvoiceStatus.Posted) throw new BusinessRuleException("payment.invoice", $"Invoice {inv.Number} is {inv.Status}; only posted invoices can be paid.");
            var outstanding = inv.PayableAmount - paid.GetValueOrDefault(inv.Id) - debited.GetValueOrDefault(inv.Id);
            if (a.Amount > outstanding)
                throw new BusinessRuleException("payment.over_allocation", $"Invoice {inv.Number}: allocation {a.Amount:0.00} exceeds the outstanding {outstanding:0.00}.");
        }
    }

    private async Task ValidatePaidFromAsync(Guid companyId, Guid accountId, CancellationToken ct)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("payment.account", "Paid-from account not found.");
        if (acc.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || acc.IsGroup || !acc.IsActive)
            throw new BusinessRuleException("payment.account", "Pay from an active bank or cash ledger.");
    }

    private async Task ApplyAsync(Actor actor, SupplierPayment p, SupplierPaymentInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        var supplier = await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: true, ct);
        await ValidatePaidFromAsync(actor.CompanyId, input.PaidFromAccountId, ct);
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount || input.Amount > JournalRules.MaxLineAmount)
            throw new BusinessRuleException("payment.amount", "Amount must be positive with at most 2 decimals.");
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("payment.mode", "Unknown payment mode.");
        var allocations = input.Allocations ?? [];
        if (allocations.GroupBy(a => a.SupplierInvoiceId).Any(g => g.Count() > 1)) throw new BusinessRuleException("payment.allocation", "An invoice is allocated twice.");
        foreach (var a in allocations)
            if (a.Amount <= 0 || decimal.Round(a.Amount, 2) != a.Amount) throw new BusinessRuleException("payment.allocation", "Allocation amounts must be positive with at most 2 decimals.");
        if (allocations.Sum(a => a.Amount) > input.Amount) throw new BusinessRuleException("payment.over_allocated", "Allocations exceed the payment amount.");

        p.BranchId = input.BranchId; p.SupplierId = supplier.Id; p.PaymentDate = input.PaymentDate; p.PaidFromAccountId = input.PaidFromAccountId;
        p.Amount = input.Amount; p.Mode = input.Mode; p.Reference = PurchasingSupport.Clean(input.Reference, 100); p.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        foreach (var a in allocations) p.Allocations.Add(new PaymentAllocation { PaymentId = p.Id, SupplierInvoiceId = a.SupplierInvoiceId, Amount = a.Amount });
        await CheckAllocationsAsync(p, lockInvoices: false, ct);
    }

    private async Task<SupplierPayment> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("supplier_payments", id, ct);
        var p = await db.SupplierPayments.Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Payment not found.");
        return p;
    }

    private async Task<List<SupplierPaymentView>> ViewsAsync(IReadOnlyList<SupplierPayment> list, CancellationToken ct)
    {
        var sids = list.Select(x => x.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var invIds = list.SelectMany(p => p.Allocations).Select(a => a.SupplierInvoiceId).Distinct().ToList();
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => invIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Number, i.SupplierInvoiceNumber }).ToDictionaryAsync(i => i.Id, ct);
        var pids = list.Select(p => p.Id).ToList();
        var adjusted = await db.SupplierAdvanceAdjustments.Where(a => pids.Contains(a.PaymentId) && a.Status == AdvanceAdjustmentStatus.Active)
            .GroupBy(a => a.PaymentId).Select(g => new { Id = g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Id, x => x.Amount, ct);
        return list.Select(p => new SupplierPaymentView(p.Id, p.Number, p.BranchId, p.SupplierId, names.GetValueOrDefault(p.SupplierId, ""), p.PaymentDate,
            p.PaidFromAccountId, p.Amount, p.Allocations.Sum(a => a.Amount), p.Mode, p.Reference, p.Status, p.JournalId, p.Notes, p.RejectionReason, p.CreatedBy,
            p.CreatedAt, p.ApprovedBy, p.ApprovedAt,
            p.Allocations.Select(a => new PaymentAllocationView(a.Id, a.SupplierInvoiceId, invs.GetValueOrDefault(a.SupplierInvoiceId)?.Number,
                invs.GetValueOrDefault(a.SupplierInvoiceId)?.SupplierInvoiceNumber ?? "", a.Amount)).ToList(), adjusted.GetValueOrDefault(p.Id))).ToList();
    }
}
