using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Planning;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services.Inventory;

public enum ForecastMethod { MovingAverage3, LinearTrend }

public record PlanningProfileInput(int LeadTimeDays, SafetyStockMethod SafetyMethod, decimal SafetyQuantity, int SafetyDays, string? Notes);
public record PlanningProfileView(Guid ItemId, int LeadTimeDays, SafetyStockMethod SafetyMethod, decimal SafetyQuantity, int SafetyDays, string? Notes);
public record DemandMonth(DateOnly Month, decimal Quantity);
public record DemandRow(Guid ItemId, string Code, string Name, string Unit, IReadOnlyList<DemandMonth> History, IReadOnlyList<DemandMonth> Forecast,
    decimal AverageDaily, decimal OnHand, decimal OpenPurchase, decimal? MonthsOfCover, PlanningProfileView? Profile, decimal? SafetyStock, decimal? ReorderPoint,
    decimal CurrentReorderLevel, bool BelowReorderPoint);
public record DemandReport(DateOnly AsOf, int HistoryMonths, int HorizonMonths, ForecastMethod Method, IReadOnlyList<DemandRow> Items, string Explanation);
public record LeadTimeRow(Guid SupplierId, string SupplierName, Guid ItemId, string ItemCode, string ItemName, int Receipts, decimal AverageDays, int MinDays, int MaxDays,
    int LastDays, int? OnTimeReceipts, int WithExpectedDate, decimal? OnTimePercent, int? PlannedLeadDays, bool SlowerThanPlanned);
public record LeadTimeReport(DateOnly From, DateOnly To, IReadOnlyList<LeadTimeRow> Rows, string Explanation);

/// <summary>
/// Supply-chain planning: sales demand history and a transparent forecast per item, safety-stock policies and reorder points,
/// and supplier lead times measured from purchase orders to posted goods receipts. Nothing here posts or orders; applying a
/// reorder point only updates the item's reorder level.
/// </summary>
public class SupplyChainService(RajexDbContext db, AuditWriter audit)
{
    public const string DemandExplanation =
        "Demand = quantity delivered or invoiced to customers (posted, reversals excluded) less customer returns, per complete calendar month. " +
        "Moving average: the average of the last 3 months for every future month. Linear trend: a least-squares line through the history, never below zero. " +
        "Average daily demand = history total ÷ days in the history. Safety stock = the fixed quantity, or average daily demand × safety days. " +
        "Reorder point = average daily demand × planned lead time + safety stock. Open purchase = approved purchase orders not yet received.";
    public const string LeadTimeExplanation =
        "Lead time = days from the purchase order date to the posted goods receipt date, per receipt line. On time = received on or before the order's expected date " +
        "(orders without an expected date are not counted). Slower than planned = average above the item's planned lead time.";

    // ---------------------------------------------------------------- planning profiles

    public async Task<PlanningProfileView?> ProfileAsync(Actor actor, Guid itemId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var p = await db.ItemPlanningProfiles.AsNoTracking().FirstOrDefaultAsync(x => x.ItemId == itemId && x.CompanyId == actor.CompanyId, ct);
        return p is null ? null : View(p);
    }

