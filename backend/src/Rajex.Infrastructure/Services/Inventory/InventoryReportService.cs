using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

public record StockSummaryRow(Guid ItemId, string ItemCode, string ItemName, string? Category, string Unit, Guid WarehouseId, string WarehouseCode,
    decimal Quantity, decimal Value, decimal AverageCost);
public record InventoryReconciliationRow(Guid AccountId, string AccountCode, string AccountName, decimal StockValue, decimal LedgerBalance, decimal Difference);
public record StockSummary(DateOnly AsOf, IReadOnlyList<StockSummaryRow> Rows, decimal TotalQuantity, decimal TotalValue,
    IReadOnlyList<InventoryReconciliationRow>? Reconciliation, bool Reconciled);

public record MovementRow(Guid Id, long Sequence, DateOnly Date, Guid WarehouseId, string WarehouseCode, string SourceType, Guid SourceId, string? SourceNumber,
    string? BatchNo, decimal InQuantity, decimal OutQuantity, decimal UnitCost, decimal Value, decimal BalanceQuantity, decimal BalanceValue, bool IsReversal);
public record MovementLedger(Guid ItemId, string ItemCode, string ItemName, string Unit, Guid? WarehouseId, DateOnly From, DateOnly To,
    decimal OpeningQuantity, decimal OpeningValue, IReadOnlyList<MovementRow> Rows, decimal InQuantity, decimal OutQuantity,
    decimal ClosingQuantity, decimal ClosingValue);

public record WarehouseQuantity(Guid WarehouseId, string WarehouseCode, decimal Quantity);
public record AvailabilityRow(Guid ItemId, string ItemCode, string ItemName, string Unit, decimal OnHand, decimal Reserved, decimal Available,
    decimal OnOrder, decimal ReorderLevel, decimal ReorderQuantity, bool BelowReorder, IReadOnlyList<WarehouseQuantity> Warehouses, decimal QualityQuantity = 0, decimal BlockedQuantity = 0);

public enum MovementClass { NonMoving, SlowMoving, Moving }
public record SlowMovingRow(Guid ItemId, string ItemCode, string ItemName, string Unit, decimal OnHand, decimal Value, DateOnly? LastIssueDate,
    int? DaysSinceLastIssue, decimal IssuedInWindow, MovementClass Class);
public record SlowMovingReport(DateOnly AsOf, int Days, IReadOnlyList<SlowMovingRow> Rows, decimal NonMovingValue, decimal SlowMovingValue);

public record BatchExpiryRow(Guid ItemId, string ItemCode, string ItemName, string Unit, Guid WarehouseId, string WarehouseCode, string BatchNo,
    DateOnly ExpiryDate, decimal Quantity, int DaysToExpiry, bool Expired);

/// <summary>Inventory reports. All figures come from the movement ledger and stock balances; valuation is reconciled to the general ledger.</summary>
public class InventoryReportService(RajexDbContext db)
{
    /// <summary>Movements that count as consumption for slow-moving analysis: issues to customers and stock adjustments, not transfers or reversals.</summary>
    private static readonly string[] ConsumptionSources = ["Delivery", "StockAdjustment"];

    private IQueryable<Warehouse> Warehouses(Actor actor)
    {
        var q = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(w => scope.Contains(w.BranchId));
        return q;
    }

