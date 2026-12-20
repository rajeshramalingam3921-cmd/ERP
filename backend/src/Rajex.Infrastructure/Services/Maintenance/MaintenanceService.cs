using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Maintenance;

public record EquipmentInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, Guid BranchId, Guid? WorkCentreId,
    Guid? FixedAssetId, [MaxLength(100)] string? Location, [MaxLength(100)] string? Manufacturer, [MaxLength(100)] string? Model, [MaxLength(100)] string? SerialNo,
    DateOnly? InstalledOn, EquipmentCriticality Criticality, [MaxLength(1000)] string? Notes, bool IsActive = true);
public record EquipmentView(Guid Id, string Code, string Name, Guid BranchId, Guid? WorkCentreId, string? WorkCentreCode, Guid? FixedAssetId, string? Location,
    string? Manufacturer, string? Model, string? SerialNo, DateOnly? InstalledOn, EquipmentCriticality Criticality, bool IsActive, string? Notes,
    bool Down, int OpenWorkOrders, int PlansDue);

public record PlanInput(Guid EquipmentId, [Required, MaxLength(200)] string Name, int IntervalDays, [MaxLength(2000)] string? Tasks, DateOnly? LastDoneDate, bool IsActive = true);
public record PlanView(Guid Id, Guid EquipmentId, string EquipmentCode, string Name, int IntervalDays, string? Tasks, DateOnly? LastDoneDate, DateOnly NextDue,
    bool Due, bool IsActive, Guid? OpenWorkOrderId);

public record WorkOrderInput(Guid EquipmentId, MaintenanceType Type, MaintenancePriority Priority, [Required, MaxLength(1000)] string Description, DateOnly PlannedDate,
    DateTimeOffset? BreakdownAt, [MaxLength(100)] string? AssignedTo);
public record WorkOrderCompleteInput(DateOnly CompletedDate, decimal DowntimeMinutes, decimal LabourHours, decimal PartsCost, [Required, MaxLength(2000)] string WorkDone);
public record WorkOrderView(Guid Id, string? Number, Guid BranchId, Guid EquipmentId, string EquipmentCode, string EquipmentName, Guid? PlanId, string? PlanName,
    MaintenanceType Type, MaintenancePriority Priority, string Description, MaintenanceStatus Status, DateOnly PlannedDate, DateTimeOffset? BreakdownAt,
    DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, DateOnly? CompletedDate, decimal DowntimeMinutes, decimal LabourHours, decimal PartsCost,
    string? WorkDone, string? AssignedTo, string? CancelReason, DateTimeOffset CreatedAt, bool Overdue,
    // Cost of spares issued from stock to this order (posted issues less posted returns); PartsCost stays for outside parts and services.
    decimal SparesCost = 0, int SpareDocuments = 0, Guid? CostJournalId = null);
public record GenerateResult(DateOnly AsOf, int Created, IReadOnlyList<WorkOrderView> WorkOrders);

public record EquipmentReliability(Guid EquipmentId, string Code, string Name, EquipmentCriticality Criticality, int Breakdowns, decimal DowntimeHours,
    decimal? MttrHours, decimal? MtbfHours, int PreventiveDone, int PreventiveOverdue, decimal PartsCost, decimal LabourHours);
public record MaintenanceReport(DateOnly From, DateOnly To, int OpenWorkOrders, int OverdueWorkOrders, int PlansDue, decimal? PreventiveShare,
    IReadOnlyList<EquipmentReliability> Equipment, string Method);

/// <summary>
/// Plant maintenance: equipment, preventive plans with due dates, work orders (preventive, breakdown, corrective) and a reliability report.
/// Work orders record downtime, labour hours and parts cost for reporting; spares leave stock through a stock issue linked to the order, which posts the cost.
/// </summary>
public class MaintenanceService(RajexDbContext db, PurchasingSupport support, AuditWriter audit, Inventory.MaterialReservationService materials)
{
    public const string DocType = "MAINTENANCE_WO";
    public const string Method =
        "Breakdowns are completed breakdown work orders in the range. MTTR = breakdown downtime ÷ breakdowns. MTBF = (calendar hours in the range − breakdown downtime) ÷ breakdowns. " +
        "Preventive share = completed preventive work orders ÷ all completed work orders. Figures come from work orders people completed; nothing is read from machines.";

