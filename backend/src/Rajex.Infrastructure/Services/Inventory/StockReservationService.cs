using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Inventory;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

/// <summary>
/// Hard stock reservations (company setting <c>HardStockReservations</c>). Scope: an item within the order's branch (all its
/// warehouses). Approving a sales order reserves, line by line, the open quantity (in stock units) up to the branch's free stock
/// (on hand − reservations of other approved orders). A dispatch may not take stock other orders have reserved:
/// quantity dispatched ≤ on hand in the branch − reservations of other orders. Every check runs while the stock balances of the
/// item in all the branch's warehouses are locked (the stock engine's lock), so two approvals or dispatches cannot both use the
/// same free stock. Reservations are released by dispatch (up to the quantity dispatched), and in full when the order is closed or
/// cancelled; cancelling a dispatched challan puts the returned quantity back on reservation.
/// </summary>
public class StockReservationService(RajexDbContext db)
{
    public async Task<bool> EnabledAsync(Guid companyId, CancellationToken ct) =>
        await db.Companies.Where(c => c.Id == companyId).Select(c => c.HardStockReservations).FirstAsync(ct);

    /// <summary>Lock keys for the items in every active warehouse of the branch (to be passed to <see cref="StockEngine.LockAsync"/>).</summary>
    public async Task<List<(Guid Item, Guid Warehouse)>> BranchKeysAsync(Guid companyId, Guid branchId, IEnumerable<Guid> itemIds, CancellationToken ct)
    {
        var whs = await BranchWarehousesAsync(companyId, branchId, ct);
        return itemIds.Distinct().SelectMany(i => whs.Select(w => (i, w))).ToList();
    }

    public Task<List<Guid>> BranchWarehousesAsync(Guid companyId, Guid branchId, CancellationToken ct) =>
        db.Warehouses.AsNoTracking().Where(w => w.CompanyId == companyId && w.BranchId == branchId).Select(w => w.Id).ToListAsync(ct);

    /// <summary>
    /// Quantity reserved for the item in the branch by approved sales orders other than <paramref name="exceptOrderId"/>, plus the open
    /// (unissued) reservations of production orders and maintenance work orders.
    /// </summary>
    private async Task<decimal> ReservedByOthersAsync(Guid companyId, Guid branchId, Guid itemId, Guid exceptOrderId, CancellationToken ct) =>
        await (from l in db.SalesOrderLines
               join o in db.SalesOrders on l.SalesOrderId equals o.Id
               where o.CompanyId == companyId && o.BranchId == branchId && o.Status == SalesOrderStatus.Approved && o.Id != exceptOrderId && l.ItemId == itemId
               select l.ReservedQuantity).SumAsync(ct)
        + await db.MaterialReservations.Where(r => r.CompanyId == companyId && r.BranchId == branchId && r.ItemId == itemId && r.Status == MaterialReservationStatus.Open)
            .SumAsync(r => r.Quantity - r.IssuedQuantity, ct);

    /// <summary>
    /// Reserves free stock for the open quantity of an approved order (no-op when the setting is off). Opens its own stock lock, so call
    /// it once per transaction, after the order is approved and before anything else locks stock.
    /// </summary>
    public async Task ReserveAsync(Actor actor, SalesOrder o, StockEngine stock, CancellationToken ct)
    {
        if (o.Status != SalesOrderStatus.Approved || !await EnabledAsync(o.CompanyId, ct)) return;
        var itemIds = o.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var stockItems = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.Type == ItemType.Stock).Select(i => i.Id).ToListAsync(ct);
        if (stockItems.Count == 0) return;
        var whs = await BranchWarehousesAsync(o.CompanyId, o.BranchId, ct);
        if (whs.Count == 0) return;
        await stock.LockAsync(o.CompanyId, actor.UserId, stockItems.SelectMany(i => whs.Select(w => (i, w))), ct);
        foreach (var itemId in stockItems)
        {
            var free = stock.LockedQuantity(itemId, whs) - await ReservedByOthersAsync(o.CompanyId, o.BranchId, itemId, o.Id, ct)
                       - o.Lines.Where(l => l.ItemId == itemId).Sum(l => l.ReservedQuantity);
            foreach (var l in o.Lines.Where(l => l.ItemId == itemId).OrderBy(l => l.LineNo))
            {
                var open = InventoryRules.StockQuantity(l.Quantity - l.DeliveredQuantity, l.UnitFactor) - l.ReservedQuantity;
                var take = Math.Max(0, Math.Min(open, free));
                l.ReservedQuantity += take; free -= take;
            }
        }
    }

    /// <summary>
    /// Dispatch guard, called with the branch-wide lock held (see <see cref="BranchKeysAsync"/>): the stock leaving for this order may not
    /// eat into other orders' reservations. Then releases this order's reservation by the quantity dispatched.
    /// </summary>
    public async Task CheckDispatchAsync(SalesOrder so, IReadOnlyDictionary<Guid, decimal> stockQtyByItem, IReadOnlyDictionary<Guid, decimal> stockQtyByOrderLine,
        StockEngine stock, IReadOnlyDictionary<Guid, string> itemCodes, CancellationToken ct)
    {
        var whs = await BranchWarehousesAsync(so.CompanyId, so.BranchId, ct);
        foreach (var (itemId, qty) in stockQtyByItem)
        {
            var onHand = stock.LockedQuantity(itemId, whs);
            var others = await ReservedByOthersAsync(so.CompanyId, so.BranchId, itemId, so.Id, ct);
            if (qty > onHand - others)
                throw new BusinessRuleException("delivery.reserved",
                    $"{itemCodes[itemId]}: {others:0.###} of the {onHand:0.###} in stock in this branch is reserved for other orders; only {Math.Max(0, onHand - others):0.###} can be dispatched on this order.");
        }
        foreach (var l in so.Lines)
            if (stockQtyByOrderLine.TryGetValue(l.Id, out var q)) l.ReservedQuantity = Math.Max(0, l.ReservedQuantity - q);
    }

    /// <summary>A cancelled challan's goods are back in stock: hold them for the order again (up to its open quantity).</summary>
    public static void Restore(SalesOrderLine l, decimal stockQty)
    {
        var open = InventoryRules.StockQuantity(l.Quantity - l.DeliveredQuantity, l.UnitFactor);
        l.ReservedQuantity = Math.Min(open, l.ReservedQuantity + stockQty);
    }

    public static void Release(SalesOrder o)
    {
        foreach (var l in o.Lines) l.ReservedQuantity = 0;
    }
}
