using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Maintenance;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

public record WorkOrderReservationLine(Guid ItemId, decimal Quantity);
public record WorkOrderReservationInput([Required, MinLength(1), MaxLength(100)] List<WorkOrderReservationLine> Lines);
public record MaterialReservationReleaseBody([Required, MaxLength(500)] string Reason);
public record MaterialReservationView(Guid Id, Guid BranchId, Guid ItemId, string ItemCode, string ItemName, MaterialReservationSource SourceType, Guid SourceId,
    string? SourceNumber, DateOnly? RequiredDate, decimal Quantity, decimal IssuedQuantity, decimal Remaining, decimal Requested, MaterialReservationStatus Status,
    DateTimeOffset? ClosedAt, string? CloseReason);
public record MaterialReservationResult(IReadOnlyList<MaterialReservationView> Lines, [property: ServerText] IReadOnlyList<string> Shortfalls);

/// <summary>
/// Hard reservations of branch stock for production orders and maintenance work orders, under the same company setting and the same
/// branch-wide stock lock as sales-order reservations. Free stock for an item in a branch = usable quantity on hand − quantity reserved for
/// approved sales orders − open production / maintenance reservations of other orders. Reserving takes what is free up to the need and
/// reports any shortfall; issuing to the order may not eat into other reservations and consumes its own; completing or cancelling the order
/// closes the rest.
/// </summary>
public class MaterialReservationService(RajexDbContext db, StockEngine stock, StockReservationService sales, AuditWriter audit)
{
    /// <summary>Open (unissued) material reservations of an item in a branch, other than the given order's.</summary>
    public Task<decimal> OpenByOthersAsync(Guid companyId, Guid branchId, Guid itemId, Guid? exceptSourceId, CancellationToken ct) =>
        db.MaterialReservations.Where(r => r.CompanyId == companyId && r.BranchId == branchId && r.ItemId == itemId && r.Status == MaterialReservationStatus.Open
                && (exceptSourceId == null || r.SourceId != exceptSourceId))
            .SumAsync(r => r.Quantity - r.IssuedQuantity, ct);

    private Task<decimal> SalesReservedAsync(Guid companyId, Guid branchId, Guid itemId, CancellationToken ct) =>
        (from l in db.SalesOrderLines
         join o in db.SalesOrders on l.SalesOrderId equals o.Id
         where o.CompanyId == companyId && o.BranchId == branchId && o.Status == SalesOrderStatus.Approved && l.ItemId == itemId
         select l.ReservedQuantity).SumAsync(ct);

