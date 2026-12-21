using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Maintenance;

/// <summary>A spare part as used by maintenance. <see cref="OnHand"/> (free stock in the caller's branches) is null without inventory.view.</summary>
public record SparePartRow(Guid ItemId, string ItemCode, string ItemName, decimal IssuedQuantity, decimal IssuedValue, int WorkOrders,
    IReadOnlyList<string> Equipment, DateOnly? LastIssued, decimal ReservedOpen, decimal? OnHand, decimal ReorderLevel, bool BelowReorder);
public record SparePartRegister(DateOnly From, DateOnly To, decimal IssuedValue, IReadOnlyList<SparePartRow> Items, bool StockShown);

public record WorkOrderHistoryRow(Guid Id, string? Number, Guid EquipmentId, string EquipmentCode, string EquipmentName, MaintenanceType Type,
    string Description, DateOnly? CompletedDate, decimal DowntimeHours, decimal LabourHours, decimal PartsCost, decimal SparesCost, decimal TotalCost, string? AssignedTo);
public record MaintenanceMonth(string Month, int Breakdowns, int Preventive, int Corrective, decimal DowntimeHours, decimal LabourHours, decimal Cost);
public record WorkOrderHistory(DateOnly From, DateOnly To, int Completed, decimal DowntimeHours, decimal LabourHours, decimal Cost,
    IReadOnlyList<MaintenanceMonth> Months, IReadOnlyList<WorkOrderHistoryRow> Rows, bool Truncated);

/// <summary>
/// Maintenance registers worked out from posted records only: the spare-parts register (9.6) from posted spare issues and returns
/// against work orders, open maintenance reservations and stock balances; and the work-order history (9.9) of completed orders with
/// downtime, labour and cost by month. Read-only.
/// </summary>
public class MaintenanceRegisterService(RajexDbContext db)
{
    private const int MaxRows = 2000;