    /// <summary>Quantity and value by item and warehouse as of a date, with stock value reconciled to the inventory ledgers.</summary>
    public async Task<StockSummary> StockSummaryAsync(Actor actor, DateOnly asOf, Guid? warehouseId, Guid? categoryId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whs = await Warehouses(actor).ToDictionaryAsync(w => w.Id, ct);
        var whIds = whs.Keys.ToList();
        var balances = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.MovementDate <= asOf && whIds.Contains(m.WarehouseId))
            .GroupBy(m => new { m.ItemId, m.WarehouseId })
            .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).ToListAsync(ct);
        var items = await ItemInfoAsync(actor.CompanyId, ct);
        var rows = balances.Where(b => (b.Q != 0 || b.V != 0) && (warehouseId is null || b.WarehouseId == warehouseId)
                                       && (categoryId is null || items[b.ItemId].CategoryId == categoryId))
            .Select(b => new StockSummaryRow(b.ItemId, items[b.ItemId].Code, items[b.ItemId].Name, items[b.ItemId].Category, items[b.ItemId].Unit,
                b.WarehouseId, whs[b.WarehouseId].Code, b.Q, b.V, InventoryRules.UnitCost(b.V, b.Q)))
            .OrderBy(r => r.ItemCode).ThenBy(r => r.WarehouseCode).ToList();

        // Reconciliation is company-wide: only for users who see every branch, and only on the unfiltered report.
        List<InventoryReconciliationRow>? recon = null;
        if (actor.BranchScope is null && actor.Has(Permissions.ReportsView))
        {
            var stockByAccount = balances.GroupBy(b => items[b.ItemId].InventoryAccountId ?? Guid.Empty).ToDictionary(g => g.Key, g => g.Sum(b => b.V));
            var ledger = await (from l in db.JournalLines
                                join j in db.Journals on l.JournalId equals j.Id
                                join a in db.Accounts on l.AccountId equals a.Id
                                where l.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.Inventory && Journal.LedgerStatuses.Contains(j.Status) && j.JournalDate <= asOf
                                group l by l.AccountId into g
                                select new { g.Key, Balance = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Balance, ct);
            var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.Inventory && !a.IsGroup)
                .OrderBy(a => a.Code).ToListAsync(ct);
            recon = accounts.Select(a =>
            {
                var s = stockByAccount.GetValueOrDefault(a.Id);
                var g = ledger.GetValueOrDefault(a.Id);
                return new InventoryReconciliationRow(a.Id, a.Code, a.Name, s, g, g - s);
            }).Where(r => r.StockValue != 0 || r.LedgerBalance != 0 || accounts.Count == 1).ToList();
        }
        return new StockSummary(asOf, rows, rows.Sum(r => r.Quantity), rows.Sum(r => r.Value), recon, recon is not null && recon.All(r => r.Difference == 0));
    }

    /// <summary>Every movement of one item (optionally one warehouse) in a date range, with opening and running balances.</summary>
    public async Task<MovementLedger> MovementLedgerAsync(Actor actor, Guid itemId, Guid? warehouseId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var items = await ItemInfoAsync(actor.CompanyId, ct);
        if (!items.TryGetValue(itemId, out var item)) throw new NotFoundException("Item not found.");
        var whs = await Warehouses(actor).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var whIds = warehouseId is { } wid ? (whs.ContainsKey(wid) ? [wid] : throw new NotFoundException("Warehouse not found.")) : whs.Keys.ToList();
        var q = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && m.ItemId == itemId && whIds.Contains(m.WarehouseId));
        var opening = await q.Where(m => m.MovementDate < from).GroupBy(_ => 1).Select(g => new { Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).FirstOrDefaultAsync(ct);
        var list = await q.Where(m => m.MovementDate >= from && m.MovementDate <= to).OrderBy(m => m.MovementDate).ThenBy(m => m.Sequence).ToListAsync(ct);
        decimal rq = opening?.Q ?? 0, rv = opening?.V ?? 0;
        var rows = new List<MovementRow>();
        foreach (var m in list)
        {
            rq += m.Quantity; rv += m.Value;
            rows.Add(new MovementRow(m.Id, m.Sequence, m.MovementDate, m.WarehouseId, whs[m.WarehouseId], m.SourceType, m.SourceId, m.SourceNumber, m.BatchNo,
                m.Quantity > 0 ? m.Quantity : 0, m.Quantity < 0 ? -m.Quantity : 0, m.UnitCost, m.Value, rq, rv, m.ReversalOfId is not null));
        }
        return new MovementLedger(itemId, item.Code, item.Name, item.Unit, warehouseId, from, to, opening?.Q ?? 0, opening?.V ?? 0, rows,
            rows.Sum(r => r.InQuantity), rows.Sum(r => r.OutQuantity), rq, rv);
    }

    /// <summary>
    /// Current stock by warehouse, quantity reserved by approved sales orders not yet delivered, quantity on order from approved
    /// purchase orders not yet received, and whether the item is at or below its reorder level.
    /// </summary>
    public async Task<List<AvailabilityRow>> AvailabilityAsync(Actor actor, Guid? warehouseId, bool belowReorderOnly, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whs = await Warehouses(actor).ToDictionaryAsync(w => w.Id, ct);
        var whIds = warehouseId is { } wid ? (whs.ContainsKey(wid) ? [wid] : throw new NotFoundException("Warehouse not found.")) : whs.Keys.ToList();
        var branchIds = whIds.Select(w => whs[w].BranchId).Distinct().ToList();
        var bal = await db.StockBalances.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && whIds.Contains(b.WarehouseId) && b.Quantity != 0).ToListAsync(ct);
        var reserved = await (from l in db.SalesOrderLines
                              join o in db.SalesOrders on l.SalesOrderId equals o.Id
                              where o.CompanyId == actor.CompanyId && o.Status == SalesOrderStatus.Approved && l.ItemId != null && branchIds.Contains(o.BranchId)
                              group l by l.ItemId into g
                              select new { ItemId = g.Key!.Value, Q = g.Sum(x => (x.Quantity - x.DeliveredQuantity) * x.UnitFactor), H = g.Sum(x => x.ReservedQuantity) })
                              .ToDictionaryAsync(x => x.ItemId, x => (x.Q, x.H), ct);
        var hard = await db.Companies.Where(c => c.Id == actor.CompanyId).Select(c => c.HardStockReservations).FirstAsync(ct);
        var onOrder = await (from l in db.PurchaseOrderLines
                             join o in db.PurchaseOrders on l.PurchaseOrderId equals o.Id
                             where o.CompanyId == actor.CompanyId && o.Status == PurchaseOrderStatus.Approved && l.ItemId != null && branchIds.Contains(o.BranchId)
                             group l by l.ItemId into g
                             select new { ItemId = g.Key!.Value, Q = g.Sum(x => (x.Quantity - x.ReceivedQuantity) * x.UnitFactor) }).ToDictionaryAsync(x => x.ItemId, x => x.Q, ct);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Type == ItemType.Stock && i.IsActive).ToListAsync(ct);
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        var rows = new List<AvailabilityRow>();
        foreach (var i in items.OrderBy(i => i.Code))
        {
            var mine = bal.Where(b => b.ItemId == i.Id).ToList();
            var onHand = mine.Sum(b => b.Quantity);
            var inQuality = mine.Sum(b => b.QualityQuantity);
            var blocked = mine.Sum(b => b.BlockedQuantity);
            var usable = onHand - inQuality - blocked;
            // Hard reservations: what approved orders actually hold; otherwise (report-only) their whole undelivered quantity.
            var r = reserved.GetValueOrDefault(i.Id);
            var res = Math.Max(0, decimal.Round(hard ? r.H : r.Q, 3));
            var ord = Math.Max(0, onOrder.GetValueOrDefault(i.Id));
            // Quality stock is expected back after inspection, so it counts against the reorder level; blocked stock does not.
            var below = i.ReorderLevel > 0 && onHand - blocked - res <= i.ReorderLevel;
            if (onHand == 0 && res == 0 && ord == 0 && !below) continue;
            if (belowReorderOnly && !below) continue;
            rows.Add(new AvailabilityRow(i.Id, i.Code, i.Name, units[i.UnitId], onHand, res, usable - res, ord, i.ReorderLevel, i.ReorderQuantity, below,
                mine.OrderBy(b => whs[b.WarehouseId].Code).Select(b => new WarehouseQuantity(b.WarehouseId, whs[b.WarehouseId].Code, b.Quantity)).ToList(),
                inQuality, blocked));
        }
        return rows;
    }

    /// <summary>
    /// Items in stock that have not been issued in the window (non-moving), or whose stock exceeds what was issued in the window
    /// (slow-moving: more than one window's worth of stock at the recent rate of use).
    /// </summary>
    public async Task<SlowMovingReport> SlowMovingAsync(Actor actor, DateOnly asOf, int days, Guid? warehouseId, bool includeMoving, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        if (days is < 1 or > 3650) throw new BusinessRuleException("report.days", "The window must be between 1 and 3650 days.");
        var whs = await Warehouses(actor).Select(w => w.Id).ToListAsync(ct);
        var whIds = warehouseId is { } wid ? (whs.Contains(wid) ? [wid] : throw new NotFoundException("Warehouse not found.")) : whs;
        var start = asOf.AddDays(-days);
        var q = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && whIds.Contains(m.WarehouseId) && m.MovementDate <= asOf);
        var stock = await q.GroupBy(m => m.ItemId).Select(g => new { g.Key, Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).ToListAsync(ct);
        // Consumption net of cancellations: a reversed issue drops out because its reversal carries the same source.
        var issues = await q.Where(m => ConsumptionSources.Contains(m.SourceType) && !db.StockMovements.Any(r => r.ReversalOfId == m.Id) && m.ReversalOfId == null && m.Quantity < 0)
            .GroupBy(m => m.ItemId)
            .Select(g => new { g.Key, Last = g.Max(m => m.MovementDate), InWindow = g.Where(m => m.MovementDate > start).Sum(m => -m.Quantity) }).ToDictionaryAsync(x => x.Key, ct);
        var items = await ItemInfoAsync(actor.CompanyId, ct);
        var rows = new List<SlowMovingRow>();
        foreach (var s in stock.Where(s => s.Q > 0).OrderBy(s => items[s.Key].Code))
        {
            var it = items[s.Key];
            var iss = issues.GetValueOrDefault(s.Key);
            var inWindow = iss?.InWindow ?? 0;
            var cls = inWindow == 0 ? MovementClass.NonMoving : s.Q > inWindow ? MovementClass.SlowMoving : MovementClass.Moving;
            if (cls == MovementClass.Moving && !includeMoving) continue;
            rows.Add(new SlowMovingRow(s.Key, it.Code, it.Name, it.Unit, s.Q, s.V, iss?.Last, iss is null ? null : asOf.DayNumber - iss.Last.DayNumber, inWindow, cls));
        }
        return new SlowMovingReport(asOf, days, rows, rows.Where(r => r.Class == MovementClass.NonMoving).Sum(r => r.Value),
            rows.Where(r => r.Class == MovementClass.SlowMoving).Sum(r => r.Value));
    }

    /// <summary>Batches in stock that have expired or expire within the given number of days.</summary>
    public async Task<List<BatchExpiryRow>> BatchExpiryAsync(Actor actor, DateOnly asOf, int withinDays, Guid? warehouseId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        if (withinDays is < 0 or > 3650) throw new BusinessRuleException("report.days", "The window must be between 0 and 3650 days.");
        var whs = await Warehouses(actor).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var limit = asOf.AddDays(withinDays);
        var batches = await db.StockBatches.AsNoTracking()
            .Where(b => b.CompanyId == actor.CompanyId && b.Quantity > 0 && b.ExpiryDate != null && b.ExpiryDate <= limit && whs.Keys.Contains(b.WarehouseId)
                        && (warehouseId == null || b.WarehouseId == warehouseId))
            .OrderBy(b => b.ExpiryDate).ToListAsync(ct);
        var items = await ItemInfoAsync(actor.CompanyId, ct);
        return batches.Select(b => new BatchExpiryRow(b.ItemId, items[b.ItemId].Code, items[b.ItemId].Name, items[b.ItemId].Unit, b.WarehouseId, whs[b.WarehouseId],
            b.BatchNo, b.ExpiryDate!.Value, b.Quantity, b.ExpiryDate!.Value.DayNumber - asOf.DayNumber, b.ExpiryDate < asOf)).ToList();
    }

    /// <summary>Stock movements of one source document (for the document's own page).</summary>
    public async Task<List<MovementRow>> DocumentMovementsAsync(Actor actor, string sourceType, Guid sourceId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whs = await Warehouses(actor).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var list = await db.StockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && m.SourceType == sourceType && m.SourceId == sourceId)
            .OrderBy(m => m.Sequence).ToListAsync(ct);
        return list.Where(m => whs.ContainsKey(m.WarehouseId)).Select(m => new MovementRow(m.Id, m.Sequence, m.MovementDate, m.WarehouseId, whs[m.WarehouseId], m.SourceType,
            m.SourceId, m.SourceNumber, m.BatchNo, m.Quantity > 0 ? m.Quantity : 0, m.Quantity < 0 ? -m.Quantity : 0, m.UnitCost, m.Value, m.BalanceQuantity,
            m.BalanceValue, m.ReversalOfId is not null)).ToList();
    }

    private record ItemInfo(string Code, string Name, string Unit, string? Category, Guid? CategoryId, Guid? InventoryAccountId);

    private async Task<Dictionary<Guid, ItemInfo>> ItemInfoAsync(Guid companyId, CancellationToken ct) =>
        await (from i in db.Items.AsNoTracking()
               join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
               join c in db.ItemCategories.AsNoTracking() on i.CategoryId equals c.Id into cc
               from c in cc.DefaultIfEmpty()
               where i.CompanyId == companyId
               select new { i.Id, Info = new ItemInfo(i.Code, i.Name, u.Code, c != null ? c.Name : null, i.CategoryId, i.InventoryAccountId) })
            .ToDictionaryAsync(x => x.Id, x => x.Info, ct);
}
