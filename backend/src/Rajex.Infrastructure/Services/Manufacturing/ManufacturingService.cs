using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record BomLineInput(Guid ComponentItemId, [Range(0.001, 999999999)] decimal Quantity, [Range(0, 99.99)] decimal ScrapPercent = 0m, [MaxLength(300)] string? Notes = null);
public record BomInput([Required, MaxLength(40)] string Code, [Required, MaxLength(160)] string Name, Guid FinishedItemId,
    [Range(0.001, 999999999)] decimal OutputQuantity = 1m, [Range(0, 999999999)] decimal StandardOverhead = 0m,
    bool IsActive = true, [MaxLength(1000)] string? Notes = null, [Required, MinLength(1), MaxLength(200)] List<BomLineInput> Lines = null!);

public record BomLineView(Guid Id, int LineNo, Guid ComponentItemId, string ComponentCode, string ComponentName, string Uom, decimal Quantity, decimal ScrapPercent, decimal GrossQuantity, string? Notes);
public record BomView(Guid Id, string Code, string Name, Guid FinishedItemId, string FinishedCode, string FinishedName, string Uom,
    decimal OutputQuantity, decimal StandardOverhead, bool IsActive, string? Notes, IReadOnlyList<BomLineView> Lines, int Revision = 1, bool ChangeControlled = false);

public record ProductionOrderInput(Guid BranchId, Guid BomId, Guid SourceWarehouseId, Guid TargetWarehouseId,
    DateOnly OrderDate, DateOnly? PlannedDate, [Range(0.001, 999999999)] decimal PlannedQuantity,
    [Range(0, 999999999)] decimal OverheadCost = 0m, Guid? OverheadAccountId = null, [MaxLength(1000)] string? Notes = null);

public record IssueComponentOverride(Guid ComponentId, string? BatchNo, List<string>? SerialNos);
public record IssueMaterialsInput(DateOnly? IssueDate = null, List<IssueComponentOverride>? Overrides = null);

public record CompleteProductionInput(DateOnly CompletionDate, [Range(0.001, 999999999)] decimal CompletedQuantity,
    [Range(0, 999999999)] decimal ScrapQuantity = 0m, decimal? OverheadCost = null, Guid? OverheadAccountId = null,
    [MaxLength(40)] string? FinishedBatchNo = null, DateOnly? FinishedExpiryDate = null, List<string>? FinishedSerialNos = null,
    bool Backflush = false);

public record ProductionOrderComponentView(Guid Id, int LineNo, Guid ComponentItemId, string ComponentCode, string ComponentName, string Uom,
    decimal PlannedQuantity, decimal IssuedQuantity, string? BatchNo, IReadOnlyList<string> SerialNos, decimal ActualCost);
public record ProductionOrderView(Guid Id, string? Number, Guid BranchId, Guid BomId, string BomCode, Guid FinishedItemId, string FinishedCode, string FinishedName,
    Guid SourceWarehouseId, string SourceWarehouseCode, Guid TargetWarehouseId, string TargetWarehouseCode,
    DateOnly OrderDate, DateOnly? PlannedDate, DateOnly? CompletedDate, decimal PlannedQuantity, decimal CompletedQuantity, decimal ScrapQuantity,
    decimal OverheadCost, Guid? OverheadAccountId, decimal ActualMaterialCost, decimal TotalProductionCost, decimal UnitCost,
    string? FinishedBatchNo, DateOnly? FinishedExpiryDate, IReadOnlyList<string> FinishedSerialNos,
    ProductionOrderStatus Status, Guid? IssueJournalId, Guid? CompletionJournalId, string? Notes, DateTimeOffset CreatedAt,
    IReadOnlyList<ProductionOrderComponentView> Components,
    bool OnHold = false, string? HoldReason = null, DateTimeOffset? HeldAt = null, int RescheduleCount = 0, bool Backflushed = false,
    Guid? CreatedBy = null, Guid? SubmittedBy = null, DateTimeOffset? SubmittedAt = null, Guid? ApprovedBy = null, DateTimeOffset? ApprovedAt = null,
    string? RejectionReason = null, decimal? PlannedCost = null);
public record RescheduleInput(DateOnly PlannedDate, [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(500)] string Reason);

public record MrpRequirementRow(Guid ItemId, string ItemCode, string ItemName, string Uom, bool HasBom, string? BomCode,
    decimal SalesDemand, decimal BomComponentDemand, decimal ReorderTarget, decimal GrossRequirement,
    decimal OnHand, decimal OnOrderPurchase, decimal OnOrderProduction, decimal NetShortage, string SuggestedAction,
    int Level = 0, decimal ProductionComponentDemand = 0, IReadOnlyList<string>? DrivenBy = null);
public record MrpReport(DateOnly AsOf, int ShortageCount, IReadOnlyList<MrpRequirementRow> Rows, int Levels = 1, bool LevelsCapped = false);

