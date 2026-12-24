using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record WorkCentreInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, Guid? BranchId,
    decimal CostRatePerHour, decimal CapacityHoursPerDay, [MaxLength(1000)] string? Notes, bool IsActive = true);
public record WorkCentreView(Guid Id, string Code, string Name, Guid? BranchId, decimal CostRatePerHour, decimal CapacityHoursPerDay, bool IsActive, string? Notes);

public record RoutingOperationInput(int Sequence, Guid WorkCentreId, [Required, MaxLength(200)] string Description, decimal SetupMinutes, decimal RunMinutesPerUnit);
public record RoutingInput([Required, MaxLength(100)] List<RoutingOperationInput> Operations);
public record RoutingOperationView(Guid Id, int Sequence, Guid WorkCentreId, string WorkCentreCode, string WorkCentreName, string Description,
    decimal SetupMinutes, decimal RunMinutesPerUnit);
public record RoutingView(Guid BomId, string BomCode, string FinishedItemCode, IReadOnlyList<RoutingOperationView> Operations, decimal StandardMinutesPerUnit);

public record ConfirmationInput(Guid? RoutingOperationId, Guid? WorkCentreId, DateOnly ConfirmationDate, [MaxLength(20)] string? Shift, [MaxLength(100)] string? Operator,
    decimal GoodQuantity, decimal ScrapQuantity, decimal ReworkQuantity, decimal SetupMinutes, decimal RunMinutes, decimal DowntimeMinutes,
    DowntimeReason? DowntimeReason, [MaxLength(500)] string? Notes);
public record ConfirmationView(Guid Id, Guid ProductionOrderId, string? OrderNumber, Guid? RoutingOperationId, int? OperationSequence, Guid WorkCentreId, string WorkCentreCode,
    DateOnly ConfirmationDate, string? Shift, string? Operator, decimal GoodQuantity, decimal ScrapQuantity, decimal ReworkQuantity,
    decimal SetupMinutes, decimal RunMinutes, decimal DowntimeMinutes, DowntimeReason? DowntimeReason, string? Notes, bool IsCancelled, string? CancelReason,
    Guid? CreatedBy, DateTimeOffset CreatedAt);

public record OperationVariance(int? Sequence, [property: ServerText] string Description, string WorkCentreCode, decimal GoodQuantity, decimal ScrapQuantity, decimal ReworkQuantity,
    decimal StandardMinutes, decimal ActualMinutes, decimal VarianceMinutes, decimal StandardCost, decimal ActualCost, decimal DowntimeMinutes);
public record MaterialVariance(string ItemCode, string ItemName, decimal PlannedQuantity, decimal IssuedQuantity, decimal VarianceQuantity, decimal IssuedCost);
public record ProductionVarianceReport(Guid ProductionOrderId, string? OrderNumber, string Status, decimal PlannedQuantity, decimal CompletedQuantity,
    decimal OrderScrapQuantity, decimal ConfirmedGood, decimal ConfirmedScrap, decimal ConfirmedRework, decimal? ScrapPercent,
    IReadOnlyList<OperationVariance> Operations, IReadOnlyList<MaterialVariance> Materials, decimal StandardConversionCost, decimal ActualConversionCost,
    decimal ActualMaterialCost, string Method);

public record DowntimeByReason(DowntimeReason Reason, decimal Minutes, int Events);
public record WorkCentrePerformance(Guid WorkCentreId, string Code, string Name, decimal CapacityMinutes, decimal SetupMinutes, decimal RunMinutes,
    decimal DowntimeMinutes, decimal GoodQuantity, decimal ScrapQuantity, decimal ReworkQuantity, int Confirmations,
    decimal? UtilisationPercent, decimal? AvailabilityPercent, decimal? PerformancePercent, decimal? QualityPercent, decimal? OeePercent,
    IReadOnlyList<DowntimeByReason> Downtime);
public record ShopFloorReport(DateOnly From, DateOnly To, string DataSource, string Method, IReadOnlyList<WorkCentrePerformance> WorkCentres,
    IReadOnlyList<DowntimeByReason> Downtime, IReadOnlyList<ConfirmationView> Recent);

