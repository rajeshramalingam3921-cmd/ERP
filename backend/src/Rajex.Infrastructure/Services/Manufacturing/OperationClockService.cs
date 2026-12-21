using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record ClockStartInput(Guid ProductionOrderId, Guid? RoutingOperationId, Guid? WorkCentreId, ClockActivity Activity, DowntimeReason? DowntimeReason,
    [MaxLength(100)] string? Operator);
public record ClockStopInput(decimal GoodQuantity, decimal ScrapQuantity, decimal ReworkQuantity, [MaxLength(20)] string? Shift, [MaxLength(500)] string? Notes);
public record ClockCancelInput([Required, MaxLength(500)] string Reason);
public record ClockView(Guid Id, Guid ProductionOrderId, string? OrderNumber, string ItemCode, Guid? RoutingOperationId, int? OperationSequence, string? OperationDescription,
    Guid WorkCentreId, string WorkCentreCode, ClockActivity Activity, DowntimeReason? DowntimeReason, string? Operator, DateTimeOffset StartedAt,
    DateTimeOffset? StoppedAt, string? StoppedByName, ClockStatus Status, decimal? Minutes, Guid? ConfirmationId, string? CancelReason, string? StartedByName);
/// <summary>The clocks plus the server's time, so a screen can show elapsed time without trusting the device clock.</summary>
public record ClockBoard(DateTimeOffset ServerNow, IReadOnlyList<ClockView> Clocks);
public record ClockOperationChoice(Guid Id, int Sequence, string Description, Guid WorkCentreId, string WorkCentreCode);
public record ClockOrderChoice(Guid Id, string? Number, string ItemCode, decimal PlannedQuantity, decimal CompletedQuantity, IReadOnlyList<ClockOperationChoice> Operations);
public record ClockWorkCentreChoice(Guid Id, string Code, string Name);
public record ClockChoices(IReadOnlyList<ClockOrderChoice> Orders, IReadOnlyList<ClockWorkCentreChoice> WorkCentres);

/// <summary>
/// 7.3 Operation start/stop. Times are the server's clock when the operator presses Start or Stop; they are never typed in, and no machine
/// is connected. Stopping a clock records one shop-floor confirmation (idempotency key <c>clock:{id}</c>) with the elapsed minutes as setup,
/// run or downtime, plus the quantities entered at stop, so the confirmation follows every rule of <see cref="ShopFloorService.ConfirmAsync"/>.
/// </summary>
public class OperationClockService(RajexDbContext db, ShopFloorService shopFloor, AuditWriter audit)
{
    /// <summary>Longest a clock may run before it must be cancelled instead of stopped (the confirmation's own limit).</summary>
    public const decimal MaxMinutes = 1440m * 7;

    public async Task<ClockBoard> ListAsync(Actor actor, ClockStatus? status, Guid? orderId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.OperationClocks.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (orderId is { } o) q = q.Where(c => c.ProductionOrderId == o);
        var rows = await q.OrderByDescending(c => c.StartedAt).Take(200).ToListAsync(ct);
        return new ClockBoard(DateTimeOffset.UtcNow, await ViewsAsync(rows, ct));
    }