    public async Task<SparePartRegister> SparesAsync(Actor actor, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        var (start, end) = Range(from, to);
        var c = actor.CompanyId;
        var br = actor.BranchScope;

        var moves = await (from a in db.StockAdjustments.AsNoTracking()
                           join l in db.StockAdjustmentLines.AsNoTracking() on a.Id equals l.AdjustmentId
                           join w in db.MaintenanceWorkOrders.AsNoTracking() on a.MaintenanceWorkOrderId equals w.Id
                           join e in db.Equipment.AsNoTracking() on w.EquipmentId equals e.Id
                           where a.CompanyId == c && a.Status == StockAdjustmentStatus.Posted && a.MaintenanceWorkOrderId != null
                                 && a.AdjustmentDate >= start && a.AdjustmentDate <= end && (br == null || br.Contains(a.BranchId))
                           select new { l.ItemId, l.PostedQuantity, l.PostedValue, a.AdjustmentDate, WorkOrderId = w.Id, e.Code }).ToListAsync(ct);
        var reserved = await db.MaterialReservations.AsNoTracking()
            .Where(r => r.CompanyId == c && r.SourceType == MaterialReservationSource.MaintenanceWorkOrder && r.Status == MaterialReservationStatus.Open
                        && (br == null || br.Contains(r.BranchId)))
            .GroupBy(r => r.ItemId).Select(g => new { ItemId = g.Key, Qty = g.Sum(r => r.Quantity - r.IssuedQuantity) }).ToDictionaryAsync(x => x.ItemId, x => x.Qty, ct);

        var itemIds = moves.Select(m => m.ItemId).Concat(reserved.Keys).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == c && itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Code, i.Name, i.ReorderLevel }).ToDictionaryAsync(i => i.Id, ct);
        var stockShown = actor.Has(Permissions.InventoryView);
        Dictionary<Guid, decimal> onHand = [];
        if (stockShown)
        {
            onHand = (await (from b in db.StockBalances.AsNoTracking()
                             join w in db.Warehouses.AsNoTracking() on b.WarehouseId equals w.Id
                             where b.CompanyId == c && itemIds.Contains(b.ItemId) && (br == null || br.Contains(w.BranchId))
                             select new { b.ItemId, Free = b.Quantity - b.QualityQuantity - b.BlockedQuantity }).ToListAsync(ct))
                .GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => x.Free));
        }

        var rows = itemIds.Where(items.ContainsKey).Select(id =>
        {
            var it = items[id];
            var m = moves.Where(x => x.ItemId == id).ToList();
            decimal? have = stockShown ? onHand.GetValueOrDefault(id) : null;
            return new SparePartRow(id, it.Code, it.Name, -m.Sum(x => x.PostedQuantity), -m.Sum(x => x.PostedValue), m.Select(x => x.WorkOrderId).Distinct().Count(),
                m.Select(x => x.Code).Distinct().OrderBy(x => x).ToList(), m.Count == 0 ? null : m.Max(x => x.AdjustmentDate), reserved.GetValueOrDefault(id),
                have, it.ReorderLevel, have is { } h && it.ReorderLevel > 0 && h <= it.ReorderLevel);
        }).OrderByDescending(r => r.IssuedValue).ThenBy(r => r.ItemCode).ToList();
        return new SparePartRegister(start, end, rows.Sum(r => r.IssuedValue), rows, stockShown);
    }

    public async Task<WorkOrderHistory> HistoryAsync(Actor actor, DateOnly? from, DateOnly? to, Guid? equipmentId, MaintenanceType? type, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        var (start, end) = Range(from, to);
        var c = actor.CompanyId;
        var br = actor.BranchScope;
        var list = await (from w in db.MaintenanceWorkOrders.AsNoTracking()
                          join e in db.Equipment.AsNoTracking() on w.EquipmentId equals e.Id
                          where w.CompanyId == c && w.Status == MaintenanceStatus.Completed && w.CompletedDate >= start && w.CompletedDate <= end
                                && (br == null || br.Contains(w.BranchId)) && (equipmentId == null || w.EquipmentId == equipmentId) && (type == null || w.Type == type)
                          orderby w.CompletedDate descending, w.Number
                          select new { w, e.Code, e.Name }).ToListAsync(ct);
        var ids = list.Select(x => x.w.Id).ToList();
        var spares = (await db.StockAdjustments.AsNoTracking()
                .Where(a => a.MaintenanceWorkOrderId != null && ids.Contains(a.MaintenanceWorkOrderId!.Value) && a.Status == StockAdjustmentStatus.Posted)
                .GroupBy(a => a.MaintenanceWorkOrderId!.Value).Select(g => new { Id = g.Key, Cost = -g.Sum(a => a.TotalValue) }).ToListAsync(ct))
            .ToDictionary(x => x.Id, x => x.Cost);

        var rows = list.Select(x =>
        {
            var s = spares.GetValueOrDefault(x.w.Id);
            return new WorkOrderHistoryRow(x.w.Id, x.w.Number, x.w.EquipmentId, x.Code, x.Name, x.w.Type, x.w.Description, x.w.CompletedDate,
                decimal.Round(x.w.DowntimeMinutes / 60m, 2), x.w.LabourHours, x.w.PartsCost, s, x.w.PartsCost + s, x.w.AssignedTo);
        }).ToList();
        var months = new List<MaintenanceMonth>();
        for (var m = new DateOnly(start.Year, start.Month, 1); m <= end; m = m.AddMonths(1))
        {
            var inMonth = rows.Where(r => r.CompletedDate is { } d && d.Year == m.Year && d.Month == m.Month).ToList();
            months.Add(new MaintenanceMonth(m.ToString("yyyy-MM"), inMonth.Count(r => r.Type == MaintenanceType.Breakdown), inMonth.Count(r => r.Type == MaintenanceType.Preventive),
                inMonth.Count(r => r.Type == MaintenanceType.Corrective), inMonth.Sum(r => r.DowntimeHours), inMonth.Sum(r => r.LabourHours), inMonth.Sum(r => r.TotalCost)));
        }
        return new WorkOrderHistory(start, end, rows.Count, rows.Sum(r => r.DowntimeHours), rows.Sum(r => r.LabourHours), rows.Sum(r => r.TotalCost),
            months, rows.Take(MaxRows).ToList(), rows.Count > MaxRows);
    }

    /// <summary>Default: the last twelve months to today. At most a year (366 days).</summary>
    private static (DateOnly Start, DateOnly End) Range(DateOnly? from, DateOnly? to)
    {
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? new DateOnly(end.Year, end.Month, 1).AddMonths(-11);
        if (end < start || end.DayNumber - start.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a range of up to a year.");
        return (start, end);
    }
}