/// <summary>
/// SAP PP-style Manufacturing: Bills of Materials, Production Orders with WIP ledger accounting (1148) integrated
/// through StockEngine (FIFO/Weighted Avg/Batches/Serials), and Material Requirements Planning (MRP).
/// </summary>
public class ManufacturingService(RajexDbContext db, PurchasingSupport support, StockEngine stock, JournalService journals, AuditWriter audit,
    Quality.QualityService quality, Services.Inventory.MaterialReservationService materials, Services.Inventory.StockReservationService hardReservations,
    WorkflowService workflow, PlannedCostService plannedCost)
{
    public const string DocType = "PRODUCTION_ORDER";
    public const string Prefix = "MO";
    public const string IssueSource = "ProductionIssue";
    public const string ReceiptSource = "ProductionReceipt";

    // -------------------- BOMs --------------------

    public async Task<List<BomView>> ListBomsAsync(Actor actor, bool? activeOnly, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.Boms.AsNoTracking().Include(b => b.Lines).Where(b => b.CompanyId == actor.CompanyId);
        if (activeOnly == true) q = q.Where(b => b.IsActive);
        var list = await q.OrderBy(b => b.Code).ToListAsync(ct);
        return await BomViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<BomView> GetBomAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var b = await db.Boms.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("BOM not found.");
        return (await BomViewsAsync(actor.CompanyId, [b], ct))[0];
    }

    public async Task<BomView> SaveBomAsync(Actor actor, Guid? id, BomInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code)) throw new BusinessRuleException("bom.code", "BOM code is required.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("bom.lines", "Add at least one raw-material component.");
        if (input.OutputQuantity <= 0) throw new BusinessRuleException("bom.output_qty", "Output quantity must be positive.");

        var itemIds = input.Lines.Select(l => l.ComponentItemId).Append(input.FinishedItemId).Distinct().ToList();
        var itemMap = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        if (!itemMap.TryGetValue(input.FinishedItemId, out var fg) || fg.Type != ItemType.Stock)
            throw new BusinessRuleException("bom.finished_item", "Finished item must be an existing Stock item.");
        var fgUnit = await db.Units.AsNoTracking().FirstAsync(u => u.Id == fg.UnitId, ct);

        foreach (var l in input.Lines)
        {
            if (l.ComponentItemId == input.FinishedItemId)
                throw new BusinessRuleException("bom.circular", "An item cannot be a component of its own BOM.");
            if (!itemMap.TryGetValue(l.ComponentItemId, out var comp) || comp.Type != ItemType.Stock)
                throw new BusinessRuleException("bom.component", "Every BOM component must be an existing Stock item.");
            if (l.Quantity <= 0) throw new BusinessRuleException("bom.qty", "Component quantity must be positive.");
            if (l.ScrapPercent is < 0 or >= 100) throw new BusinessRuleException("bom.scrap", "Scrap % must be between 0 and 99.99.");
        }
        // Multi-level: no component may (through its own BOMs, at any depth) need the finished item again.
        var graph = (await db.Boms.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && b.IsActive && b.Id != id)
                .SelectMany(b => b.Lines.Select(l => new { b.FinishedItemId, l.ComponentItemId })).ToListAsync(ct))
            .GroupBy(x => x.FinishedItemId).ToDictionary(g => g.Key, g => g.Select(x => x.ComponentItemId).ToHashSet());
        if (input.IsActive && LeadsTo(graph, input.Lines.Select(l => l.ComponentItemId), input.FinishedItemId) is { } loopVia)
            throw new BusinessRuleException("bom.circular",
                $"This BOM would make {fg.Code} a component of itself through {(itemMap.TryGetValue(loopVia, out var lv) ? lv.Code : "another BOM")}.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.Boms.AnyAsync(b => b.CompanyId == actor.CompanyId && b.Code == code && b.Id != id, ct))
            throw new BusinessRuleException("bom.duplicate_code", $"BOM code '{code}' already exists.");

        Bom bom;
        if (id is null)
        {
            bom = new Bom { CompanyId = actor.CompanyId };
            db.Boms.Add(bom);
        }
        else
        {
            bom = await db.Boms.Include(b => b.Lines).FirstOrDefaultAsync(b => b.Id == id && b.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("BOM not found.");
            var before = bom.Lines.OrderBy(l => l.LineNo).Select(l => (l.ComponentItemId, l.Quantity, l.ScrapPercent));
            var after = input.Lines.Select(l => (l.ComponentItemId, l.Quantity, l.ScrapPercent));
            if (bom.OutputQuantity != input.OutputQuantity || !before.SequenceEqual(after))
            {
                // Components or output changed: this is a new product version. Keep the old one.
                if (bom.ChangeControlled)
                    throw new BusinessRuleException("bom.change_control", "This BOM is under change control: change its components through an engineering change.");
                EngineeringChangeService.Snapshot(db, bom, "Direct edit", null);
                bom.Revision += 1;
            }
            db.BomLines.RemoveRange(bom.Lines);
            await db.SaveChangesAsync(ct);
            bom.Lines.Clear();
        }

        bom.Code = code;
        bom.Name = input.Name.Trim();
        bom.FinishedItemId = fg.Id;
        bom.OutputQuantity = input.OutputQuantity;
        bom.Uom = fgUnit.Code;
        bom.StandardOverhead = input.StandardOverhead;
        bom.IsActive = input.IsActive;
        bom.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var lineNo = 0;
        foreach (var l in input.Lines)
        {
            lineNo++;
            // Added explicitly: a new line with a preset key would otherwise be taken for an existing row on an update.
            var line = new BomLine
            {
                BomId = bom.Id, LineNo = lineNo, ComponentItemId = l.ComponentItemId,
                Quantity = l.Quantity, ScrapPercent = l.ScrapPercent, Notes = PurchasingSupport.Clean(l.Notes, 300)
            };
            db.BomLines.Add(line);
            if (!bom.Lines.Contains(line)) bom.Lines.Add(line);
        }

        audit.Add(actor.CompanyId, id is null ? "bom.created" : "bom.updated", nameof(Bom), bom.Id, new { bom.Code, bom.FinishedItemId, lines = bom.Lines.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await BomViewsAsync(actor.CompanyId, [bom], ct))[0];
    }

    // -------------------- Production Orders --------------------

    public async Task<Paged<ProductionOrderView>> ListOrdersAsync(Actor actor, ProductionOrderStatus? status, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.ProductionOrders.AsNoTracking().Include(o => o.Components).Where(o => o.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(o => scope.Contains(o.BranchId));
        if (status is { } s) q = q.Where(o => o.Status == s);
        var total = await q.CountAsync(ct);
        var list = await q.OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new(await OrderViewsAsync(actor.CompanyId, list, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<ProductionOrderView> GetOrderAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var o = await db.ProductionOrders.AsNoTracking().Include(x => x.Components)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Production order not found.");
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    public async Task<(ProductionOrderView View, bool Replayed)> CreateOrderAsync(Actor actor, ProductionOrderInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        if (key is not null && await db.ProductionOrders.AsNoTracking().Include(x => x.Components)
                .FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } existing)
            return ((await OrderViewsAsync(actor.CompanyId, [existing], ct))[0], true);

        await support.BranchAsync(actor, input.BranchId, ct);
        var bom = await db.Boms.AsNoTracking().Include(b => b.Lines)
            .FirstOrDefaultAsync(b => b.Id == input.BomId && b.CompanyId == actor.CompanyId && b.IsActive, ct)
            ?? throw new BusinessRuleException("production.bom", "Active BOM not found.");
        if (input.PlannedQuantity <= 0) throw new BusinessRuleException("production.qty", "Planned quantity must be positive.");

        var whs = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId && w.IsActive
            && (w.Id == input.SourceWarehouseId || w.Id == input.TargetWarehouseId)).ToDictionaryAsync(w => w.Id, ct);
        if (!whs.ContainsKey(input.SourceWarehouseId)) throw new BusinessRuleException("production.source_wh", "Source warehouse not found or inactive.");
        if (!whs.ContainsKey(input.TargetWarehouseId)) throw new BusinessRuleException("production.target_wh", "Target warehouse not found or inactive.");
        if (input.OverheadCost > 0 && input.OverheadAccountId is null)
            throw new BusinessRuleException("production.overhead_account", "Choose an overhead recovery / expense ledger when overhead cost is > 0.");
        if (input.OverheadAccountId is { } ohId && !await db.Accounts.AnyAsync(a => a.Id == ohId && a.CompanyId == actor.CompanyId && !a.IsGroup && a.IsActive, ct))
            throw new BusinessRuleException("production.overhead_account", "Overhead ledger not found or inactive.");

        var scale = input.PlannedQuantity / bom.OutputQuantity;
        var compItems = await db.Items.AsNoTracking().Where(i => bom.Lines.Select(l => l.ComponentItemId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var unitIds = compItems.Values.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var order = new ProductionOrder
        {
            CompanyId = actor.CompanyId, BranchId = input.BranchId, BomId = bom.Id, FinishedItemId = bom.FinishedItemId,
            SourceWarehouseId = input.SourceWarehouseId, TargetWarehouseId = input.TargetWarehouseId,
            OrderDate = input.OrderDate, PlannedDate = input.PlannedDate, PlannedQuantity = input.PlannedQuantity,
            OverheadCost = input.OverheadCost > 0 ? input.OverheadCost : Math.Round(bom.StandardOverhead * scale, 2, MidpointRounding.AwayFromZero),
            OverheadAccountId = input.OverheadAccountId, Status = ProductionOrderStatus.Draft,
            Notes = PurchasingSupport.Clean(input.Notes, 1000), IdempotencyKey = key
        };

        var lineNo = 0;
        foreach (var bl in bom.Lines.OrderBy(l => l.LineNo))
        {
            lineNo++;
            var raw = bl.Quantity * scale * (1m + bl.ScrapPercent / 100m);
            var allowsFrac = units[compItems[bl.ComponentItemId].UnitId].AllowsFraction;
            var planned = allowsFrac ? Math.Round(raw, 3, MidpointRounding.AwayFromZero) : Math.Ceiling(raw);
            order.Components.Add(new ProductionOrderComponent
            {
                ProductionOrderId = order.Id, LineNo = lineNo, ComponentItemId = bl.ComponentItemId, PlannedQuantity = Math.Max(0.001m, planned)
            });
        }

        db.ProductionOrders.Add(order);
        audit.Add(actor.CompanyId, "production_order.created", nameof(ProductionOrder), order.Id, new { bom = bom.Code, order.PlannedQuantity });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.ProductionOrders.AsNoTracking().Include(x => x.Components).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await OrderViewsAsync(actor.CompanyId, [winner], ct))[0], true);
        }
        return ((await OrderViewsAsync(actor.CompanyId, [order], ct))[0], false);
    }

    /// <summary>Releases the order to the shop floor, or sends it for approval when an approval chain covers its planned cost.</summary>
    public async Task<ProductionOrderView> ReleaseAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status is ProductionOrderStatus.Released or ProductionOrderStatus.PendingApproval) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        if (o.Status != ProductionOrderStatus.Draft) throw new BusinessRuleException("production.state", $"Only drafts can be released (current: {o.Status}).");
        o.RejectionReason = null;
        var cost = await plannedCost.ForAsync(actor.CompanyId, o.Id, ct);
        if (await workflow.AppliesAsync(actor.CompanyId, nameof(ProductionOrder), cost.Total, ct))
        {
            o.Status = ProductionOrderStatus.PendingApproval;
            o.SubmittedBy = actor.UserId; o.SubmittedAt = DateTimeOffset.UtcNow; o.PlannedCost = cost.Total;
            audit.Add(actor.CompanyId, "production_order.submitted", nameof(ProductionOrder), o.Id,
                new { o.PlannedCost, withoutCost = cost.Lines.Where(l => l.UnitCost is null).Select(l => l.ItemCode).ToList() });
        }
        else await ReleaseCoreAsync(actor, o, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    private async Task ReleaseCoreAsync(Actor actor, ProductionOrder o, CancellationToken ct)
    {
        o.Number = await support.NumberAsync(actor.CompanyId, o.BranchId, o.OrderDate, DocType, Prefix, ct);
        o.Status = ProductionOrderStatus.Released;
        audit.Add(actor.CompanyId, "production_order.released", nameof(ProductionOrder), o.Id, new { o.Number });
    }

    /// <summary>Approves the release of an order that waits for it. Under an approval chain it is released with the last step; before it the order keeps waiting.</summary>
    public async Task<ProductionOrderView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(ProductionOrder), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status == ProductionOrderStatus.Released && o.ApprovedBy == actor.UserId) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        if (o.Status != ProductionOrderStatus.PendingApproval)
            throw new BusinessRuleException("production.state", $"Only production orders awaiting approval can be approved (current: {o.Status}).");
        EnsureNotMaker(actor, o);
        if (await workflow.ApproveAsync(actor, nameof(ProductionOrder), o.Id, note, ct))
        {
            PurchasingSupport.EnsureWithinLimit(actor, o.PlannedCost ?? 0, "Production order");
            o.ApprovedBy = actor.UserId; o.ApprovedAt = DateTimeOffset.UtcNow;
            audit.Add(actor.CompanyId, "production_order.approved", nameof(ProductionOrder), o.Id, new { o.PlannedCost });
            await ReleaseCoreAsync(actor, o, ct);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    public async Task<ProductionOrderView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(ProductionOrder), ct);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("production.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status != ProductionOrderStatus.PendingApproval)
            throw new BusinessRuleException("production.state", $"Only production orders awaiting approval can be rejected (current: {o.Status}).");
        EnsureNotMaker(actor, o);
        await workflow.RejectAsync(actor, nameof(ProductionOrder), o.Id, why, ct);
        o.Status = ProductionOrderStatus.Draft; o.RejectionReason = why;
        audit.Add(actor.CompanyId, "production_order.rejected", nameof(ProductionOrder), o.Id, new { reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    private static void EnsureNotMaker(Actor actor, ProductionOrder o)
    {
        if (o.CreatedBy == actor.UserId || o.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or reject a production order you created or submitted.");
    }

    /// <summary>Issues raw materials from SourceWarehouse into Work-in-Progress: Dr 1148 WIP / Cr Raw Material Inventory.</summary>
    public async Task<ProductionOrderView> IssueMaterialsAsync(Actor actor, Guid id, IssueMaterialsInput? input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status == ProductionOrderStatus.InProgress) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        RequireNotHeld(o);
        if (o.Status != ProductionOrderStatus.Released) throw new BusinessRuleException("production.state", $"Only released orders can issue materials (current: {o.Status}).");

        await IssueCoreAsync(actor, o, input?.IssueDate ?? o.OrderDate, input?.Overrides, 1m, ct);

        o.Status = ProductionOrderStatus.InProgress;
        audit.Add(actor.CompanyId, "production_order.materials_issued", nameof(ProductionOrder), o.Id, new { o.Number, o.ActualMaterialCost });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    /// <summary>Stock to lock for issuing the components: the source warehouse, or with hard reservations every warehouse of the branch.</summary>
    private async Task<List<(Guid Item, Guid Warehouse)>> IssueLockKeysAsync(ProductionOrder o, bool hard, CancellationToken ct)
    {
        var keys = o.Components.Select(c => (c.ComponentItemId, o.SourceWarehouseId)).ToList();
        if (hard) keys.AddRange(await hardReservations.BranchKeysAsync(o.CompanyId, o.BranchId, o.Components.Select(c => c.ComponentItemId), ct));
        return keys.Distinct().ToList();
    }

    /// <summary>Issues the components into WIP (Dr WIP / Cr raw-material inventory) at <paramref name="factor"/> × planned quantity.</summary>
    private async Task IssueCoreAsync(Actor actor, ProductionOrder o, DateOnly issueDate, List<IssueComponentOverride>? overridesIn, decimal factor, CancellationToken ct,
        bool locked = false)
    {
        var overrides = (overridesIn ?? []).ToDictionary(x => x.ComponentId);
        // Backflush issues what the output actually consumed: the planned quantity scaled by (completed + scrap) / planned output.
        decimal QtyOf(ProductionOrderComponent c) => factor == 1m ? c.PlannedQuantity : Math.Round(c.PlannedQuantity * factor, 3, MidpointRounding.AwayFromZero);
        var hard = await hardReservations.EnabledAsync(actor.CompanyId, ct);
        if (!locked) await stock.LockAsync(actor.CompanyId, actor.UserId, await IssueLockKeysAsync(o, hard, ct), ct);
        if (hard)
        {
            // Hard reservations: the issue may not take stock held for sales orders or other orders; it consumes this order's own reservation.
            var whs = await hardReservations.BranchWarehousesAsync(actor.CompanyId, o.BranchId, ct);
            await materials.CheckIssueAsync(actor.CompanyId, o.BranchId, o.Id,
                o.Components.GroupBy(c => c.ComponentItemId).ToDictionary(g => g.Key, g => g.Sum(QtyOf)), whs, "production.reserved", ct);
        }

        var src = new StockSource(IssueSource, o.Id, o.Number, o.BranchId, issueDate);
        var invCredits = new Dictionary<Guid, decimal>();
        decimal totalMatCost = 0m;

        foreach (var c in o.Components.OrderBy(x => x.LineNo))
        {
            overrides.TryGetValue(c.Id, out var ov);
            var batch = ov?.BatchNo ?? c.BatchNo;
            var serials = ov?.SerialNos ?? c.SerialNos;
            var qty = QtyOf(c);
            if (qty <= 0) continue;
            var moves = await stock.IssueAsync(src, new StockOut(c.ComponentItemId, o.SourceWarehouseId, qty, batch, c.Id, AllowExpired: false, Serials: serials), ct);
            var cost = -moves.Sum(m => m.Value);
            c.IssuedQuantity = qty;
            c.BatchNo = batch;
            if (serials is { Count: > 0 }) c.SerialNos = serials.ToList();
            c.ActualCost = cost;
            totalMatCost += cost;

            var item = stock.ItemOf(c.ComponentItemId);
            var invAcct = item.InventoryAccountId!.Value;
            invCredits[invAcct] = invCredits.GetValueOrDefault(invAcct) + cost;
        }

        o.ActualMaterialCost = totalMatCost;
        if (totalMatCost > 0)
        {
            var wipAccount = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.WorkInProgress, ct);
            var jLines = new List<JournalLineInput> { new(wipAccount, totalMatCost, 0, $"{(factor == 1m ? "Materials issued for" : "Materials backflushed for")} {o.Number}") };
            foreach (var (accId, amt) in invCredits.Where(kv => kv.Value > 0))
                jLines.Add(new(accId, 0, amt, $"Raw materials consumed by {o.Number}"));
            var j = await journals.PostSystemJournalAsync(actor, o.BranchId, issueDate, $"Material issue for production order {o.Number}", o.Number, IssueSource, o.Id, jLines, ct);
            o.IssueJournalId = j.Id;
        }
    }

    /// <summary>Receives finished goods into TargetWarehouse: Dr Finished Goods Inventory / Cr 1148 WIP (+ Cr Overhead).</summary>
    public async Task<ProductionOrderView> CompleteAsync(Actor actor, Guid id, CompleteProductionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status == ProductionOrderStatus.Completed) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        RequireNotHeld(o);
        if (input.CompletedQuantity <= 0) throw new BusinessRuleException("production.completed_qty", "Completed quantity must be positive.");
        if (input.ScrapQuantity < 0) throw new BusinessRuleException("production.scrap_qty", "Scrap quantity cannot be negative.");
        if (input.Backflush)
        {
            // Backflush: a released order is completed in one step; its components are issued automatically for what was produced.
            if (o.Status != ProductionOrderStatus.Released)
                throw new BusinessRuleException("production.backflush_state", $"Only a released order whose materials have not been issued can be backflushed (current: {o.Status}).");
            if (input.CompletionDate < o.OrderDate) throw new BusinessRuleException("production.dates", "The completion date cannot be before the order date.");
            var serialItems = await db.Items.AsNoTracking().Where(i => o.Components.Select(c => c.ComponentItemId).Contains(i.Id) && i.TrackSerial).Select(i => i.Code).ToListAsync(ct);
            if (serialItems.Count > 0)
                throw new BusinessRuleException("production.backflush_serial", $"Serial-tracked components ({string.Join(", ", serialItems)}) must be issued with their serial numbers, not backflushed.");
            // Stock is locked once for the components and the finished item.
            await stock.LockAsync(actor.CompanyId, actor.UserId,
                (await IssueLockKeysAsync(o, await hardReservations.EnabledAsync(actor.CompanyId, ct), ct)).Append((o.FinishedItemId, o.TargetWarehouseId)), ct);
            await IssueCoreAsync(actor, o, input.CompletionDate, null, (input.CompletedQuantity + input.ScrapQuantity) / o.PlannedQuantity, ct, locked: true);
            o.Backflushed = true;
            audit.Add(actor.CompanyId, "production_order.backflushed", nameof(ProductionOrder), o.Id, new { o.Number, o.ActualMaterialCost });
        }
        else if (o.Status != ProductionOrderStatus.InProgress) throw new BusinessRuleException("production.state", $"Issue materials before completing (current: {o.Status}).");

        var overhead = input.OverheadCost ?? o.OverheadCost;
        var overheadAccId = input.OverheadAccountId ?? o.OverheadAccountId;
        if (overhead < 0) throw new BusinessRuleException("production.overhead", "Overhead cost cannot be negative.");
        if (overhead > 0)
        {
            if (overheadAccId is null) throw new BusinessRuleException("production.overhead_account", "Choose an overhead recovery ledger when overhead cost > 0.");
            if (!await db.Accounts.AnyAsync(a => a.Id == overheadAccId && a.CompanyId == actor.CompanyId && !a.IsGroup && a.IsActive, ct))
                throw new BusinessRuleException("production.overhead_account", "Overhead ledger not found or inactive.");
        }

        var totalCost = o.ActualMaterialCost + overhead;
        if (!input.Backflush) await stock.LockAsync(actor.CompanyId, actor.UserId, [(o.FinishedItemId, o.TargetWarehouseId)], ct);
        var fgItem = stock.ItemOf(o.FinishedItemId);
        var src = new StockSource(ReceiptSource, o.Id, o.Number, o.BranchId, input.CompletionDate);
        await stock.ReceiveAsync(src, new StockIn(o.FinishedItemId, o.TargetWarehouseId, input.CompletedQuantity, totalCost,
            input.FinishedBatchNo, input.FinishedExpiryDate, o.Id, Serials: input.FinishedSerialNos,
            Use: fgItem.InspectionRequired ? Domain.Inventory.StockUse.Quality : Domain.Inventory.StockUse.Unrestricted), ct);
        if (fgItem.InspectionRequired)
            await quality.CreateAutomaticLotAsync(actor, o.BranchId, Domain.Quality.InspectionOrigin.Final, null, o.Id, o.FinishedItemId, o.TargetWarehouseId,
                input.CompletedQuantity, input.CompletionDate, $"Opened automatically on completion of production order {o.Number}.", ct);

        o.CompletedDate = input.CompletionDate;
        o.CompletedQuantity = input.CompletedQuantity;
        o.ScrapQuantity = input.ScrapQuantity;
        o.OverheadCost = overhead;
        o.OverheadAccountId = overheadAccId;
        o.TotalProductionCost = totalCost;
        o.FinishedBatchNo = PurchasingSupport.Clean(input.FinishedBatchNo, 40);
        o.FinishedExpiryDate = input.FinishedExpiryDate;
        o.FinishedSerialNos = input.FinishedSerialNos?.ToList() ?? [];

        if (totalCost > 0)
        {
            var wipAccount = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.WorkInProgress, ct);
            var jLines = new List<JournalLineInput> { new(fgItem.InventoryAccountId!.Value, totalCost, 0, $"Finished goods received from {o.Number}") };
            if (o.ActualMaterialCost > 0) jLines.Add(new(wipAccount, 0, o.ActualMaterialCost, $"WIP cleared on completion of {o.Number}"));
            if (overhead > 0) jLines.Add(new(overheadAccId!.Value, 0, overhead, $"Manufacturing overhead absorbed into {o.Number}"));
            var j = await journals.PostSystemJournalAsync(actor, o.BranchId, input.CompletionDate, $"Finished goods receipt for production order {o.Number}", o.Number, ReceiptSource, o.Id, jLines, ct);
            o.CompletionJournalId = j.Id;
        }

        o.Status = ProductionOrderStatus.Completed;
        await materials.CloseForSourceAsync(o.Id, "Order completed", ct);
        audit.Add(actor.CompanyId, "production_order.completed", nameof(ProductionOrder), o.Id, new { o.Number, o.CompletedQuantity, o.TotalProductionCost });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    internal static void RequireNotHeld(ProductionOrder o)
    {
        if (o.OnHold) throw new BusinessRuleException("production.on_hold", $"Production order {o.Number} is on hold ({o.HoldReason}); resume it first.");
    }

    /// <summary>Puts a released or in-progress order on hold. Stock and journals already posted stay as they are.</summary>
    public async Task<ProductionOrderView> HoldAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("production.reason_required", "Give a reason for the hold.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.OnHold) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        if (o.Status is not (ProductionOrderStatus.Released or ProductionOrderStatus.InProgress))
            throw new BusinessRuleException("production.state", $"Only released or in-progress orders can be put on hold (current: {o.Status}).");
        o.OnHold = true; o.HoldReason = why; o.HeldAt = DateTimeOffset.UtcNow; o.HeldBy = actor.UserId;
        audit.Add(actor.CompanyId, "production_order.held", nameof(ProductionOrder), o.Id, new { o.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    public async Task<ProductionOrderView> ResumeAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (!o.OnHold) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        var heldFor = o.HeldAt is { } at ? Math.Round((DateTimeOffset.UtcNow - at).TotalHours, 1) : (double?)null;
        audit.Add(actor.CompanyId, "production_order.resumed", nameof(ProductionOrder), o.Id, new { o.Number, held = o.HoldReason, heldHours = heldFor });
        o.OnHold = false; o.HoldReason = null; o.HeldAt = null; o.HeldBy = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    /// <summary>Moves the planned date of an open order, with a reason. The old and new dates are audited.</summary>
    public async Task<ProductionOrderView> RescheduleAsync(Actor actor, Guid id, RescheduleInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        var why = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("production.reason_required", "Give a reason for the new date.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status is not (ProductionOrderStatus.Draft or ProductionOrderStatus.Released or ProductionOrderStatus.InProgress))
            throw new BusinessRuleException("production.state", $"Only open orders can be rescheduled (current: {o.Status}).");
        if (input.PlannedDate < o.OrderDate)
            throw new BusinessRuleException("production.planned_date", $"The planned date cannot be before the order date {o.OrderDate:yyyy-MM-dd}.");
        if (o.PlannedDate == input.PlannedDate) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        audit.Add(actor.CompanyId, "production_order.rescheduled", nameof(ProductionOrder), o.Id, new { o.Number, from = o.PlannedDate, to = input.PlannedDate, reason = why });
        o.PlannedDate = input.PlannedDate;
        o.RescheduleCount++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    public async Task<ProductionOrderView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status == ProductionOrderStatus.Cancelled) return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
        if (o.Status is ProductionOrderStatus.Draft or ProductionOrderStatus.PendingApproval or ProductionOrderStatus.Released)
        {
            actor.Require(Permissions.InventoryAdjust);
            o.Status = ProductionOrderStatus.Cancelled;
            o.OnHold = false;
            await materials.CloseForSourceAsync(o.Id, "Order cancelled", ct);
            audit.Add(actor.CompanyId, "production_order.cancelled", nameof(ProductionOrder), o.Id);
        }
        else
        {
            actor.Require(Permissions.InventoryApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("production.reason_required", "A reason is required to cancel a started/completed production order.");
            var revDate = reversalDate ?? o.CompletedDate ?? o.OrderDate;
            await quality.CancelAutomaticLotsAsync(actor.CompanyId, null, o.Id, reason.Trim(), ct);
            var fgMoves = await stock.OpenMovementsAsync(actor.CompanyId, ReceiptSource, o.Id, ct);
            var rmMoves = await stock.OpenMovementsAsync(actor.CompanyId, IssueSource, o.Id, ct);
            var allMoves = fgMoves.Concat(rmMoves).ToList();
            if (allMoves.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, allMoves.Select(m => (m.ItemId, m.WarehouseId)), ct);
                if (fgMoves.Count > 0) await stock.ReverseAsync(fgMoves, revDate, ct);
                if (rmMoves.Count > 0) await stock.ReverseAsync(rmMoves, revDate, ct);
            }
            if (o.CompletionJournalId is { } cj)
                await journals.ReverseSystemJournalAsync(actor, cj, revDate, $"Production order {o.Number} cancelled: {reason.Trim()}", ct);
            if (o.IssueJournalId is { } ij)
                await journals.ReverseSystemJournalAsync(actor, ij, revDate, $"Production order {o.Number} cancelled: {reason.Trim()}", ct);
            o.Status = ProductionOrderStatus.Cancelled;
            o.OnHold = false;
            await materials.CloseForSourceAsync(o.Id, "Order cancelled", ct);
            audit.Add(actor.CompanyId, "production_order.cancelled", nameof(ProductionOrder), o.Id, new { o.Number, reason });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await OrderViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    // -------------------- MRP (Material Requirements Planning) --------------------

    /// <summary>The first of <paramref name="starts"/> from which <paramref name="target"/> is reachable in the BOM graph (finished item → components), if any.</summary>
    internal static Guid? LeadsTo(Dictionary<Guid, HashSet<Guid>> graph, IEnumerable<Guid> starts, Guid target)
    {
        foreach (var start in starts.Distinct())
        {
            var seen = new HashSet<Guid>();
            var stack = new Stack<Guid>([start]);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                if (n == target) return start;
                if (!seen.Add(n) || !graph.TryGetValue(n, out var next)) continue;
                foreach (var x in next) stack.Push(x);
            }
        }
        return null;
    }

    public const int MrpMaxLevels = 25;

    /// <summary>
    /// Multi-level MRP. Every stock item gets a low-level code (its deepest position in any active BOM), and items are planned level by level:
    /// gross requirement = open sales orders + dependent demand from planned orders of its parents + components still to be issued to released
    /// production orders + reorder level; the net shortage of a manufactured item is exploded through its BOM (with scrap) into its components'
    /// dependent demand, so a shortage of a finished good reaches sub-assemblies and their raw materials. Nothing is created: the result is a plan.
    /// </summary>
    public async Task<MrpReport> MrpAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.IsActive && i.Type == ItemType.Stock).ToListAsync(ct);
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        var boms = await db.Boms.AsNoTracking().Include(b => b.Lines).Where(b => b.CompanyId == actor.CompanyId && b.IsActive).ToListAsync(ct);
        var bomByFg = boms.GroupBy(b => b.FinishedItemId).ToDictionary(g => g.Key, g => g.OrderBy(b => b.Code).First());

        var onHand = await db.StockBalances.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId)
            .GroupBy(b => b.ItemId).Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity - x.BlockedQuantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        var salesDemand = await (from l in db.SalesOrderLines.AsNoTracking()
                                 join o in db.SalesOrders.AsNoTracking() on l.SalesOrderId equals o.Id
                                 where o.CompanyId == actor.CompanyId && o.Status == SalesOrderStatus.Approved && l.ItemId != null && l.Quantity > l.DeliveredQuantity
                                 group l by l.ItemId!.Value into g
                                 select new { g.Key, Qty = g.Sum(x => (x.Quantity - x.DeliveredQuantity) * x.UnitFactor) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        var onOrderPo = await (from l in db.PurchaseOrderLines.AsNoTracking()
                               join o in db.PurchaseOrders.AsNoTracking() on l.PurchaseOrderId equals o.Id
                               where o.CompanyId == actor.CompanyId && o.Status == PurchaseOrderStatus.Approved && l.ItemId != null && l.Quantity > l.ReceivedQuantity
                               group l by l.ItemId!.Value into g
                               select new { g.Key, Qty = g.Sum(x => (x.Quantity - x.ReceivedQuantity) * x.UnitFactor) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        var onOrderMo = await db.ProductionOrders.AsNoTracking()
            .Where(o => o.CompanyId == actor.CompanyId && (o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress))
            .GroupBy(o => o.FinishedItemId).Select(g => new { g.Key, Qty = g.Sum(x => x.PlannedQuantity - x.CompletedQuantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        // Released orders have not drawn their components yet: those quantities are already committed.
        var moComponentDemand = await (from c in db.ProductionOrderComponents.AsNoTracking()
                                       join o in db.ProductionOrders.AsNoTracking() on c.ProductionOrderId equals o.Id
                                       where o.CompanyId == actor.CompanyId && o.Status == ProductionOrderStatus.Released && c.PlannedQuantity > c.IssuedQuantity
                                       group c by c.ComponentItemId into g
                                       select new { g.Key, Qty = g.Sum(x => x.PlannedQuantity - x.IssuedQuantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        // Low-level codes: a component sits one level below the deepest parent that uses it. Capped, so stored data with a loop cannot hang the run.
        var level = items.ToDictionary(i => i.Id, _ => 0);
        var capped = false;
        for (var pass = 0; pass < MrpMaxLevels; pass++)
        {
            var changed = false;
            foreach (var b in boms)
            {
                var parent = level.GetValueOrDefault(b.FinishedItemId);
                foreach (var l in b.Lines)
                    if (level.ContainsKey(l.ComponentItemId) && level[l.ComponentItemId] < parent + 1) { level[l.ComponentItemId] = parent + 1; changed = true; }
            }
            if (!changed) break;
            if (pass == MrpMaxLevels - 1) capped = true;
        }

        var dependent = new Dictionary<Guid, decimal>();
        var drivenBy = new Dictionary<Guid, SortedSet<string>>();
        var code = items.ToDictionary(i => i.Id, i => i.Code);
        var rows = new List<MrpRequirementRow>();
        foreach (var it in items.OrderBy(i => level[i.Id]).ThenBy(i => i.Code))
        {
            var sd = salesDemand.GetValueOrDefault(it.Id);
            var bd = dependent.GetValueOrDefault(it.Id);
            var pd = moComponentDemand.GetValueOrDefault(it.Id);
            var gross = sd + bd + pd + it.ReorderLevel;
            var oh = onHand.GetValueOrDefault(it.Id);
            var po = onOrderPo.GetValueOrDefault(it.Id);
            var mo = onOrderMo.GetValueOrDefault(it.Id);
            var shortage = Math.Max(0m, gross - (oh + po + mo));
            var hasBom = bomByFg.TryGetValue(it.Id, out var bom);
            if (shortage > 0 && hasBom)
            {
                var scale = shortage / bom!.OutputQuantity;
                foreach (var bl in bom.Lines.Where(l => level.ContainsKey(l.ComponentItemId) && level[l.ComponentItemId] > level[it.Id]))
                {
                    var req = Math.Round(bl.Quantity * scale * (1m + bl.ScrapPercent / 100m), 3, MidpointRounding.AwayFromZero);
                    dependent[bl.ComponentItemId] = dependent.GetValueOrDefault(bl.ComponentItemId) + req;
                    (drivenBy.TryGetValue(bl.ComponentItemId, out var set) ? set : drivenBy[bl.ComponentItemId] = new SortedSet<string>(StringComparer.Ordinal)).Add(it.Code);
                }
            }
            if (gross == 0 && oh == 0 && po == 0 && mo == 0) continue;
            var action = shortage <= 0 ? "Sufficient" : (hasBom ? "Manufacture" : "Purchase");
            rows.Add(new(it.Id, it.Code, it.Name, units.GetValueOrDefault(it.UnitId, "NOS"), hasBom, bom?.Code,
                sd, bd, it.ReorderLevel, gross, oh, po, mo, shortage, action, level[it.Id], pd,
                drivenBy.TryGetValue(it.Id, out var parents) ? parents.ToList() : []));
        }

        return new(DateOnly.FromDateTime(DateTime.UtcNow), rows.Count(r => r.NetShortage > 0),
            rows.OrderByDescending(r => r.NetShortage).ThenBy(r => r.Level).ThenBy(r => r.ItemCode).ToList(),
            rows.Count == 0 ? 0 : rows.Max(r => r.Level) + 1, capped);
    }

    private async Task<ProductionOrder> LockOrderAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("production_orders", id, ct);
        var o = await db.ProductionOrders.Include(x => x.Components).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Production order not found.");
        return o;
    }

    private async Task<List<BomView>> BomViewsAsync(Guid companyId, IReadOnlyList<Bom> list, CancellationToken ct)
    {
        var itemIds = list.Select(b => b.FinishedItemId).Concat(list.SelectMany(b => b.Lines).Select(l => l.ComponentItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var unitIds = items.Values.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        return list.Select(b =>
        {
            var fg = items.GetValueOrDefault(b.FinishedItemId);
            return new BomView(b.Id, b.Code, b.Name, b.FinishedItemId, fg?.Code ?? "", fg?.Name ?? "", b.Uom, b.OutputQuantity, b.StandardOverhead, b.IsActive, b.Notes,
                b.Lines.OrderBy(l => l.LineNo).Select(l =>
                {
                    var ci = items.GetValueOrDefault(l.ComponentItemId);
                    var u = ci is not null ? units.GetValueOrDefault(ci.UnitId, "NOS") : "NOS";
                    var gross = Math.Round(l.Quantity * (1m + l.ScrapPercent / 100m), 3, MidpointRounding.AwayFromZero);
                    return new BomLineView(l.Id, l.LineNo, l.ComponentItemId, ci?.Code ?? "", ci?.Name ?? "", u, l.Quantity, l.ScrapPercent, gross, l.Notes);
                }).ToList(), b.Revision, b.ChangeControlled);
        }).ToList();
    }

    private async Task<List<ProductionOrderView>> OrderViewsAsync(Guid companyId, IReadOnlyList<ProductionOrder> list, CancellationToken ct)
    {
        var bomIds = list.Select(o => o.BomId).Distinct().ToList();
        var boms = await db.Boms.AsNoTracking().Where(b => bomIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Code, ct);
        var whIds = list.SelectMany(o => new[] { o.SourceWarehouseId, o.TargetWarehouseId }).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var itemIds = list.Select(o => o.FinishedItemId).Concat(list.SelectMany(o => o.Components).Select(c => c.ComponentItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var unitIds = items.Values.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        return list.Select(o =>
        {
            var fg = items.GetValueOrDefault(o.FinishedItemId);
            var unitCost = o.CompletedQuantity > 0 ? Math.Round(o.TotalProductionCost / o.CompletedQuantity, 4, MidpointRounding.AwayFromZero) : 0m;
            return new ProductionOrderView(o.Id, o.Number, o.BranchId, o.BomId, boms.GetValueOrDefault(o.BomId, ""), o.FinishedItemId, fg?.Code ?? "", fg?.Name ?? "",
                o.SourceWarehouseId, whs.GetValueOrDefault(o.SourceWarehouseId, ""), o.TargetWarehouseId, whs.GetValueOrDefault(o.TargetWarehouseId, ""),
                o.OrderDate, o.PlannedDate, o.CompletedDate, o.PlannedQuantity, o.CompletedQuantity, o.ScrapQuantity,
                o.OverheadCost, o.OverheadAccountId, o.ActualMaterialCost, o.TotalProductionCost, unitCost,
                o.FinishedBatchNo, o.FinishedExpiryDate, o.FinishedSerialNos, o.Status, o.IssueJournalId, o.CompletionJournalId, o.Notes, o.CreatedAt,
                o.Components.OrderBy(c => c.LineNo).Select(c =>
                {
                    var ci = items.GetValueOrDefault(c.ComponentItemId);
                    return new ProductionOrderComponentView(c.Id, c.LineNo, c.ComponentItemId, ci?.Code ?? "", ci?.Name ?? "",
                        ci is not null ? units.GetValueOrDefault(ci.UnitId, "NOS") : "NOS",
                        c.PlannedQuantity, c.IssuedQuantity, c.BatchNo, c.SerialNos, c.ActualCost);
                }).ToList(), o.OnHold, o.HoldReason, o.HeldAt, o.RescheduleCount, o.Backflushed,
                o.CreatedBy, o.SubmittedBy, o.SubmittedAt, o.ApprovedBy, o.ApprovedAt, o.RejectionReason, o.PlannedCost);
        }).ToList();
    }
}