    public async Task<PlanningProfileView> SaveProfileAsync(Actor actor, Guid itemId, PlanningProfileInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Item not found.");
        if (item.Type != ItemType.Stock) throw new BusinessRuleException("planning.item_type", "Planning applies to stock items.");
        if (input.LeadTimeDays is < 0 or > 730) throw new BusinessRuleException("planning.lead_time", "Lead time is 0 to 730 days.");
        if (!Enum.IsDefined(input.SafetyMethod)) throw new BusinessRuleException("planning.method", "Unknown safety-stock method.");
        if (input.SafetyQuantity < 0 || decimal.Round(input.SafetyQuantity, 3) != input.SafetyQuantity) throw new BusinessRuleException("planning.safety_quantity", "Safety quantity is zero or more with at most 3 decimals.");
        if (input.SafetyDays is < 0 or > 365) throw new BusinessRuleException("planning.safety_days", "Safety days are 0 to 365.");
        var p = await db.ItemPlanningProfiles.FirstOrDefaultAsync(x => x.ItemId == itemId, ct);
        if (p is null) { p = new ItemPlanningProfile { CompanyId = actor.CompanyId, ItemId = itemId }; db.ItemPlanningProfiles.Add(p); }
        p.LeadTimeDays = input.LeadTimeDays; p.SafetyMethod = input.SafetyMethod;
        p.SafetyQuantity = input.SafetyMethod == SafetyStockMethod.Fixed ? input.SafetyQuantity : 0m;
        p.SafetyDays = input.SafetyMethod == SafetyStockMethod.DaysOfDemand ? input.SafetyDays : 0;
        p.Notes = PurchasingSupport.Clean(input.Notes, 500);
        audit.Add(actor.CompanyId, "planning.profile_saved", nameof(ItemPlanningProfile), p.Id, new { item.Code, p.LeadTimeDays, p.SafetyMethod, p.SafetyQuantity, p.SafetyDays });
        await db.SaveChangesAsync(ct);
        return View(p);
    }

    private static PlanningProfileView View(ItemPlanningProfile p) => new(p.ItemId, p.LeadTimeDays, p.SafetyMethod, p.SafetyQuantity, p.SafetyDays, p.Notes);

    /// <summary>Writes the suggested reorder point into the item's reorder level (used by low-stock alerts). Needs a planning profile.</summary>
    public async Task<DemandRow> ApplyReorderPointAsync(Actor actor, Guid itemId, DateOnly asOf, int historyMonths, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var report = await DemandAsync(actor, asOf, historyMonths, 3, ForecastMethod.MovingAverage3, itemId, ct);
        var row = report.Items.SingleOrDefault() ?? throw new NotFoundException("Item not found.");
        if (row.ReorderPoint is not { } rop) throw new BusinessRuleException("planning.no_profile", "Set the lead time and safety stock first.");
        var item = await db.Items.FirstAsync(i => i.Id == itemId, ct);
        var before = item.ReorderLevel;
        item.ReorderLevel = rop;
        audit.Add(actor.CompanyId, "planning.reorder_level_applied", nameof(Item), item.Id, new { item.Code, before, after = rop });
        await db.SaveChangesAsync(ct);
        return (await DemandAsync(actor, asOf, historyMonths, 3, ForecastMethod.MovingAverage3, itemId, ct)).Items.Single();
    }

    // ---------------------------------------------------------------- demand

    public async Task<DemandReport> DemandAsync(Actor actor, DateOnly asOf, int historyMonths, int horizonMonths, ForecastMethod method, Guid? itemId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        if (historyMonths is < 3 or > 24) throw new BusinessRuleException("demand.history", "Use 3 to 24 months of history.");
        if (horizonMonths is < 1 or > 12) throw new BusinessRuleException("demand.horizon", "Forecast 1 to 12 months.");
        if (!Enum.IsDefined(method)) throw new BusinessRuleException("demand.method", "Unknown forecast method.");
        var firstMonth = new DateOnly(asOf.Year, asOf.Month, 1).AddMonths(-historyMonths);
        var lastDay = new DateOnly(asOf.Year, asOf.Month, 1).AddDays(-1);
        string[] salesSources = [DeliveryService.Source, SalesInvoiceService.Source];

        var mv = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && m.MovementDate >= firstMonth && m.MovementDate <= lastDay
            && m.ReversalOfId == null && !db.StockMovements.Any(r => r.ReversalOfId == m.Id)
            && ((salesSources.Contains(m.SourceType) && m.Quantity < 0) || (m.SourceType == CustomerNoteService.Source && m.Quantity > 0)));
        if (actor.BranchScope is { } scope) mv = mv.Where(m => scope.Contains(m.BranchId));
        if (itemId is { } only) mv = mv.Where(m => m.ItemId == only);
        var moves = await mv.GroupBy(m => new { m.ItemId, m.MovementDate.Year, m.MovementDate.Month })
            .Select(g => new { g.Key.ItemId, g.Key.Year, g.Key.Month, Qty = -g.Sum(m => m.Quantity) }).ToListAsync(ct);