    // ---------------------------------------------------------------- equipment

    public async Task<List<EquipmentView>> EquipmentAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        var list = await db.Equipment.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId).OrderBy(e => e.Code).ToListAsync(ct);
        list = list.Where(e => actor.CanAccessBranch(e.BranchId)).ToList();
        return await EquipmentViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<EquipmentView> SaveEquipmentAsync(Actor actor, Guid? id, EquipmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        actor.RequireBranch(input.BranchId);
        var code = input.Code.Trim().ToUpperInvariant();
        if (!await db.Branches.AnyAsync(b => b.Id == input.BranchId && b.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("equipment.branch", "Branch not found.");
        if (input.WorkCentreId is { } wc && !await db.WorkCentres.AnyAsync(w => w.Id == wc && w.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("equipment.work_centre", "Work centre not found.");
        if (input.FixedAssetId is { } fa && !await db.FixedAssets.AnyAsync(a => a.Id == fa && a.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("equipment.asset", "Fixed asset not found.");
        if (!Enum.IsDefined(input.Criticality)) throw new BusinessRuleException("equipment.criticality", "Unknown criticality.");
        if (await db.Equipment.AnyAsync(e => e.CompanyId == actor.CompanyId && e.Code == code && e.Id != id, ct))
            throw new ConflictException("equipment.duplicate_code", $"Equipment code '{code}' is already used.");
        Equipment e;
        if (id is null) { e = new Equipment { CompanyId = actor.CompanyId }; db.Equipment.Add(e); }
        else
        {
            e = await db.Equipment.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Equipment not found.");
            actor.RequireBranch(e.BranchId);
            if (e.BranchId != input.BranchId && await db.MaintenanceWorkOrders.AnyAsync(w => w.EquipmentId == e.Id, ct))
                throw new BusinessRuleException("equipment.branch_locked", "Equipment with work orders cannot move to another branch.");
        }
        e.Code = code; e.Name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("equipment.name", "Name is required.");
        e.BranchId = input.BranchId; e.WorkCentreId = input.WorkCentreId; e.FixedAssetId = input.FixedAssetId; e.Location = PurchasingSupport.Clean(input.Location, 100);
        e.Manufacturer = PurchasingSupport.Clean(input.Manufacturer, 100); e.Model = PurchasingSupport.Clean(input.Model, 100); e.SerialNo = PurchasingSupport.Clean(input.SerialNo, 100);
        e.InstalledOn = input.InstalledOn; e.Criticality = input.Criticality; e.IsActive = input.IsActive; e.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        audit.Add(actor.CompanyId, id is null ? "equipment.created" : "equipment.updated", nameof(Equipment), e.Id, new { e.Code, e.IsActive });
        await db.SaveChangesAsync(ct);
        return (await EquipmentViewsAsync(actor.CompanyId, [e], ct))[0];
    }

    private async Task<List<EquipmentView>> EquipmentViewsAsync(Guid companyId, IReadOnlyList<Equipment> list, CancellationToken ct)
    {
        var ids = list.Select(e => e.Id).ToList();
        var open = await db.MaintenanceWorkOrders.AsNoTracking().Where(w => ids.Contains(w.EquipmentId) && (w.Status == MaintenanceStatus.Open || w.Status == MaintenanceStatus.InProgress))
            .Select(w => new { w.EquipmentId, w.Type }).ToListAsync(ct);
        var plans = await PlanViewsAsync(await db.MaintenancePlans.AsNoTracking().Where(p => ids.Contains(p.EquipmentId) && p.IsActive).ToListAsync(ct), ct);
        var wcIds = list.Where(e => e.WorkCentreId != null).Select(e => e.WorkCentreId!.Value).ToList();
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => wcIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(e => new EquipmentView(e.Id, e.Code, e.Name, e.BranchId, e.WorkCentreId, e.WorkCentreId is { } w ? wcs.GetValueOrDefault(w) : null, e.FixedAssetId,
            e.Location, e.Manufacturer, e.Model, e.SerialNo, e.InstalledOn, e.Criticality, e.IsActive, e.Notes,
            open.Any(o => o.EquipmentId == e.Id && o.Type == MaintenanceType.Breakdown), open.Count(o => o.EquipmentId == e.Id),
            plans.Count(p => p.EquipmentId == e.Id && p.Due))).ToList();
    }

    // ---------------------------------------------------------------- plans

    public async Task<List<PlanView>> PlansAsync(Actor actor, Guid? equipmentId, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        var q = from p in db.MaintenancePlans.AsNoTracking()
                join e in db.Equipment.AsNoTracking() on p.EquipmentId equals e.Id
                where p.CompanyId == actor.CompanyId
                select new { p, e.BranchId };
        if (equipmentId is { } eq) q = q.Where(x => x.p.EquipmentId == eq);
        var list = (await q.ToListAsync(ct)).Where(x => actor.CanAccessBranch(x.BranchId)).Select(x => x.p).ToList();
        return (await PlanViewsAsync(list, ct)).OrderBy(p => p.Due ? 0 : 1).ThenBy(p => p.NextDue).ToList();
    }

    public async Task<PlanView> SavePlanAsync(Actor actor, Guid? id, PlanInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        var eq = await db.Equipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == input.EquipmentId && e.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("plan.equipment", "Equipment not found.");
        actor.RequireBranch(eq.BranchId);
        if (input.IntervalDays is < 1 or > 3650) throw new BusinessRuleException("plan.interval", "The interval is 1 to 3650 days.");
        MaintenancePlan p;
        if (id is null) { p = new MaintenancePlan { CompanyId = actor.CompanyId }; db.MaintenancePlans.Add(p); }
        else
        {
            p = await db.MaintenancePlans.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Plan not found.");
            if (p.EquipmentId != input.EquipmentId) throw new BusinessRuleException("plan.equipment", "A plan stays with its equipment; create a new plan instead.");
        }
        p.EquipmentId = eq.Id; p.Name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("plan.name", "Name is required.");
        p.IntervalDays = input.IntervalDays; p.Tasks = PurchasingSupport.Clean(input.Tasks, 2000); p.IsActive = input.IsActive;
        if (id is null || p.LastDoneDate is null) p.LastDoneDate = input.LastDoneDate; // afterwards it moves only when preventive work is completed
        audit.Add(actor.CompanyId, id is null ? "maintenance_plan.created" : "maintenance_plan.updated", nameof(MaintenancePlan), p.Id, new { eq.Code, p.Name, p.IntervalDays });
        await db.SaveChangesAsync(ct);
        return (await PlanViewsAsync([p], ct))[0];
    }

    private async Task<List<PlanView>> PlanViewsAsync(IReadOnlyList<MaintenancePlan> list, CancellationToken ct, DateOnly? asOf = null)
    {
        var today = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var eqIds = list.Select(p => p.EquipmentId).Distinct().ToList();
        var eqs = await db.Equipment.AsNoTracking().Where(e => eqIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
        var planIds = list.Select(p => p.Id).ToList();
        var open = await db.MaintenanceWorkOrders.AsNoTracking()
            .Where(w => w.PlanId != null && planIds.Contains(w.PlanId!.Value) && (w.Status == MaintenanceStatus.Open || w.Status == MaintenanceStatus.InProgress))
            .Select(w => new { Plan = w.PlanId!.Value, w.Id }).ToListAsync(ct);
        return list.Select(p =>
        {
            var next = p.LastDoneDate?.AddDays(p.IntervalDays) ?? DateOnly.FromDateTime(p.CreatedAt.UtcDateTime);
            return new PlanView(p.Id, p.EquipmentId, eqs.GetValueOrDefault(p.EquipmentId, ""), p.Name, p.IntervalDays, p.Tasks, p.LastDoneDate, next,
                p.IsActive && next <= today, p.IsActive, open.FirstOrDefault(o => o.Plan == p.Id)?.Id);
        }).ToList();
    }

    /// <summary>Creates a preventive work order for every active plan due within the look-ahead that has no open work order. Safe to repeat.</summary>
    public async Task<GenerateResult> GenerateDueAsync(Actor actor, DateOnly asOf, int lookAheadDays, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        if (lookAheadDays is < 0 or > 90) throw new BusinessRuleException("plan.look_ahead", "Look ahead 0 to 90 days.");
        var horizon = asOf.AddDays(lookAheadDays);
        var plans = (await (from p in db.MaintenancePlans.AsNoTracking()
                            join e in db.Equipment.AsNoTracking() on p.EquipmentId equals e.Id
                            where p.CompanyId == actor.CompanyId && p.IsActive && e.IsActive
                            select new { p, e }).ToListAsync(ct)).Where(x => actor.CanAccessBranch(x.e.BranchId)).ToList();
        var views = (await PlanViewsAsync(plans.Select(x => x.p).ToList(), ct, horizon)).Where(v => v.Due && v.OpenWorkOrderId is null).ToList();
        var created = new List<MaintenanceWorkOrder>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One generation at a time per company, so two clicks cannot both create a work order for the same plan.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('maintenance-generate'), hashtext({actor.CompanyId.ToString()}))", ct);
        foreach (var v in views)
        {
            if (await db.MaintenanceWorkOrders.AnyAsync(w => w.PlanId == v.Id && (w.Status == MaintenanceStatus.Open || w.Status == MaintenanceStatus.InProgress), ct)) continue;
            var x = plans.First(p => p.p.Id == v.Id);
            var planned = v.NextDue < asOf ? asOf : v.NextDue;
            var wo = new MaintenanceWorkOrder
            {
                CompanyId = actor.CompanyId, BranchId = x.e.BranchId, EquipmentId = x.e.Id, PlanId = v.Id, Type = MaintenanceType.Preventive, Priority = MaintenancePriority.Normal,
                Description = (v.Tasks is null ? v.Name : $"{v.Name}: {v.Tasks}").Truncate(1000), Status = MaintenanceStatus.Open, PlannedDate = planned,
            };
            wo.Number = await support.NumberAsync(actor.CompanyId, wo.BranchId, planned, DocType, "MWO", ct);
            db.MaintenanceWorkOrders.Add(wo);
            created.Add(wo);
        }
        audit.Add(actor.CompanyId, "maintenance.generated", nameof(MaintenancePlan), null, new { asOf, lookAheadDays, Created = created.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new GenerateResult(asOf, created.Count, await WorkOrderViewsAsync(created, ct));
    }

    // ---------------------------------------------------------------- work orders

    public async Task<Paged<WorkOrderView>> WorkOrdersAsync(Actor actor, MaintenanceStatus? status, Guid? equipmentId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        var q = db.MaintenanceWorkOrders.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(w => scope.Contains(w.BranchId));
        if (status is { } s) q = q.Where(w => w.Status == s);
        if (equipmentId is { } e) q = q.Where(w => w.EquipmentId == e);
        var total = await q.CountAsync(ct);
        var list = await q.OrderBy(w => w.Status == MaintenanceStatus.Completed || w.Status == MaintenanceStatus.Cancelled).ThenBy(w => w.PlannedDate)
            .ThenByDescending(w => w.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new(await WorkOrderViewsAsync(list, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<WorkOrderView> WorkOrderAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        return (await WorkOrderViewsAsync([await LoadAsync(actor, id, false, ct)], ct))[0];
    }

    public async Task<(WorkOrderView View, bool Replayed)> CreateWorkOrderAsync(Actor actor, WorkOrderInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        if (key is not null && await db.MaintenanceWorkOrders.AsNoTracking().FirstOrDefaultAsync(w => w.CompanyId == actor.CompanyId && w.IdempotencyKey == key, ct) is { } prior)
            return ((await WorkOrderViewsAsync([prior], ct))[0], true);
        var eq = await db.Equipment.AsNoTracking().FirstOrDefaultAsync(e => e.Id == input.EquipmentId && e.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("work_order.equipment", "Equipment not found.");
        actor.RequireBranch(eq.BranchId);
        if (!eq.IsActive) throw new BusinessRuleException("work_order.equipment", $"{eq.Code} is inactive.");
        if (!Enum.IsDefined(input.Type) || !Enum.IsDefined(input.Priority)) throw new BusinessRuleException("work_order.value", "Unknown type or priority.");
        if (input.Type == MaintenanceType.Preventive) throw new BusinessRuleException("work_order.preventive", "Preventive work orders come from maintenance plans.");
        if (input.Type == MaintenanceType.Breakdown && input.BreakdownAt is null) throw new BusinessRuleException("work_order.breakdown_at", "Record when the equipment stopped.");
        if (input.BreakdownAt is { } at && at > DateTimeOffset.UtcNow.AddMinutes(5)) throw new BusinessRuleException("work_order.breakdown_at", "The breakdown time is in the future.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var wo = new MaintenanceWorkOrder
        {
            CompanyId = actor.CompanyId, BranchId = eq.BranchId, EquipmentId = eq.Id, Type = input.Type, Priority = input.Priority, Status = MaintenanceStatus.Open,
            Description = PurchasingSupport.Clean(input.Description, 1000) ?? throw new BusinessRuleException("work_order.description", "Describe the problem or the work."),
            PlannedDate = input.PlannedDate, BreakdownAt = input.Type == MaintenanceType.Breakdown ? input.BreakdownAt : null,
            AssignedTo = PurchasingSupport.Clean(input.AssignedTo, 100), IdempotencyKey = key,
        };
        wo.Number = await support.NumberAsync(actor.CompanyId, wo.BranchId, input.PlannedDate, DocType, "MWO", ct);
        db.MaintenanceWorkOrders.Add(wo);
        audit.Add(actor.CompanyId, "work_order.created", nameof(MaintenanceWorkOrder), wo.Id, new { wo.Number, eq.Code, wo.Type, wo.Priority });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return ((await WorkOrderViewsAsync([await db.MaintenanceWorkOrders.AsNoTracking().FirstAsync(w => w.CompanyId == actor.CompanyId && w.IdempotencyKey == key, ct)], ct))[0], true);
        }
        return ((await WorkOrderViewsAsync([wo], ct))[0], false);
    }

    public async Task<WorkOrderView> StartAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        var wo = await LoadAsync(actor, id, true, ct);
        if (wo.Status == MaintenanceStatus.InProgress) return (await WorkOrderViewsAsync([wo], ct))[0];
        if (wo.Status != MaintenanceStatus.Open) throw new BusinessRuleException("work_order.state", $"A {wo.Status} work order cannot be started.");
        wo.Status = MaintenanceStatus.InProgress; wo.StartedAt = DateTimeOffset.UtcNow; wo.UpdatedAt = DateTimeOffset.UtcNow; wo.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "work_order.started", nameof(MaintenanceWorkOrder), wo.Id, new { wo.Number });
        await db.SaveChangesAsync(ct);
        return (await WorkOrderViewsAsync([wo], ct))[0];
    }

    public async Task<WorkOrderView> CompleteAsync(Actor actor, Guid id, WorkOrderCompleteInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM maintenance_work_orders WHERE id = {id} FOR UPDATE", ct);
        var wo = await LoadAsync(actor, id, true, ct);
        if (wo.Status == MaintenanceStatus.Completed) return (await WorkOrderViewsAsync([wo], ct))[0];
        if (wo.Status is not (MaintenanceStatus.Open or MaintenanceStatus.InProgress)) throw new BusinessRuleException("work_order.state", $"A {wo.Status} work order cannot be completed.");
        if (input.CompletedDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("work_order.date", "The completion date is in the future.");
        if (wo.BreakdownAt is { } b && input.CompletedDate < DateOnly.FromDateTime(b.UtcDateTime)) throw new BusinessRuleException("work_order.date", "Completed before the breakdown.");
        decimal[] nums = [input.DowntimeMinutes, input.LabourHours, input.PartsCost];
        if (nums.Any(n => n < 0 || decimal.Round(n, 2) != n)) throw new BusinessRuleException("work_order.values", "Downtime, hours and cost must be zero or more with at most 2 decimals.");
        if (wo.Type == MaintenanceType.Breakdown && input.DowntimeMinutes == 0) throw new BusinessRuleException("work_order.downtime", "Record how long the equipment was down.");
        wo.Status = MaintenanceStatus.Completed; wo.CompletedDate = input.CompletedDate; wo.CompletedAt = DateTimeOffset.UtcNow; wo.StartedAt ??= wo.CompletedAt;
        await materials.CloseForSourceAsync(wo.Id, "Work order completed", ct);
        wo.DowntimeMinutes = input.DowntimeMinutes; wo.LabourHours = input.LabourHours; wo.PartsCost = input.PartsCost;
        wo.WorkDone = PurchasingSupport.Clean(input.WorkDone, 2000) ?? throw new BusinessRuleException("work_order.work_done", "Record the work done.");
        wo.UpdatedAt = DateTimeOffset.UtcNow; wo.UpdatedBy = actor.UserId;
        if (wo.PlanId is { } planId)
        {
            var plan = await db.MaintenancePlans.FirstAsync(p => p.Id == planId, ct);
            if (plan.LastDoneDate is null || plan.LastDoneDate < input.CompletedDate) plan.LastDoneDate = input.CompletedDate;
        }
        audit.Add(actor.CompanyId, "work_order.completed", nameof(MaintenanceWorkOrder), wo.Id, new { wo.Number, wo.DowntimeMinutes, wo.LabourHours, wo.PartsCost });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await WorkOrderViewsAsync([wo], ct))[0];
    }

    public async Task<WorkOrderView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceManage);
        var wo = await LoadAsync(actor, id, true, ct);
        if (wo.Status == MaintenanceStatus.Cancelled) return (await WorkOrderViewsAsync([wo], ct))[0];
        if (wo.Status == MaintenanceStatus.Completed) throw new BusinessRuleException("work_order.state", "A completed work order cannot be cancelled.");
        if (await db.StockAdjustments.AnyAsync(a => a.MaintenanceWorkOrderId == wo.Id
                && (a.Status == StockAdjustmentStatus.Posted || a.Status == StockAdjustmentStatus.PendingApproval), ct))
            throw new BusinessRuleException("work_order.spares", "Spares are issued to this work order; cancel those stock issues (or return the spares) first.");
        wo.Status = MaintenanceStatus.Cancelled; wo.CancelReason = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("work_order.reason_required", "Give a reason.");
        await materials.CloseForSourceAsync(wo.Id, "Work order cancelled", ct);
        wo.UpdatedAt = DateTimeOffset.UtcNow; wo.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "work_order.cancelled", nameof(MaintenanceWorkOrder), wo.Id, new { wo.Number, wo.CancelReason });
        await db.SaveChangesAsync(ct);
        return (await WorkOrderViewsAsync([wo], ct))[0];
    }

    private async Task<MaintenanceWorkOrder> LoadAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        var q = db.MaintenanceWorkOrders.Where(w => w.Id == id && w.CompanyId == actor.CompanyId);
        var wo = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (wo is null || !actor.CanAccessBranch(wo.BranchId)) throw new NotFoundException("Work order not found.");
        return wo;
    }

    private async Task<List<WorkOrderView>> WorkOrderViewsAsync(IReadOnlyList<MaintenanceWorkOrder> list, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var eqIds = list.Select(w => w.EquipmentId).Distinct().ToList();
        var eqs = await db.Equipment.AsNoTracking().Where(e => eqIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var planIds = list.Where(w => w.PlanId != null).Select(w => w.PlanId!.Value).Distinct().ToList();
        var plans = await db.MaintenancePlans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var spares = await SparesAsync(list.Select(w => w.Id).ToList(), ct);
        return list.Select(w => new WorkOrderView(w.Id, w.Number, w.BranchId, w.EquipmentId, eqs[w.EquipmentId].Code, eqs[w.EquipmentId].Name, w.PlanId,
            w.PlanId is { } p ? plans.GetValueOrDefault(p) : null, w.Type, w.Priority, w.Description, w.Status, w.PlannedDate, w.BreakdownAt, w.StartedAt, w.CompletedAt,
            w.CompletedDate, w.DowntimeMinutes, w.LabourHours, w.PartsCost, w.WorkDone, w.AssignedTo, w.CancelReason, w.CreatedAt,
            w.Status is MaintenanceStatus.Open or MaintenanceStatus.InProgress && w.PlannedDate < today,
            spares.GetValueOrDefault(w.Id).Cost, spares.GetValueOrDefault(w.Id).Documents, w.CostJournalId)).ToList();
    }

    /// <summary>Net cost of posted spare issues (less returns) per work order. An adjustment's value is the change in stock value:
    /// negative for an issue, positive for a return, so the cost is its negation.</summary>
    private async Task<Dictionary<Guid, (decimal Cost, int Documents)>> SparesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var rows = await db.StockAdjustments.AsNoTracking()
            .Where(a => a.MaintenanceWorkOrderId != null && ids.Contains(a.MaintenanceWorkOrderId!.Value) && a.Status == StockAdjustmentStatus.Posted)
            .GroupBy(a => a.MaintenanceWorkOrderId!.Value)
            .Select(g => new { Id = g.Key, Cost = -g.Sum(a => a.TotalValue), Count = g.Count() })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => (r.Cost, r.Count));
    }

    // ---------------------------------------------------------------- reliability

    public async Task<MaintenanceReport> ReportAsync(Actor actor, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        actor.Require(Permissions.MaintenanceView);
        if (end < start || end.DayNumber - start.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a range of up to a year.");
        var eqs = await EquipmentAsync(actor, ct);
        var ids = eqs.Select(e => e.Id).ToList();
        var done = await db.MaintenanceWorkOrders.AsNoTracking()
            .Where(w => ids.Contains(w.EquipmentId) && w.Status == MaintenanceStatus.Completed && w.CompletedDate >= start && w.CompletedDate <= end).ToListAsync(ct);
        var open = await db.MaintenanceWorkOrders.AsNoTracking()
            .Where(w => ids.Contains(w.EquipmentId) && (w.Status == MaintenanceStatus.Open || w.Status == MaintenanceStatus.InProgress)).ToListAsync(ct);
        var spares = await SparesAsync(done.Select(w => w.Id).ToList(), ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var hours = (end.DayNumber - start.DayNumber + 1) * 24m;
        var plans = await PlansAsync(actor, null, ct);
        var rows = eqs.Select(e =>
        {
            var bd = done.Where(w => w.EquipmentId == e.Id && w.Type == MaintenanceType.Breakdown).ToList();
            var down = decimal.Round(bd.Sum(w => w.DowntimeMinutes) / 60m, 2);
            return new EquipmentReliability(e.Id, e.Code, e.Name, e.Criticality, bd.Count, down,
                bd.Count == 0 ? null : decimal.Round(down / bd.Count, 2), bd.Count == 0 ? null : decimal.Round((hours - down) / bd.Count, 1),
                done.Count(w => w.EquipmentId == e.Id && w.Type == MaintenanceType.Preventive),
                open.Count(w => w.EquipmentId == e.Id && w.Type == MaintenanceType.Preventive && w.PlannedDate < today),
                done.Where(w => w.EquipmentId == e.Id).Sum(w => w.PartsCost + spares.GetValueOrDefault(w.Id).Cost), done.Where(w => w.EquipmentId == e.Id).Sum(w => w.LabourHours));
        }).OrderByDescending(r => r.DowntimeHours).ThenBy(r => r.Code).ToList();
        return new MaintenanceReport(start, end, open.Count, open.Count(w => w.PlannedDate < today), plans.Count(p => p.Due && p.OpenWorkOrderId is null),
            done.Count == 0 ? null : decimal.Round(done.Count(w => w.Type == MaintenanceType.Preventive) * 100m / done.Count, 1), rows, Method);
    }
}
