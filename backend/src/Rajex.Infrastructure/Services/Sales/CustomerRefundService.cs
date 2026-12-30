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

public record CustomerRefundInput(Guid BranchId, Guid CustomerId, DateOnly RefundDate, RefundSource Source, Guid? CustomerReceiptId, Guid? CustomerNoteId,
    Guid PaidFromAccountId, decimal Amount, PaymentMode Mode, [MaxLength(100)] string? Reference, [MaxLength(1000)] string? Notes);
public record CustomerRefundView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, DateOnly RefundDate, RefundSource Source,
    Guid? CustomerReceiptId, Guid? CustomerNoteId, string? SourceNumber, Guid PaidFromAccountId, decimal Amount, PaymentMode Mode, string? Reference,
    RefundStatus Status, Guid? JournalId, string? Notes, string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? SubmittedBy,
    Guid? ApprovedBy, DateTimeOffset? ApprovedAt);
/// <summary>What can still be refunded to a customer: per unapplied receipt and per posted credit note, capped by the credit balance.</summary>
public record RefundableSource(RefundSource Source, Guid Id, string? Number, DateOnly Date, decimal Amount, decimal Available);
public record RefundableView(Guid CustomerId, decimal CreditBalance, decimal PendingRefunds, decimal Refundable, IReadOnlyList<RefundableSource> Sources);

/// <summary>
/// Refunds of customer money: an unapplied receipt amount (advance or overpayment) or a credit note paid back. Dr customer receivable
/// (party) / Cr bank or cash. A refund never exceeds what is left of its source (other pending and posted refunds counted) nor the
/// customer's credit balance in the ledger; both are re-checked under row locks (source, then customer) when submitted and posted.
/// Approval follows the company's payment-approval switch (payments.approve, maker-checker, approval limit).
/// </summary>
public class CustomerRefundService(RajexDbContext db, SalesSupport support, JournalService journals, AuditWriter audit)
{
    public const string DocType = "CUSTOMER_REFUND";
    public const string Prefix = "RF";
    public const string Source = "CustomerRefund";