        var profiles = await db.ItemPlanningProfiles.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId).ToDictionaryAsync(p => p.ItemId, ct);
        var withDemand = moves.Select(m => m.ItemId).ToHashSet();
        var iq = from i in db.Items.AsNoTracking()
                 join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                 where i.CompanyId == actor.CompanyId && i.Type == ItemType.Stock
                 select new { i.Id, i.Code, i.Name, Unit = u.Code, i.ReorderLevel, i.IsActive };
        if (itemId is { } one) iq = iq.Where(i => i.Id == one);
        var items = (await iq.OrderBy(i => i.Code).ToListAsync(ct))
            .Where(i => itemId != null || (i.IsActive && (withDemand.Contains(i.Id) || profiles.ContainsKey(i.Id)))).Take(500).ToList();
        var ids = items.Select(i => i.Id).ToList();

        var whScope = actor.BranchScope is { } bs ? db.Warehouses.Where(w => bs.Contains(w.BranchId)).Select(w => w.Id) : db.Warehouses.Select(w => w.Id);
        var onHand = await db.StockBalances.AsNoTracking().Where(b => ids.Contains(b.ItemId) && whScope.Contains(b.WarehouseId))
            .GroupBy(b => b.ItemId).Select(g => new { g.Key, Q = g.Sum(b => b.Quantity - b.BlockedQuantity) }).ToDictionaryAsync(x => x.Key, x => x.Q, ct);
        var poq = from l in db.PurchaseOrderLines.AsNoTracking()
                  join o in db.PurchaseOrders.AsNoTracking() on l.PurchaseOrderId equals o.Id
                  where o.CompanyId == actor.CompanyId && o.Status == PurchaseOrderStatus.Approved && l.ItemId != null && ids.Contains(l.ItemId.Value) && l.Quantity > l.ReceivedQuantity
                  select new { o.BranchId, Item = l.ItemId!.Value, Open = (l.Quantity - l.ReceivedQuantity) * l.UnitFactor };
        if (actor.BranchScope is { } ps) poq = poq.Where(x => ps.Contains(x.BranchId));
        var open = (await poq.ToListAsync(ct)).GroupBy(x => x.Item).ToDictionary(g => g.Key, g => g.Sum(x => x.Open));

        var months = Enumerable.Range(0, historyMonths).Select(k => firstMonth.AddMonths(k)).ToList();
        var days = lastDay.DayNumber - firstMonth.DayNumber + 1;
        var rows = items.Select(i =>
        {
            var hist = months.Select(mo => new DemandMonth(mo, moves.Where(x => x.ItemId == i.Id && x.Year == mo.Year && x.Month == mo.Month).Sum(x => x.Qty))).ToList();
            var forecast = Forecast(hist.Select(h => h.Quantity).ToList(), horizonMonths, method)
                .Select((q, k) => new DemandMonth(lastDay.AddDays(1).AddMonths(k), q)).ToList();
            var avgDaily = decimal.Round(Math.Max(0m, hist.Sum(h => h.Quantity)) / days, 4);
            var oh = onHand.GetValueOrDefault(i.Id);
            var op = decimal.Round(open.GetValueOrDefault(i.Id), 3);
            var monthly = forecast.Count > 0 ? forecast.Average(f => f.Quantity) : 0m;
            decimal? cover = monthly > 0 ? decimal.Round((oh + op) / monthly, 1) : null;
            var prof = profiles.GetValueOrDefault(i.Id);
            decimal? safety = prof is null ? null : prof.SafetyMethod == SafetyStockMethod.Fixed ? prof.SafetyQuantity : RoundUp(avgDaily * prof.SafetyDays);
            decimal? rop = prof is null ? null : RoundUp(avgDaily * prof.LeadTimeDays) + safety!.Value;
            return new DemandRow(i.Id, i.Code, i.Name, i.Unit, hist, forecast, avgDaily, oh, op, cover, prof is null ? null : View(prof), safety, rop,
                i.ReorderLevel, rop is { } r && oh + op < r);
        }).ToList();
        return new DemandReport(asOf, historyMonths, horizonMonths, method, rows, DemandExplanation);
    }

    private static decimal RoundUp(decimal q) => Math.Ceiling(q * 1000m) / 1000m;

    /// <summary>Forecast per future month from monthly history (oldest first).</summary>
    public static List<decimal> Forecast(IReadOnlyList<decimal> history, int horizon, ForecastMethod method)
    {
        if (history.Count == 0) return Enumerable.Repeat(0m, horizon).ToList();
        if (method == ForecastMethod.MovingAverage3)
        {
            var ma = decimal.Round(history.TakeLast(3).Average(), 3);
            return Enumerable.Repeat(Math.Max(0m, ma), horizon).ToList();
        }
        // Least squares through (0, h0) … (n-1, hn-1), projected to n … n+horizon-1.
        var n = history.Count;
        var xMean = (n - 1) / 2m;
        var yMean = history.Average();
        decimal num = 0, den = 0;
        for (var x = 0; x < n; x++) { num += (x - xMean) * (history[x] - yMean); den += (x - xMean) * (x - xMean); }
        var slope = den == 0 ? 0 : num / den;
        return Enumerable.Range(n, horizon).Select(x => Math.Max(0m, decimal.Round(yMean + slope * (x - xMean), 3))).ToList();
    }

    // ---------------------------------------------------------------- lead times

    public async Task<LeadTimeReport> LeadTimesAsync(Actor actor, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        actor.Require(Permissions.PurchaseView);
        if (end < start || end.DayNumber - start.DayNumber > 731) throw new BusinessRuleException("lead_time.range", "Choose a range of up to two years.");
        var q = from gl in db.GoodsReceiptLines.AsNoTracking()
                join g in db.GoodsReceipts.AsNoTracking() on gl.GoodsReceiptId equals g.Id
                join pl in db.PurchaseOrderLines.AsNoTracking() on gl.PurchaseOrderLineId equals pl.Id
                join o in db.PurchaseOrders.AsNoTracking() on g.PurchaseOrderId equals o.Id
                join s in db.Suppliers.AsNoTracking() on g.SupplierId equals s.Id
                join i in db.Items.AsNoTracking() on pl.ItemId equals i.Id
                where g.CompanyId == actor.CompanyId && g.Status == ReceiptStatus.Posted && g.ReceiptDate >= start && g.ReceiptDate <= end
                select new { g.BranchId, g.SupplierId, SupplierName = s.Name, ItemId = i.Id, i.Code, i.Name, g.ReceiptDate, o.OrderDate, o.ExpectedDate };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        var lines = await q.ToListAsync(ct);
        var planned = await db.ItemPlanningProfiles.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId).ToDictionaryAsync(p => p.ItemId, p => p.LeadTimeDays, ct);
        var rows = lines.GroupBy(x => new { x.SupplierId, x.SupplierName, x.ItemId, x.Code, x.Name }).Select(g =>
        {
            var d = g.OrderBy(x => x.ReceiptDate).Select(x => x.ReceiptDate.DayNumber - x.OrderDate.DayNumber).ToList();
            var withExp = g.Where(x => x.ExpectedDate != null).ToList();
            var onTime = withExp.Count(x => x.ReceiptDate <= x.ExpectedDate);
            var avg = decimal.Round((decimal)d.Average(), 1);
            int? plan = planned.TryGetValue(g.Key.ItemId, out var p) ? p : null;
            return new LeadTimeRow(g.Key.SupplierId, g.Key.SupplierName, g.Key.ItemId, g.Key.Code, g.Key.Name, d.Count, avg, d.Min(), d.Max(), d[^1],
                withExp.Count == 0 ? null : onTime, withExp.Count, withExp.Count == 0 ? null : decimal.Round(onTime * 100m / withExp.Count, 1), plan, plan is { } pv && avg > pv);
        }).OrderByDescending(r => r.SlowerThanPlanned).ThenByDescending(r => r.AverageDays).ThenBy(r => r.SupplierName).ToList();
        return new LeadTimeReport(start, end, rows, LeadTimeExplanation);
    }
}
