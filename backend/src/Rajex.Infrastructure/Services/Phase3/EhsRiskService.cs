using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Ehs;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Ehs;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Phase3;

public record RiskLineInput([Required, MaxLength(300)] string Hazard, [MaxLength(500)] string? Consequence, [MaxLength(1000)] string? ExistingControls,
    int Likelihood, int Severity, [MaxLength(1000)] string? AdditionalControls, int? ResidualLikelihood, int? ResidualSeverity, [MaxLength(100)] string? Owner,
    DateOnly? TargetDate);
public record RiskAssessmentInput(Guid BranchId, [Required, MaxLength(200)] string Activity, [MaxLength(200)] string? Area, [MaxLength(200)] string? Team,
    DateOnly AssessedOn, DateOnly? ReviewDue, [Required] IReadOnlyList<RiskLineInput> Lines);
public record RiskLineView(Guid Id, int LineNo, string Hazard, string? Consequence, string? ExistingControls, int Likelihood, int Severity, int Rating, string Band,
    string? AdditionalControls, int? ResidualLikelihood, int? ResidualSeverity, int? ResidualRating, string? ResidualBand, string? Owner, DateOnly? TargetDate);
public record RiskAssessmentView(Guid Id, string? Number, Guid BranchId, string Activity, string? Area, string? Team, DateOnly AssessedOn, DateOnly? ReviewDue,
    bool ReviewOverdue, RiskAssessmentStatus Status, int HighestRating, string HighestBand, int HighRiskLines, Guid? SubmittedBy, DateTimeOffset? SubmittedAt,
    Guid? ApprovedBy, DateTimeOffset? ApprovedAt, string? ReturnReason, string? CancelReason, Guid? RevisionOfId, Guid? CreatedBy, DateTimeOffset CreatedAt,
    IReadOnlyList<RiskLineView> Lines);

public record SafetyCourseRow(Guid CourseId, string Code, string Name, int? ValidityMonths, int Valid, int Expiring, int Expired, int NotTrained, decimal? CompliancePercent);
/// <summary>One person who is not fully compliant for one safety course. Name and code only; no personal details.</summary>
public record SafetyGapRow(Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid CourseId, string CourseCode, string State, DateOnly? ExpiresOn);
public record SafetyTrainingView(DateOnly AsOf, int Employees, IReadOnlyList<SafetyCourseRow> Courses, IReadOnlyList<SafetyGapRow> Gaps, string Explanation);

/// <summary>
/// EHS risk assessment (HIRA) and safety-training compliance (16). Ratings are likelihood × severity on 1–5 scales: 1–4 low, 5–9 medium,
/// 10–14 high, 15–25 very high. A line rated 15 or more needs additional controls and a lower residual rating before the assessment can be
/// submitted. Approval needs <c>ehs.approve</c> by someone other than the submitter. Reading needs <c>ehs.view</c>; editing <c>ehs.manage</c>.
/// </summary>
public class EhsRiskService(RajexDbContext db, EhsSupport support, AuditWriter audit)
{
    public const string DocType = "EHS_HIRA";
    public const int HighRisk = 15;
    public const int ExpiringDays = 30;

    public static string Band(int rating) => rating switch { >= 15 => "VeryHigh", >= 10 => "High", >= 5 => "Medium", _ => "Low" };

    public async Task<List<RiskAssessmentView>> ListAsync(Actor actor, RiskAssessmentStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var q = db.RiskAssessments.AsNoTracking().Include(r => r.Lines).Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (status is { } s) q = q.Where(r => r.Status == s);
        return (await q.OrderByDescending(r => r.AssessedOn).ThenByDescending(r => r.CreatedAt).Take(300).ToListAsync(ct)).Select(View).ToList();
    }