    public async Task<ClockChoices> ChoicesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        var q = db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == actor.CompanyId && !o.OnHold
            && (o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress));
        if (actor.BranchScope is { } scope) q = q.Where(o => scope.Contains(o.BranchId));
        var orders = await q.OrderBy(o => o.Number).Take(300).ToListAsync(ct);
        var bomIds = orders.Select(o => o.BomId).Distinct().ToList();
        var itemIds = orders.Select(o => o.FinishedItemId).Distinct().ToList();
        var ops = await db.RoutingOperations.AsNoTracking().Where(r => bomIds.Contains(r.BomId)).ToListAsync(ct);
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId).ToListAsync(ct);
        var wcById = wcs.ToDictionary(w => w.Id);
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code, ct);
        var list = orders.Select(o => new ClockOrderChoice(o.Id, o.Number, items.GetValueOrDefault(o.FinishedItemId, ""), o.PlannedQuantity, o.CompletedQuantity,
            ops.Where(r => r.BomId == o.BomId).OrderBy(r => r.Sequence)
                .Select(r => new ClockOperationChoice(r.Id, r.Sequence, r.Description, r.WorkCentreId, wcById.TryGetValue(r.WorkCentreId, out var w) ? w.Code : "")).ToList())).ToList();
        var active = wcs.Where(w => w.IsActive && (w.BranchId is null || actor.CanAccessBranch(w.BranchId.Value)))
            .OrderBy(w => w.Code).Select(w => new ClockWorkCentreChoice(w.Id, w.Code, w.Name)).ToList();
        return new ClockChoices(list, active);
    }

    public async Task<ClockView> StartAsync(Actor actor, ClockStartInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        if (!Enum.IsDefined(input.Activity)) throw new BusinessRuleException("clock.activity", "Unknown activity.");
        var o = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.ProductionOrderId && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Production order not found.");
        if (o.Status is not (ProductionOrderStatus.Released or ProductionOrderStatus.InProgress))
            throw new BusinessRuleException("clock.order_status", $"Clocks run on released or in-progress orders (this one is {o.Status}).");
        ManufacturingService.RequireNotHeld(o);
        RoutingOperation? op = null;
        if (input.RoutingOperationId is { } opId)
            op = await db.RoutingOperations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == opId && r.BomId == o.BomId, ct)
                ?? throw new BusinessRuleException("clock.operation", "That operation is not on this order's routing.");
        var wcId = op?.WorkCentreId ?? input.WorkCentreId ?? throw new BusinessRuleException("clock.work_centre", "Choose the operation or the work centre.");
        if (op is not null && input.WorkCentreId is { } given && given != op.WorkCentreId)
            throw new BusinessRuleException("clock.work_centre", "The work centre does not match the operation.");
        var wc = await db.WorkCentres.AsNoTracking().FirstOrDefaultAsync(w => w.Id == wcId && w.CompanyId == actor.CompanyId, ct);
        if (wc is null || !wc.IsActive) throw new BusinessRuleException("clock.work_centre", "Work centre not found or inactive.");
        DowntimeReason? reason = null;
        if (input.Activity == ClockActivity.Downtime)
        {
            reason = input.DowntimeReason ?? throw new BusinessRuleException("clock.downtime_reason", "Choose why the work centre is down.");
            if (!Enum.IsDefined(reason.Value)) throw new BusinessRuleException("clock.downtime_reason", "Unknown downtime reason.");
        }
        var clock = new OperationClock
        {
            CompanyId = actor.CompanyId, BranchId = o.BranchId, ProductionOrderId = o.Id, RoutingOperationId = op?.Id, WorkCentreId = wc.Id,
            Activity = input.Activity, DowntimeReason = reason, Operator = PurchasingSupport.Clean(input.Operator, 100),
            StartedAt = DateTimeOffset.UtcNow, Status = ClockStatus.Running,
        };
        db.OperationClocks.Add(clock);
        audit.Add(actor.CompanyId, "production.clock_started", nameof(OperationClock), clock.Id, new { o.Number, wc.Code, clock.Activity, clock.DowntimeReason });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            throw new BusinessRuleException("clock.already_running", $"A {input.Activity.ToString().ToLowerInvariant()} clock is already running for this operation; stop it first.");
        }
        return (await ViewsAsync([clock], ct))[0];
    }

    /// <summary>
    /// Stops a running clock and records its confirmation. The clock row is locked for the whole stop, so a double click or a retry waits
    /// and then sees the clock already stopped; the confirmation's idempotency key keeps a second confirmation from being written.
    /// </summary>
    public async Task<ClockView> StopAsync(Actor actor, Guid id, ClockStopInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM operation_clocks WHERE id = {id} FOR UPDATE", ct);
        var clock = await LoadAsync(actor, id, ct);
        if (clock.Status == ClockStatus.Stopped) { await tx.CommitAsync(ct); return (await ViewsAsync([clock], ct))[0]; }
        if (clock.Status == ClockStatus.Cancelled) throw new BusinessRuleException("clock.cancelled", "This clock was cancelled.");

        var now = DateTimeOffset.UtcNow;
        var minutes = decimal.Round((decimal)(now - clock.StartedAt).TotalMinutes, 2, MidpointRounding.AwayFromZero);
        if (minutes < 0) minutes = 0;
        if (minutes > MaxMinutes)
            throw new BusinessRuleException("clock.too_long", "This clock has run for more than a week; cancel it and record the time as a confirmation instead.");

        var (conf, _) = await shopFloor.ConfirmAsync(actor, clock.ProductionOrderId, new ConfirmationInput(
            clock.RoutingOperationId, clock.WorkCentreId, DateOnly.FromDateTime(now.UtcDateTime), input.Shift, clock.Operator,
            input.GoodQuantity, input.ScrapQuantity, input.ReworkQuantity,
            clock.Activity == ClockActivity.Setup ? minutes : 0, clock.Activity == ClockActivity.Run ? minutes : 0, clock.Activity == ClockActivity.Downtime ? minutes : 0,
            clock.DowntimeReason, input.Notes), $"clock:{clock.Id:N}", ct);

        clock.Status = ClockStatus.Stopped;
        clock.StoppedAt = now;
        clock.StoppedBy = actor.UserId;
        clock.Minutes = conf.SetupMinutes + conf.RunMinutes + conf.DowntimeMinutes;
        clock.ConfirmationId = conf.Id;
        clock.UpdatedAt = now; clock.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "production.clock_stopped", nameof(OperationClock), clock.Id, new { clock.Minutes, ConfirmationId = conf.Id });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([clock], ct))[0];
    }

    /// <summary>Cancels a running clock (started by mistake, or left running). Nothing is confirmed.</summary>
    public async Task<ClockView> CancelAsync(Actor actor, Guid id, ClockCancelInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM operation_clocks WHERE id = {id} FOR UPDATE", ct);
        var clock = await LoadAsync(actor, id, ct);
        if (clock.Status == ClockStatus.Cancelled) { await tx.CommitAsync(ct); return (await ViewsAsync([clock], ct))[0]; }
        if (clock.Status == ClockStatus.Stopped)
            throw new BusinessRuleException("clock.stopped", "This clock is already stopped and confirmed; cancel the confirmation instead.");
        clock.CancelReason = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("clock.reason_required", "Give a reason for cancelling.");
        clock.Status = ClockStatus.Cancelled;
        clock.StoppedAt = DateTimeOffset.UtcNow; clock.StoppedBy = actor.UserId;
        clock.UpdatedAt = clock.StoppedAt.Value; clock.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "production.clock_cancelled", nameof(OperationClock), clock.Id, new { clock.CancelReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([clock], ct))[0];
    }

    private async Task<OperationClock> LoadAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var c = await db.OperationClocks.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Clock not found.");
        return c;
    }

    private async Task<List<ClockView>> ViewsAsync(IReadOnlyList<OperationClock> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var orderIds = rows.Select(r => r.ProductionOrderId).Distinct().ToList();
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Number, o.FinishedItemId }).ToDictionaryAsync(o => o.Id, ct);
        var itemIds = orders.Values.Select(o => o.FinishedItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code, ct);
        var opIds = rows.Where(r => r.RoutingOperationId is not null).Select(r => r.RoutingOperationId!.Value).Distinct().ToList();
        var ops = await db.RoutingOperations.AsNoTracking().Where(r => opIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, ct);
        var wcIds = rows.Select(r => r.WorkCentreId).Distinct().ToList();
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => wcIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var userIds = rows.SelectMany(r => new[] { r.CreatedBy, r.StoppedBy }).Where(u => u is not null).Select(u => u!.Value).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        string? Name(Guid? u) => u is { } x && users.TryGetValue(x, out var n) ? n : null;
        return rows.Select(r =>
        {
            var o = orders[r.ProductionOrderId];
            var op = r.RoutingOperationId is { } oid && ops.TryGetValue(oid, out var x) ? x : null;
            return new ClockView(r.Id, r.ProductionOrderId, o.Number, items.GetValueOrDefault(o.FinishedItemId, ""), r.RoutingOperationId, op?.Sequence, op?.Description,
                r.WorkCentreId, wcs.GetValueOrDefault(r.WorkCentreId, ""), r.Activity, r.DowntimeReason, r.Operator, r.StartedAt, r.StoppedAt, Name(r.StoppedBy),
                r.Status, r.Minutes, r.ConfirmationId, r.CancelReason, Name(r.CreatedBy));
        }).ToList();
    }
}