    public async Task<MaterialReservationResult> ReserveProductionAsync(Actor actor, Guid orderId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await RequireEnabledAsync(actor, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM production_orders WHERE id = {orderId} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var o = await db.ProductionOrders.AsNoTracking().Include(x => x.Components).FirstOrDefaultAsync(x => x.Id == orderId && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Production order not found.");
        if (o.Status != ProductionOrderStatus.Released)
            throw new BusinessRuleException("reservation.state", $"Materials are reserved for a released order before they are issued (current: {o.Status}).");
        var need = o.Components.GroupBy(c => c.ComponentItemId).ToDictionary(g => g.Key, g => g.Sum(c => c.PlannedQuantity));
        var result = await ReserveCoreAsync(actor, o.BranchId, MaterialReservationSource.ProductionOrder, o.Id, o.Number, o.PlannedDate ?? o.OrderDate, need, ct);
        audit.Add(actor.CompanyId, "material_reservation.production", nameof(ProductionOrder), o.Id, new { o.Number, shortfalls = result.Shortfalls });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result with { Lines = await ListAsync(actor, o.Id, null, false, ct) };
    }

    /// <summary>Sets the spare parts held for a work order: each line is the total quantity wanted (issued so far included).</summary>
    public async Task<MaterialReservationResult> ReserveWorkOrderAsync(Actor actor, Guid workOrderId, WorkOrderReservationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        actor.Require(Permissions.InventoryView);
        await RequireEnabledAsync(actor, ct);
        var lines = input.Lines ?? [];
        if (lines.Count == 0) throw new BusinessRuleException("reservation.lines", "Add at least one spare part.");
        if (lines.GroupBy(l => l.ItemId).Any(g => g.Count() > 1)) throw new BusinessRuleException("reservation.lines", "An item is listed twice.");
        if (lines.Any(l => l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity))
            throw new BusinessRuleException("reservation.quantity", "Quantities must be positive (up to 3 decimals).");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM maintenance_work_orders WHERE id = {workOrderId} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var wo = await db.MaintenanceWorkOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == workOrderId && x.CompanyId == actor.CompanyId, ct);
        if (wo is null || !actor.CanAccessBranch(wo.BranchId)) throw new NotFoundException("Work order not found.");
        if (wo.Status is not (MaintenanceStatus.Open or MaintenanceStatus.InProgress))
            throw new BusinessRuleException("reservation.state", $"Spares are reserved for open or in-progress work orders (current: {wo.Status}).");
        var result = await ReserveCoreAsync(actor, wo.BranchId, MaterialReservationSource.MaintenanceWorkOrder, wo.Id, wo.Number, wo.PlannedDate,
            lines.ToDictionary(l => l.ItemId, l => l.Quantity), ct);
        audit.Add(actor.CompanyId, "material_reservation.work_order", nameof(MaintenanceWorkOrder), wo.Id, new { wo.Number, shortfalls = result.Shortfalls });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result with { Lines = await ListAsync(actor, wo.Id, null, false, ct) };
    }

    private async Task<MaterialReservationResult> ReserveCoreAsync(Actor actor, Guid branchId, MaterialReservationSource type, Guid sourceId, string? number,
        DateOnly? required, Dictionary<Guid, decimal> need, CancellationToken ct)
    {
        var items = await db.Items.AsNoTracking().Where(i => need.Keys.Contains(i.Id) && i.CompanyId == actor.CompanyId).ToDictionaryAsync(i => i.Id, ct);
        if (items.Count != need.Count) throw new BusinessRuleException("reservation.item", "Item not found.");
        var stockItems = need.Keys.Where(i => items[i].Type == ItemType.Stock).ToList();
        if (stockItems.Count == 0) throw new BusinessRuleException("reservation.item", "None of these items is held in stock.");
        var keys = await sales.BranchKeysAsync(actor.CompanyId, branchId, stockItems, ct);
        if (keys.Count == 0) throw new BusinessRuleException("reservation.warehouse", "The branch has no warehouse.");
        var whs = keys.Select(k => k.Warehouse).Distinct().ToList();
        await stock.LockAsync(actor.CompanyId, actor.UserId, keys, ct);
        var existing = await db.MaterialReservations.Where(r => r.SourceId == sourceId).ToListAsync(ct);
        var shortfalls = new List<string>();
        foreach (var itemId in stockItems)
        {
            var row = existing.FirstOrDefault(r => r.ItemId == itemId);
            if (row is null)
            {
                row = new MaterialReservation { CompanyId = actor.CompanyId, BranchId = branchId, ItemId = itemId, SourceType = type, SourceId = sourceId };
                db.MaterialReservations.Add(row);
            }
            row.RequestedQuantity = need[itemId];
            row.SourceNumber = number; row.RequiredDate = required; row.Status = MaterialReservationStatus.Open; row.ClosedAt = null; row.CloseReason = null;
            var wantRemaining = Math.Max(0, need[itemId] - row.IssuedQuantity);
            var free = stock.LockedQuantity(itemId, whs) - await SalesReservedAsync(actor.CompanyId, branchId, itemId, ct)
                       - await OpenByOthersAsync(actor.CompanyId, branchId, itemId, sourceId, ct);
            var take = Math.Max(0, Math.Min(wantRemaining, free));
            row.Quantity = row.IssuedQuantity + take;
            if (take < wantRemaining) shortfalls.Add($"{items[itemId].Code}: {take:0.###} of {wantRemaining:0.###} reserved ({wantRemaining - take:0.###} short)");
        }
        // Items no longer wanted on a work order: release what is unissued.
        foreach (var gone in existing.Where(r => !need.ContainsKey(r.ItemId) && r.Status == MaterialReservationStatus.Open))
        {
            gone.Quantity = gone.IssuedQuantity;
            gone.RequestedQuantity = gone.IssuedQuantity;
        }
        return new MaterialReservationResult([], shortfalls);
    }

    public async Task<IReadOnlyList<MaterialReservationView>> ReleaseAsync(Actor actor, Guid sourceId, string reason, CancellationToken ct = default)
    {
        var why = Clean(reason) ?? throw new BusinessRuleException("reservation.reason", "Give a reason.");
        var rows = await db.MaterialReservations.Where(r => r.SourceId == sourceId && r.CompanyId == actor.CompanyId).ToListAsync(ct);
        if (rows.Count == 0) throw new NotFoundException("No reservations for this order.");
        actor.Require(rows[0].SourceType == MaterialReservationSource.ProductionOrder ? Permissions.InventoryAdjust : Permissions.MaintenanceManage);
        if (!actor.CanAccessBranch(rows[0].BranchId)) throw new NotFoundException("No reservations for this order.");
        Close(rows, why);
        audit.Add(actor.CompanyId, "material_reservation.released", rows[0].SourceType.ToString(), sourceId, new { reason = why });
        await db.SaveChangesAsync(ct);
        return await ListAsync(actor, sourceId, null, false, ct);
    }

    public async Task<IReadOnlyList<MaterialReservationView>> ListAsync(Actor actor, Guid? sourceId, Guid? itemId, bool openOnly, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.MaterialReservations.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (sourceId is { } s) q = q.Where(r => r.SourceId == s);
        if (itemId is { } i) q = q.Where(r => r.ItemId == i);
        if (openOnly) q = q.Where(r => r.Status == MaterialReservationStatus.Open && r.Quantity > r.IssuedQuantity);
        var rows = await q.OrderBy(r => r.RequiredDate).ThenBy(r => r.SourceNumber).Take(1000).ToListAsync(ct);
        var ids = rows.Select(r => r.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return rows.Select(r => new MaterialReservationView(r.Id, r.BranchId, r.ItemId, items[r.ItemId].Code, items[r.ItemId].Name, r.SourceType, r.SourceId, r.SourceNumber,
            r.RequiredDate, r.Quantity, r.IssuedQuantity, r.Status == MaterialReservationStatus.Open ? r.Quantity - r.IssuedQuantity : 0,
            r.RequestedQuantity, r.Status, r.ClosedAt, r.CloseReason)).ToList();
    }

    /// <summary>
    /// Issue guard for a production order or work order, called inside its transaction with the branch-wide lock held (keys from
    /// <see cref="StockReservationService.BranchKeysAsync"/>) and before the stock moves: the quantity issued may not take stock reserved for
    /// sales orders or other orders. Then consumes the order's own reservation by the quantity issued.
    /// </summary>
    public async Task CheckIssueAsync(Guid companyId, Guid branchId, Guid sourceId, IReadOnlyDictionary<Guid, decimal> qtyByItem, IReadOnlyCollection<Guid> branchWarehouses,
        string errorCode, CancellationToken ct)
    {
        var own = await db.MaterialReservations.Where(r => r.SourceId == sourceId && r.Status == MaterialReservationStatus.Open).ToListAsync(ct);
        foreach (var (itemId, qty) in qtyByItem)
        {
            if (qty <= 0) continue;
            var onHand = stock.LockedQuantity(itemId, branchWarehouses);
            var others = await SalesReservedAsync(companyId, branchId, itemId, ct) + await OpenByOthersAsync(companyId, branchId, itemId, sourceId, ct);
            if (qty > onHand - others)
                throw new BusinessRuleException(errorCode,
                    $"{stock.ItemOf(itemId).Code}: {others:0.###} of the {onHand:0.###} in stock in this branch is reserved for other orders; only {Math.Max(0, onHand - others):0.###} can be issued here.");
            if (own.FirstOrDefault(r => r.ItemId == itemId) is { } row) row.IssuedQuantity = Math.Min(row.Quantity, row.IssuedQuantity + qty);
        }
    }

    /// <summary>Closes the order's open reservations (order completed or cancelled); call inside the order's transaction.</summary>
    public async Task CloseForSourceAsync(Guid sourceId, string reason, CancellationToken ct)
    {
        var rows = await db.MaterialReservations.Where(r => r.SourceId == sourceId && r.Status == MaterialReservationStatus.Open).ToListAsync(ct);
        Close(rows, reason);
    }

    private static void Close(List<MaterialReservation> rows, string reason)
    {
        foreach (var r in rows.Where(r => r.Status == MaterialReservationStatus.Open))
        {
            r.Status = MaterialReservationStatus.Closed; r.ClosedAt = DateTimeOffset.UtcNow; r.CloseReason = reason;
        }
    }

    private async Task RequireEnabledAsync(Actor actor, CancellationToken ct)
    {
        if (!await sales.EnabledAsync(actor.CompanyId, ct))
            throw new BusinessRuleException("reservation.disabled", "Hard stock reservations are switched off for this company (company settings).");
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, 500)];
}
