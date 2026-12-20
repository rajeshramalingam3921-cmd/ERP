using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Ehs;

public record EnvParameterInput(Guid BranchId, [Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, EnvironmentalCategory Category,
    [Required, MaxLength(20)] string Unit, decimal? LowerLimit, decimal? UpperLimit, bool IsActive, [MaxLength(1000)] string? Notes);
public record EnvParameterView(Guid Id, Guid BranchId, string Code, string Name, EnvironmentalCategory Category, string Unit, decimal? LowerLimit,
    decimal? UpperLimit, bool IsActive, string? Notes, decimal? LastValue, DateOnly? LastReadingDate, bool? LastExceeded);
public record EnvReadingInput(Guid ParameterId, DateOnly ReadingDate, decimal Value, [MaxLength(200)] string? Location, [MaxLength(100)] string? Reference,
    [MaxLength(1000)] string? Notes);
public record EnvReadingCancelInput([Required, MaxLength(500)] string Reason);
/// <summary><c>Source</c> is always "Manual entry": readings are typed in from lab reports or meters read by hand, never from sensors.</summary>
public record EnvReadingView(Guid Id, Guid BranchId, Guid ParameterId, string ParameterCode, string ParameterName, string Unit, DateOnly ReadingDate,
    decimal Value, decimal? LowerLimit, decimal? UpperLimit, bool Exceeded, string? Location, string? Reference, string? Notes, Guid? ActionId,
    bool Cancelled, string? CancelReason, string Source, DateTimeOffset CreatedAt);

/// <summary>
/// Environmental monitoring by manual entry: parameters with optional lower and upper limits, and readings checked against the limits in force
/// when entered. A reading outside its limits is an exceedance, which can raise an EHS action. Readings are never edited, only cancelled.
/// </summary>
public class EhsEnvironmentService(RajexDbContext db, EhsSupport support, AuditWriter audit)
{
    public const string ManualSource = "Manual entry";

    public async Task<IReadOnlyList<EnvParameterView>> ParametersAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.EhsParameters.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        var rows = await q.OrderBy(p => p.Code).ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var last = (await db.EhsReadings.AsNoTracking().Where(r => ids.Contains(r.ParameterId) && !r.Cancelled)
                .Select(r => new { r.ParameterId, r.ReadingDate, r.CreatedAt, r.Value, r.Exceeded }).ToListAsync(ct))
            .GroupBy(r => r.ParameterId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ReadingDate).ThenByDescending(r => r.CreatedAt).First());
        return rows.Select(p => new EnvParameterView(p.Id, p.BranchId, p.Code, p.Name, p.Category, p.Unit, p.LowerLimit, p.UpperLimit, p.IsActive, p.Notes,
            last.GetValueOrDefault(p.Id)?.Value, last.GetValueOrDefault(p.Id)?.ReadingDate, last.GetValueOrDefault(p.Id)?.Exceeded)).ToList();
    }

    public async Task<EnvParameterView> SaveParameterAsync(Actor actor, Guid? id, EnvParameterInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (!Enum.IsDefined(input.Category)) throw new BusinessRuleException("validation", "Unknown category.");
        if (input.LowerLimit is { } lo && input.UpperLimit is { } hi && lo > hi) throw new BusinessRuleException("parameter.limits", "The lower limit is above the upper limit.");
        await support.BranchAsync(actor, input.BranchId, ct);
        EhsParameter p;
        if (id is { } existing)
        {
            p = await db.EhsParameters.FirstOrDefaultAsync(x => x.Id == existing && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Parameter not found.");
            actor.RequireBranch(p.BranchId);
            if (p.BranchId != input.BranchId && await db.EhsReadings.AnyAsync(r => r.ParameterId == p.Id, ct))
                throw new BusinessRuleException("parameter.branch_fixed", "This parameter has readings; its branch cannot change.");
        }
        else
        {
            p = new EhsParameter { CompanyId = actor.CompanyId };
            db.EhsParameters.Add(p);
        }
        var before = new { p.LowerLimit, p.UpperLimit };
        p.BranchId = input.BranchId;
        p.Code = PurchasingSupport.Clean(input.Code, 20)?.ToUpperInvariant() ?? throw new BusinessRuleException("parameter.code", "Code is required.");
        p.Name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("parameter.name", "Name is required.");
        p.Unit = PurchasingSupport.Clean(input.Unit, 20) ?? throw new BusinessRuleException("parameter.unit", "Unit is required.");
        p.Category = input.Category; p.LowerLimit = input.LowerLimit; p.UpperLimit = input.UpperLimit; p.IsActive = input.IsActive;
        p.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        audit.Add(actor.CompanyId, id is null ? "ehs_parameter.created" : "ehs_parameter.updated", nameof(EhsParameter), p.Id,
            new { p.Code, before, after = new { p.LowerLimit, p.UpperLimit } });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new BusinessRuleException("parameter.code_taken", $"Parameter code {p.Code} is already used.");
        }
        return (await ParametersAsync(actor, ct)).First(x => x.Id == p.Id);
    }

    public async Task<IReadOnlyList<EnvReadingView>> ReadingsAsync(Actor actor, Guid? parameterId, DateOnly? from, DateOnly? to, bool exceededOnly,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.EhsReadings.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (parameterId is { } pid) q = q.Where(r => r.ParameterId == pid);
        if (from is { } f) q = q.Where(r => r.ReadingDate >= f);
        if (to is { } t) q = q.Where(r => r.ReadingDate <= t);
        if (exceededOnly) q = q.Where(r => r.Exceeded && !r.Cancelled);
        var ids = await q.OrderByDescending(r => r.ReadingDate).ThenByDescending(r => r.CreatedAt).Take(500).Select(r => r.Id).ToListAsync(ct);
        return await ViewsAsync(ids, ct);
    }

    public async Task<(EnvReadingView View, bool Replayed)> RecordAsync(Actor actor, EnvReadingInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        if (key is not null && await db.EhsReadings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync([prior.Id], ct))[0], true);
        var p = await db.EhsParameters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.ParameterId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("reading.parameter", "Parameter not found.");
        actor.RequireBranch(p.BranchId);
        if (!p.IsActive) throw new BusinessRuleException("reading.parameter", "That parameter is inactive.");
        if (input.ReadingDate > EhsSupport.Today) throw new BusinessRuleException("reading.date", "The reading date is in the future.");
        if (input.Value != decimal.Round(input.Value, 4) || Math.Abs(input.Value) >= 100_000_000_000_000m)
            throw new BusinessRuleException("reading.value", "The value has too many digits.");
        var r = new EhsReading
        {
            CompanyId = actor.CompanyId, BranchId = p.BranchId, ParameterId = p.Id, ReadingDate = input.ReadingDate, Value = input.Value,
            LowerLimit = p.LowerLimit, UpperLimit = p.UpperLimit, Exceeded = IsExceeded(input.Value, p.LowerLimit, p.UpperLimit),
            Location = PurchasingSupport.Clean(input.Location, 200), Reference = PurchasingSupport.Clean(input.Reference, 100),
            Notes = PurchasingSupport.Clean(input.Notes, 1000), IdempotencyKey = key,
        };
        db.EhsReadings.Add(r);
        audit.Add(actor.CompanyId, "ehs_reading.recorded", nameof(EhsReading), r.Id, new { p.Code, r.ReadingDate, r.Value, r.Exceeded });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var won = await db.EhsReadings.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([won.Id], ct))[0], true);
        }
        return ((await ViewsAsync([r.Id], ct))[0], false);
    }

    public async Task<EnvReadingView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("reading.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (!r.Cancelled)
        {
            if (r.ActionId is { } aid && await db.EhsActions.AnyAsync(a => a.Id == aid && a.Status == EhsActionStatus.Open, ct))
                throw new BusinessRuleException("reading.open_action", "An open action was raised for this reading; finish or cancel it first.");
            r.Cancelled = true; r.CancelReason = why;
            audit.Add(actor.CompanyId, "ehs_reading.cancelled", nameof(EhsReading), r.Id, new { reason = why });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await ViewsAsync([id], ct))[0];
    }

    /// <summary>Raises a corrective action for an exceedance. One action per reading.</summary>
    public async Task<EnvReadingView> RaiseActionAsync(Actor actor, Guid id, EhsActionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Cancelled) throw new BusinessRuleException("reading.cancelled", "This reading is cancelled.");
        if (!r.Exceeded) throw new BusinessRuleException("reading.within_limits", "This reading is within its limits.");
        if (r.ActionId is not null) throw new BusinessRuleException("reading.action_exists", "An action was already raised for this reading.");
        var a = EhsSupport.NewAction(r.CompanyId, r.BranchId, EhsActionSource.Environmental, r.Id, input);
        db.EhsActions.Add(a);
        r.ActionId = a.Id;
        audit.Add(actor.CompanyId, "ehs_action.raised", nameof(EhsAction), a.Id, new { reading = r.Id, a.DueDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([id], ct))[0];
    }

    public static bool IsExceeded(decimal value, decimal? lower, decimal? upper) => (lower is { } lo && value < lo) || (upper is { } hi && value > hi);

    private async Task<EhsReading> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("ehs_readings", id, ct);
        var r = await db.EhsReadings.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Reading not found.");
        return r;
    }

    private async Task<List<EnvReadingView>> ViewsAsync(List<Guid> ids, CancellationToken ct)
    {
        var rows = await db.EhsReadings.AsNoTracking().Where(r => ids.Contains(r.Id))
            .Join(db.EhsParameters, r => r.ParameterId, p => p.Id, (r, p) => new { r, p.Code, p.Name, p.Unit }).ToListAsync(ct);
        var byId = rows.ToDictionary(x => x.r.Id);
        return ids.Where(byId.ContainsKey).Select(id => byId[id]).Select(x => new EnvReadingView(x.r.Id, x.r.BranchId, x.r.ParameterId, x.Code, x.Name, x.Unit,
            x.r.ReadingDate, x.r.Value, x.r.LowerLimit, x.r.UpperLimit, x.r.Exceeded, x.r.Location, x.r.Reference, x.r.Notes, x.r.ActionId, x.r.Cancelled,
            x.r.CancelReason, ManualSource, x.r.CreatedAt)).ToList();
    }
}
