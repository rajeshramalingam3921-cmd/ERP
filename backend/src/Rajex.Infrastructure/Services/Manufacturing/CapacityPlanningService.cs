using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record CapacitySummary(
    int ActiveWorkCentres,
    int ScheduledOrders,
    int OnHoldOrders,
    int OverdueOrders,
    int OrdersWithoutRouting,
    int OverloadedBuckets,
    decimal TotalAvailableMinutes,
    decimal TotalLoadMinutes,
    decimal? OverallUtilisationPercent);

public record WorkCentreLoadRow(
    Guid WorkCentreId,
    string Code,
    string Name,
    decimal CapacityHoursPerDay,
    decimal DailyCapacityMinutes,
    decimal PeriodAvailableMinutes,
    decimal ScheduledMinutes,
    decimal? UtilisationPercent,
    decimal PeakDayUtilisationPercent,
    int OverloadedDays,
    int OrderCount);

public record CapacityBucket(
    Guid WorkCentreId,
    string WorkCentreCode,
    DateOnly Date,
    decimal AvailableMinutes,
    decimal ScheduledMinutes,
    decimal UtilisationPercent,
    bool IsOverloaded,
    IReadOnlyList<ScheduledOrderSlot> Orders);

public record ScheduledOrderSlot(
    Guid OrderId,
    string? OrderNumber,
    string FinishedItemCode,
    string FinishedItemName,
    string Status,
    bool OnHold,
    DateOnly ScheduleDate,
    DateOnly OrderDate,
    DateOnly? PlannedDate,
    decimal PlannedQuantity,
    decimal CompletedQuantity,
    int OperationSequence,
    string OperationDescription,
    decimal RemainingMinutes,
    int RescheduleCount,
    Guid WorkCentreId = default,
    string WorkCentreCode = "");

public record UnroutedOrderRow(
    Guid OrderId,
    string? OrderNumber,
    string FinishedItemCode,
    string FinishedItemName,
    string Status,
    bool OnHold,
    DateOnly ScheduleDate,
    decimal PlannedQuantity);

public record CapacityPlanReport(
    DateOnly From,
    DateOnly To,
    bool IncludeDrafts,
    string Method,
    CapacitySummary Summary,
    IReadOnlyList<WorkCentreLoadRow> WorkCentres,
    IReadOnlyList<CapacityBucket> DailyLoad,
    IReadOnlyList<ScheduledOrderSlot> Schedule,
    IReadOnlyList<UnroutedOrderRow> OrdersWithoutRouting);

/// <summary>
/// Work-centre capacity planning and production scheduling: compares remaining routing load of open production orders
/// (net of non-cancelled shop-floor confirmations) against active work-centre daily capacity to surface bottlenecks.
/// </summary>
public class CapacityPlanningService(RajexDbContext db)
{
    public const int MaxHorizonDays = 180;

    public const string PlanningMethod =
        "Rough-cut capacity plan calculated from open production orders (effective schedule date = planned date, or order date when unset) " +
        "and BOM routing operations. Remaining load per operation = max(0, setup + run minutes per unit × remaining quantity − confirmed setup and run minutes). " +
        "Daily capacity = work centre hours per day × 60 minutes; any work-centre day whose scheduled minutes exceed daily capacity is flagged overloaded.";

