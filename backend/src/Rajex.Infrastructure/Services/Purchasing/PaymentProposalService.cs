using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record ProposalLineInput(Guid SupplierInvoiceId, decimal Amount);
/// <summary>When <see cref="Lines"/> is null the proposal takes every open bill of the branch due on or before the cut-off, in full.</summary>
public record PaymentProposalInput(Guid BranchId, DateOnly ProposalDate, DateOnly PaymentDate, DateOnly DueOnOrBefore, Guid PaidFromAccountId, PaymentMode Mode,
    [MaxLength(1000)] string? Notes, [MaxLength(PaymentProposalService.MaxLines)] List<ProposalLineInput>? Lines, Guid? SupplierId = null);

public record DueBillView(Guid SupplierInvoiceId, string? Number, string SupplierInvoiceNumber, Guid SupplierId, string SupplierCode, string SupplierName,
    DateOnly InvoiceDate, DateOnly DueDate, int DaysOverdue, decimal PayableAmount, decimal Outstanding, string? InProposal);
public record ProposalLineView(Guid Id, Guid SupplierId, string SupplierName, Guid SupplierInvoiceId, string? InvoiceNumber, string SupplierInvoiceNumber,
    DateOnly DueDate, decimal Amount, decimal Outstanding, Guid? PaymentId, string? PaymentNumber);
public record ProposalSupplierTotal(Guid SupplierId, string SupplierName, int Bills, decimal Amount);
public record PaymentProposalView(Guid Id, string? Number, Guid BranchId, DateOnly ProposalDate, DateOnly PaymentDate, DateOnly DueOnOrBefore,
    Guid PaidFromAccountId, string PaidFromName, PaymentMode Mode, PaymentProposalStatus Status, decimal Total, int Bills, string? Notes, string? RejectionReason,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? SubmittedBy, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, DateTimeOffset? ExecutedAt,
    string? CancelReason, IReadOnlyList<ProposalSupplierTotal> Suppliers, IReadOnlyList<ProposalLineView> Lines);

