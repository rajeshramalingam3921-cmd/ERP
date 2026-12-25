using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record PurchaseOrderLineInput(Guid? RequisitionLineId, [Required, MaxLength(500)] string Description, Guid AccountId, decimal Quantity,
    [MaxLength(20)] string? Uom, decimal Rate, decimal GstRate, Guid? ItemId = null, Guid? ContractLineId = null);
public record PurchaseOrderInput(Guid BranchId, Guid SupplierId, DateOnly OrderDate, DateOnly? ExpectedDate, [MaxLength(2000)] string? Terms,
    [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<PurchaseOrderLineInput> Lines);

public record PurchaseOrderLineView(Guid Id, int LineNo, Guid? RequisitionLineId, string Description, Guid AccountId, decimal Quantity, string Uom,
    decimal Rate, decimal GstRate, decimal TaxableAmount, decimal TaxAmount, decimal ReceivedQuantity, decimal InvoicedQuantity, Guid? ItemId = null,
    decimal UnitFactor = 1, Guid? ContractLineId = null);
public record PurchaseOrderView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, DateOnly OrderDate, DateOnly? ExpectedDate,
    PurchaseOrderStatus Status, bool IsInterState, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount, string? Terms, string? Notes,
    string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IReadOnlyList<PurchaseOrderLineView> Lines,
    int AmendmentNo = 0, bool AmendmentPending = false);

public class PurchaseOrderService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, AuditWriter audit, Tax.TaxPolicy tax, WorkflowService workflow)
{
    public const string DocType = "PURCHASE_ORDER";
    public const string Prefix = "PO";

    public async Task<Paged<PurchaseOrderView>> ListAsync(Actor actor, PurchaseOrderStatus? status, Guid? supplierId, string? search, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).Where(p => p.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        if (status is { } s) q = q.Where(p => p.Status == s);
        if (supplierId is { } sid) q = q.Where(p => p.SupplierId == sid);
        if (!string.IsNullOrWhiteSpace(search)) { var t = $"%{search.Trim()}%"; q = q.Where(p => p.Number != null && EF.Functions.ILike(p.Number, t)); }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.OrderDate).ThenByDescending(p => p.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<PurchaseOrderView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<PurchaseOrderView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var p = await db.PurchaseOrders.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Purchase order not found.");
        return (await ViewsAsync([p], ct))[0];
    }