    public async Task<RiskAssessmentView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var r = await db.RiskAssessments.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Risk assessment not found.");
        return View(r);
    }

    public async Task<RiskAssessmentView> CreateAsync(Actor actor, RiskAssessmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await support.BranchAsync(actor, input.BranchId, ct);
        var r = new RiskAssessment { CompanyId = actor.CompanyId, BranchId = input.BranchId, Status = RiskAssessmentStatus.Draft };
        Apply(r, input);
        db.RiskAssessments.Add(r);
        audit.Add(actor.CompanyId, "hira.created", nameof(RiskAssessment), r.Id, new { r.Activity, lines = r.Lines.Count });
        await db.SaveChangesAsync(ct);
        return View(r);
    }

    public async Task<RiskAssessmentView> UpdateAsync(Actor actor, Guid id, RiskAssessmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RiskAssessmentStatus.Draft) throw new BusinessRuleException("hira.state", "Only a draft risk assessment can be edited.");
        if (input.BranchId != r.BranchId) throw new BusinessRuleException("hira.branch_fixed", "The branch of a risk assessment cannot change.");
        db.RiskAssessmentLines.RemoveRange(r.Lines);
        r.Lines = [];
        Apply(r, input);
        db.RiskAssessmentLines.AddRange(r.Lines);
        audit.Add(actor.CompanyId, "hira.updated", nameof(RiskAssessment), r.Id, new { r.Activity, lines = r.Lines.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    public async Task<RiskAssessmentView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RiskAssessmentStatus.Submitted)
        {
            if (r.Status != RiskAssessmentStatus.Draft) throw new BusinessRuleException("hira.state", $"This risk assessment is {r.Status.ToString().ToLowerInvariant()}.");
            foreach (var l in r.Lines.Where(l => l.Rating >= HighRisk))
            {
                if (l.AdditionalControls is null || l.ResidualRating is null)
                    throw new BusinessRuleException("hira.controls_required",
                        $"Line {l.LineNo} ({l.Hazard}) is rated {l.Rating}: add the additional controls and the residual rating after them.");
                if (l.ResidualRating >= l.Rating)
                    throw new BusinessRuleException("hira.residual_not_lower", $"Line {l.LineNo} ({l.Hazard}): the controls must bring the rating below {l.Rating}.");
            }
            r.Number ??= await support.NumberAsync(actor.CompanyId, r.BranchId, DateOnly.FromDateTime(DateTime.UtcNow), DocType, "HIRA", ct);
            r.Status = RiskAssessmentStatus.Submitted; r.SubmittedBy = actor.UserId; r.SubmittedAt = DateTimeOffset.UtcNow; r.ReturnReason = null;
            audit.Add(actor.CompanyId, "hira.submitted", nameof(RiskAssessment), r.Id, new { r.Number });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return View(r);
    }

    /// <summary>Approves the assessment. If it revises an earlier approved one, that one becomes Superseded.</summary>
    public async Task<RiskAssessmentView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RiskAssessmentStatus.Approved)
        {
            if (r.Status != RiskAssessmentStatus.Submitted) throw new BusinessRuleException("hira.state", "Only a submitted risk assessment can be approved.");
            if (r.SubmittedBy == actor.UserId)
                throw new BusinessRuleException("hira.self_approval", "A risk assessment must be approved by someone other than the person who submitted it.");
            if (r.RevisionOfId is { } prevId)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM risk_assessments WHERE id = {prevId} FOR UPDATE", ct);
                var prev = await db.RiskAssessments.FirstOrDefaultAsync(x => x.Id == prevId && x.CompanyId == r.CompanyId, ct);
                if (prev is { Status: RiskAssessmentStatus.Approved }) prev.Status = RiskAssessmentStatus.Superseded;
            }
            r.Status = RiskAssessmentStatus.Approved; r.ApprovedBy = actor.UserId; r.ApprovedAt = DateTimeOffset.UtcNow;
            audit.Add(actor.CompanyId, "hira.approved", nameof(RiskAssessment), r.Id, new { r.Number, r.RevisionOfId });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return View(r);
    }

    public async Task<RiskAssessmentView> ReturnAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsApprove);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("validation", "Say what must change.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RiskAssessmentStatus.Submitted) throw new BusinessRuleException("hira.state", "Only a submitted risk assessment can be returned.");
        r.Status = RiskAssessmentStatus.Draft; r.ReturnReason = why;
        audit.Add(actor.CompanyId, "hira.returned", nameof(RiskAssessment), r.Id, new { r.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(r);
    }

    public async Task<RiskAssessmentView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("validation", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RiskAssessmentStatus.Cancelled)
        {
            if (r.Status is not (RiskAssessmentStatus.Draft or RiskAssessmentStatus.Submitted))
                throw new BusinessRuleException("hira.state", "An approved risk assessment is replaced by revising it, not cancelled.");
            r.Status = RiskAssessmentStatus.Cancelled; r.CancelReason = why;
            audit.Add(actor.CompanyId, "hira.cancelled", nameof(RiskAssessment), r.Id, new { r.Number, reason = why });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return View(r);
    }

    /// <summary>Starts a draft revision of an approved assessment, copying its lines. Only one open revision at a time.</summary>
    public async Task<RiskAssessmentView> ReviseAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RiskAssessmentStatus.Approved) throw new BusinessRuleException("hira.state", "Only the approved (current) assessment can be revised.");
        if (await db.RiskAssessments.AnyAsync(x => x.RevisionOfId == r.Id && (x.Status == RiskAssessmentStatus.Draft || x.Status == RiskAssessmentStatus.Submitted), ct))
            throw new BusinessRuleException("hira.open_revision", "A revision of this assessment is already in progress.");
        var today = EhsSupport.Today;
        var copy = new RiskAssessment
        {
            CompanyId = r.CompanyId, BranchId = r.BranchId, Activity = r.Activity, Area = r.Area, Team = r.Team, AssessedOn = today,
            ReviewDue = r.ReviewDue is { } due && due > today ? due : null, Status = RiskAssessmentStatus.Draft, RevisionOfId = r.Id,
            Lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new RiskAssessmentLine
            {
                LineNo = l.LineNo, Hazard = l.Hazard, Consequence = l.Consequence, ExistingControls = l.ExistingControls, Likelihood = l.Likelihood, Severity = l.Severity,
                AdditionalControls = l.AdditionalControls, ResidualLikelihood = l.ResidualLikelihood, ResidualSeverity = l.ResidualSeverity, Owner = l.Owner, TargetDate = l.TargetDate,
            }).ToList(),
        };
        db.RiskAssessments.Add(copy);
        audit.Add(actor.CompanyId, "hira.revision_started", nameof(RiskAssessment), copy.Id, new { revisionOf = r.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return View(copy);
    }

    private static void Apply(RiskAssessment r, RiskAssessmentInput input)
    {
        if (input.Lines is null || input.Lines.Count == 0) throw new BusinessRuleException("hira.lines", "List at least one hazard.");
        if (input.Lines.Count > 100) throw new BusinessRuleException("hira.lines", "At most 100 hazards per assessment; split the activity.");
        if (input.ReviewDue is { } due && due <= input.AssessedOn) throw new BusinessRuleException("hira.review_due", "The review date must be after the assessment date.");
        r.Activity = PurchasingSupport.Clean(input.Activity, 200) ?? throw new BusinessRuleException("validation", "Name the activity or task assessed.");
        r.Area = PurchasingSupport.Clean(input.Area, 200);
        r.Team = PurchasingSupport.Clean(input.Team, 200);
        r.AssessedOn = input.AssessedOn; r.ReviewDue = input.ReviewDue;
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!InScale(l.Likelihood) || !InScale(l.Severity)) throw new BusinessRuleException("hira.scale", $"Line {n}: likelihood and severity are 1 to 5.");
            if ((l.ResidualLikelihood is null) != (l.ResidualSeverity is null))
                throw new BusinessRuleException("hira.scale", $"Line {n}: give both the residual likelihood and severity, or neither.");
            if (l.ResidualLikelihood is { } rl && (!InScale(rl) || !InScale(l.ResidualSeverity!.Value)))
                throw new BusinessRuleException("hira.scale", $"Line {n}: residual likelihood and severity are 1 to 5.");
            r.Lines.Add(new RiskAssessmentLine
            {
                AssessmentId = r.Id, LineNo = n,
                Hazard = PurchasingSupport.Clean(l.Hazard, 300) ?? throw new BusinessRuleException("validation", $"Line {n}: describe the hazard."),
                Consequence = PurchasingSupport.Clean(l.Consequence, 500), ExistingControls = PurchasingSupport.Clean(l.ExistingControls, 1000),
                Likelihood = l.Likelihood, Severity = l.Severity, AdditionalControls = PurchasingSupport.Clean(l.AdditionalControls, 1000),
                ResidualLikelihood = l.ResidualLikelihood, ResidualSeverity = l.ResidualSeverity, Owner = PurchasingSupport.Clean(l.Owner, 100), TargetDate = l.TargetDate,
            });
        }
    }

    private static bool InScale(int v) => v is >= 1 and <= 5;

    private async Task<RiskAssessment> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM risk_assessments WHERE id = {id} FOR UPDATE", ct);
        var r = await db.RiskAssessments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("Risk assessment not found.");
        return r;
    }

    private static RiskAssessmentView View(RiskAssessment r)
    {
        var lines = r.Lines.OrderBy(l => l.LineNo).Select(l => new RiskLineView(l.Id, l.LineNo, l.Hazard, l.Consequence, l.ExistingControls, l.Likelihood, l.Severity,
            l.Rating, Band(l.Rating), l.AdditionalControls, l.ResidualLikelihood, l.ResidualSeverity, l.ResidualRating,
            l.ResidualRating is { } rr ? Band(rr) : null, l.Owner, l.TargetDate)).ToList();
        var highest = lines.Count == 0 ? 0 : lines.Max(l => l.Rating);
        return new RiskAssessmentView(r.Id, r.Number, r.BranchId, r.Activity, r.Area, r.Team, r.AssessedOn, r.ReviewDue,
            r.Status == RiskAssessmentStatus.Approved && r.ReviewDue is { } d && d < EhsSupport.Today, r.Status, highest, Band(highest),
            lines.Count(l => l.Rating >= HighRisk), r.SubmittedBy, r.SubmittedAt, r.ApprovedBy, r.ApprovedAt, r.ReturnReason, r.CancelReason, r.RevisionOfId,
            r.CreatedBy, r.CreatedAt, lines);
    }

    /// <summary>
    /// Safety-training compliance: for every active employee (in the actor's branches) and every active safety course, whether their latest
    /// passed, un-voided training is valid, expiring within 30 days, expired, or missing.
    /// </summary>
    public async Task<SafetyTrainingView> TrainingAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.EhsView);
        var today = EhsSupport.Today;
        var courses = await db.TrainingCourses.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.IsActive && c.IsSafety).OrderBy(c => c.Code).ToListAsync(ct);
        var eq = db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.Status == EmployeeStatus.Active);
        if (actor.BranchScope is { } scope) eq = eq.Where(e => scope.Contains(e.BranchId));
        var emps = await eq.OrderBy(e => e.Name).Select(e => new { e.Id, e.Code, e.Name }).ToListAsync(ct);
        var courseIds = courses.Select(c => c.Id).ToList();
        var empIds = emps.Select(e => e.Id).ToList();
        var records = await db.TrainingRecords.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && !r.IsVoided && r.Passed && courseIds.Contains(r.CourseId) && empIds.Contains(r.EmployeeId))
            .Select(r => new { r.EmployeeId, r.CourseId, r.CompletedOn, r.ExpiresOn }).ToListAsync(ct);
        var latest = records.GroupBy(r => (r.EmployeeId, r.CourseId)).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CompletedOn).First());
        var rows = new List<SafetyCourseRow>();
        var gaps = new List<SafetyGapRow>();
        foreach (var c in courses)
        {
            int valid = 0, expiring = 0, expired = 0, missing = 0;
            foreach (var e in emps)
            {
                string state;
                DateOnly? exp = null;
                if (!latest.TryGetValue((e.Id, c.Id), out var rec)) { state = "NotTrained"; missing++; }
                else
                {
                    exp = rec.ExpiresOn;
                    if (exp is { } x && x < today) { state = "Expired"; expired++; }
                    else if (exp is { } y && y <= today.AddDays(ExpiringDays)) { state = "Expiring"; expiring++; }
                    else { state = "Valid"; valid++; }
                }
                if (state != "Valid") gaps.Add(new SafetyGapRow(e.Id, e.Code, e.Name, c.Id, c.Code, state, exp));
            }
            rows.Add(new SafetyCourseRow(c.Id, c.Code, c.Name, c.ValidityMonths, valid, expiring, expired, missing,
                emps.Count == 0 ? null : Math.Round(100m * (valid + expiring) / emps.Count, 1)));
        }
        var order = new Dictionary<string, int> { ["Expired"] = 0, ["NotTrained"] = 1, ["Expiring"] = 2 };
        return new SafetyTrainingView(today, emps.Count, rows,
            gaps.OrderBy(g => order[g.State]).ThenBy(g => g.ExpiresOn).ThenBy(g => g.EmployeeName).Take(1000).ToList(),
            "Counts every active employee against every active course marked as a safety course in Training. Compliant = valid or expiring within 30 days. " +
            "Mark a course as a safety course on the Training page.");
    }
}