/// <summary>
/// Payment proposal (payment run): due list → proposal → one approval for the whole batch → execute, which posts one supplier payment per
/// supplier in a single transaction. A bill can be on only one live (draft, awaiting approval or approved) proposal at a time.
/// </summary>
public class PaymentProposalService(RajexDbContext db, PurchasingSupport support, SupplierInvoiceService invoices, SupplierPaymentService payments,
    AuditWriter audit, WorkflowService workflow)
{
    public const int MaxLines = 500;
    public const string DocType = "PAYMENT_PROPOSAL";
    public const string Prefix = "PP";
    private static readonly PaymentProposalStatus[] Live = [PaymentProposalStatus.Draft, PaymentProposalStatus.PendingApproval, PaymentProposalStatus.Approved];

    /// <summary>Posted bills with an outstanding balance due on or before the cut-off, oldest due first.</summary>
    public async Task<List<DueBillView>> DueListAsync(Actor actor, DateOnly dueOnOrBefore, Guid? branchId, Guid? supplierId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SupplierInvoiceStatus.Posted && i.DueDate <= dueOnOrBefore);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (branchId is { } b) q = q.Where(i => i.BranchId == b);
        if (supplierId is { } s) q = q.Where(i => i.SupplierId == s);
        var list = await q.OrderBy(i => i.DueDate).ThenBy(i => i.Number).Take(5000).ToListAsync(ct);
        var ids = list.Select(i => i.Id).ToList();
        var outstanding = await OutstandingAsync(ids, ct);
        var inProposal = await LiveProposalsAsync(ids, null, ct);
        var sids = list.Select(i => i.SupplierId).Distinct().ToList();
        var sup = await db.Suppliers.AsNoTracking().Where(x => sids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return list.Where(i => outstanding.GetValueOrDefault(i.Id) > 0).Select(i => new DueBillView(i.Id, i.Number, i.SupplierInvoiceNumber, i.SupplierId,
            sup[i.SupplierId].Code, sup[i.SupplierId].Name, i.InvoiceDate, i.DueDate, Math.Max(0, today.DayNumber - i.DueDate.DayNumber), i.PayableAmount,
            outstanding[i.Id], inProposal.GetValueOrDefault(i.Id))).ToList();
    }

    public async Task<Paged<PaymentProposalView>> ListAsync(Actor actor, PaymentProposalStatus? status, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.PaymentProposals.AsNoTracking().Include(p => p.Lines).Where(p => p.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        if (status is { } s) q = q.Where(p => p.Status == s);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.ProposalDate).ThenByDescending(p => p.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        var views = new List<PaymentProposalView>();
        foreach (var p in items) views.Add(await ViewAsync(p, ct));
        return new Paged<PaymentProposalView>(views, page.SafePage, page.SafeSize, total);
    }

    public async Task<PaymentProposalView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var p = await db.PaymentProposals.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Payment proposal not found.");
        return await ViewAsync(p, ct);
    }

    public async Task<(PaymentProposalView View, bool Replayed)> CreateAsync(Actor actor, PaymentProposalInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        if (key is not null && await db.PaymentProposals.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return (await ViewAsync(existing, ct), true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = new PaymentProposal { CompanyId = actor.CompanyId, Status = PaymentProposalStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, p, input, ct);
        p.Number = await support.NumberAsync(actor.CompanyId, p.BranchId, p.ProposalDate, DocType, Prefix, ct);
        db.PaymentProposals.Add(p);
        audit.Add(actor.CompanyId, "payment_proposal.created", nameof(PaymentProposal), p.Id, new { p.Number, bills = p.Lines.Count, total = p.Lines.Sum(l => l.Amount) });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.PaymentProposals.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (await ViewAsync(winner, ct), true);
        }
        return (await ViewAsync(p, ct), false);
    }

    public async Task<PaymentProposalView> UpdateAsync(Actor actor, Guid id, PaymentProposalInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status != PaymentProposalStatus.Draft) throw new BusinessRuleException("proposal.not_editable", $"A {p.Status} proposal cannot be edited.");
        if (input.BranchId != p.BranchId) throw new BusinessRuleException("proposal.branch", "The branch of a numbered proposal cannot change.");
        db.PaymentProposalLines.RemoveRange(p.Lines);
        await db.SaveChangesAsync(ct);
        p.Lines.Clear();
        await ApplyAsync(actor, p, input, ct);
        audit.Add(actor.CompanyId, "payment_proposal.updated", nameof(PaymentProposal), p.Id, new { bills = p.Lines.Count, total = p.Lines.Sum(l => l.Amount) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(p, ct);
    }

    /// <summary>Sends for approval; when the company does not require payment approval the proposal is approved by the submitter.</summary>
    public async Task<PaymentProposalView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status is PaymentProposalStatus.PendingApproval or PaymentProposalStatus.Approved) return await ViewAsync(p, ct);
        if (p.Status != PaymentProposalStatus.Draft) throw new BusinessRuleException("proposal.state", $"Only drafts can be submitted (current: {p.Status}).");
        await CheckLinesAsync(p, lockInvoices: true, ct);
        p.SubmittedBy = actor.UserId; p.SubmittedAt = DateTimeOffset.UtcNow; p.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        var total = p.Lines.Sum(l => l.Amount);
        if (company.RequirePaymentApproval || await workflow.AppliesAsync(actor.CompanyId, nameof(PaymentProposal), total, ct))
        {
            p.Status = PaymentProposalStatus.PendingApproval;
            audit.Add(actor.CompanyId, "payment_proposal.submitted", nameof(PaymentProposal), p.Id, new { total });
        }
        else
        {
            p.Status = PaymentProposalStatus.Approved; p.ApprovedBy = actor.UserId; p.ApprovedAt = DateTimeOffset.UtcNow;
            audit.Add(actor.CompanyId, "payment_proposal.approved", nameof(PaymentProposal), p.Id, new { total, selfApproved = true });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(p, ct);
    }

    public async Task<PaymentProposalView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PaymentProposal), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PaymentProposalStatus.Approved && p.ApprovedBy == actor.UserId) return await ViewAsync(p, ct);
        if (p.Status != PaymentProposalStatus.PendingApproval) throw new BusinessRuleException("proposal.state", $"Only proposals awaiting approval can be approved (current: {p.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, p, "payment proposal");
        if (await workflow.ApproveAsync(actor, nameof(PaymentProposal), p.Id, note, ct))
        {
            PurchasingSupport.EnsureWithinLimit(actor, p.Lines.Sum(l => l.Amount), "Payment proposal");
            await CheckLinesAsync(p, lockInvoices: true, ct);
            p.Status = PaymentProposalStatus.Approved; p.ApprovedBy = actor.UserId; p.ApprovedAt = DateTimeOffset.UtcNow;
            audit.Add(actor.CompanyId, "payment_proposal.approved", nameof(PaymentProposal), p.Id, new { total = p.Lines.Sum(l => l.Amount) });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(p, ct);
    }

    public async Task<PaymentProposalView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PaymentProposal), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("proposal.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status != PaymentProposalStatus.PendingApproval) throw new BusinessRuleException("proposal.state", $"Only proposals awaiting approval can be rejected (current: {p.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, p, "payment proposal");
        await workflow.RejectAsync(actor, nameof(PaymentProposal), p.Id, reason, ct);
        p.Status = PaymentProposalStatus.Draft; p.RejectionReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "payment_proposal.rejected", nameof(PaymentProposal), p.Id, new { reason = p.RejectionReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(p, ct);
    }

    /// <summary>
    /// Posts one payment per supplier for an approved proposal, all in one transaction. Retrying an executed proposal returns it unchanged,
    /// so a double click or a refresh can never pay twice. If any bill was settled meanwhile, nothing is paid and the reason is returned.
    /// </summary>
    public async Task<PaymentProposalView> ExecuteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PaymentProposalStatus.Executed) return await ViewAsync(p, ct);
        if (p.Status != PaymentProposalStatus.Approved || p.ApprovedBy is not { } approver || p.ApprovedAt is not { } approvedAt)
            throw new BusinessRuleException("proposal.state", $"Only approved proposals can be executed (current: {p.Status}).");
        foreach (var g in p.Lines.GroupBy(l => l.SupplierId).OrderBy(g => g.Key))
        {
            var input = new SupplierPaymentInput(p.BranchId, g.Key, p.PaymentDate, p.PaidFromAccountId, g.Sum(l => l.Amount), p.Mode, null,
                $"Payment proposal {p.Number}", g.Select(l => new PaymentAllocationInput(l.SupplierInvoiceId, l.Amount)).ToList());
            var pay = await payments.CreatePostedForProposalAsync(actor, input, approver, approvedAt, p.Number!, ct);
            foreach (var l in g) l.PaymentId = pay.Id;
        }
        p.Status = PaymentProposalStatus.Executed; p.ExecutedAt = DateTimeOffset.UtcNow; p.ExecutedBy = actor.UserId;
        audit.Add(actor.CompanyId, "payment_proposal.executed", nameof(PaymentProposal), p.Id,
            new { payments = p.Lines.Select(l => l.SupplierId).Distinct().Count(), total = p.Lines.Sum(l => l.Amount) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(p, ct);
    }

    /// <summary>Cancels a proposal that has not been executed; the bills become free for another proposal. Executed proposals are history.</summary>
    public async Task<PaymentProposalView> CancelAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockAsync(actor, id, ct);
        if (p.Status == PaymentProposalStatus.Cancelled) return await ViewAsync(p, ct);
        if (p.Status == PaymentProposalStatus.Executed)
            throw new BusinessRuleException("proposal.executed", "An executed proposal cannot be cancelled; cancel the individual payments instead.");
        if (p.Status == PaymentProposalStatus.Approved)
        {
            actor.Require(Permissions.PaymentsApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("proposal.reason_required", "A reason is required to cancel an approved proposal.");
        }
        p.Status = PaymentProposalStatus.Cancelled; p.CancelledAt = DateTimeOffset.UtcNow; p.CancelReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "payment_proposal.cancelled", nameof(PaymentProposal), p.Id, new { reason = p.CancelReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(p, ct);
    }

    private async Task ApplyAsync(Actor actor, PaymentProposal p, PaymentProposalInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        if (input.PaymentDate < input.ProposalDate) throw new BusinessRuleException("proposal.date", "The payment date cannot be before the proposal date.");
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("proposal.mode", "Unknown payment mode.");
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == input.PaidFromAccountId && a.CompanyId == actor.CompanyId, ct);
        if (acc is null || acc.Subtype is not (Domain.Accounting.AccountSubtype.Bank or Domain.Accounting.AccountSubtype.Cash) || acc.IsGroup || !acc.IsActive)
            throw new BusinessRuleException("proposal.account", "Pay from an active bank or cash ledger.");

        List<ProposalLineInput> lines;
        if (input.Lines is null)
        {
            // Every open bill of the branch due by the cut-off that is not already on another live proposal, in full.
            var due = await DueListAsync(actor, input.DueOnOrBefore, input.BranchId, input.SupplierId, ct);
            lines = due.Where(d => d.InProposal is null).Select(d => new ProposalLineInput(d.SupplierInvoiceId, d.Outstanding)).ToList();
        }
        else lines = input.Lines;
        if (lines.Count == 0) throw new BusinessRuleException("proposal.empty", "No bills to pay: nothing open is due by the cut-off, or every due bill is already on a proposal.");
        if (lines.Count > MaxLines) throw new BusinessRuleException("proposal.too_many", $"A proposal can hold at most {MaxLines} bills.");
        if (lines.GroupBy(l => l.SupplierInvoiceId).Any(g => g.Count() > 1)) throw new BusinessRuleException("proposal.duplicate", "A bill is listed twice.");
        foreach (var l in lines)
            if (l.Amount <= 0 || decimal.Round(l.Amount, 2) != l.Amount) throw new BusinessRuleException("proposal.amount", "Amounts must be positive with at most 2 decimals.");

        p.BranchId = input.BranchId; p.ProposalDate = input.ProposalDate; p.PaymentDate = input.PaymentDate; p.DueOnOrBefore = input.DueOnOrBefore;
        p.PaidFromAccountId = input.PaidFromAccountId; p.Mode = input.Mode; p.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => lines.Select(l => l.SupplierInvoiceId).Contains(i.Id) && i.CompanyId == actor.CompanyId)
            .ToDictionaryAsync(i => i.Id, ct);
        foreach (var l in lines)
        {
            if (!invs.TryGetValue(l.SupplierInvoiceId, out var inv)) throw new BusinessRuleException("proposal.invoice", "A bill on the proposal was not found.");
            var line = new PaymentProposalLine { ProposalId = p.Id, SupplierId = inv.SupplierId, SupplierInvoiceId = inv.Id, Amount = l.Amount };
            p.Lines.Add(line);
            db.PaymentProposalLines.Add(line); // explicit: a new line with a preset key would otherwise be taken for an existing row
        }
        await CheckLinesAsync(p, lockInvoices: true, ct);
    }

    /// <summary>Every bill must be posted, of this branch, of an active supplier, not on another live proposal, and the amount within its outstanding.</summary>
    private async Task CheckLinesAsync(PaymentProposal p, bool lockInvoices, CancellationToken ct)
    {
        var ids = p.Lines.Select(l => l.SupplierInvoiceId).Distinct().OrderBy(x => x).ToList();
        if (lockInvoices) foreach (var id in ids) await support.LockAsync("supplier_invoices", id, ct);
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var outstanding = await OutstandingAsync(ids, ct);
        var elsewhere = await LiveProposalsAsync(ids, p.Id, ct);
        var sids = invs.Values.Select(i => i.SupplierId).Distinct().ToList();
        var inactive = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id) && !s.IsActive).Select(s => s.Name).ToListAsync(ct);
        if (inactive.Count > 0) throw new BusinessRuleException("proposal.supplier", $"Supplier {inactive[0]} is inactive; remove its bills.");
        foreach (var l in p.Lines)
        {
            var inv = invs[l.SupplierInvoiceId];
            if (inv.CompanyId != p.CompanyId) throw new BusinessRuleException("proposal.invoice", "A bill on the proposal was not found.");
            if (inv.Status != SupplierInvoiceStatus.Posted) throw new BusinessRuleException("proposal.invoice", $"Bill {inv.Number} is {inv.Status}; only posted bills can be paid.");
            if (inv.BranchId != p.BranchId) throw new BusinessRuleException("proposal.branch", $"Bill {inv.Number} belongs to another branch.");
            if (elsewhere.TryGetValue(inv.Id, out var other)) throw new BusinessRuleException("proposal.taken", $"Bill {inv.Number} is already on proposal {other}.");
            var open = outstanding.GetValueOrDefault(inv.Id);
            if (l.Amount > open)
                throw new BusinessRuleException("proposal.over_payment", $"Bill {inv.Number}: {l.Amount:0.00} exceeds the outstanding {open:0.00}.");
        }
    }

    private async Task<Dictionary<Guid, decimal>> OutstandingAsync(List<Guid> ids, CancellationToken ct)
    {
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).Select(i => new { i.Id, i.PayableAmount }).ToListAsync(ct);
        var paid = await invoices.PaidAmountsAsync(ids, ct);
        var debited = await invoices.DebitedAmountsAsync(ids, ct);
        return invs.ToDictionary(i => i.Id, i => i.PayableAmount - paid.GetValueOrDefault(i.Id) - debited.GetValueOrDefault(i.Id));
    }

    /// <summary>Bill id → number of the live proposal holding it (other than <paramref name="except"/>).</summary>
    private async Task<Dictionary<Guid, string?>> LiveProposalsAsync(List<Guid> ids, Guid? except, CancellationToken ct) =>
        (await (from l in db.PaymentProposalLines join p in db.PaymentProposals on l.ProposalId equals p.Id
                where ids.Contains(l.SupplierInvoiceId) && Live.Contains(p.Status) && p.Id != except
                select new { l.SupplierInvoiceId, p.Number }).ToListAsync(ct))
        .GroupBy(x => x.SupplierInvoiceId).ToDictionary(g => g.Key, g => (string?)g.First().Number);

    private async Task<PaymentProposal> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("payment_proposals", id, ct);
        var p = await db.PaymentProposals.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Payment proposal not found.");
        return p;
    }

    private async Task<PaymentProposalView> ViewAsync(PaymentProposal p, CancellationToken ct)
    {
        var ids = p.Lines.Select(l => l.SupplierInvoiceId).Distinct().ToList();
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, i.Number, i.SupplierInvoiceNumber, i.DueDate }).ToDictionaryAsync(i => i.Id, ct);
        var outstanding = await OutstandingAsync(ids, ct);
        var sids = p.Lines.Select(l => l.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var pids = p.Lines.Where(l => l.PaymentId != null).Select(l => l.PaymentId!.Value).Distinct().ToList();
        var pays = await db.SupplierPayments.AsNoTracking().Where(x => pids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var acc = await db.Accounts.AsNoTracking().Where(a => a.Id == p.PaidFromAccountId).Select(a => a.Code + " " + a.Name).FirstOrDefaultAsync(ct) ?? "";
        var lines = p.Lines.OrderBy(l => names.GetValueOrDefault(l.SupplierId)).ThenBy(l => invs[l.SupplierInvoiceId].DueDate)
            .Select(l => new ProposalLineView(l.Id, l.SupplierId, names.GetValueOrDefault(l.SupplierId, ""), l.SupplierInvoiceId, invs[l.SupplierInvoiceId].Number,
                invs[l.SupplierInvoiceId].SupplierInvoiceNumber, invs[l.SupplierInvoiceId].DueDate, l.Amount, outstanding.GetValueOrDefault(l.SupplierInvoiceId),
                l.PaymentId, l.PaymentId is { } pid ? pays.GetValueOrDefault(pid) : null)).ToList();
        var suppliers = lines.GroupBy(l => (l.SupplierId, l.SupplierName)).Select(g => new ProposalSupplierTotal(g.Key.SupplierId, g.Key.SupplierName, g.Count(), g.Sum(l => l.Amount)))
            .OrderBy(s => s.SupplierName).ToList();
        return new PaymentProposalView(p.Id, p.Number, p.BranchId, p.ProposalDate, p.PaymentDate, p.DueOnOrBefore, p.PaidFromAccountId, acc, p.Mode, p.Status,
            p.Lines.Sum(l => l.Amount), p.Lines.Count, p.Notes, p.RejectionReason, p.CreatedBy, p.CreatedAt, p.SubmittedBy, p.ApprovedBy, p.ApprovedAt, p.ExecutedAt,
            p.CancelReason, suppliers, lines);
    }
}