    public async Task<CapacityPlanReport> PlanAsync(
        Actor actor,
        DateOnly from,
        DateOnly to,
        Guid? branchId,
        Guid? workCentreId,
        bool includeDrafts,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        if (to < from)
            throw new BusinessRuleException("capacity.dates", "The end date cannot be before the start date.");
        if (to.DayNumber - from.DayNumber > MaxHorizonDays)
            throw new BusinessRuleException("capacity.range", $"Choose a planning horizon of at most {MaxHorizonDays} days.");

        if (branchId is { } b)
        {
            actor.RequireBranch(b);
            if (!await db.Branches.AsNoTracking().AnyAsync(x => x.Id == b && x.CompanyId == actor.CompanyId, ct))
                throw new BusinessRuleException("capacity.branch", "Branch not found.");
        }

        if (workCentreId is { } wcFilterId)
        {
            var wcExists = await db.WorkCentres.AsNoTracking()
                .FirstOrDefaultAsync(w => w.Id == wcFilterId && w.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("capacity.work_centre", "Work centre not found.");
            if (wcExists.BranchId is { } wcBranch) actor.RequireBranch(wcBranch);
        }

        var wcQuery = db.WorkCentres.AsNoTracking()
            .Where(w => w.CompanyId == actor.CompanyId && w.IsActive);
        if (actor.BranchScope is { } wcScope)
            wcQuery = wcQuery.Where(w => w.BranchId == null || wcScope.Contains(w.BranchId.Value));
        if (branchId is { } brWc)
            wcQuery = wcQuery.Where(w => w.BranchId == null || w.BranchId == brWc);
        if (workCentreId is { } wcOnly)
            wcQuery = wcQuery.Where(w => w.Id == wcOnly);
        var workCentres = await wcQuery.OrderBy(w => w.Code).ToListAsync(ct);
        var wcMap = workCentres.ToDictionary(w => w.Id);

        ProductionOrderStatus[] statuses = includeDrafts
            ? [ProductionOrderStatus.Draft, ProductionOrderStatus.PendingApproval, ProductionOrderStatus.Released, ProductionOrderStatus.InProgress]
            : [ProductionOrderStatus.Released, ProductionOrderStatus.InProgress];

        var orderQuery = db.ProductionOrders.AsNoTracking()
            .Where(o => o.CompanyId == actor.CompanyId && statuses.Contains(o.Status));
        if (actor.BranchScope is { } orderScope)
            orderQuery = orderQuery.Where(o => orderScope.Contains(o.BranchId));
        if (branchId is { } brOrder)
            orderQuery = orderQuery.Where(o => o.BranchId == brOrder);

        var orders = await orderQuery
            .OrderBy(o => o.PlannedDate ?? o.OrderDate)
            .ThenBy(o => o.Number)
            .ThenBy(o => o.CreatedAt)
            .ToListAsync(ct);

        var itemIds = orders.Select(o => o.FinishedItemId).Distinct().ToList();
        var items = itemIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.Items.AsNoTracking()
                .Where(i => i.CompanyId == actor.CompanyId && itemIds.Contains(i.Id))
                .Select(i => new { i.Id, i.Code, i.Name })
                .ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);

        var bomIds = orders.Select(o => o.BomId).Distinct().ToList();
        List<RoutingOperation> routings = bomIds.Count == 0
            ? []
            : await db.RoutingOperations.AsNoTracking()
                .Where(r => r.CompanyId == actor.CompanyId && bomIds.Contains(r.BomId))
                .OrderBy(r => r.Sequence)
                .ToListAsync(ct);
        var routingsByBom = routings.GroupBy(r => r.BomId).ToDictionary(g => g.Key, g => g.ToList());

        var orderIds = orders.Select(o => o.Id).Distinct().ToList();
        List<ProductionConfirmation> confirmations = orderIds.Count == 0
            ? []
            : await db.ProductionConfirmations.AsNoTracking()
                .Where(c => c.CompanyId == actor.CompanyId && !c.IsCancelled && orderIds.Contains(c.ProductionOrderId) && c.RoutingOperationId != null)
                .ToListAsync(ct);
        var confirmedByOrderOp = confirmations
            .GroupBy(c => (c.ProductionOrderId, c.RoutingOperationId!.Value))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.SetupMinutes + x.RunMinutes));

        var schedule = new List<ScheduledOrderSlot>();
        var unrouted = new List<UnroutedOrderRow>();
        var bucketSlots = new Dictionary<(Guid WorkCentreId, DateOnly Date), List<ScheduledOrderSlot>>();
        var wcOrderIds = workCentres.ToDictionary(w => w.Id, _ => new HashSet<Guid>());
        var overdueOrderIds = new HashSet<Guid>();
        var onHoldOrderIds = new HashSet<Guid>();

        foreach (var order in orders)
        {
            var effectiveDate = order.PlannedDate ?? order.OrderDate;
            var (itemCode, itemName) = items.TryGetValue(order.FinishedItemId, out var it) ? it : ("", "");

            if (!routingsByBom.TryGetValue(order.BomId, out var bomOps) || bomOps.Count == 0)
            {
                if (workCentreId is null)
                {
                    unrouted.Add(new UnroutedOrderRow(
                        order.Id,
                        order.Number,
                        itemCode,
                        itemName,
                        order.Status.ToString(),
                        order.OnHold,
                        effectiveDate,
                        order.PlannedQuantity));
                    if (effectiveDate < from) overdueOrderIds.Add(order.Id);
                    if (order.OnHold && effectiveDate <= to) onHoldOrderIds.Add(order.Id);
                }
                continue;
            }

            var matchingOps = bomOps.Where(op => wcMap.ContainsKey(op.WorkCentreId)).ToList();
            if (matchingOps.Count == 0) continue;

            if (effectiveDate < from)
            {
                overdueOrderIds.Add(order.Id);
                if (order.OnHold) onHoldOrderIds.Add(order.Id);
                continue;
            }

            if (effectiveDate > to) continue;

            if (order.OnHold) onHoldOrderIds.Add(order.Id);

            var remainingQty = Math.Max(0m, order.PlannedQuantity - order.CompletedQuantity);
            foreach (var op in matchingOps)
            {
                var wc = wcMap[op.WorkCentreId];
                var plannedMinutes = op.SetupMinutes + op.RunMinutesPerUnit * remainingQty;
                var confirmedMinutes = confirmedByOrderOp.GetValueOrDefault((order.Id, op.Id));
                var remainingMinutes = Math.Max(0m, decimal.Round(plannedMinutes - confirmedMinutes, 2));

                var slot = new ScheduledOrderSlot(
                    order.Id,
                    order.Number,
                    itemCode,
                    itemName,
                    order.Status.ToString(),
                    order.OnHold,
                    effectiveDate,
                    order.OrderDate,
                    order.PlannedDate,
                    order.PlannedQuantity,
                    order.CompletedQuantity,
                    op.Sequence,
                    op.Description,
                    remainingMinutes,
                    order.RescheduleCount,
                    wc.Id,
                    wc.Code);

                schedule.Add(slot);
                wcOrderIds[wc.Id].Add(order.Id);

                var key = (wc.Id, effectiveDate);
                if (!bucketSlots.TryGetValue(key, out var list))
                {
                    list = [];
                    bucketSlots[key] = list;
                }
                list.Add(slot);
            }
        }

        var orderedSchedule = schedule
            .OrderBy(s => s.ScheduleDate)
            .ThenBy(s => s.OrderNumber ?? "", StringComparer.Ordinal)
            .ThenBy(s => s.OrderId)
            .ThenBy(s => s.OperationSequence)
            .ToList();

        var orderedUnrouted = unrouted
            .OrderBy(u => u.ScheduleDate)
            .ThenBy(u => u.OrderNumber ?? "", StringComparer.Ordinal)
            .ThenBy(u => u.OrderId)
            .ToList();

        var dailyLoad = new List<CapacityBucket>();
        foreach (var ((wcId, date), slots) in bucketSlots)
        {
            var scheduledMinutes = decimal.Round(slots.Sum(s => s.RemainingMinutes), 2);
            if (scheduledMinutes <= 0m) continue;

            var wc = wcMap[wcId];
            var dailyCap = decimal.Round(wc.CapacityHoursPerDay * 60m, 2);
            var util = dailyCap > 0m ? decimal.Round(scheduledMinutes * 100m / dailyCap, 1) : 0m;
            var orderedSlots = slots
                .OrderBy(s => s.OrderNumber ?? "", StringComparer.Ordinal)
                .ThenBy(s => s.OrderId)
                .ThenBy(s => s.OperationSequence)
                .ToList();

            dailyLoad.Add(new CapacityBucket(
                wc.Id,
                wc.Code,
                date,
                dailyCap,
                scheduledMinutes,
                util,
                scheduledMinutes > dailyCap,
                orderedSlots));
        }

        dailyLoad = dailyLoad
            .OrderBy(b => b.Date)
            .ThenBy(b => b.WorkCentreCode, StringComparer.Ordinal)
            .ToList();

        var bucketsByWc = dailyLoad.GroupBy(b => b.WorkCentreId).ToDictionary(g => g.Key, g => g.ToList());
        var days = to.DayNumber - from.DayNumber + 1;

        var wcRows = workCentres.Select(wc =>
        {
            var dailyCap = decimal.Round(wc.CapacityHoursPerDay * 60m, 2);
            var periodAvail = decimal.Round(dailyCap * days, 2);
            List<CapacityBucket> wcBuckets = bucketsByWc.GetValueOrDefault(wc.Id) ?? [];
            var scheduledMins = decimal.Round(wcBuckets.Sum(b => b.ScheduledMinutes), 2);
            decimal? util = periodAvail > 0m ? decimal.Round(scheduledMins * 100m / periodAvail, 1) : null;
            var peak = wcBuckets.Count == 0 ? 0m : wcBuckets.Max(b => b.UtilisationPercent);
            var overloadedDays = wcBuckets.Count(b => b.IsOverloaded);

            return new WorkCentreLoadRow(
                wc.Id,
                wc.Code,
                wc.Name,
                wc.CapacityHoursPerDay,
                dailyCap,
                periodAvail,
                scheduledMins,
                util,
                peak,
                overloadedDays,
                wcOrderIds[wc.Id].Count);
        }).ToList();

        var totalAvailable = decimal.Round(wcRows.Sum(w => w.PeriodAvailableMinutes), 2);
        var totalLoad = decimal.Round(wcRows.Sum(w => w.ScheduledMinutes), 2);
        decimal? overallUtil = totalAvailable > 0m ? decimal.Round(totalLoad * 100m / totalAvailable, 1) : null;

        var summary = new CapacitySummary(
            ActiveWorkCentres: workCentres.Count,
            ScheduledOrders: orderedSchedule.Select(s => s.OrderId).Distinct().Count(),
            OnHoldOrders: onHoldOrderIds.Count,
            OverdueOrders: overdueOrderIds.Count,
            OrdersWithoutRouting: orderedUnrouted.Count,
            OverloadedBuckets: dailyLoad.Count(b => b.IsOverloaded),
            TotalAvailableMinutes: totalAvailable,
            TotalLoadMinutes: totalLoad,
            OverallUtilisationPercent: overallUtil);

        return new CapacityPlanReport(
            from,
            to,
            includeDrafts,
            PlanningMethod,
            summary,
            wcRows,
            dailyLoad,
            orderedSchedule,
            orderedUnrouted);
    }
}
