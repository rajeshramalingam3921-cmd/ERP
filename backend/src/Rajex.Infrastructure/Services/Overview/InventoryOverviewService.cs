using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Overview;

public record WarehouseStock(Guid WarehouseId, string Code, string Name, decimal Quantity, decimal Value, decimal? SharePercent);
public record StockPoint(string Month, decimal Value, decimal Quantity);
public record MovementRow(DateOnly Date, string? SourceNumber, string SourceType, string ItemCode, string ItemName, string Warehouse, decimal Quantity);
public record BatchRow(string BatchNo, string ItemCode, string ItemName, DateOnly FirstReceived, DateOnly? ExpiryDate, decimal OnHand);
public record CycleCountRow(Guid Id, string? Number, string Warehouse, DateOnly CountDate, int Lines, int Counted, int Variances);
public record HoldStock(decimal QualityQuantity, decimal QualityValue, decimal BlockedQuantity, decimal BlockedValue, int Items);
public record InventoryOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, IReadOnlyList<WarehouseStock> Warehouses, IReadOnlyList<StockPoint> Trend,
    IReadOnlyList<MovementRow> Movements, IReadOnlyList<BatchRow> Batches, IReadOnlyList<CycleCountRow> CycleCounts, IReadOnlyList<LowStockItem> LowStock,
    int BelowReorder, HoldStock Hold, string BinNote);

