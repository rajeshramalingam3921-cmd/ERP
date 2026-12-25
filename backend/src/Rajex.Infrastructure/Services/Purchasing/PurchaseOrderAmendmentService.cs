using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record AmendLineInput(Guid LineId, decimal Quantity, decimal Rate);
public record AmendNewLineInput([Required, MaxLength(500)] string Description, Guid AccountId, decimal Quantity, [MaxLength(20)] string? Uom, decimal Rate,
    decimal GstRate, Guid? ItemId = null);
public record PurchaseOrderAmendmentInput([Required, MaxLength(500)] string Reason, DateOnly? ExpectedDate, [MaxLength(2000)] string? Terms,
    [MaxLength(200)] List<AmendLineInput>? Lines, [MaxLength(50)] List<AmendNewLineInput>? NewLines);

public record AmendmentLineView(Guid Id, Guid? PurchaseOrderLineId, int LineNo, string Description, string Uom, decimal GstRate, decimal OldQuantity,
    decimal NewQuantity, decimal OldRate, decimal NewRate, bool IsNew);
public record PurchaseOrderAmendmentView(Guid Id, Guid PurchaseOrderId, int AmendmentNo, string Reason, PurchaseOrderAmendmentStatus Status,
    decimal OldTotal, decimal NewTotal, DateOnly? OldExpectedDate, DateOnly? NewExpectedDate, string? OldTerms, string? NewTerms,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? RejectionReason, IReadOnlyList<AmendmentLineView> Lines);