    public async Task<Paged<CustomerRefundView>> ListAsync(Actor actor, RefundStatus? status, Guid? customerId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.CustomerRefunds.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (status is { } s) q = q.Where(r => r.Status == s);
        if (customerId is { } c) q = q.Where(r => r.CustomerId == c);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(r => r.RefundDate).ThenByDescending(r => r.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<CustomerRefundView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<CustomerRefundView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var r = await db.CustomerRefunds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Refund not found.");
        return (await ViewsAsync([r], ct))[0];
    }

    /// <summary>The customer's refundable receipts and credit notes in the actor's branches.</summary>
    public async Task<RefundableView> RefundableAsync(Actor actor, Guid customerId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        await support.CustomerAsync(actor.CompanyId, customerId, requireActive: false, ct);
        var receipts = await db.CustomerReceipts.AsNoTracking().Include(r => r.Allocations)
            .Where(r => r.CompanyId == actor.CompanyId && r.CustomerId == customerId && r.Status == CustomerReceiptStatus.Posted).ToListAsync(ct);
        var notes = await db.CustomerNotes.AsNoTracking()
            .Where(n => n.CompanyId == actor.CompanyId && n.CustomerId == customerId && n.Status == NoteStatus.Posted && n.Kind == NoteKind.CreditNote).ToListAsync(ct);
        if (actor.BranchScope is { } scope) { receipts = receipts.Where(r => scope.Contains(r.BranchId)).ToList(); notes = notes.Where(n => scope.Contains(n.BranchId)).ToList(); }
        var refunded = await RefundedAsync(actor.CompanyId, null, ct);
        var sources = receipts.Select(r => new RefundableSource(RefundSource.Receipt, r.Id, r.Number, r.ReceiptDate, r.Amount,
                ReceiptRefundable(r) - refunded.GetValueOrDefault(r.Id)))
            .Concat(notes.Select(n => new RefundableSource(RefundSource.CreditNote, n.Id, n.Number, n.NoteDate, n.TotalAmount, n.TotalAmount - refunded.GetValueOrDefault(n.Id))))
            .Where(s => s.Available > 0).OrderBy(s => s.Date).ToList();
        var credit = -await support.LedgerBalanceAsync(actor.CompanyId, customerId, ct);
        var pending = await PendingRefundsAsync(actor.CompanyId, customerId, null, ct);
        return new RefundableView(customerId, credit, pending, Math.Max(0, credit - pending), sources);
    }

    public async Task<(CustomerRefundView View, bool Replayed)> CreateAsync(Actor actor, CustomerRefundInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReceiptsCreate);
        if (key is not null && await db.CustomerRefunds.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = new CustomerRefund { CompanyId = actor.CompanyId, Status = RefundStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, r, input, ct);
        r.Number = await support.NumberAsync(actor.CompanyId, r.BranchId, r.RefundDate, DocType, Prefix, ct);
        db.CustomerRefunds.Add(r);
        audit.Add(actor.CompanyId, "customer_refund.created", nameof(CustomerRefund), r.Id, new { r.Number, r.Amount, r.Source });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.CustomerRefunds.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([r], ct))[0], false);
    }

    public async Task<CustomerRefundView> UpdateAsync(Actor actor, Guid id, CustomerRefundInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReceiptsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RefundStatus.Draft) throw new BusinessRuleException("refund.not_editable", $"A {r.Status} refund cannot be edited.");
        if (input.BranchId != r.BranchId) throw new BusinessRuleException("refund.branch", "The branch of a numbered refund cannot change.");
        await ApplyAsync(actor, r, input, ct);
        audit.Add(actor.CompanyId, "customer_refund.updated", nameof(CustomerRefund), r.Id, new { r.Amount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    /// <summary>Submits for approval (reserving the amount), or posts directly when the company does not require payment approval.</summary>
    public async Task<CustomerRefundView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReceiptsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status is RefundStatus.PendingApproval or RefundStatus.Posted) return (await ViewsAsync([r], ct))[0];
        if (r.Status != RefundStatus.Draft) throw new BusinessRuleException("refund.state", $"Only drafts can be submitted (current: {r.Status}).");
        r.SubmittedBy = actor.UserId; r.SubmittedAt = DateTimeOffset.UtcNow; r.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePaymentApproval)
        {
            await CheckAvailableAsync(r, lockRows: true, ct);
            r.Status = RefundStatus.PendingApproval;
            audit.Add(actor.CompanyId, "customer_refund.submitted", nameof(CustomerRefund), r.Id);
        }
        else await PostCoreAsync(actor, r, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    public async Task<CustomerRefundView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == RefundStatus.Posted && r.ApprovedBy == actor.UserId) return (await ViewsAsync([r], ct))[0];
        if (r.Status != RefundStatus.PendingApproval) throw new BusinessRuleException("refund.state", $"Only refunds awaiting approval can be approved (current: {r.Status}).");
        SalesSupport.EnsureNotMaker(actor, r, "refund");
        SalesSupport.EnsureWithinLimit(actor, r.Amount, "Refund");
        r.ApprovedBy = actor.UserId; r.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, r, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    public async Task<CustomerRefundView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("refund.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RefundStatus.PendingApproval) throw new BusinessRuleException("refund.state", $"Only refunds awaiting approval can be rejected (current: {r.Status}).");
        SalesSupport.EnsureNotMaker(actor, r, "refund");
        r.Status = RefundStatus.Draft; r.RejectionReason = SalesSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "customer_refund.rejected", nameof(CustomerRefund), r.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    /// <summary>Drafts and pending refunds are cancelled; a posted refund (e.g. a returned transfer) is reversed by a user with payments.approve.</summary>
    public async Task<CustomerRefundView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == RefundStatus.Cancelled) return (await ViewsAsync([r], ct))[0];
        if (r.Status is RefundStatus.Draft or RefundStatus.PendingApproval)
        {
            actor.Require(Permissions.ReceiptsCreate);
            r.Status = RefundStatus.Cancelled;
            audit.Add(actor.CompanyId, "customer_refund.cancelled", nameof(CustomerRefund), r.Id);
        }
        else
        {
            actor.Require(Permissions.PaymentsApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("refund.reason_required", "A reason is required to cancel a posted refund.");
            var date = reversalDate ?? r.RefundDate;
            if (date < r.RefundDate) throw new BusinessRuleException("refund.dates", "The reversal date cannot be before the refund date.");
            if (r.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, date, $"Refund {r.Number} cancelled: {reason.Trim()}", ct);
            r.Status = RefundStatus.Cancelled;
            audit.Add(actor.CompanyId, "customer_refund.cancelled", nameof(CustomerRefund), r.Id, new { reason, reversed = r.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([r], ct))[0];
    }

    /// <summary>Dr customer receivable (party) / Cr bank or cash.</summary>
    private async Task PostCoreAsync(Actor actor, CustomerRefund r, CancellationToken ct)
    {
        var customer = await support.CustomerAsync(actor.CompanyId, r.CustomerId, requireActive: false, ct);
        await ValidatePaidFromAsync(actor.CompanyId, r.PaidFromAccountId, ct);
        var sourceNumber = await CheckAvailableAsync(r, lockRows: true, ct);
        var lines = new List<JournalLineInput>
        {
            new(customer.ReceivableAccountId, r.Amount, 0, $"Refund of {(r.Source == RefundSource.Receipt ? "receipt" : "credit note")} {sourceNumber}", null, PartyType.Customer, customer.Id),
            new(r.PaidFromAccountId, 0, r.Amount, $"Refund to {customer.Name} {Wording.Words(r.Mode)}{(r.Reference is null ? "" : " " + r.Reference)}"),
        };
        var j = await journals.PostSystemJournalAsync(actor, r.BranchId, r.RefundDate, $"Refund to {customer.Name}", r.Number, Source, r.Id, lines, ct);
        r.JournalId = j.Id; r.Status = RefundStatus.Posted;
        audit.Add(actor.CompanyId, "customer_refund.posted", nameof(CustomerRefund), r.Id, new { r.Number, r.Amount, journal = j.Number });
    }

    /// <summary>Receipt money not allocated to invoices (TDS deducted by the customer is not cash and is never refunded beyond the cash received).</summary>
    private static decimal ReceiptRefundable(CustomerReceipt rc) => Math.Min(rc.Amount, rc.Amount + rc.TdsAmount - rc.Allocations.Sum(a => a.Amount));

    /// <summary>Refunded or reserved (pending approval) per source document.</summary>
    private async Task<Dictionary<Guid, decimal>> RefundedAsync(Guid companyId, Guid? excludeId, CancellationToken ct)
    {
        var rows = await db.CustomerRefunds.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Id != excludeId && (x.Status == RefundStatus.Posted || x.Status == RefundStatus.PendingApproval))
            .Select(x => new { Key = x.CustomerReceiptId ?? x.CustomerNoteId!.Value, x.Amount }).ToListAsync(ct);
        return rows.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));
    }

    private Task<decimal> PendingRefundsAsync(Guid companyId, Guid customerId, Guid? excludeId, CancellationToken ct) =>
        db.CustomerRefunds.Where(x => x.CompanyId == companyId && x.CustomerId == customerId && x.Id != excludeId && x.Status == RefundStatus.PendingApproval)
            .SumAsync(x => x.Amount, ct);

    /// <summary>
    /// The refund must fit (1) what is left of its source after other posted and pending refunds and (2) the customer's credit balance in
    /// the ledger less other pending refunds. Locks the source document and then the customer row so concurrent refunds are serialised.
    /// Returns the source's number.
    /// </summary>
    private async Task<string?> CheckAvailableAsync(CustomerRefund r, bool lockRows, CancellationToken ct)
    {
        decimal available; string? number;
        if (r.Source == RefundSource.Receipt)
        {
            if (lockRows) await support.LockAsync("customer_receipts", r.CustomerReceiptId!.Value, ct);
            var rc = await db.CustomerReceipts.AsNoTracking().Include(x => x.Allocations).FirstOrDefaultAsync(x => x.Id == r.CustomerReceiptId && x.CompanyId == r.CompanyId, ct)
                ?? throw new BusinessRuleException("refund.source", "Receipt not found.");
            if (rc.CustomerId != r.CustomerId) throw new BusinessRuleException("refund.source", $"Receipt {rc.Number} belongs to another customer.");
            if (rc.Status != CustomerReceiptStatus.Posted) throw new BusinessRuleException("refund.source", $"Receipt {rc.Number} is {rc.Status}; only posted receipts can be refunded.");
            if (r.RefundDate < rc.ReceiptDate) throw new BusinessRuleException("refund.dates", "The refund date cannot be before the receipt date.");
            available = ReceiptRefundable(rc); number = rc.Number;
        }
        else
        {
            if (lockRows) await support.LockAsync("customer_notes", r.CustomerNoteId!.Value, ct);
            var n = await db.CustomerNotes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == r.CustomerNoteId && x.CompanyId == r.CompanyId, ct)
                ?? throw new BusinessRuleException("refund.source", "Credit note not found.");
            if (n.CustomerId != r.CustomerId) throw new BusinessRuleException("refund.source", $"Credit note {n.Number} belongs to another customer.");
            if (n.Kind != NoteKind.CreditNote || n.Status != NoteStatus.Posted) throw new BusinessRuleException("refund.source", "Only posted credit notes can be refunded.");
            if (r.RefundDate < n.NoteDate) throw new BusinessRuleException("refund.dates", "The refund date cannot be before the credit note date.");
            available = n.TotalAmount; number = n.Number;
        }
        if (lockRows) await support.LockAsync("customers", r.CustomerId, ct);
        var sourceId = r.CustomerReceiptId ?? r.CustomerNoteId!.Value;
        var left = available - (await RefundedAsync(r.CompanyId, r.Id, ct)).GetValueOrDefault(sourceId);
        if (r.Amount > left)
            throw new BusinessRuleException("refund.exceeds_available", $"Only {Math.Max(0, left):0.00} of {(r.Source == RefundSource.Receipt ? "receipt" : "credit note")} {number} is left to refund.");
        var credit = -await support.LedgerBalanceAsync(r.CompanyId, r.CustomerId, ct) - await PendingRefundsAsync(r.CompanyId, r.CustomerId, r.Id, ct);
        if (r.Amount > credit)
            throw new BusinessRuleException("refund.exceeds_credit",
                $"The customer's credit balance available for refund is {Math.Max(0, credit):0.00}; the refund ({r.Amount:0.00}) would leave them owing money.");
        return number;
    }

    private async Task ValidatePaidFromAsync(Guid companyId, Guid accountId, CancellationToken ct)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("refund.account", "Paid-from account not found.");
        if (acc.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || acc.IsGroup || !acc.IsActive)
            throw new BusinessRuleException("refund.account", "Pay from an active bank or cash ledger.");
    }

    private async Task ApplyAsync(Actor actor, CustomerRefund r, CustomerRefundInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, input.CustomerId, requireActive: false, ct);
        await ValidatePaidFromAsync(actor.CompanyId, input.PaidFromAccountId, ct);
        if (!Enum.IsDefined(input.Source)) throw new BusinessRuleException("refund.source", "Unknown refund source.");
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("refund.mode", "Unknown payment mode.");
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount || input.Amount > JournalRules.MaxLineAmount)
            throw new BusinessRuleException("refund.amount", "Amount must be positive with at most 2 decimals.");
        Guid? receiptId = null, noteId = null;
        if (input.Source == RefundSource.Receipt)
        {
            receiptId = input.CustomerReceiptId ?? throw new BusinessRuleException("refund.source", "Choose the receipt to refund.");
            var br = await db.CustomerReceipts.AsNoTracking().Where(x => x.Id == receiptId && x.CompanyId == actor.CompanyId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
            if (br is null || !actor.CanAccessBranch(br.Value)) throw new BusinessRuleException("refund.source", "Receipt not found.");
        }
        else
        {
            noteId = input.CustomerNoteId ?? throw new BusinessRuleException("refund.source", "Choose the credit note to refund.");
            var br = await db.CustomerNotes.AsNoTracking().Where(x => x.Id == noteId && x.CompanyId == actor.CompanyId).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync(ct);
            if (br is null || !actor.CanAccessBranch(br.Value)) throw new BusinessRuleException("refund.source", "Credit note not found.");
        }
        r.BranchId = input.BranchId; r.CustomerId = customer.Id; r.RefundDate = input.RefundDate; r.Source = input.Source;
        r.CustomerReceiptId = receiptId; r.CustomerNoteId = noteId; r.PaidFromAccountId = input.PaidFromAccountId; r.Amount = input.Amount;
        r.Mode = input.Mode; r.Reference = SalesSupport.Clean(input.Reference, 100); r.Notes = SalesSupport.Clean(input.Notes, 1000);
        await CheckAvailableAsync(r, lockRows: false, ct); // early feedback; re-checked under locks when submitted and posted
    }

    private async Task<CustomerRefund> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM customer_refunds WHERE id = {id} FOR UPDATE", ct);
        var r = await db.CustomerRefunds.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Refund not found.");
        return r;
    }

    private async Task<List<CustomerRefundView>> ViewsAsync(IReadOnlyList<CustomerRefund> list, CancellationToken ct)
    {
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var rids = list.Where(x => x.CustomerReceiptId is not null).Select(x => x.CustomerReceiptId!.Value).Distinct().ToList();
        var nids = list.Where(x => x.CustomerNoteId is not null).Select(x => x.CustomerNoteId!.Value).Distinct().ToList();
        var rnums = await db.CustomerReceipts.AsNoTracking().Where(x => rids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var nnums = await db.CustomerNotes.AsNoTracking().Where(x => nids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        return list.Select(r => new CustomerRefundView(r.Id, r.Number, r.BranchId, r.CustomerId, names.GetValueOrDefault(r.CustomerId, ""), r.RefundDate, r.Source,
            r.CustomerReceiptId, r.CustomerNoteId, r.CustomerReceiptId is { } rid ? rnums.GetValueOrDefault(rid) : r.CustomerNoteId is { } nid ? nnums.GetValueOrDefault(nid) : null,
            r.PaidFromAccountId, r.Amount, r.Mode, r.Reference, r.Status, r.JournalId, r.Notes, r.RejectionReason, r.CreatedBy, r.CreatedAt, r.SubmittedBy,
            r.ApprovedBy, r.ApprovedAt)).ToList();
    }
}
