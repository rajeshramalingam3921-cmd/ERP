using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Manufacturing;

/// <summary><see cref="UnitCost"/> is null for a component that was never received and has no released standard cost: it counts as nothing.</summary>
public record PlannedCostLine(string ItemCode, string ItemName, string Uom, decimal Quantity, decimal? UnitCost)
{
    public decimal? Amount => UnitCost is { } u ? Math.Round(Quantity * u, 2, MidpointRounding.AwayFromZero) : null;
}

public record PlannedCost(IReadOnlyList<PlannedCostLine> Lines, decimal Overhead)
{
    public decimal Total => Lines.Sum(l => l.Amount ?? 0) + Overhead;
}

/// <summary>
/// What a production order is expected to cost before anything is issued to it: its planned components at the company's moving-average cost, else the
/// cost of the last receipt, else the released standard cost, plus its overhead. Approval chains and limits are checked against this amount.
/// </summary>
public class PlannedCostService(RajexDbContext db)
{
    public async Task<PlannedCost> ForAsync(Guid companyId, Guid orderId, CancellationToken ct = default)
    {
        var overhead = await db.ProductionOrders.Where(o => o.Id == orderId && o.CompanyId == companyId).Select(o => o.OverheadCost).FirstAsync(ct);
        var parts = await (from c in db.Set<ProductionOrderComponent>()
                           join i in db.Items on c.ComponentItemId equals i.Id
                           join u in db.Units on i.UnitId equals u.Id
                           where c.ProductionOrderId == orderId && i.CompanyId == companyId
                           orderby c.LineNo
                           select new { i.Id, i.Code, i.Name, Uom = u.Code, c.PlannedQuantity }).ToListAsync(ct);
        var ids = parts.Select(p => p.Id).Distinct().ToList();
        var averages = await db.StockBalances.Where(b => b.CompanyId == companyId && ids.Contains(b.ItemId) && b.Quantity > 0)
            .GroupBy(b => b.ItemId).Select(g => new { g.Key, Cost = g.Sum(x => x.Value) / g.Sum(x => x.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Cost, ct);
        var receipts = await db.StockMovements.Where(m => m.CompanyId == companyId && ids.Contains(m.ItemId) && m.Quantity > 0 && m.ReversalOfId == null)
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Cost = g.OrderByDescending(m => m.Sequence).Select(m => m.UnitCost).First() }).ToDictionaryAsync(x => x.Key, x => x.Cost, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var standards = (await db.StandardCosts.Where(s => s.CompanyId == companyId && ids.Contains(s.ItemId) && s.Status == StandardCostStatus.Released && s.EffectiveFrom <= today)
            .Select(s => new { s.ItemId, s.EffectiveFrom, s.TotalCost }).ToListAsync(ct)).GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.MaxBy(s => s.EffectiveFrom)!.TotalCost);
        decimal? CostOf(Guid item) => averages.TryGetValue(item, out var a) ? a : receipts.TryGetValue(item, out var r) ? r : standards.TryGetValue(item, out var s) ? s : null;
        return new PlannedCost(parts.Select(p => new PlannedCostLine(p.Code, p.Name, p.Uom, p.PlannedQuantity, CostOf(p.Id))).ToList(), overhead);
    }
}