/// <summary>
/// Amendments of approved purchase orders. Quantities can be raised or lowered (never below what was received or invoiced), rates changed on
/// lines with nothing received or invoiced, lines added, and the expected date and terms changed. Lines tied to a requisition or contract keep
/// their quantity and rate (their reservations are not re-done). Applied with the approval rules of a new order; the database lets an
/// approved order change only inside the transaction that applies an approved amendment.
/// </summary>
public class PurchaseOrderAmendmentService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, AuditWriter audit, Tax.TaxPolicy tax,
    WorkflowService workflow)
{
    public async Task<List<PurchaseOrderAmendmentView>> ListAsync(Actor actor, Guid poId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var po = await db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == poId && x.CompanyId == actor.CompanyId, ct);
        if (po is null || !actor.CanAccessBranch(po.BranchId)) throw new NotFoundException("Purchase order not found.");
        var list = await db.PurchaseOrderAmendments.AsNoTracking().Include(a => a.Lines).Where(a => a.PurchaseOrderId == poId)
            .OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        return list.Select(View).ToList();
    }

    public async Task<(PurchaseOrderAmendmentView View, bool Replayed)> RequestAsync(Actor actor, Guid poId, PurchaseOrderAmendmentInput input, string? key,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (key is not null && await db.PurchaseOrderAmendments.AsNoTracking().Include(a => a.Lines)
                .FirstOrDefaultAsync(a => a.CompanyId == actor.CompanyId && a.IdempotencyKey == key, ct) is { } existing)
            return (View(existing), true);
        if (string.IsNullOrWhiteSpace(input.Reason)) throw new BusinessRuleException("po_amend.reason", "Give the reason for the amendment.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, poId, ct);
        if (po.Status != PurchaseOrderStatus.Approved)
            throw new BusinessRuleException("po_amend.state", $"Only approved purchase orders can be amended (current: {po.Status}).");
        if (await db.PurchaseOrderAmendments.AnyAsync(a => a.PurchaseOrderId == po.Id && a.Status == PurchaseOrderAmendmentStatus.PendingApproval, ct))
            throw new BusinessRuleException("po_amend.pending", "An amendment of this order is already awaiting approval.");
        var supplier = await support.SupplierAsync(actor.CompanyId, po.SupplierId, requireActive: true, ct);
        if (input.ExpectedDate is { } ed && ed < po.OrderDate) throw new BusinessRuleException("po_amend.expected_date", "Expected date is before the order date.");

        var a = new PurchaseOrderAmendment
        {
            CompanyId = actor.CompanyId, PurchaseOrderId = po.Id, AmendmentNo = po.AmendmentNo + 1, Reason = input.Reason.Trim()[..Math.Min(500, input.Reason.Trim().Length)],
            Status = PurchaseOrderAmendmentStatus.PendingApproval, IdempotencyKey = key, OldTotal = po.TotalAmount,
            OldExpectedDate = po.ExpectedDate, NewExpectedDate = input.ExpectedDate, OldTerms = po.Terms, NewTerms = PurchasingSupport.Clean(input.Terms, 2000),
        };
        var byId = po.Lines.ToDictionary(l => l.Id);
        var changes = input.Lines ?? [];
        if (changes.GroupBy(c => c.LineId).Any(g => g.Count() > 1)) throw new BusinessRuleException("po_amend.duplicate", "A line is listed twice.");
        foreach (var c in changes)
        {
            if (!byId.TryGetValue(c.LineId, out var l)) throw new BusinessRuleException("po_amend.line", "A line to change is not on this order.");
            if (c.Quantity == l.Quantity && c.Rate == l.Rate) continue;
            a.Lines.Add(new PurchaseOrderAmendmentLine { AmendmentId = a.Id, PurchaseOrderLineId = l.Id, LineNo = l.LineNo, Description = l.Description, ItemId = l.ItemId,
                AccountId = l.AccountId, Uom = l.Uom, UnitFactor = l.UnitFactor, GstRate = l.GstRate, OldQuantity = l.Quantity, NewQuantity = c.Quantity, OldRate = l.Rate, NewRate = c.Rate });
        }
        var newLines = input.NewLines ?? [];
        if (newLines.Count > 0)
        {
            var items = await inventory.ItemsAsync(actor.CompanyId, newLines.Select(l => l.ItemId), requireActive: true, ct);
            await support.PurchaseAccountsAsync(actor.CompanyId, newLines.Where(l => l.ItemId is not { } i || !items[i].IsStock).Select(l => l.AccountId), ct);
            var next = po.Lines.Max(l => l.LineNo);
            foreach (var nl in newLines)
            {
                next++;
                if (string.IsNullOrWhiteSpace(nl.Description)) throw new BusinessRuleException("po_amend.description", $"Line {next}: description is required.");
                var item = nl.ItemId is { } iid ? items[iid] : null;
                var unit = item?.Unit(nl.Uom, next);
                if (item is not null) item.StockQuantity(nl.Quantity, unit!.Code, unit.Factor, next);
                a.Lines.Add(new PurchaseOrderAmendmentLine { AmendmentId = a.Id, LineNo = next, Description = nl.Description.Trim(), ItemId = item?.Item.Id,
                    AccountId = item is { IsStock: true } ? item.Item.InventoryAccountId!.Value : nl.AccountId,
                    Uom = unit?.Code ?? PurchasingSupport.Clean(nl.Uom, 20)?.ToUpperInvariant() ?? "NOS", UnitFactor = unit?.Factor ?? 1, GstRate = nl.GstRate,
                    NewQuantity = nl.Quantity, NewRate = nl.Rate });
            }
            await tax.CheckPurchaseAsync(await support.CompanyAsync(actor.CompanyId, ct), supplier, po.OrderDate,
                a.Lines.Where(l => l.PurchaseOrderLineId is null).Select(l => new Tax.TaxLine(l.LineNo, l.GstRate, null)), ct);
        }
        if (a.Lines.Count == 0 && a.NewExpectedDate == a.OldExpectedDate && a.NewTerms == a.OldTerms)
            throw new BusinessRuleException("po_amend.no_change", "Nothing would change.");
        Validate(po, a);
        a.NewTotal = NewTotal(po, a);

        db.PurchaseOrderAmendments.Add(a);
        audit.Add(actor.CompanyId, "purchase_order.amendment_requested", nameof(PurchaseOrder), po.Id,
            new { amendmentId = a.Id, amendment = a.AmendmentNo, a.Reason, a.OldTotal, a.NewTotal, lines = a.Lines.Count });
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (!company.RequirePurchaseApproval && !await workflow.AppliesAsync(actor.CompanyId, nameof(PurchaseOrderAmendment), Math.Max(a.NewTotal, a.OldTotal), ct))
        {
            await db.SaveChangesAsync(ct);
            await ApplyAsync(actor, po, a, ct);
        }
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.PurchaseOrderAmendments.AsNoTracking().Include(x => x.Lines)
                    .FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } winner)
                return (View(winner), true);
            throw new BusinessRuleException("po_amend.pending", "An amendment of this order is already awaiting approval.");
        }
        return (View(a), false);
    }

    public async Task<PurchaseOrderAmendmentView> ApproveAsync(Actor actor, Guid poId, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PurchaseOrderAmendment), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, poId, ct);
        var a = await AmendmentAsync(po, id, ct);
        if (a.Status == PurchaseOrderAmendmentStatus.Applied && a.DecidedBy == actor.UserId) return View(a);
        if (a.Status != PurchaseOrderAmendmentStatus.PendingApproval)
            throw new BusinessRuleException("po_amend.state", $"Only amendments awaiting approval can be approved (current: {a.Status}).");
        if (a.CreatedBy == actor.UserId) throw new ForbiddenException("Maker-checker: you cannot approve an amendment you requested.");
        if (po.Status != PurchaseOrderStatus.Approved)
            throw new BusinessRuleException("po_amend.state", $"The order is now {po.Status}; it can no longer be amended.");
        if (await workflow.ApproveAsync(actor, nameof(PurchaseOrderAmendment), a.Id, note, ct))
        {
            PurchasingSupport.EnsureWithinLimit(actor, Math.Max(a.NewTotal, po.TotalAmount), "Purchase order");
            await ApplyAsync(actor, po, a, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(a);
    }

    public async Task<PurchaseOrderAmendmentView> RejectAsync(Actor actor, Guid poId, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PurchaseOrderAmendment), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("po_amend.reason", "A rejection reason is required.");
        return await DecideAsync(actor, poId, id, async a =>
        {
            if (a.CreatedBy == actor.UserId) throw new ForbiddenException("Maker-checker: you cannot reject an amendment you requested; withdraw it instead.");
            await workflow.RejectAsync(actor, nameof(PurchaseOrderAmendment), a.Id, reason, ct);
            a.Status = PurchaseOrderAmendmentStatus.Rejected; a.RejectionReason = reason.Trim()[..Math.Min(500, reason.Trim().Length)];
            return "purchase_order.amendment_rejected";
        }, ct);
    }

    public async Task<PurchaseOrderAmendmentView> WithdrawAsync(Actor actor, Guid poId, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        return await DecideAsync(actor, poId, id, a => { a.Status = PurchaseOrderAmendmentStatus.Withdrawn; return Task.FromResult("purchase_order.amendment_withdrawn"); }, ct);
    }

    private async Task<PurchaseOrderAmendmentView> DecideAsync(Actor actor, Guid poId, Guid id, Func<PurchaseOrderAmendment, Task<string>> decide, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, poId, ct);
        var a = await AmendmentAsync(po, id, ct);
        if (a.Status != PurchaseOrderAmendmentStatus.PendingApproval)
            throw new BusinessRuleException("po_amend.state", $"Only amendments awaiting approval can be decided (current: {a.Status}).");
        var action = await decide(a);
        a.DecidedBy = actor.UserId; a.DecidedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, action, nameof(PurchaseOrder), po.Id, new { amendmentId = a.Id, amendment = a.AmendmentNo, reason = a.RejectionReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(a);
    }

    /// <summary>Re-checks against the order as it is now (receipts may have arrived), then changes it inside this transaction.</summary>
    private async Task ApplyAsync(Actor actor, PurchaseOrder po, PurchaseOrderAmendment a, CancellationToken ct)
    {
        if (a.AmendmentNo != po.AmendmentNo + 1) throw new BusinessRuleException("po_amend.stale", "The order was amended meanwhile; request the change again.");
        Validate(po, a);
        a.Status = PurchaseOrderAmendmentStatus.Applied; a.DecidedBy = actor.UserId; a.DecidedAt = DateTimeOffset.UtcNow;
        a.AppliedTxid = await db.Database.SqlQueryRaw<long>("SELECT txid_current() AS \"Value\"").SingleAsync(ct);
        await db.SaveChangesAsync(ct); // the guard triggers look for this applied amendment in the current transaction
        foreach (var al in a.Lines)
        {
            var amount = PurchaseRules.LineAmount(al.NewQuantity, al.NewRate);
            var gst = PurchaseRules.Gst(amount, al.GstRate, po.IsInterState);
            if (al.PurchaseOrderLineId is { } lid)
            {
                var l = po.Lines.First(x => x.Id == lid);
                l.Quantity = al.NewQuantity; l.Rate = al.NewRate; l.TaxableAmount = amount; l.TaxAmount = gst.Total;
            }
            else
            {
                var nl = new PurchaseOrderLine { PurchaseOrderId = po.Id, LineNo = al.LineNo, Description = al.Description, ItemId = al.ItemId, AccountId = al.AccountId,
                    Quantity = al.NewQuantity, Uom = al.Uom, UnitFactor = al.UnitFactor, Rate = al.NewRate, GstRate = al.GstRate, TaxableAmount = amount, TaxAmount = gst.Total };
                po.Lines.Add(nl);
                db.PurchaseOrderLines.Add(nl);
            }
        }
        po.ExpectedDate = a.NewExpectedDate; po.Terms = a.NewTerms;
        po.TaxableAmount = po.Lines.Sum(l => l.TaxableAmount); po.TaxAmount = po.Lines.Sum(l => l.TaxAmount); po.TotalAmount = po.TaxableAmount + po.TaxAmount;
        po.AmendmentNo = a.AmendmentNo;
        a.NewTotal = po.TotalAmount;
        audit.Add(actor.CompanyId, "purchase_order.amended", nameof(PurchaseOrder), po.Id, new { amendmentId = a.Id, amendment = a.AmendmentNo, a.OldTotal, a.NewTotal, amendmentReason = a.Reason });
    }

    private static void Validate(PurchaseOrder po, PurchaseOrderAmendment a)
    {
        foreach (var al in a.Lines)
        {
            PurchaseRules.ValidateQuantity(al.NewQuantity, al.LineNo);
            PurchaseRules.ValidateRate(al.NewRate, al.LineNo);
            if (al.PurchaseOrderLineId is not { } lid) continue;
            var l = po.Lines.First(x => x.Id == lid);
            if ((l.RequisitionLineId is not null || l.ContractLineId is not null))
                throw new BusinessRuleException("po_amend.linked", $"Line {l.LineNo} comes from a requisition or contract; its quantity and rate cannot be amended.");
            var done = Math.Max(l.ReceivedQuantity, l.InvoicedQuantity);
            if (al.NewQuantity < done)
                throw new BusinessRuleException("po_amend.below_received", $"Line {l.LineNo}: {done:0.###} {l.Uom} is already received or invoiced; the quantity cannot go below that.");
            if (al.NewRate != l.Rate && done > 0)
                throw new BusinessRuleException("po_amend.rate_received", $"Line {l.LineNo}: the rate cannot change once goods are received or invoiced.");
        }
    }

    private static decimal NewTotal(PurchaseOrder po, PurchaseOrderAmendment a)
    {
        decimal total = 0;
        foreach (var l in po.Lines)
        {
            var al = a.Lines.FirstOrDefault(x => x.PurchaseOrderLineId == l.Id);
            total += al is null ? l.TaxableAmount + l.TaxAmount : Line(al.NewQuantity, al.NewRate, al.GstRate);
        }
        foreach (var al in a.Lines.Where(x => x.PurchaseOrderLineId is null)) total += Line(al.NewQuantity, al.NewRate, al.GstRate);
        return total;
        decimal Line(decimal q, decimal r, decimal g) { var amt = PurchaseRules.LineAmount(q, r); return amt + PurchaseRules.Gst(amt, g, po.IsInterState).Total; }
    }

    private async Task<PurchaseOrder> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("purchase_orders", id, ct);
        var po = await db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (po is null || !actor.CanAccessBranch(po.BranchId)) throw new NotFoundException("Purchase order not found.");
        return po;
    }

    private async Task<PurchaseOrderAmendment> AmendmentAsync(PurchaseOrder po, Guid id, CancellationToken ct) =>
        await db.PurchaseOrderAmendments.Include(a => a.Lines).FirstOrDefaultAsync(a => a.Id == id && a.PurchaseOrderId == po.Id, ct)
        ?? throw new NotFoundException("Amendment not found.");

    private static PurchaseOrderAmendmentView View(PurchaseOrderAmendment a) => new(a.Id, a.PurchaseOrderId, a.AmendmentNo, a.Reason, a.Status, a.OldTotal,
        a.NewTotal, a.OldExpectedDate, a.NewExpectedDate, a.OldTerms, a.NewTerms, a.CreatedBy, a.CreatedAt, a.DecidedBy, a.DecidedAt, a.RejectionReason,
        a.Lines.OrderBy(l => l.LineNo).Select(l => new AmendmentLineView(l.Id, l.PurchaseOrderLineId, l.LineNo, l.Description, l.Uom, l.GstRate, l.OldQuantity,
            l.NewQuantity, l.OldRate, l.NewRate, l.PurchaseOrderLineId is null)).ToList());
}
