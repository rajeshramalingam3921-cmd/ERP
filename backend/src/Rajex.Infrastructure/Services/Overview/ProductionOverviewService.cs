using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Overview;

public record ProductionOrderRow(Guid Id, string? Number, string ItemCode, string ItemName, decimal PlannedQuantity, decimal CompletedQuantity,
    DateOnly? PlannedDate, ProductionOrderStatus Status, bool OnHold);
public record ShortageRow(Guid ItemId, string ItemCode, string ItemName, string Warehouse, decimal Required, decimal Available, decimal Short);
public record OrderStatusCount(string Status, int Count);
public record ProductionOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, IReadOnlyList<OrderStatusCount> Statuses, int OnHold,
    IReadOnlyList<ProductionOrderRow> Orders, IReadOnlyList<ShortageRow> Shortages, decimal? AverageLeadDays, int Boms, int WorkCentres);

/// <summary>
/// The production planning overview, from production orders: planned and completed quantities by month, schedule adherence (orders
/// completed on or before their planned date), plan attainment, open orders and component shortages against unrestricted stock in each
/// order's source warehouse. Quantities of different items are added together, so they are counts of units, not of one product.
/// </summary>
public class ProductionOverviewService(RajexDbContext db)
{
    public async Task<ProductionOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);
        var c = actor.CompanyId;
        var br = actor.BranchScope;
        var start = p.MonthStarts[0];
        var orders = db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == c && (br == null || br.Contains(o.BranchId)));

        var planned = await orders.Where(o => o.Status != ProductionOrderStatus.Cancelled && o.Status != ProductionOrderStatus.Draft && o.Status != ProductionOrderStatus.PendingApproval
                && (o.PlannedDate ?? o.OrderDate) >= start && (o.PlannedDate ?? o.OrderDate) <= p.To)
            .Select(o => new { Date = o.PlannedDate ?? o.OrderDate, o.PlannedQuantity }).ToListAsync(ct);
        var done = await orders.Where(o => o.Status == ProductionOrderStatus.Completed && o.CompletedDate >= start && o.CompletedDate <= p.To)
            .Select(o => new { Date = o.CompletedDate!.Value, o.OrderDate, o.PlannedDate, o.PlannedQuantity, o.CompletedQuantity }).ToListAsync(ct);

        var adherence = p.MonthStarts.Select(m =>
        {
            var rows = done.Where(d => d.Date.Year == m.Year && d.Date.Month == m.Month && d.PlannedDate != null).ToList();
            return OverviewSupport.Percent(rows.Count(d => d.Date <= d.PlannedDate), rows.Count);
        }).ToList();
        var attainment = p.MonthStarts.Select(m =>
        {
            var rows = done.Where(d => d.Date.Year == m.Year && d.Date.Month == m.Month).ToList();
            return OverviewSupport.Percent(rows.Sum(d => d.CompletedQuantity), rows.Sum(d => d.PlannedQuantity));
        }).ToList();
        var released = await orders.CountAsync(o => o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress, ct);

        // Components still to issue on released and running orders, against unrestricted stock in their source warehouses.
        var need = await (from k in db.ProductionOrderComponents
                          join o in orders on k.ProductionOrderId equals o.Id
                          where (o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress) && k.PlannedQuantity > k.IssuedQuantity
                          group k by new { k.ComponentItemId, o.SourceWarehouseId } into g
                          select new { g.Key.ComponentItemId, g.Key.SourceWarehouseId, Required = g.Sum(x => x.PlannedQuantity - x.IssuedQuantity) }).ToListAsync(ct);
        var needItems = need.Select(n => n.ComponentItemId).Distinct().ToList();
        var needWh = need.Select(n => n.SourceWarehouseId).Distinct().ToList();
        var available = await db.StockBalances.AsNoTracking().Where(b => b.CompanyId == c && needItems.Contains(b.ItemId) && needWh.Contains(b.WarehouseId))
            .Select(b => new { b.ItemId, b.WarehouseId, Free = b.Quantity - b.QualityQuantity - b.BlockedQuantity }).ToListAsync(ct);
        var short_ = need.Select(n => new { n, Free = available.Where(a => a.ItemId == n.ComponentItemId && a.WarehouseId == n.SourceWarehouseId).Sum(a => a.Free) })
            .Where(x => x.n.Required > x.Free).OrderByDescending(x => x.n.Required - x.Free).ToList();

        var empty = Array.Empty<decimal?>();
        var kpis = new List<Kpi>
        {
            OverviewSupport.FromTrend("planned", "Planned production", "quantity", OverviewSupport.Monthly(p, planned.Select(x => (x.Date, x.PlannedQuantity))),
                "Released orders due in the month"),
            new("released", "Released orders", released, null, "count", empty, "Released or in progress now"),
            OverviewSupport.FromTrend("completed", "Completed quantity", "quantity", OverviewSupport.Monthly(p, done.Select(x => (x.Date, x.CompletedQuantity)))),
            new("shortages", "Material shortages", short_.Select(x => x.n.ComponentItemId).Distinct().Count(), null, "count", empty, "Components short for open orders"),
            OverviewSupport.FromTrend("attainment", "Plan attainment", "percent", attainment, "Completed ÷ planned quantity of orders completed in the month"),
            OverviewSupport.FromTrend("adherence", "Schedule adherence", "percent", adherence, "Orders completed on or before their planned date"),
        };

        var statuses = await orders.GroupBy(o => o.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var onHold = await orders.CountAsync(o => o.OnHold && o.Status != ProductionOrderStatus.Completed && o.Status != ProductionOrderStatus.Cancelled, ct);
        var recent = await (from o in orders
                            join i in db.Items on o.FinishedItemId equals i.Id
                            where o.Status != ProductionOrderStatus.Cancelled
                            orderby o.OrderDate descending, o.CreatedAt descending
                            select new ProductionOrderRow(o.Id, o.Number, i.Code, i.Name, o.PlannedQuantity, o.CompletedQuantity, o.PlannedDate, o.Status, o.OnHold))
            .Take(6).ToListAsync(ct);

        var shortIds = short_.Take(8).Select(x => x.n.ComponentItemId).ToList();
        var shortWh = short_.Take(8).Select(x => x.n.SourceWarehouseId).ToList();
        var items = await db.Items.AsNoTracking().Where(i => shortIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var whs = await db.Warehouses.AsNoTracking().Where(w => shortWh.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var shortages = short_.Take(8).Select(x => new ShortageRow(x.n.ComponentItemId, items[x.n.ComponentItemId].Code, items[x.n.ComponentItemId].Name,
            whs.GetValueOrDefault(x.n.SourceWarehouseId, ""), x.n.Required, x.Free, x.n.Required - x.Free)).ToList();

        var monthDone = done.Where(d => d.Date >= p.From).ToList();
        decimal? lead = monthDone.Count == 0 ? null : Math.Round((decimal)monthDone.Average(d => d.Date.DayNumber - d.OrderDate.DayNumber), 1);
        var boms = await db.Boms.CountAsync(b => b.CompanyId == c && b.IsActive, ct);
        var wcs = await db.WorkCentres.CountAsync(w => w.CompanyId == c && w.IsActive, ct);

        return new ProductionOverview(p, kpis,
            Enum.GetValues<ProductionOrderStatus>().Select(s => new OrderStatusCount(s.ToString(), statuses.FirstOrDefault(x => x.Key == s)?.N ?? 0)).ToList(),
            onHold, recent, shortages, lead, boms, wcs);
    }
}
