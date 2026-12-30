using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

/// <summary>
/// What a stock adjustment will be worth when it is posted, for those who decide about it before: which approval chain covers it, whose approval limit is
/// enough, and what an approver reads. Without a sign, as the approval limit counts it. Stock that goes out counts at the average cost it has in the
/// warehouse now, a physical count for its difference from the books.
/// </summary>
public static class StockAdjustmentWorth
{
    public sealed class Line
    {
        public Guid AdjustmentId { get; init; }
        public Guid LineId { get; init; }
        public decimal Value { get; init; }
    }

    public static IQueryable<Line> Lines(RajexDbContext db, Guid companyId) =>
        from l in db.StockAdjustmentLines
        join a in db.StockAdjustments on l.AdjustmentId equals a.Id
        from stock in db.StockBalances.Where(b => b.ItemId == l.ItemId && b.WarehouseId == a.WarehouseId).DefaultIfEmpty()
        from batch in db.StockBatches.Where(b => b.ItemId == l.ItemId && b.WarehouseId == a.WarehouseId && b.BatchNo == l.BatchNo).DefaultIfEmpty()
        where a.CompanyId == companyId
        let average = stock!.Quantity > 0 ? stock.Value / stock.Quantity : 0m
        let book = (l.BatchNo == null ? (decimal?)stock.Quantity : (decimal?)batch!.Quantity) ?? 0m
        select new Line
        {
            AdjustmentId = a.Id, LineId = l.Id,
            Value = Math.Round(a.Kind != StockAdjustmentKind.Count ? l.Quantity * (l.UnitCost ?? average)
                : l.Quantity < book ? (book - l.Quantity) * average : (l.Quantity - book) * (l.UnitCost ?? average), 2),
        };
}