/// <summary>
/// Shop floor: work centres, routings (standard times per BOM), confirmations of output, scrap, rework, time and downtime against
/// production orders, the order variance report and a work-centre performance (OEE) view. Every figure comes from confirmations that
/// people entered; there is no machine connection and nothing is simulated.
/// </summary>
public class ShopFloorService(RajexDbContext db, AuditWriter audit)
{
    public const string DataSource = "Manual production confirmations entered by users. No machines are connected, so nothing here is live machine data.";
    public const string PerformanceMethod =
        "Availability = (setup + run) ÷ (setup + run + downtime) of the recorded time. Performance = standard run minutes (routing time × good and scrap quantity) ÷ " +
        "actual run minutes, only for confirmations against a routing operation. Quality = good ÷ (good + scrap). OEE = availability × performance × quality, " +
        "shown only when all three are known. Utilisation = (setup + run) ÷ capacity (hours per day × calendar days in the range).";
    public const string VarianceMethod =
        "Standard minutes = routing setup once per operation that has confirmations + run minutes per unit × confirmed good and scrap quantity. " +
        "Conversion cost = minutes × the work centre's hourly rate; it is a management figure and is not posted to the ledger. " +
        "Material figures come from the order's issued components at their actual stock cost.";

    // ---------------------------------------------------------------- work centres

