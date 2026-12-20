using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Ehs;

public record EhsCount(string Key, int Count);
/// <summary>
/// Frequency rates need the hours worked in the period, which the caller supplies (from its own time records); without it they are null rather
/// than estimated. LTIFR = lost-time injuries × 1,000,000 ÷ hours worked; severity rate = lost days × 1,000,000 ÷ hours worked.
/// </summary>
public record EhsSummary(DateOnly From, DateOnly To, Guid? BranchId, int Incidents, IReadOnlyList<EhsCount> ByKind, IReadOnlyList<EhsCount> BySeverity,
    int Injuries, int LostTimeInjuries, int LostDays, int NearMisses, int Reportable, int OpenIncidents, decimal? HoursWorked, decimal? Ltifr,
    decimal? SeverityRate, int OpenActions, int OverdueActions, int PermitsIssued, int PermitsActive, int PermitsExpiredNotClosed,
    int InspectionsCompleted, decimal? AverageInspectionScore, int Readings, int Exceedances, int ExceedancesWithoutAction);

public class EhsReportService(RajexDbContext db)
{
    public async Task<EhsSummary> SummaryAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, decimal? hoursWorked, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        if (to < from) throw new BusinessRuleException("validation", "The end date is before the start date.");
        if (to.DayNumber - from.DayNumber > 3660) throw new BusinessRuleException("validation", "The period is limited to ten years.");
        if (hoursWorked is <= 0) throw new BusinessRuleException("validation", "Hours worked must be more than zero.");
        if (branchId is { } b) actor.RequireBranch(b);
        var scope = actor.BranchScope;
        bool Visible(Guid branch) => (branchId is null || branch == branchId) && (scope is null || scope.Contains(branch));

        var incidents = (await db.EhsIncidents.AsNoTracking()
                .Where(i => i.CompanyId == actor.CompanyId && i.Status != IncidentStatus.Cancelled && i.ReportedDate >= from && i.ReportedDate <= to)
                .Select(i => new { i.BranchId, i.Kind, i.Severity, i.Status, i.LostTime, i.LostDays, i.Reportable }).ToListAsync(ct))
            .Where(i => Visible(i.BranchId)).ToList();
        var today = EhsSupport.Today;
        var actions = (await db.EhsActions.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.Status == EhsActionStatus.Open)
                .Select(a => new { a.BranchId, a.DueDate }).ToListAsync(ct))
            .Where(a => Visible(a.BranchId)).ToList();
        var fromTs = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var toTs = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var now = DateTimeOffset.UtcNow;
        var permits = (await db.EhsPermits.AsNoTracking()
                .Where(p => p.CompanyId == actor.CompanyId && (p.Status == PermitStatus.Approved || p.Status == PermitStatus.Closed)
                    && p.ApprovedAt >= fromTs && p.ApprovedAt < toTs)
                .Select(p => new { p.BranchId }).ToListAsync(ct)).Count(p => Visible(p.BranchId));
        var approvedNow = (await db.EhsPermits.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId && p.Status == PermitStatus.Approved)
                .Select(p => new { p.BranchId, p.ValidFrom, p.ValidTo }).ToListAsync(ct))
            .Where(p => Visible(p.BranchId)).ToList();
        var inspections = (await db.EhsInspections.AsNoTracking().Include(i => i.Items)
                .Where(i => i.CompanyId == actor.CompanyId && i.Status == SafetyInspectionStatus.Completed && i.InspectionDate >= from && i.InspectionDate <= to)
                .ToListAsync(ct))
            .Where(i => Visible(i.BranchId))
            .Select(i => EhsInspectionService.Score(i.Items.Count(x => x.Result == ChecklistResult.Pass), i.Items.Count(x => x.Result == ChecklistResult.Fail)))
            .ToList();
        var readings = (await db.EhsReadings.AsNoTracking()
                .Where(r => r.CompanyId == actor.CompanyId && !r.Cancelled && r.ReadingDate >= from && r.ReadingDate <= to)
                .Select(r => new { r.BranchId, r.Exceeded, r.ActionId }).ToListAsync(ct))
            .Where(r => Visible(r.BranchId)).ToList();

        var injuries = incidents.Where(i => i.Kind == IncidentKind.Injury).ToList();
        var lti = injuries.Count(i => i.LostTime);
        var lostDays = injuries.Sum(i => i.LostDays);
        decimal? Rate(decimal n) => hoursWorked is { } h ? Math.Round(n * 1_000_000m / h, 2) : null;
        var scored = inspections.Where(s => s is not null).Select(s => s!.Value).ToList();
        return new EhsSummary(from, to, branchId, incidents.Count,
            incidents.GroupBy(i => i.Kind).OrderBy(g => g.Key).Select(g => new EhsCount(g.Key.ToString(), g.Count())).ToList(),
            incidents.GroupBy(i => i.Severity).OrderBy(g => g.Key).Select(g => new EhsCount(g.Key.ToString(), g.Count())).ToList(),
            injuries.Count, lti, lostDays, incidents.Count(i => i.Kind == IncidentKind.NearMiss), incidents.Count(i => i.Reportable),
            incidents.Count(i => i.Status is IncidentStatus.Reported or IncidentStatus.UnderInvestigation),
            hoursWorked, Rate(lti), Rate(lostDays),
            actions.Count, actions.Count(a => a.DueDate is { } d && d < today),
            permits, approvedNow.Count(p => p.ValidFrom <= now && p.ValidTo > now), approvedNow.Count(p => p.ValidTo <= now),
            inspections.Count, scored.Count == 0 ? null : Math.Round(scored.Average(), 1),
            readings.Count, readings.Count(r => r.Exceeded), readings.Count(r => r.Exceeded && r.ActionId is null));
    }
}