/// <summary>
/// The inventory overview, from the stock movement ledger (values as at each month end) and current stock balances (quality hold and
/// blocked stock). Only the warehouses of the user's branches are counted.
/// </summary>
public class InventoryOverviewService(RajexDbContext db, MisService mis)
{
    public async Task<InventoryOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);
        var c = actor.CompanyId;
        var wq = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == c);
        if (actor.BranchScope is { } scope) wq = wq.Where(w => scope.Contains(w.BranchId));
        var warehouses = await wq.OrderBy(w => w.Code).ToListAsync(ct);
        var whIds = warehouses.Select(w => w.Id).ToList();
        var moves = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == c && whIds.Contains(m.WarehouseId));

        // Month-end value and quantity: everything before the first trend month, then each month's movements on top.
        var first = p.MonthStarts[0];
        var opening = await moves.Where(m => m.MovementDate < first).GroupBy(_ => 1)
            .Select(g => new { Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).FirstOrDefaultAsync(ct);
        var monthly = await moves.Where(m => m.MovementDate >= first && m.MovementDate <= p.To)
            .GroupBy(m => new { m.MovementDate.Year, m.MovementDate.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).ToListAsync(ct);
        decimal q = opening?.Q ?? 0, v = opening?.V ?? 0;
        var trend = new List<StockPoint>();
        for (var i = 0; i < p.MonthStarts.Count; i++)
        {
            var m = p.MonthStarts[i];
            var row = monthly.FirstOrDefault(x => x.Year == m.Year && x.Month == m.Month);
            q += row?.Q ?? 0; v += row?.V ?? 0;
            trend.Add(new StockPoint(p.Months[i], v, q));
        }

        var byWarehouse = await moves.Where(m => m.MovementDate <= p.To).GroupBy(m => m.WarehouseId)
            .Select(g => new { g.Key, Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).ToListAsync(ct);
        var total = byWarehouse.Sum(x => x.V);
        var whRows = warehouses.Select(w => (w, s: byWarehouse.FirstOrDefault(x => x.Key == w.Id)))
            .Where(x => x.w.IsActive || x.s is not null)
            .Select(x => new WarehouseStock(x.w.Id, x.w.Code, x.w.Name, x.s?.Q ?? 0, x.s?.V ?? 0, OverviewSupport.Percent(x.s?.V ?? 0, total)))
            .OrderByDescending(x => x.Value).ToList();

        var section = await mis.InventoryAsync(actor, p.To < today ? p.To : today, null, ct);

        // Stock held for inspection or blocked, valued at each balance's average cost.
        var balances = await db.StockBalances.AsNoTracking().Where(b => b.CompanyId == c && whIds.Contains(b.WarehouseId) && (b.QualityQuantity != 0 || b.BlockedQuantity != 0))
            .Select(b => new { b.ItemId, b.Quantity, b.Value, b.QualityQuantity, b.BlockedQuantity }).ToListAsync(ct);
        decimal Avg(decimal qty, decimal val) => qty == 0 ? 0 : val / qty;
        var hold = new HoldStock(balances.Sum(b => b.QualityQuantity), Math.Round(balances.Sum(b => b.QualityQuantity * Avg(b.Quantity, b.Value)), 2),
            balances.Sum(b => b.BlockedQuantity), Math.Round(balances.Sum(b => b.BlockedQuantity * Avg(b.Quantity, b.Value)), 2),
            balances.Select(b => b.ItemId).Distinct().Count());

        var activeSkus = await db.Items.CountAsync(i => i.CompanyId == c && i.IsActive && i.Type == ItemType.Stock, ct);
        var empty = Array.Empty<decimal?>();
        var kpis = new List<Kpi>
        {
            OverviewSupport.FromTrend("stock-value", "Total stock value", "inr", trend.Select(t => (decimal?)t.Value).ToList(), "As at the month end"),
            OverviewSupport.FromTrend("stock-quantity", "Total stock quantity", "quantity", trend.Select(t => (decimal?)t.Quantity).ToList(), "All units added together"),
            new("warehouses", "Warehouses", warehouses.Count(w => w.IsActive), null, "count", empty),
            new("skus", "Active stock items", activeSkus, null, "count", empty),
            new("low-stock", "Low stock items", section.BelowReorder, null, "count", empty, "At or below the reorder level"),
            new("hold-value", "Quality hold and blocked", hold.QualityValue + hold.BlockedValue, null, "inr", empty, $"{hold.Items} item(s), now"),
        };

        var recent = await (from m in moves
                            join i in db.Items on m.ItemId equals i.Id
                            join w in db.Warehouses on m.WarehouseId equals w.Id
                            orderby m.MovementDate descending, m.Sequence descending
                            select new MovementRow(m.MovementDate, m.SourceNumber, m.SourceType, i.Code, i.Name, w.Code, m.Quantity)).Take(8).ToListAsync(ct);

        var batchKeys = await moves.Where(m => m.BatchNo != null && m.Quantity > 0).GroupBy(m => new { m.ItemId, m.BatchNo })
            .Select(g => new { g.Key.ItemId, g.Key.BatchNo, First = g.Min(m => m.MovementDate), Expiry = g.Max(m => m.ExpiryDate) })
            .OrderByDescending(x => x.First).Take(5).ToListAsync(ct);
        var batchItemIds = batchKeys.Select(b => b.ItemId).ToList();
        var batchNos = batchKeys.Select(b => b.BatchNo).ToList();
        var batchQty = await moves.Where(m => batchItemIds.Contains(m.ItemId) && batchNos.Contains(m.BatchNo)).GroupBy(m => new { m.ItemId, m.BatchNo })
            .Select(g => new { g.Key.ItemId, g.Key.BatchNo, Q = g.Sum(m => m.Quantity) }).ToListAsync(ct);
        var items = await db.Items.AsNoTracking().Where(i => batchItemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var batches = batchKeys.Select(b => new BatchRow(b.BatchNo!, items[b.ItemId].Code, items[b.ItemId].Name, b.First, b.Expiry,
            batchQty.FirstOrDefault(x => x.ItemId == b.ItemId && x.BatchNo == b.BatchNo)?.Q ?? 0)).ToList();

        var counts = await db.CycleCounts.AsNoTracking().Where(x => x.CompanyId == c && x.Status == CycleCountStatus.Open && whIds.Contains(x.WarehouseId))
            .OrderByDescending(x => x.CountDate).Take(3)
            .Select(x => new CycleCountRow(x.Id, x.Number, db.Warehouses.Where(w => w.Id == x.WarehouseId).Select(w => w.Code).FirstOrDefault() ?? "", x.CountDate,
                x.Lines.Count, x.Lines.Count(l => l.CountedQuantity != null), x.Lines.Count(l => l.CountedQuantity != null && l.CountedQuantity != l.BookQuantity)))
            .ToListAsync(ct);

        return new InventoryOverview(p, kpis, whRows, trend, recent, batches, counts, section.LowStock, section.BelowReorder, hold,
            "Bin utilisation needs stock kept per bin; stock is kept per warehouse today, so no bin heat map is shown.");
    }
}