    public async Task<List<WorkCentreView>> WorkCentresAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        return (await db.WorkCentres.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId).OrderBy(w => w.Code).ToListAsync(ct)).Select(View).ToList();
    }

    public async Task<WorkCentreView> SaveWorkCentreAsync(Actor actor, Guid? id, WorkCentreInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        var code = input.Code.Trim().ToUpperInvariant();
        var name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("work_centre.name", "Name is required.");
        if (input.CostRatePerHour < 0 || decimal.Round(input.CostRatePerHour, 2) != input.CostRatePerHour)
            throw new BusinessRuleException("work_centre.rate", "Cost per hour must be zero or more with at most 2 decimals.");
        if (input.CapacityHoursPerDay is <= 0 or > 24) throw new BusinessRuleException("work_centre.capacity", "Capacity must be more than 0 and at most 24 hours a day.");
        if (input.BranchId is { } b && !await db.Branches.AnyAsync(x => x.Id == b && x.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("work_centre.branch", "Branch not found.");
        if (await db.WorkCentres.AnyAsync(w => w.CompanyId == actor.CompanyId && w.Code == code && w.Id != id, ct))
            throw new ConflictException("work_centre.duplicate_code", $"Work centre code '{code}' is already used.");
        WorkCentre w;
        if (id is null) { w = new WorkCentre { CompanyId = actor.CompanyId }; db.WorkCentres.Add(w); }
        else w = await db.WorkCentres.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Work centre not found.");
        w.Code = code; w.Name = name; w.BranchId = input.BranchId; w.CostRatePerHour = input.CostRatePerHour;
        w.CapacityHoursPerDay = decimal.Round(input.CapacityHoursPerDay, 2); w.IsActive = input.IsActive; w.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        audit.Add(actor.CompanyId, id is null ? "work_centre.created" : "work_centre.updated", nameof(WorkCentre), w.Id, new { w.Code, w.CostRatePerHour, w.IsActive });
        await db.SaveChangesAsync(ct);
        return View(w);
    }

    private static WorkCentreView View(WorkCentre w) => new(w.Id, w.Code, w.Name, w.BranchId, w.CostRatePerHour, w.CapacityHoursPerDay, w.IsActive, w.Notes);

    // ---------------------------------------------------------------- routings

    public async Task<RoutingView> RoutingAsync(Actor actor, Guid bomId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var bom = await db.Boms.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bomId && b.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("BOM not found.");
        return await RoutingViewAsync(bom, ct);
    }

    public async Task<RoutingView> SaveRoutingAsync(Actor actor, Guid bomId, RoutingInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        var bom = await db.Boms.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bomId && b.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("BOM not found.");
        var ops = input.Operations ?? [];
        if (ops.Select(o => o.Sequence).Distinct().Count() != ops.Count) throw new BusinessRuleException("routing.duplicate_sequence", "Each operation needs its own sequence number.");
        var wcIds = ops.Select(o => o.WorkCentreId).Distinct().ToList();
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId && wcIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);
        foreach (var o in ops)
        {
            if (o.Sequence is <= 0 or > 9999) throw new BusinessRuleException("routing.sequence", "Sequence numbers are 1 to 9999.");
            if (!wcs.TryGetValue(o.WorkCentreId, out var wc) || !wc.IsActive) throw new BusinessRuleException("routing.work_centre", $"Operation {o.Sequence}: choose an active work centre.");
            if (string.IsNullOrWhiteSpace(o.Description)) throw new BusinessRuleException("routing.description", $"Operation {o.Sequence}: describe the operation.");
            if (o.SetupMinutes < 0 || o.RunMinutesPerUnit < 0 || decimal.Round(o.SetupMinutes, 2) != o.SetupMinutes || decimal.Round(o.RunMinutesPerUnit, 4) != o.RunMinutesPerUnit)
                throw new BusinessRuleException("routing.minutes", $"Operation {o.Sequence}: times must be zero or more (setup up to 2 decimals, run up to 4).");
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.RoutingOperations.Where(r => r.BomId == bomId).ToListAsync(ct);
        var bySeq = existing.ToDictionary(r => r.Sequence);
        foreach (var r in existing.Where(r => ops.All(o => o.Sequence != r.Sequence))) db.RoutingOperations.Remove(r);
        foreach (var o in ops)
        {
            if (!bySeq.TryGetValue(o.Sequence, out var r)) { r = new RoutingOperation { CompanyId = actor.CompanyId, BomId = bomId, Sequence = o.Sequence }; db.RoutingOperations.Add(r); }
            r.WorkCentreId = o.WorkCentreId; r.Description = o.Description.Trim(); r.SetupMinutes = o.SetupMinutes; r.RunMinutesPerUnit = o.RunMinutesPerUnit;
        }
        audit.Add(actor.CompanyId, "routing.saved", "Bom", bomId, new { bom.Code, Operations = ops.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RoutingViewAsync(bom, ct);
    }

    private async Task<RoutingView> RoutingViewAsync(Bom bom, CancellationToken ct)
    {
        var ops = await (from r in db.RoutingOperations.AsNoTracking()
                         join w in db.WorkCentres.AsNoTracking() on r.WorkCentreId equals w.Id
                         where r.BomId == bom.Id
                         orderby r.Sequence
                         select new RoutingOperationView(r.Id, r.Sequence, w.Id, w.Code, w.Name, r.Description, r.SetupMinutes, r.RunMinutesPerUnit)).ToListAsync(ct);
        var item = await db.Items.AsNoTracking().Where(i => i.Id == bom.FinishedItemId).Select(i => i.Code).FirstAsync(ct);
        return new RoutingView(bom.Id, bom.Code, item, ops, ops.Sum(o => o.RunMinutesPerUnit));
    }

    // ---------------------------------------------------------------- confirmations

    public async Task<List<ConfirmationView>> ConfirmationsAsync(Actor actor, Guid orderId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var o = await OrderAsync(actor, orderId, ct);
        var list = await db.ProductionConfirmations.AsNoTracking().Where(c => c.ProductionOrderId == o.Id)
            .OrderBy(c => c.ConfirmationDate).ThenBy(c => c.CreatedAt).ToListAsync(ct);
        return await ViewsAsync(list, ct);
    }

    public async Task<(ConfirmationView View, bool Replayed)> ConfirmAsync(Actor actor, Guid orderId, ConfirmationInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        if (key is not null && await db.ProductionConfirmations.AsNoTracking().FirstOrDefaultAsync(c => c.CompanyId == actor.CompanyId && c.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync([prior], ct))[0], true);
        var o = await OrderAsync(actor, orderId, ct);
        if (o.Status is not (ProductionOrderStatus.Released or ProductionOrderStatus.InProgress))
            throw new BusinessRuleException("confirmation.order_status", $"Confirmations are recorded on released or in-progress orders (this one is {o.Status}).");
        ManufacturingService.RequireNotHeld(o);
        RoutingOperation? op = null;
        if (input.RoutingOperationId is { } opId)
            op = await db.RoutingOperations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == opId && r.BomId == o.BomId, ct)
                ?? throw new BusinessRuleException("confirmation.operation", "That operation is not on this order's routing.");
        var wcId = op?.WorkCentreId ?? input.WorkCentreId ?? throw new BusinessRuleException("confirmation.work_centre", "Choose the operation or the work centre.");
        if (op is not null && input.WorkCentreId is { } given && given != op.WorkCentreId)
            throw new BusinessRuleException("confirmation.work_centre", "The work centre does not match the operation.");
        var wc = await db.WorkCentres.AsNoTracking().FirstOrDefaultAsync(w => w.Id == wcId && w.CompanyId == actor.CompanyId, ct);
        if (wc is null || !wc.IsActive) throw new BusinessRuleException("confirmation.work_centre", "Work centre not found or inactive.");
        if (input.ConfirmationDate < o.OrderDate) throw new BusinessRuleException("confirmation.date", "The confirmation date is before the order date.");
        if (input.ConfirmationDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("confirmation.date", "Confirmations cannot be dated in the future.");
        decimal[] qty = [input.GoodQuantity, input.ScrapQuantity, input.ReworkQuantity];
        decimal[] mins = [input.SetupMinutes, input.RunMinutes, input.DowntimeMinutes];
        if (qty.Any(q => q < 0 || decimal.Round(q, 3) != q)) throw new BusinessRuleException("confirmation.quantity", "Quantities must be zero or more with at most 3 decimals.");
        if (mins.Any(m => m < 0 || m > 1440 * 7 || decimal.Round(m, 2) != m)) throw new BusinessRuleException("confirmation.minutes", "Minutes must be between 0 and a week, with at most 2 decimals.");
        if (qty.Sum() + mins.Sum() == 0) throw new BusinessRuleException("confirmation.empty", "Enter a quantity or a time.");
        if (input.DowntimeMinutes > 0 && input.DowntimeReason is null) throw new BusinessRuleException("confirmation.downtime_reason", "Choose why the work centre was down.");
        if (input.DowntimeReason is { } dr && !Enum.IsDefined(dr)) throw new BusinessRuleException("confirmation.downtime_reason", "Unknown downtime reason.");
        var c = new ProductionConfirmation
        {
            CompanyId = actor.CompanyId, BranchId = o.BranchId, ProductionOrderId = o.Id, RoutingOperationId = op?.Id, OperationSequence = op?.Sequence, WorkCentreId = wc.Id,
            ConfirmationDate = input.ConfirmationDate, Shift = PurchasingSupport.Clean(input.Shift, 20), Operator = PurchasingSupport.Clean(input.Operator, 100),
            GoodQuantity = input.GoodQuantity, ScrapQuantity = input.ScrapQuantity, ReworkQuantity = input.ReworkQuantity,
            SetupMinutes = input.SetupMinutes, RunMinutes = input.RunMinutes, DowntimeMinutes = input.DowntimeMinutes,
            DowntimeReason = input.DowntimeMinutes > 0 ? input.DowntimeReason : null, Notes = PurchasingSupport.Clean(input.Notes, 500), IdempotencyKey = key,
        };
        db.ProductionConfirmations.Add(c);
        audit.Add(actor.CompanyId, "production.confirmed", nameof(ProductionConfirmation), c.Id, new { o.Number, wc.Code, c.GoodQuantity, c.ScrapQuantity, c.DowntimeMinutes });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var winner = await db.ProductionConfirmations.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([c], ct))[0], false);
    }

    public async Task<ConfirmationView> CancelConfirmationAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.ShopFloorManage);
        var c = await db.ProductionConfirmations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Confirmation not found.");
        if (c.IsCancelled) return (await ViewsAsync([c], ct))[0];
        c.CancelReason = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("confirmation.reason_required", "Give a reason for cancelling.");
        c.IsCancelled = true; c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "production.confirmation_cancelled", nameof(ProductionConfirmation), c.Id, new { c.CancelReason });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    // ---------------------------------------------------------------- variance

    public async Task<ProductionVarianceReport> VarianceAsync(Actor actor, Guid orderId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var o = await OrderAsync(actor, orderId, ct);
        var conf = await db.ProductionConfirmations.AsNoTracking().Where(c => c.ProductionOrderId == o.Id && !c.IsCancelled).ToListAsync(ct);
        var ops = await db.RoutingOperations.AsNoTracking().Where(r => r.BomId == o.BomId).ToListAsync(ct);
        var wcIds = ops.Select(x => x.WorkCentreId).Concat(conf.Select(c => c.WorkCentreId)).Distinct().ToList();
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => wcIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);
        static decimal Money(decimal x) => decimal.Round(x, 2, MidpointRounding.AwayFromZero);

        var rows = new List<OperationVariance>();
        foreach (var op in ops.OrderBy(x => x.Sequence))
        {
            var cs = conf.Where(c => c.RoutingOperationId == op.Id).ToList();
            var wc = wcs[op.WorkCentreId];
            var produced = cs.Sum(c => c.GoodQuantity + c.ScrapQuantity);
            var std = (cs.Count > 0 ? op.SetupMinutes : 0) + op.RunMinutesPerUnit * produced;
            var actual = cs.Sum(c => c.SetupMinutes + c.RunMinutes);
            var actualCost = cs.Sum(c => (c.SetupMinutes + c.RunMinutes) * wcs[c.WorkCentreId].CostRatePerHour / 60m);
            rows.Add(new OperationVariance(op.Sequence, op.Description, wc.Code, cs.Sum(c => c.GoodQuantity), cs.Sum(c => c.ScrapQuantity), cs.Sum(c => c.ReworkQuantity),
                decimal.Round(std, 2), actual, decimal.Round(actual - std, 2), Money(std * wc.CostRatePerHour / 60m), Money(actualCost), cs.Sum(c => c.DowntimeMinutes)));
        }
        foreach (var g in conf.Where(c => c.RoutingOperationId is null || ops.All(x => x.Id != c.RoutingOperationId)).GroupBy(c => c.WorkCentreId))
        {
            var wc = wcs[g.Key];
            var actual = g.Sum(c => c.SetupMinutes + c.RunMinutes);
            rows.Add(new OperationVariance(null, "Not on the routing", wc.Code, g.Sum(c => c.GoodQuantity), g.Sum(c => c.ScrapQuantity), g.Sum(c => c.ReworkQuantity),
                0, actual, actual, 0, Money(actual * wc.CostRatePerHour / 60m), g.Sum(c => c.DowntimeMinutes)));
        }

        var comps = await (from pc in db.ProductionOrderComponents.AsNoTracking()
                           join i in db.Items.AsNoTracking() on pc.ComponentItemId equals i.Id
                           where pc.ProductionOrderId == o.Id
                           orderby pc.LineNo
                           select new MaterialVariance(i.Code, i.Name, pc.PlannedQuantity, pc.IssuedQuantity, pc.IssuedQuantity - pc.PlannedQuantity, pc.ActualCost)).ToListAsync(ct);
        // The last operation (or, without a routing, all confirmations) tells how much good output the floor reported.
        var last = ops.OrderByDescending(x => x.Sequence).FirstOrDefault();
        var final = last is null ? conf : conf.Where(c => c.RoutingOperationId == last.Id).ToList();
        var good = final.Sum(c => c.GoodQuantity);
        var scrap = conf.Sum(c => c.ScrapQuantity);
        return new ProductionVarianceReport(o.Id, o.Number, o.Status.ToString(), o.PlannedQuantity, o.CompletedQuantity, o.ScrapQuantity, good, scrap,
            conf.Sum(c => c.ReworkQuantity), good + scrap == 0 ? null : decimal.Round(scrap * 100m / (good + scrap), 2), rows, comps,
            rows.Sum(r => r.StandardCost), rows.Sum(r => r.ActualCost), o.ActualMaterialCost, VarianceMethod);
    }

    // ---------------------------------------------------------------- shop-floor performance

    public async Task<ShopFloorReport> PerformanceAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        if (to < from) throw new BusinessRuleException("report.range", "The end date is before the start date.");
        if (to.DayNumber - from.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a range of at most a year.");
        if (branchId is { } b) actor.RequireBranch(b);
        var q = db.ProductionConfirmations.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && !c.IsCancelled && c.ConfirmationDate >= from && c.ConfirmationDate <= to);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (branchId is { } br) q = q.Where(c => c.BranchId == br);
        var conf = await q.ToListAsync(ct);
        var opIds = conf.Where(c => c.RoutingOperationId != null).Select(c => c.RoutingOperationId!.Value).Distinct().ToList();
        var runStd = await db.RoutingOperations.AsNoTracking().Where(r => opIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.RunMinutesPerUnit, ct);
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId && (w.IsActive || conf.Select(c => c.WorkCentreId).Contains(w.Id)))
            .OrderBy(w => w.Code).ToListAsync(ct);
        if (branchId is { } bf) wcs = wcs.Where(w => w.BranchId is null || w.BranchId == bf || conf.Any(c => c.WorkCentreId == w.Id)).ToList();
        var days = to.DayNumber - from.DayNumber + 1;
        static decimal? Pct(decimal num, decimal den) => den <= 0 ? null : decimal.Round(num * 100m / den, 1);
        static List<DowntimeByReason> Down(IEnumerable<ProductionConfirmation> cs) => cs.Where(c => c.DowntimeMinutes > 0 && c.DowntimeReason != null)
            .GroupBy(c => c.DowntimeReason!.Value).Select(g => new DowntimeByReason(g.Key, g.Sum(c => c.DowntimeMinutes), g.Count()))
            .OrderByDescending(d => d.Minutes).ToList();

        var perf = wcs.Select(w =>
        {
            var cs = conf.Where(c => c.WorkCentreId == w.Id).ToList();
            decimal setup = cs.Sum(c => c.SetupMinutes), run = cs.Sum(c => c.RunMinutes), down = cs.Sum(c => c.DowntimeMinutes);
            decimal good = cs.Sum(c => c.GoodQuantity), scrap = cs.Sum(c => c.ScrapQuantity);
            var timed = cs.Where(c => c.RoutingOperationId is { } id && runStd.ContainsKey(id) && c.RunMinutes > 0).ToList();
            var stdRun = timed.Sum(c => runStd[c.RoutingOperationId!.Value] * (c.GoodQuantity + c.ScrapQuantity));
            var availability = Pct(setup + run, setup + run + down);
            var performance = Pct(stdRun, timed.Sum(c => c.RunMinutes));
            var quality = Pct(good, good + scrap);
            decimal? oee = availability is { } a && performance is { } p && quality is { } ql ? decimal.Round(a * Math.Min(p, 100m) * ql / 10000m, 1) : null;
            var capacity = w.CapacityHoursPerDay * 60m * days;
            return new WorkCentrePerformance(w.Id, w.Code, w.Name, capacity, setup, run, down, good, scrap, cs.Sum(c => c.ReworkQuantity), cs.Count,
                Pct(setup + run, capacity), availability, performance, quality, oee, Down(cs));
        }).ToList();
        var recent = await ViewsAsync(conf.OrderByDescending(c => c.ConfirmationDate).ThenByDescending(c => c.CreatedAt).Take(20).ToList(), ct);
        return new ShopFloorReport(from, to, DataSource, PerformanceMethod, perf, Down(conf), recent);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<ProductionOrder> OrderAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var o = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Production order not found.");
        return o;
    }

    private async Task<List<ConfirmationView>> ViewsAsync(IReadOnlyList<ProductionConfirmation> list, CancellationToken ct)
    {
        var wcIds = list.Select(c => c.WorkCentreId).Distinct().ToList();
        var wcs = await db.WorkCentres.AsNoTracking().Where(w => wcIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var oIds = list.Select(c => c.ProductionOrderId).Distinct().ToList();
        var orders = await db.ProductionOrders.AsNoTracking().Where(o => oIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number, ct);
        return list.Select(c => new ConfirmationView(c.Id, c.ProductionOrderId, orders.GetValueOrDefault(c.ProductionOrderId), c.RoutingOperationId, c.OperationSequence,
            c.WorkCentreId, wcs.GetValueOrDefault(c.WorkCentreId, ""), c.ConfirmationDate, c.Shift, c.Operator, c.GoodQuantity, c.ScrapQuantity, c.ReworkQuantity,
            c.SetupMinutes, c.RunMinutes, c.DowntimeMinutes, c.DowntimeReason, c.Notes, c.IsCancelled, c.CancelReason, c.CreatedBy, c.CreatedAt)).ToList();
    }
}