    public async Task<(PurchaseOrderView View, bool Replayed)> CreateAsync(Actor actor, PurchaseOrderInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (key is not null && await db.PurchaseOrders.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = new PurchaseOrder { CompanyId = actor.CompanyId, Status = PurchaseOrderStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, po, input, ct);
        po.Number = await support.NumberAsync(actor.CompanyId, po.BranchId, po.OrderDate, DocType, Prefix, ct);
        db.PurchaseOrders.Add(po);
        audit.Add(actor.CompanyId, "purchase_order.created", nameof(PurchaseOrder), po.Id, new { po.Number, po.TotalAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.PurchaseOrders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([po], ct))[0], false);
    }

    /// <summary>Creates a numbered draft order inside the caller's transaction (a selected supplier quotation); normal approval follows.</summary>
    internal async Task<PurchaseOrder> CreateDraftInTransactionAsync(Actor actor, PurchaseOrderInput input, string source, CancellationToken ct)
    {
        actor.Require(Permissions.PurchaseCreate);
        var po = new PurchaseOrder { CompanyId = actor.CompanyId, Status = PurchaseOrderStatus.Draft };
        await ApplyAsync(actor, po, input, ct);
        po.Number = await support.NumberAsync(actor.CompanyId, po.BranchId, po.OrderDate, DocType, Prefix, ct);
        db.PurchaseOrders.Add(po);
        audit.Add(actor.CompanyId, "purchase_order.created", nameof(PurchaseOrder), po.Id, new { po.Number, po.TotalAmount, source });
        return po;
    }

    public async Task<PurchaseOrderView> UpdateAsync(Actor actor, Guid id, PurchaseOrderInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, id, ct);
        if (po.Status != PurchaseOrderStatus.Draft) throw new BusinessRuleException("purchase_order.not_editable", $"A {po.Status} purchase order cannot be edited.");
        if (input.BranchId != po.BranchId) throw new BusinessRuleException("purchase_order.branch", "The branch of a numbered purchase order cannot change.");
        db.PurchaseOrderLines.RemoveRange(po.Lines);
        await db.SaveChangesAsync(ct);
        po.Lines.Clear();
        await ApplyAsync(actor, po, input, ct);
        audit.Add(actor.CompanyId, "purchase_order.updated", nameof(PurchaseOrder), po.Id, new { po.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([po], ct))[0];
    }

    public async Task<PurchaseOrderView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, id, ct);
        if (po.Status is PurchaseOrderStatus.PendingApproval or PurchaseOrderStatus.Approved) return (await ViewsAsync([po], ct))[0];
        if (po.Status != PurchaseOrderStatus.Draft) throw new BusinessRuleException("purchase_order.state", $"Only drafts can be submitted (current: {po.Status}).");
        await support.SupplierAsync(actor.CompanyId, po.SupplierId, requireActive: true, ct);
        po.SubmittedBy = actor.UserId; po.SubmittedAt = DateTimeOffset.UtcNow; po.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePurchaseApproval || await workflow.AppliesAsync(actor.CompanyId, nameof(PurchaseOrder), po.TotalAmount, ct)) po.Status = PurchaseOrderStatus.PendingApproval;
        else await ApproveCoreAsync(actor, po, ct);
        audit.Add(actor.CompanyId, "purchase_order.submitted", nameof(PurchaseOrder), po.Id, new { po.Status });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([po], ct))[0];
    }

    /// <summary>Approves the order. Under an approval chain it takes effect with the last step; before it the order keeps waiting.</summary>
    public async Task<PurchaseOrderView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PurchaseOrder), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, id, ct);
        if (po.Status == PurchaseOrderStatus.Approved && po.ApprovedBy == actor.UserId) return (await ViewsAsync([po], ct))[0];
        if (po.Status != PurchaseOrderStatus.PendingApproval)
            throw new BusinessRuleException("purchase_order.state", $"Only purchase orders awaiting approval can be approved (current: {po.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, po, "purchase order");
        if (await workflow.ApproveAsync(actor, nameof(PurchaseOrder), po.Id, note, ct))
        {
            PurchasingSupport.EnsureWithinLimit(actor, po.TotalAmount, "Purchase order");
            await ApproveCoreAsync(actor, po, ct);
            audit.Add(actor.CompanyId, "purchase_order.approved", nameof(PurchaseOrder), po.Id, new { po.TotalAmount });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([po], ct))[0];
    }

    public async Task<PurchaseOrderView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(PurchaseOrder), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("purchase_order.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, id, ct);
        if (po.Status != PurchaseOrderStatus.PendingApproval)
            throw new BusinessRuleException("purchase_order.state", $"Only purchase orders awaiting approval can be rejected (current: {po.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, po, "purchase order");
        await workflow.RejectAsync(actor, nameof(PurchaseOrder), po.Id, reason, ct);
        po.Status = PurchaseOrderStatus.Draft; po.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "purchase_order.rejected", nameof(PurchaseOrder), po.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([po], ct))[0];
    }

    /// <summary>
    /// Draft/pending orders are cancelled. An approved order with no receipts is cancelled and releases its requisition quantity;
    /// one with receipts is short-closed (no further receipts; already received goods can still be invoiced).
    /// </summary>
    public async Task<PurchaseOrderView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(actor, id, ct);
        if (po.Status is PurchaseOrderStatus.Cancelled or PurchaseOrderStatus.Closed) return (await ViewsAsync([po], ct))[0];
        if (po.Status is PurchaseOrderStatus.Draft or PurchaseOrderStatus.PendingApproval)
        {
            actor.Require(Permissions.PurchaseCreate);
            po.Status = PurchaseOrderStatus.Cancelled;
            audit.Add(actor.CompanyId, "purchase_order.cancelled", nameof(PurchaseOrder), po.Id);
        }
        else
        {
            actor.Require(Permissions.PurchaseApprove);
            if (await db.PurchaseOrderAmendments.AnyAsync(a => a.PurchaseOrderId == po.Id && a.Status == PurchaseOrderAmendmentStatus.PendingApproval, ct))
                throw new BusinessRuleException("purchase_order.amendment_pending", "An amendment of this order is awaiting approval; approve, reject or withdraw it first.");
            var hasReceipts = po.Lines.Any(l => l.ReceivedQuantity > 0) ||
                await db.GoodsReceipts.AnyAsync(g => g.PurchaseOrderId == po.Id && g.Status == ReceiptStatus.Draft, ct);
            if (hasReceipts)
            {
                if (await db.GoodsReceipts.AnyAsync(g => g.PurchaseOrderId == po.Id && g.Status == ReceiptStatus.Draft, ct))
                    throw new BusinessRuleException("purchase_order.draft_receipts", "Post or cancel the draft goods receipts of this order first.");
                po.Status = PurchaseOrderStatus.Closed;
                audit.Add(actor.CompanyId, "purchase_order.closed", nameof(PurchaseOrder), po.Id);
            }
            else
            {
                await ReleaseRequisitionsAsync(po, ct);
                await ReleaseContractsAsync(po, ct);
                po.Status = PurchaseOrderStatus.Cancelled;
                audit.Add(actor.CompanyId, "purchase_order.cancelled", nameof(PurchaseOrder), po.Id);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([po], ct))[0];
    }

    /// <summary>Approval reserves the requisition quantities; checked under lock so two orders cannot over-order one requisition.</summary>
    private async Task ApproveCoreAsync(Actor actor, PurchaseOrder po, CancellationToken ct)
    {
        var reqLineIds = po.Lines.Where(l => l.RequisitionLineId is not null).Select(l => l.RequisitionLineId!.Value).Distinct().ToList();
        if (reqLineIds.Count > 0)
        {
            var reqIds = await db.PurchaseRequisitionLines.Where(l => reqLineIds.Contains(l.Id)).Select(l => l.RequisitionId).Distinct().OrderBy(x => x).ToListAsync(ct);
            foreach (var rid in reqIds) await support.LockAsync("purchase_requisitions", rid, ct);
            var reqLines = await db.PurchaseRequisitionLines.Where(l => reqLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
            var reqs = await db.PurchaseRequisitions.Where(r => reqIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
            foreach (var group in po.Lines.Where(l => l.RequisitionLineId is not null).GroupBy(l => l.RequisitionLineId!.Value))
            {
                var rl = reqLines[group.Key];
                var req = reqs[rl.RequisitionId];
                if (req.CompanyId != actor.CompanyId || req.Status != RequisitionStatus.Approved)
                    throw new BusinessRuleException("purchase_order.requisition", $"Requisition {req.Number} is not approved or is closed.");
                var qty = group.Sum(l => l.Quantity);
                if (rl.OrderedQuantity + qty > rl.Quantity)
                    throw new BusinessRuleException("purchase_order.requisition_qty",
                        $"Requisition {req.Number} line {rl.LineNo}: only {rl.Quantity - rl.OrderedQuantity:0.###} remains to be ordered.");
                rl.OrderedQuantity += qty;
            }
            foreach (var req in reqs.Values)
            {
                var lines = await db.PurchaseRequisitionLines.Where(l => l.RequisitionId == req.Id).ToListAsync(ct);
                if (lines.All(l => l.OrderedQuantity >= l.Quantity)) req.Status = RequisitionStatus.Closed;
            }
        }
        await ReserveContractsAsync(actor, po, ct);
        po.Status = PurchaseOrderStatus.Approved; po.ApprovedBy = actor.UserId; po.ApprovedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Resolves contract lines named on an order (company-scoped; the contract must be active).</summary>
    private async Task<Dictionary<Guid, (PurchaseContractLine Line, PurchaseContract Contract)>> ContractLinesAsync(Actor actor, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (list.Count == 0) return [];
        var rows = await (from l in db.PurchaseContractLines
                          join c in db.PurchaseContracts on l.ContractId equals c.Id
                          where list.Contains(l.Id) && c.CompanyId == actor.CompanyId
                          select new { l, c }).ToListAsync(ct);
        if (rows.Count != list.Count) throw new BusinessRuleException("purchase_order.contract", "A contract line on this order does not exist.");
        var inactive = rows.FirstOrDefault(r => r.c.Status != PurchaseContractStatus.Active);
        if (inactive is not null) throw new BusinessRuleException("purchase_order.contract", $"Contract {inactive.c.Number} is not active ({inactive.c.Status}).");
        return rows.ToDictionary(r => r.l.Id, r => (r.l, r.c));
    }

    /// <summary>Approval releases quantity from the contracts, under a lock so two orders cannot overdraw one contract line.</summary>
    private async Task ReserveContractsAsync(Actor actor, PurchaseOrder po, CancellationToken ct)
    {
        var lineIds = po.Lines.Where(l => l.ContractLineId is not null).Select(l => l.ContractLineId!.Value).Distinct().ToList();
        if (lineIds.Count == 0) return;
        var contractIds = await db.PurchaseContractLines.Where(l => lineIds.Contains(l.Id)).Select(l => l.ContractId).Distinct().OrderBy(x => x).ToListAsync(ct);
        foreach (var cid in contractIds) await support.LockAsync("purchase_contracts", cid, ct);
        var lines = await ContractLinesAsync(actor, lineIds.Cast<Guid?>(), ct);
        foreach (var group in po.Lines.Where(l => l.ContractLineId is not null).GroupBy(l => l.ContractLineId!.Value))
        {
            var (cl, c) = lines[group.Key];
            if (po.OrderDate < c.ValidFrom || po.OrderDate > c.ValidTo)
                throw new BusinessRuleException("purchase_order.contract_validity", $"Contract {c.Number} is not valid on {po.OrderDate:dd MMM yyyy}.");
            var qty = group.Sum(l => l.Quantity);
            if (cl.ReleasedQuantity + qty > cl.Quantity)
                throw new BusinessRuleException("purchase_order.contract_qty",
                    $"Contract {c.Number} line {cl.LineNo}: only {cl.Quantity - cl.ReleasedQuantity:0.###} {cl.Uom} remains.");
            cl.ReleasedQuantity += qty;
        }
    }

    private async Task ReleaseContractsAsync(PurchaseOrder po, CancellationToken ct)
    {
        var lineIds = po.Lines.Where(l => l.ContractLineId is not null).Select(l => l.ContractLineId!.Value).Distinct().ToList();
        if (lineIds.Count == 0) return;
        var contractIds = await db.PurchaseContractLines.Where(l => lineIds.Contains(l.Id)).Select(l => l.ContractId).Distinct().OrderBy(x => x).ToListAsync(ct);
        foreach (var cid in contractIds) await support.LockAsync("purchase_contracts", cid, ct);
        var lines = await db.PurchaseContractLines.Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        foreach (var l in po.Lines.Where(l => l.ContractLineId is not null))
            lines[l.ContractLineId!.Value].ReleasedQuantity = Math.Max(0, lines[l.ContractLineId!.Value].ReleasedQuantity - l.Quantity);
    }

    private async Task ReleaseRequisitionsAsync(PurchaseOrder po, CancellationToken ct)
    {
        var lineIds = po.Lines.Where(l => l.RequisitionLineId is not null).Select(l => l.RequisitionLineId!.Value).Distinct().ToList();
        if (lineIds.Count == 0) return;
        var reqIds = await db.PurchaseRequisitionLines.Where(l => lineIds.Contains(l.Id)).Select(l => l.RequisitionId).Distinct().OrderBy(x => x).ToListAsync(ct);
        foreach (var rid in reqIds) await support.LockAsync("purchase_requisitions", rid, ct);
        var reqLines = await db.PurchaseRequisitionLines.Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        foreach (var l in po.Lines.Where(l => l.RequisitionLineId is not null))
        {
            var rl = reqLines[l.RequisitionLineId!.Value];
            rl.OrderedQuantity = Math.Max(0, rl.OrderedQuantity - l.Quantity);
        }
        var reqs = await db.PurchaseRequisitions.Where(r => reqIds.Contains(r.Id) && r.Status == RequisitionStatus.Closed).ToListAsync(ct);
        foreach (var r in reqs) r.Status = RequisitionStatus.Approved; // remaining quantity can be ordered again
    }

    private async Task<PurchaseOrder> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("purchase_orders", id, ct);
        var po = await db.PurchaseOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (po is null || !actor.CanAccessBranch(po.BranchId)) throw new NotFoundException("Purchase order not found.");
        return po;
    }

    private async Task ApplyAsync(Actor actor, PurchaseOrder po, PurchaseOrderInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var supplier = await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: true, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("purchase_order.lines", "Add at least one line.");
        if (input.ExpectedDate is { } ed && ed < input.OrderDate) throw new BusinessRuleException("purchase_order.expected_date", "Expected date is before the order date.");
        // Stock items always debit their inventory ledger; other lines need an expense or asset ledger.
        var items = await inventory.ItemsAsync(actor.CompanyId, input.Lines.Select(l => l.ItemId), requireActive: true, ct);
        await support.PurchaseAccountsAsync(actor.CompanyId, input.Lines.Where(l => l.ItemId is not { } i || !items[i].IsStock).Select(l => l.AccountId), ct);

        var reqLineIds = input.Lines.Where(l => l.RequisitionLineId is not null).Select(l => l.RequisitionLineId!.Value).Distinct().ToList();
        if (reqLineIds.Count > 0)
        {
            var valid = await (from l in db.PurchaseRequisitionLines
                               join r in db.PurchaseRequisitions on l.RequisitionId equals r.Id
                               where reqLineIds.Contains(l.Id) && r.CompanyId == actor.CompanyId && r.BranchId == input.BranchId && r.Status == RequisitionStatus.Approved
                               select l.Id).CountAsync(ct);
            if (valid != reqLineIds.Count)
                throw new BusinessRuleException("purchase_order.requisition", "Each requisition line must belong to an approved requisition of the same branch.");
        }

        var contractLines = await ContractLinesAsync(actor, input.Lines.Select(l => l.ContractLineId), ct);
        var ln = 0;
        foreach (var l in input.Lines)
        {
            ln++;
            if (l.ContractLineId is not { } cid) continue;
            var (cl, c) = contractLines[cid];
            if (c.SupplierId != supplier.Id)
                throw new BusinessRuleException("purchase_order.contract_supplier", $"Line {ln}: contract {c.Number} is with another supplier.");
            if (input.OrderDate < c.ValidFrom || input.OrderDate > c.ValidTo)
                throw new BusinessRuleException("purchase_order.contract_validity", $"Line {ln}: contract {c.Number} is valid from {c.ValidFrom:dd MMM yyyy} to {c.ValidTo:dd MMM yyyy}.");
            if (cl.ItemId != l.ItemId)
                throw new BusinessRuleException("purchase_order.contract_item", $"Line {ln}: the item must be the one on contract {c.Number} line {cl.LineNo}.");
            if (l.Rate != cl.Rate)
                throw new BusinessRuleException("purchase_order.contract_rate", $"Line {ln}: the rate must be the contract rate {cl.Rate:0.####}.");
            if (l.GstRate != cl.GstRate)
                throw new BusinessRuleException("purchase_order.contract_gst", $"Line {ln}: the GST rate must be the contract's {cl.GstRate:0.##}%.");
            var uom = PurchasingSupport.Clean(l.Uom, 20)?.ToUpperInvariant();
            if (uom is not null && uom != cl.Uom && !(cl.ItemId is not null && items.TryGetValue(cl.ItemId.Value, out var it) && it.Unit(l.Uom, ln).Code == cl.Uom))
                throw new BusinessRuleException("purchase_order.contract_uom", $"Line {ln}: the unit must be the contract's {cl.Uom}.");
        }

        po.BranchId = input.BranchId; po.SupplierId = supplier.Id; po.OrderDate = input.OrderDate; po.ExpectedDate = input.ExpectedDate;
        po.Terms = PurchasingSupport.Clean(input.Terms, 2000); po.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        po.IsInterState = await support.IsInterStateAsync(actor.CompanyId, branch, supplier, ct);
        var n = 0;
        decimal taxable = 0, taxTotal = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (string.IsNullOrWhiteSpace(l.Description)) throw new BusinessRuleException("purchase_order.description", $"Line {n}: description is required.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            PurchaseRules.ValidateRate(l.Rate, n);
            var item = l.ItemId is { } iid ? items[iid] : null;
            var unit = item?.Unit(l.Uom, n);
            if (item is not null) item.StockQuantity(l.Quantity, unit!.Code, unit.Factor, n);
            var amount = PurchaseRules.LineAmount(l.Quantity, l.Rate);
            var gst = PurchaseRules.Gst(amount, l.GstRate, po.IsInterState);
            po.Lines.Add(new PurchaseOrderLine
            {
                PurchaseOrderId = po.Id, LineNo = n, RequisitionLineId = l.RequisitionLineId, ContractLineId = l.ContractLineId, Description = l.Description.Trim(), ItemId = item?.Item.Id,
                AccountId = item is { IsStock: true } ? item.Item.InventoryAccountId!.Value : l.AccountId,
                Quantity = l.Quantity, Uom = unit?.Code ?? PurchasingSupport.Clean(l.Uom, 20)?.ToUpperInvariant() ?? "NOS", UnitFactor = unit?.Factor ?? 1,
                Rate = l.Rate, GstRate = l.GstRate,
                TaxableAmount = amount, TaxAmount = gst.Total,
            });
            taxable += amount; taxTotal += gst.Total;
        }
        await tax.CheckPurchaseAsync(await support.CompanyAsync(actor.CompanyId, ct), supplier, input.OrderDate,
            po.Lines.Select(x => new Tax.TaxLine(x.LineNo, x.GstRate, null)), ct);
        po.TaxableAmount = taxable; po.TaxAmount = taxTotal; po.TotalAmount = taxable + taxTotal;
    }

    private async Task<List<PurchaseOrderView>> ViewsAsync(IReadOnlyList<PurchaseOrder> list, CancellationToken ct)
    {
        var ids = list.Select(p => p.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var poIds = list.Select(p => p.Id).ToList();
        var pending = (await db.PurchaseOrderAmendments.Where(a => poIds.Contains(a.PurchaseOrderId) && a.Status == PurchaseOrderAmendmentStatus.PendingApproval)
            .Select(a => a.PurchaseOrderId).ToListAsync(ct)).ToHashSet();
        return list.Select(p => new PurchaseOrderView(p.Id, p.Number, p.BranchId, p.SupplierId, names.GetValueOrDefault(p.SupplierId, ""), p.OrderDate, p.ExpectedDate,
            p.Status, p.IsInterState, p.TaxableAmount, p.TaxAmount, p.TotalAmount, p.Terms, p.Notes, p.RejectionReason, p.CreatedBy, p.CreatedAt, p.ApprovedBy, p.ApprovedAt,
            p.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseOrderLineView(l.Id, l.LineNo, l.RequisitionLineId, l.Description, l.AccountId, l.Quantity, l.Uom,
                l.Rate, l.GstRate, l.TaxableAmount, l.TaxAmount, l.ReceivedQuantity, l.InvoicedQuantity, l.ItemId, l.UnitFactor, l.ContractLineId)).ToList(),
            p.AmendmentNo, pending.Contains(p.Id))).ToList();
    }
}
