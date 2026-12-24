using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Hr;

// =========================================================================
// Recruitment DTOs (Module 10.2)
// =========================================================================

public record JobRequisitionInput(
    Guid BranchId,
    [MaxLength(40)] string? Code,
    [MaxLength(160)] string Title,
    Guid? DepartmentId,
    Guid? DesignationId,
    int Openings = 1,
    EmploymentType EmploymentType = EmploymentType.Permanent,
    decimal? BudgetCtcMin = null,
    decimal? BudgetCtcMax = null,
    DateOnly? TargetJoinDate = null,
    [MaxLength(1000)] string? Justification = null,
    [MaxLength(4000)] string? JobDescription = null);

public record RequisitionDecisionInput([MaxLength(500)] string? Reason);

public record JobRequisitionView(
    Guid Id,
    Guid BranchId,
    string BranchName,
    string Code,
    string Title,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? DesignationId,
    string? DesignationName,
    int Openings,
    EmploymentType EmploymentType,
    decimal? BudgetCtcMin,
    decimal? BudgetCtcMax,
    DateOnly? TargetJoinDate,
    string? Justification,
    string? JobDescription,
    JobRequisitionStatus Status,
    Guid? CreatedBy,
    DateTimeOffset CreatedAt,
    Guid? ApprovedBy,
    DateTimeOffset? ApprovedAt,
    string? RejectionReason,
    int CandidateCount,
    int HiredCount);

public record JobRequisitionDetailView(
    JobRequisitionView Requisition,
    IReadOnlyList<CandidateApplicationView> Candidates);

public record CandidateCreateInput(
    Guid RequisitionId,
    [MaxLength(140)] string CandidateName,
    [MaxLength(200)] string Email,
    [MaxLength(30)] string? Phone = null,
    [MaxLength(60)] string? Source = null,
    decimal? ExperienceYears = null,
    decimal? ExpectedCtc = null,
    [MaxLength(1000)] string? Notes = null);

public record CandidateStageUpdateInput(
    CandidateStage Stage,
    DateTimeOffset? InterviewAt = null,
    [MaxLength(120)] string? InterviewerName = null,
    int? InterviewRating = null,
    [MaxLength(2000)] string? InterviewFeedback = null,
    decimal? OfferedCtc = null,
    DateOnly? OfferedJoinDate = null,
    [MaxLength(1000)] string? Notes = null);

public record ConvertCandidateInput(
    [MaxLength(20)] string? EmployeeCode = null,
    Guid? BranchId = null,
    Guid? DepartmentId = null,
    Guid? DesignationId = null,
    EmploymentType? EmploymentType = null,
    DateOnly? DateOfJoining = null,
    [MaxLength(254)] string? WorkEmail = null,
    [MaxLength(30)] string? WorkPhone = null,
    Guid? UserId = null);

public record CandidateApplicationView(
    Guid Id,
    Guid RequisitionId,
    string RequisitionCode,
    string RequisitionTitle,
    string CandidateName,
    string Email,
    string? Phone,
    string? Source,
    decimal? ExperienceYears,
    decimal? ExpectedCtc,
    CandidateStage Stage,
    DateTimeOffset? InterviewAt,
    string? InterviewerName,
    int? InterviewRating,
    string? InterviewFeedback,
    decimal? OfferedCtc,
    DateOnly? OfferedJoinDate,
    string? Notes,
    Guid? ConvertedEmployeeId,
    string? ConvertedEmployeeCode,
    DateTimeOffset CreatedAt);

public record ConvertCandidateResult(
    CandidateApplicationView Candidate,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName);

// =========================================================================
// Performance Management DTOs (Module 10.8)
// =========================================================================

public record PerformanceCycleInput(
    [MaxLength(40)] string? Code,
    [MaxLength(140)] string Name,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    [MaxLength(1000)] string? Notes = null);

public record PerformanceCycleView(
    Guid Id,
    string Code,
    string Name,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    PerformanceCycleStatus Status,
    string? Notes,
    int ReviewCount,
    int CompletedCount,
    decimal? AverageFinalRating,
    DateTimeOffset CreatedAt);

public record PerformanceGoalInput(
    [MaxLength(200)] string Title,
    [MaxLength(200)] string? Metric = null,
    decimal WeightPercent = 25,
    [MaxLength(500)] string? Comments = null);

public record PerformanceReviewCreateInput(
    Guid CycleId,
    Guid EmployeeId,
    Guid? ReviewerEmployeeId = null,
    IReadOnlyList<PerformanceGoalInput>? Goals = null,
    bool OpenSelfReview = false);

public record UpdateReviewGoalsInput(
    IReadOnlyList<PerformanceGoalInput> Goals,
    bool OpenSelfReview = false);

public record GoalScoreInput(
    Guid GoalId,
    decimal Score,
    [MaxLength(500)] string? Comments = null);

public record SelfAssessmentInput(
    decimal? SelfRating = null,
    [MaxLength(2000)] string? SelfComments = null,
    IReadOnlyList<GoalScoreInput>? GoalScores = null);

public record ManagerReviewInput(
    decimal? ManagerRating = null,
    decimal? FinalRating = null,
    [MaxLength(2000)] string? ManagerComments = null,
    [MaxLength(2000)] string? DevelopmentPlan = null,
    IReadOnlyList<GoalScoreInput>? GoalScores = null);

public record PerformanceGoalView(
    Guid Id,
    string Title,
    string? Metric,
    decimal WeightPercent,
    decimal? SelfScore,
    decimal? ManagerScore,
    string? Comments);

public record PerformanceReviewView(
    Guid Id,
    Guid CycleId,
    string CycleCode,
    string CycleName,
    PerformanceCycleStatus CycleStatus,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? DepartmentName,
    string? DesignationName,
    Guid? ReviewerEmployeeId,
    string? ReviewerName,
    PerformanceReviewStatus Status,
    decimal? SelfRating,
    string? SelfComments,
    decimal? ManagerRating,
    string? ManagerComments,
    decimal? FinalRating,
    string? DevelopmentPlan,
    DateTimeOffset? SelfSubmittedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<PerformanceGoalView> Goals,
    DateTimeOffset CreatedAt);

// =========================================================================
// Employee Self-Service (ESS) DTOs (Module 10.10)
// =========================================================================

public record LinkEmployeeUserInput(Guid? UserId);
public record EssLinkResult(Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid? UserId);

public record EssEmployeeDetails(
    Guid Id,
    string Code,
    string Name,
    Guid BranchId,
    string BranchName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? DesignationId,
    string? DesignationName,
    Guid? ManagerId,
    string? ManagerName,
    EmploymentType EmploymentType,
    DateOnly DateOfJoining,
    DateOnly? ConfirmationDate,
    string? WorkEmail,
    string? WorkPhone,
    EmployeeStatus Status,
    DateOnly? ExitDate);

public record EssProfileView(
    bool Linked,
    string UserEmail,
    string UserFullName,
    EssEmployeeDetails? Employee);

public record EssPayslipView(
    Guid Id,
    Guid PayrollRunId,
    DateOnly Month,
    int DaysInMonth,
    decimal PayableDays,
    decimal LopDays,
    decimal Gross,
    decimal Deductions,
    decimal AdvanceRecovery,
    decimal Reimbursements,
    decimal Net,
    bool Paid,
    DateOnly? PaidOn,
    IReadOnlyList<PayslipLineView> Lines);

public record EssLeaveTypeOption(
    Guid Id,
    string Code,
    string Name,
    bool IsPaid,
    bool AllowHalfDay,
    bool AllowNegativeBalance);

public record EssLeaveOverview(
    bool Linked,
    IReadOnlyList<LeaveBalanceView> Balances,
    IReadOnlyList<LeaveApplicationView> Applications,
    IReadOnlyList<EssLeaveTypeOption> LeaveTypes);

public record EssLeaveApplyInput(
    Guid LeaveTypeId,
    DateOnly FromDate,
    DateOnly ToDate,
    bool HalfDayStart = false,
    bool HalfDayEnd = false,
    [MaxLength(500)] string? Reason = null);

public record EssAttendanceView(
    bool Linked,
    DateOnly Month,
    IReadOnlyList<AttendanceDayView> Entries,
    int PresentCount,
    int AbsentCount,
    int HalfDayCount,
    int OnDutyCount);

public record EssExpenseAccountOption(Guid Id, string Code, string Name);

public record EssReimbursementsView(
    bool Linked,
    IReadOnlyList<ReimbursementView> Claims,
    IReadOnlyList<EssExpenseAccountOption> ExpenseAccounts);

public record EssReimbursementInput(
    DateOnly ClaimDate,
    [MaxLength(300)] string? Description,
    decimal Amount,
    Guid? ExpenseAccountId = null);

/// <summary>
/// Enterprise HRMS services for Module 10: Recruitment (10.2), Performance Management (10.8),
/// and Employee Self-Service / ESS (10.10).
/// </summary>
public partial class HrEnterpriseService(RajexDbContext db, AuditWriter audit)
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRx();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);
    private static bool Money(decimal v) => v > 0 && decimal.Round(v, 2) == v && v <= JournalRules.MaxLineAmount;
    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);
    private static DateOnly MonthEnd(DateOnly m) => m.AddMonths(1).AddDays(-1);

    // =========================================================================
    // 10.2 RECRUITMENT — JOB REQUISITIONS
    // =========================================================================

    public async Task<List<JobRequisitionView>> ListRequisitionsAsync(
        Actor actor,
        JobRequisitionStatus? status,
        Guid? branchId,
        Guid? departmentId,
        string? search,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = db.JobRequisitions.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (status is { } s) q = q.Where(r => r.Status == s);
        if (branchId is { } b) q = q.Where(r => r.BranchId == b);
        if (departmentId is { } d) q = q.Where(r => r.DepartmentId == d);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(r => EF.Functions.ILike(r.Code, t) || EF.Functions.ILike(r.Title, t));
        }

        var rows = await q.OrderByDescending(r => r.CreatedAt).Take(500).ToListAsync(ct);
        return await RequisitionViewsAsync(actor.CompanyId, rows, ct);
    }

    public async Task<JobRequisitionDetailView> GetRequisitionAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var req = await db.JobRequisitions.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct);
        if (req is null || !actor.CanAccessBranch(req.BranchId))
            throw new NotFoundException("Job requisition not found.");

        var view = (await RequisitionViewsAsync(actor.CompanyId, [req], ct))[0];
        var candidates = await ListCandidatesAsync(actor, req.Id, null, null, ct);
        return new JobRequisitionDetailView(view, candidates);
    }

    public async Task<JobRequisitionView> CreateRequisitionAsync(Actor actor, JobRequisitionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        actor.RequireBranch(input.BranchId);

        var title = Clean(input.Title, 160) ?? throw new BusinessRuleException("recruitment.title", "Job requisition title is required.");
        if (input.Openings <= 0 || input.Openings > 1000)
            throw new BusinessRuleException("recruitment.openings", "Openings must be between 1 and 1000.");
        if (!Enum.IsDefined(input.EmploymentType))
            throw new BusinessRuleException("recruitment.employment_type", "Unknown employment type.");
        if (input.BudgetCtcMin is < 0 || input.BudgetCtcMax is < 0)
            throw new BusinessRuleException("recruitment.budget", "Budget CTC values cannot be negative.");
        if (input.BudgetCtcMin is { } min && input.BudgetCtcMax is { } max && max < min)
            throw new BusinessRuleException("recruitment.budget", "Maximum budget CTC cannot be less than minimum budget CTC.");

        var branch = await db.Branches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == input.BranchId && b.CompanyId == actor.CompanyId && b.IsActive, ct)
            ?? throw new BusinessRuleException("recruitment.branch", "Branch not found or inactive.");

        if (input.DepartmentId is { } deptId)
        {
            var deptExists = await db.Departments.AsNoTracking()
                .AnyAsync(d => d.Id == deptId && d.CompanyId == actor.CompanyId, ct);
            if (!deptExists) throw new BusinessRuleException("recruitment.department", "Department not found.");
        }

        if (input.DesignationId is { } desigId)
        {
            var desigExists = await db.Designations.AsNoTracking()
                .AnyAsync(d => d.Id == desigId && d.CompanyId == actor.CompanyId, ct);
            if (!desigExists) throw new BusinessRuleException("recruitment.designation", "Designation not found.");
        }

        var code = Clean(input.Code, 40)?.ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
        {
            var count = await db.JobRequisitions.CountAsync(r => r.CompanyId == actor.CompanyId, ct);
            code = $"REQ-{DateTime.UtcNow:yyyy}-{count + 1:D4}";
            while (await db.JobRequisitions.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Code == code, ct))
            {
                code = $"REQ-{DateTime.UtcNow:yyyy}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            }
        }
        else if (await db.JobRequisitions.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Code == code, ct))
        {
            throw new ConflictException("recruitment.duplicate_code", $"Requisition code '{code}' is already used.");
        }

        var req = new JobRequisition
        {
            CompanyId = actor.CompanyId,
            BranchId = branch.Id,
            Code = code,
            Title = title,
            DepartmentId = input.DepartmentId,
            DesignationId = input.DesignationId,
            Openings = input.Openings,
            EmploymentType = input.EmploymentType,
            BudgetCtcMin = input.BudgetCtcMin,
            BudgetCtcMax = input.BudgetCtcMax,
            TargetJoinDate = input.TargetJoinDate,
            Justification = Clean(input.Justification, 1000),
            JobDescription = Clean(input.JobDescription, 4000),
            Status = JobRequisitionStatus.Draft,
        };

        db.JobRequisitions.Add(req);
        audit.Add(actor.CompanyId, "recruitment.requisition_created", nameof(JobRequisition), req.Id,
            new { req.Code, req.Title, req.BranchId, req.Openings });

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("recruitment.duplicate_code", $"Requisition code '{code}' is already used.");
        }

        return (await RequisitionViewsAsync(actor.CompanyId, [req], ct))[0];
    }

    public async Task<JobRequisitionView> SubmitRequisitionAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var req = await LoadRequisitionAsync(actor, id, ct);
        if (req.Status != JobRequisitionStatus.Draft)
            throw new BusinessRuleException("recruitment.state", $"Only a draft requisition can be submitted; this requisition is {req.Status}.");

        req.Status = JobRequisitionStatus.Submitted;
        req.RejectionReason = null;
        audit.Add(actor.CompanyId, "recruitment.requisition_submitted", nameof(JobRequisition), req.Id, new { req.Code });
        await db.SaveChangesAsync(ct);
        return (await RequisitionViewsAsync(actor.CompanyId, [req], ct))[0];
    }

    public async Task<JobRequisitionView> ApproveRequisitionAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        var req = await LoadRequisitionAsync(actor, id, ct);
        if (req.Status != JobRequisitionStatus.Submitted)
            throw new BusinessRuleException("recruitment.state", $"Only a submitted requisition can be approved; this requisition is {req.Status}.");

        var requireApproval = await db.Companies.AsNoTracking()
            .Where(c => c.Id == actor.CompanyId)
            .Select(c => c.RequireJournalApproval)
            .FirstAsync(ct);
        if (requireApproval && req.CreatedBy == actor.UserId)
            throw new BusinessRuleException("recruitment.self_approval", "Maker-checker: a job requisition must be approved by someone other than the person who created it.");

        req.Status = JobRequisitionStatus.Approved;
        req.ApprovedBy = actor.UserId;
        req.ApprovedAt = DateTimeOffset.UtcNow;
        req.RejectionReason = null;
        audit.Add(actor.CompanyId, "recruitment.requisition_approved", nameof(JobRequisition), req.Id, new { req.Code });
        await db.SaveChangesAsync(ct);
        return (await RequisitionViewsAsync(actor.CompanyId, [req], ct))[0];
    }

    public async Task<JobRequisitionView> RejectRequisitionAsync(Actor actor, Guid id, RequisitionDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        var req = await LoadRequisitionAsync(actor, id, ct);
        if (req.Status != JobRequisitionStatus.Submitted)
            throw new BusinessRuleException("recruitment.state", $"Only a submitted requisition can be rejected; this requisition is {req.Status}.");

        var reason = Clean(input.Reason, 500)
            ?? throw new BusinessRuleException("recruitment.reason_required", "Provide a reason for rejecting this requisition.");

        req.Status = JobRequisitionStatus.Draft;
        req.RejectionReason = reason;
        audit.Add(actor.CompanyId, "recruitment.requisition_rejected", nameof(JobRequisition), req.Id, new { req.Code, reason });
        await db.SaveChangesAsync(ct);
        return (await RequisitionViewsAsync(actor.CompanyId, [req], ct))[0];
    }

    public async Task<JobRequisitionView> CloseRequisitionAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var req = await LoadRequisitionAsync(actor, id, ct);
        if (req.Status is JobRequisitionStatus.Closed or JobRequisitionStatus.Cancelled)
            throw new BusinessRuleException("recruitment.state", $"Requisition is already {req.Status}.");

        var previous = req.Status;
        req.Status = JobRequisitionStatus.Closed;
        audit.Add(actor.CompanyId, "recruitment.requisition_closed", nameof(JobRequisition), req.Id, new { req.Code, previous });
        await db.SaveChangesAsync(ct);
        return (await RequisitionViewsAsync(actor.CompanyId, [req], ct))[0];
    }

    private async Task<JobRequisition> LoadRequisitionAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var req = await db.JobRequisitions.FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct);
        if (req is null || !actor.CanAccessBranch(req.BranchId))
            throw new NotFoundException("Job requisition not found.");
        return req;
    }

    private async Task<List<JobRequisitionView>> RequisitionViewsAsync(Guid companyId, IReadOnlyList<JobRequisition> list, CancellationToken ct)
    {
        if (list.Count == 0) return [];
        var reqIds = list.Select(r => r.Id).ToList();
        var branches = await db.Branches.AsNoTracking().Where(b => b.CompanyId == companyId).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var depts = await db.Departments.AsNoTracking().Where(d => d.CompanyId == companyId).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var desigs = await db.Designations.AsNoTracking().Where(d => d.CompanyId == companyId).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var stats = await db.CandidateApplications.AsNoTracking()
            .Where(c => c.CompanyId == companyId && reqIds.Contains(c.RequisitionId))
            .GroupBy(c => c.RequisitionId)
            .Select(g => new
            {
                g.Key,
                Total = g.Count(),
                Hired = g.Count(c => c.Stage == CandidateStage.Hired || c.ConvertedEmployeeId != null),
            })
            .ToDictionaryAsync(x => x.Key, ct);

        return list.Select(r =>
        {
            stats.TryGetValue(r.Id, out var st);
            return new JobRequisitionView(
                r.Id,
                r.BranchId,
                branches.GetValueOrDefault(r.BranchId, ""),
                r.Code,
                r.Title,
                r.DepartmentId,
                r.DepartmentId is { } did ? depts.GetValueOrDefault(did) : null,
                r.DesignationId,
                r.DesignationId is { } gid ? desigs.GetValueOrDefault(gid) : null,
                r.Openings,
                r.EmploymentType,
                r.BudgetCtcMin,
                r.BudgetCtcMax,
                r.TargetJoinDate,
                r.Justification,
                r.JobDescription,
                r.Status,
                r.CreatedBy,
                r.CreatedAt,
                r.ApprovedBy,
                r.ApprovedAt,
                r.RejectionReason,
                st?.Total ?? 0,
                st?.Hired ?? 0);
        }).ToList();
    }

    // =========================================================================
    // 10.2 RECRUITMENT — CANDIDATES & CONVERSION TO EMPLOYEE
    // =========================================================================

    public async Task<List<CandidateApplicationView>> ListCandidatesAsync(
        Actor actor,
        Guid? requisitionId,
        CandidateStage? stage,
        string? search,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = from c in db.CandidateApplications.AsNoTracking()
                join r in db.JobRequisitions.AsNoTracking() on c.RequisitionId equals r.Id
                where c.CompanyId == actor.CompanyId
                select new { c, r };

        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.r.BranchId));
        if (requisitionId is { } rid) q = q.Where(x => x.c.RequisitionId == rid);
        if (stage is { } st) q = q.Where(x => x.c.Stage == st);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(x => EF.Functions.ILike(x.c.CandidateName, t) || EF.Functions.ILike(x.c.Email, t) || (x.c.Source != null && EF.Functions.ILike(x.c.Source, t)));
        }

        var rows = await q.OrderByDescending(x => x.c.CreatedAt).Take(500).ToListAsync(ct);
        var empIds = rows.Where(x => x.c.ConvertedEmployeeId != null).Select(x => x.c.ConvertedEmployeeId!.Value).Distinct().ToList();
        var empCodes = empIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Code, ct);

        return rows.Select(x => ToCandidateView(x.c, x.r, x.c.ConvertedEmployeeId is { } eid ? empCodes.GetValueOrDefault(eid) : null)).ToList();
    }

    public async Task<CandidateApplicationView> AddCandidateAsync(Actor actor, CandidateCreateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var req = await LoadRequisitionAsync(actor, input.RequisitionId, ct);
        if (req.Status is not (JobRequisitionStatus.Approved or JobRequisitionStatus.Open))
            throw new BusinessRuleException("recruitment.requisition_not_open", $"Candidates can only be added to an Approved or Open requisition; this one is {req.Status}.");

        var name = Clean(input.CandidateName, 140) ?? throw new BusinessRuleException("recruitment.candidate_name", "Candidate name is required.");
        var email = Clean(input.Email, 200) ?? throw new BusinessRuleException("recruitment.candidate_email", "Candidate email is required.");
        if (!EmailRx().IsMatch(email))
            throw new BusinessRuleException("recruitment.candidate_email", "Candidate email format is invalid.");
        if (input.ExperienceYears is < 0 or > 80)
            throw new BusinessRuleException("recruitment.experience", "Experience years must be between 0 and 80.");
        if (input.ExpectedCtc is < 0)
            throw new BusinessRuleException("recruitment.expected_ctc", "Expected CTC cannot be negative.");

        if (req.Status == JobRequisitionStatus.Approved)
            req.Status = JobRequisitionStatus.Open;

        var cand = new CandidateApplication
        {
            CompanyId = actor.CompanyId,
            RequisitionId = req.Id,
            CandidateName = name,
            Email = email.ToLowerInvariant(),
            Phone = Clean(input.Phone, 30),
            Source = Clean(input.Source, 60),
            ExperienceYears = input.ExperienceYears,
            ExpectedCtc = input.ExpectedCtc,
            Stage = CandidateStage.Applied,
            Notes = Clean(input.Notes, 1000),
        };

        db.CandidateApplications.Add(cand);
        audit.Add(actor.CompanyId, "recruitment.candidate_added", nameof(CandidateApplication), cand.Id,
            new { req.Code, cand.CandidateName, cand.Email, cand.Source });
        await db.SaveChangesAsync(ct);

        return ToCandidateView(cand, req, null);
    }

    public async Task<CandidateApplicationView> UpdateCandidateStageAsync(
        Actor actor,
        Guid id,
        CandidateStageUpdateInput input,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        if (!Enum.IsDefined(input.Stage))
            throw new BusinessRuleException("recruitment.stage", "Unknown candidate stage.");

        var cand = await db.CandidateApplications.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Candidate application not found.");
        var req = await LoadRequisitionAsync(actor, cand.RequisitionId, ct);

        if (cand.ConvertedEmployeeId is not null)
            throw new BusinessRuleException("recruitment.already_converted", "This candidate has already been converted into an employee.");
        if (!IsAllowedStageTransition(cand.Stage, input.Stage))
            throw new BusinessRuleException("recruitment.invalid_stage", $"Cannot transition candidate from {Label(cand.Stage)} to {Label(input.Stage)}.");

        if (input.InterviewRating is { } rating && (rating < 1 || rating > 5))
            throw new BusinessRuleException("recruitment.rating", "Interview rating must be between 1 and 5.");
        if (input.OfferedCtc is <= 0)
            throw new BusinessRuleException("recruitment.offered_ctc", "Offered CTC must be positive.");

        var previous = cand.Stage;
        cand.Stage = input.Stage;
        if (input.InterviewAt is not null) cand.InterviewAt = input.InterviewAt;
        if (input.InterviewerName is not null) cand.InterviewerName = Clean(input.InterviewerName, 120);
        if (input.InterviewRating is not null) cand.InterviewRating = input.InterviewRating;
        if (input.InterviewFeedback is not null) cand.InterviewFeedback = Clean(input.InterviewFeedback, 2000);
        if (input.OfferedCtc is not null) cand.OfferedCtc = input.OfferedCtc;
        if (input.OfferedJoinDate is not null) cand.OfferedJoinDate = input.OfferedJoinDate;
        if (input.Notes is not null) cand.Notes = Clean(input.Notes, 1000);

        audit.Add(actor.CompanyId, "recruitment.candidate_stage_updated", nameof(CandidateApplication), cand.Id,
            new { req.Code, cand.CandidateName, from = previous, to = cand.Stage, cand.InterviewRating, cand.OfferedCtc });
        await db.SaveChangesAsync(ct);

        return ToCandidateView(cand, req, null);
    }

    public async Task<ConvertCandidateResult> ConvertCandidateToEmployeeAsync(
        Actor actor,
        Guid candidateId,
        ConvertCandidateInput input,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var cand = await db.CandidateApplications.FirstOrDefaultAsync(c => c.Id == candidateId && c.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Candidate application not found.");
        var req = await LoadRequisitionAsync(actor, cand.RequisitionId, ct);

        if (cand.ConvertedEmployeeId is not null)
            throw new BusinessRuleException("recruitment.already_converted", "This candidate has already been converted into an employee.");
        if (cand.Stage is not (CandidateStage.Offer or CandidateStage.Hired))
            throw new BusinessRuleException("recruitment.not_offered", $"Only candidates at Offer or Hired stage can be converted to an employee; current stage is {Label(cand.Stage)}.");

        var branchId = input.BranchId ?? req.BranchId;
        actor.RequireBranch(branchId);
        var branch = await db.Branches.AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == branchId && b.CompanyId == actor.CompanyId && b.IsActive, ct)
            ?? throw new BusinessRuleException("employee.branch", "Branch not found or inactive.");

        var deptId = input.DepartmentId ?? req.DepartmentId;
        Department? dept = null;
        if (deptId is { } did)
        {
            dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == did && d.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("employee.department", "Department not found.");
        }

        var desigId = input.DesignationId ?? req.DesignationId;
        Designation? desig = null;
        if (desigId is { } gid)
        {
            desig = await db.Designations.AsNoTracking().FirstOrDefaultAsync(d => d.Id == gid && d.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("employee.designation", "Designation not found.");
        }

        var empType = input.EmploymentType ?? req.EmploymentType;
        if (!Enum.IsDefined(empType))
            throw new BusinessRuleException("employee.type", "Unknown employment type.");

        var workEmail = Clean(input.WorkEmail, 254) ?? Clean(cand.Email, 254);
        if (workEmail is not null && !EmailRx().IsMatch(workEmail))
            throw new BusinessRuleException("employee.work_email", "Work email format is invalid.");

        if (input.UserId is { } uid)
        {
            var memberExists = await db.UserCompanyRoles.AsNoTracking()
                .AnyAsync(r => r.CompanyId == actor.CompanyId && r.UserId == uid, ct);
            if (!memberExists)
                throw new BusinessRuleException("ess.user_not_member", "The selected user is not a member of this company.");
            if (await db.Employees.AnyAsync(e => e.CompanyId == actor.CompanyId && e.UserId == uid, ct))
                throw new ConflictException("ess.user_already_linked", "This user is already linked to another employee.");
        }

        var code = Clean(input.EmployeeCode, 20)?.ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
        {
            var count = await db.Employees.CountAsync(e => e.CompanyId == actor.CompanyId, ct);
            code = $"EMP{count + 1:D4}";
            while (await db.Employees.AnyAsync(e => e.CompanyId == actor.CompanyId && e.Code == code, ct))
            {
                code = $"EMP{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
            }
        }
        else if (await db.Employees.AnyAsync(e => e.CompanyId == actor.CompanyId && e.Code == code, ct))
        {
            throw new ConflictException("employee.duplicate_code", $"Employee code '{code}' is already used.");
        }

        var doj = input.DateOfJoining ?? cand.OfferedJoinDate ?? req.TargetJoinDate ?? Today;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var emp = new Employee
        {
            CompanyId = actor.CompanyId,
            BranchId = branch.Id,
            Code = code,
            Name = cand.CandidateName,
            DepartmentId = dept?.Id,
            DesignationId = desig?.Id,
            EmploymentType = empType,
            DateOfJoining = doj,
            WorkEmail = workEmail?.ToLowerInvariant(),
            WorkPhone = Clean(input.WorkPhone, 30) ?? cand.Phone,
            UserId = input.UserId,
            Status = EmployeeStatus.Active,
        };
        db.Employees.Add(emp);

        db.EmploymentEvents.Add(new EmploymentEvent
        {
            CompanyId = actor.CompanyId,
            EmployeeId = emp.Id,
            Type = EmploymentEventType.Joined,
            EffectiveDate = emp.DateOfJoining,
            Details = $"Hired via requisition {req.Code} at {branch.Name}{(desig is null ? "" : $" as {desig.Name}")}{(dept is null ? "" : $", {dept.Name}")} ({emp.EmploymentType})",
            Notes = cand.OfferedCtc is { } ctc ? $"Offered CTC: {ctc:N2}" : null,
        });

        cand.ConvertedEmployeeId = emp.Id;
        cand.Stage = CandidateStage.Hired;

        audit.Add(actor.CompanyId, "recruitment.candidate_converted", nameof(CandidateApplication), cand.Id,
            new { RequisitionCode = req.Code, cand.CandidateName, EmployeeId = emp.Id, EmployeeCode = emp.Code, emp.DateOfJoining });

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("employee.duplicate_code", $"Employee code '{code}' is already used.");
        }

        return new ConvertCandidateResult(ToCandidateView(cand, req, emp.Code), emp.Id, emp.Code, emp.Name);
    }

    /// <summary>"Applied" alone would be translated as an applied amendment or an allocated receipt.</summary>
    private static string Label(CandidateStage s) => s == CandidateStage.Applied ? "Application received" : s.ToString();

    private static bool IsAllowedStageTransition(CandidateStage current, CandidateStage next)
    {
        if (current == next) return true;
        return current switch
        {
            CandidateStage.Applied => next is CandidateStage.Screening or CandidateStage.Interview or CandidateStage.Rejected or CandidateStage.Withdrawn,
            CandidateStage.Screening => next is CandidateStage.Interview or CandidateStage.Offer or CandidateStage.Rejected or CandidateStage.Withdrawn,
            CandidateStage.Interview => next is CandidateStage.Offer or CandidateStage.Rejected or CandidateStage.Withdrawn,
            CandidateStage.Offer => next is CandidateStage.Hired or CandidateStage.Rejected or CandidateStage.Withdrawn,
            CandidateStage.Hired => false,
            CandidateStage.Rejected or CandidateStage.Withdrawn => next is CandidateStage.Screening,
            _ => false,
        };
    }

    private static CandidateApplicationView ToCandidateView(CandidateApplication c, JobRequisition r, string? empCode) =>
        new(
            c.Id,
            c.RequisitionId,
            r.Code,
            r.Title,
            c.CandidateName,
            c.Email,
            c.Phone,
            c.Source,
            c.ExperienceYears,
            c.ExpectedCtc,
            c.Stage,
            c.InterviewAt,
            c.InterviewerName,
            c.InterviewRating,
            c.InterviewFeedback,
            c.OfferedCtc,
            c.OfferedJoinDate,
            c.Notes,
            c.ConvertedEmployeeId,
            empCode,
            c.CreatedAt);

    // =========================================================================
    // 10.8 PERFORMANCE MANAGEMENT — CYCLES & REVIEWS
    // =========================================================================

    public async Task<List<PerformanceCycleView>> ListCyclesAsync(Actor actor, PerformanceCycleStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = db.PerformanceCycles.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId);
        if (status is { } s) q = q.Where(c => c.Status == s);

        var cycles = await q.OrderByDescending(c => c.PeriodStart).ThenByDescending(c => c.CreatedAt).Take(200).ToListAsync(ct);
        if (cycles.Count == 0) return [];

        var cycleIds = cycles.Select(c => c.Id).ToList();
        var reviewStats = await (from rev in db.PerformanceReviews.AsNoTracking()
                                 join emp in db.Employees.AsNoTracking() on rev.EmployeeId equals emp.Id
                                 where rev.CompanyId == actor.CompanyId && cycleIds.Contains(rev.CycleId)
                                 select new { rev.CycleId, rev.Status, rev.FinalRating, emp.BranchId })
            .ToListAsync(ct);

        var scopedStats = reviewStats.Where(x => actor.CanAccessBranch(x.BranchId))
            .GroupBy(x => x.CycleId)
            .ToDictionary(g => g.Key, g =>
            {
                var rated = g.Where(x => x.FinalRating.HasValue).Select(x => x.FinalRating!.Value).ToList();
                return new
                {
                    Total = g.Count(),
                    Completed = g.Count(x => x.Status == PerformanceReviewStatus.Completed),
                    Avg = rated.Count > 0 ? decimal.Round(rated.Average(), 2) : (decimal?)null,
                };
            });

        return cycles.Select(c =>
        {
            scopedStats.TryGetValue(c.Id, out var st);
            return new PerformanceCycleView(
                c.Id,
                c.Code,
                c.Name,
                c.PeriodStart,
                c.PeriodEnd,
                c.Status,
                c.Notes,
                st?.Total ?? 0,
                st?.Completed ?? 0,
                st?.Avg,
                c.CreatedAt);
        }).ToList();
    }

    public async Task<PerformanceCycleView> CreateCycleAsync(Actor actor, PerformanceCycleInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var name = Clean(input.Name, 140) ?? throw new BusinessRuleException("performance.cycle_name", "Cycle name is required.");
        if (input.PeriodEnd < input.PeriodStart)
            throw new BusinessRuleException("performance.period", "Cycle end date cannot be before start date.");

        var code = Clean(input.Code, 40)?.ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
        {
            var count = await db.PerformanceCycles.CountAsync(c => c.CompanyId == actor.CompanyId, ct);
            code = $"APP-{input.PeriodStart:yyyy}-{count + 1:D2}";
            while (await db.PerformanceCycles.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code, ct))
            {
                code = $"APP-{input.PeriodStart:yyyy}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}";
            }
        }
        else if (await db.PerformanceCycles.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code, ct))
        {
            throw new ConflictException("performance.duplicate_code", $"Performance cycle code '{code}' is already used.");
        }

        var cycle = new PerformanceCycle
        {
            CompanyId = actor.CompanyId,
            Code = code,
            Name = name,
            PeriodStart = input.PeriodStart,
            PeriodEnd = input.PeriodEnd,
            Status = PerformanceCycleStatus.Draft,
            Notes = Clean(input.Notes, 1000),
        };
        db.PerformanceCycles.Add(cycle);
        audit.Add(actor.CompanyId, "performance.cycle_created", nameof(PerformanceCycle), cycle.Id,
            new { cycle.Code, cycle.Name, cycle.PeriodStart, cycle.PeriodEnd });

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("performance.duplicate_code", $"Performance cycle code '{code}' is already used.");
        }

        return new PerformanceCycleView(cycle.Id, cycle.Code, cycle.Name, cycle.PeriodStart, cycle.PeriodEnd, cycle.Status, cycle.Notes, 0, 0, null, cycle.CreatedAt);
    }

    public async Task<PerformanceCycleView> ActivateCycleAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var cycle = await db.PerformanceCycles.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Performance cycle not found.");
        if (cycle.Status == PerformanceCycleStatus.Closed)
            throw new BusinessRuleException("performance.cycle_state", "A closed performance cycle cannot be reactivated.");

        if (cycle.Status != PerformanceCycleStatus.Active)
        {
            cycle.Status = PerformanceCycleStatus.Active;
            audit.Add(actor.CompanyId, "performance.cycle_activated", nameof(PerformanceCycle), cycle.Id, new { cycle.Code });
            await db.SaveChangesAsync(ct);
        }

        return (await ListCyclesAsync(actor, null, ct)).First(c => c.Id == cycle.Id);
    }

    public async Task<PerformanceCycleView> CloseCycleAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var cycle = await db.PerformanceCycles.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Performance cycle not found.");
        if (cycle.Status != PerformanceCycleStatus.Closed)
        {
            cycle.Status = PerformanceCycleStatus.Closed;
            audit.Add(actor.CompanyId, "performance.cycle_closed", nameof(PerformanceCycle), cycle.Id, new { cycle.Code });
            await db.SaveChangesAsync(ct);
        }

        return (await ListCyclesAsync(actor, null, ct)).First(c => c.Id == cycle.Id);
    }

    public async Task<List<PerformanceReviewView>> ListReviewsAsync(
        Actor actor,
        Guid? cycleId,
        Guid? employeeId,
        PerformanceReviewStatus? status,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = from rev in db.PerformanceReviews.AsNoTracking()
                join emp in db.Employees.AsNoTracking() on rev.EmployeeId equals emp.Id
                where rev.CompanyId == actor.CompanyId
                select new { rev, emp.BranchId };

        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (cycleId is { } cid) q = q.Where(x => x.rev.CycleId == cid);
        if (employeeId is { } eid) q = q.Where(x => x.rev.EmployeeId == eid);
        if (status is { } st) q = q.Where(x => x.rev.Status == st);

        var reviews = await q.OrderByDescending(x => x.rev.CreatedAt).Take(500).Select(x => x.rev).ToListAsync(ct);
        return await ReviewViewsAsync(actor.CompanyId, reviews, ct);
    }

    public async Task<PerformanceReviewView> GetReviewAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var review = await db.PerformanceReviews.AsNoTracking().Include(r => r.Goals)
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Performance review not found.");
        var empBranch = await db.Employees.AsNoTracking()
            .Where(e => e.Id == review.EmployeeId)
            .Select(e => e.BranchId)
            .FirstAsync(ct);
        if (!actor.CanAccessBranch(empBranch))
            throw new NotFoundException("Performance review not found.");

        return (await ReviewViewsAsync(actor.CompanyId, [review], ct))[0];
    }

    public async Task<PerformanceReviewView> CreateReviewAsync(Actor actor, PerformanceReviewCreateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var cycle = await db.PerformanceCycles.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == input.CycleId && c.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("performance.cycle", "Performance cycle not found.");
        if (cycle.Status == PerformanceCycleStatus.Closed)
            throw new BusinessRuleException("performance.cycle_closed", "Cannot create reviews in a closed performance cycle.");

        var emp = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == input.EmployeeId && e.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("performance.employee", "Employee not found.");
        actor.RequireBranch(emp.BranchId);

        var reviewerId = input.ReviewerEmployeeId ?? emp.ManagerId;
        if (reviewerId is { } rid)
        {
            if (rid == emp.Id)
                throw new BusinessRuleException("performance.self_reviewer", "An employee cannot be assigned as their own reviewer.");
            var reviewerExists = await db.Employees.AsNoTracking()
                .AnyAsync(e => e.Id == rid && e.CompanyId == actor.CompanyId, ct);
            if (!reviewerExists)
                throw new BusinessRuleException("performance.reviewer", "Reviewer employee not found.");
        }

        if (await db.PerformanceReviews.AnyAsync(r => r.CompanyId == actor.CompanyId && r.CycleId == cycle.Id && r.EmployeeId == emp.Id, ct))
            throw new ConflictException("performance.duplicate_review", "A performance review already exists for this employee in this cycle.");

        var goals = ValidateAndBuildGoals(input.Goals ?? []);

        var review = new PerformanceReview
        {
            CompanyId = actor.CompanyId,
            CycleId = cycle.Id,
            EmployeeId = emp.Id,
            ReviewerEmployeeId = reviewerId,
            Status = input.OpenSelfReview ? PerformanceReviewStatus.SelfReview : PerformanceReviewStatus.GoalSetting,
        };
        db.PerformanceReviews.Add(review);
        foreach (var g in goals)
        {
            g.ReviewId = review.Id;
            db.PerformanceGoals.Add(g);
            review.Goals.Add(g);
        }

        audit.Add(actor.CompanyId, "performance.review_created", nameof(PerformanceReview), review.Id,
            new { CycleCode = cycle.Code, EmployeeCode = emp.Code, GoalCount = goals.Count });

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("performance.duplicate_review", "A performance review already exists for this employee in this cycle.");
        }

        return (await ReviewViewsAsync(actor.CompanyId, [review], ct))[0];
    }

    public async Task<PerformanceReviewView> UpdateReviewGoalsAsync(Actor actor, Guid id, UpdateReviewGoalsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var (review, cycle, _) = await LoadReviewForUpdateAsync(actor, id, ct);
        if (cycle.Status == PerformanceCycleStatus.Closed)
            throw new BusinessRuleException("performance.cycle_closed", "Cannot edit goals in a closed cycle.");
        if (review.Status != PerformanceReviewStatus.GoalSetting)
            throw new BusinessRuleException("performance.state", $"Goals can only be edited during GoalSetting; this review is {review.Status}.");

        var newGoals = ValidateAndBuildGoals(input.Goals ?? []);
        db.PerformanceGoals.RemoveRange(review.Goals);
        review.Goals.Clear();
        foreach (var g in newGoals)
        {
            g.ReviewId = review.Id;
            db.PerformanceGoals.Add(g);
            review.Goals.Add(g);
        }

        if (input.OpenSelfReview)
            review.Status = PerformanceReviewStatus.SelfReview;

        audit.Add(actor.CompanyId, "performance.goals_updated", nameof(PerformanceReview), review.Id,
            new { GoalCount = newGoals.Count, review.Status });
        await db.SaveChangesAsync(ct);

        return (await ReviewViewsAsync(actor.CompanyId, [review], ct))[0];
    }

    public async Task<PerformanceReviewView> OpenSelfReviewAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var (review, cycle, _) = await LoadReviewForUpdateAsync(actor, id, ct);
        if (cycle.Status == PerformanceCycleStatus.Closed)
            throw new BusinessRuleException("performance.cycle_closed", "Cannot update a review in a closed cycle.");
        if (review.Status != PerformanceReviewStatus.GoalSetting)
            throw new BusinessRuleException("performance.state", $"Only a GoalSetting review can be opened for self-review; current status is {review.Status}.");

        review.Status = PerformanceReviewStatus.SelfReview;
        audit.Add(actor.CompanyId, "performance.self_review_opened", nameof(PerformanceReview), review.Id, null);
        await db.SaveChangesAsync(ct);

        return (await ReviewViewsAsync(actor.CompanyId, [review], ct))[0];
    }

    public async Task<PerformanceReviewView> SubmitSelfAssessmentAsync(Actor actor, Guid id, SelfAssessmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var (review, cycle, _) = await LoadReviewForUpdateAsync(actor, id, ct);
        return await ApplySelfAssessmentCoreAsync(actor.CompanyId, review, cycle, input, "performance.self_assessment_submitted", ct);
    }

    public async Task<PerformanceReviewView> SubmitManagerReviewAsync(Actor actor, Guid id, ManagerReviewInput input, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.HrManage) && !actor.Has(Permissions.HrApprove))
            actor.Require(Permissions.HrManage);

        var (review, cycle, _) = await LoadReviewForUpdateAsync(actor, id, ct);
        if (cycle.Status == PerformanceCycleStatus.Closed)
            throw new BusinessRuleException("performance.cycle_closed", "Cannot complete a review in a closed cycle.");
        if (review.Status != PerformanceReviewStatus.ManagerReview)
            throw new BusinessRuleException("performance.state", $"Manager review requires status ManagerReview; current status is {review.Status}.");

        if (input.GoalScores is { Count: > 0 })
        {
            var goalsById = review.Goals.ToDictionary(g => g.Id);
            foreach (var gs in input.GoalScores)
            {
                if (!goalsById.TryGetValue(gs.GoalId, out var goal))
                    throw new BusinessRuleException("performance.goal", "One or more goal IDs do not belong to this review.");
                ValidateScore(gs.Score, "performance.score", "Goal manager score");
                goal.ManagerScore = decimal.Round(gs.Score, 2);
                if (gs.Comments is not null) goal.Comments = Clean(gs.Comments, 500);
            }
        }

        var computedManagerRating = ComputeWeightedScore(review.Goals, g => g.ManagerScore);
        if (input.ManagerRating is { } mr)
        {
            ValidateScore(mr, "performance.rating", "Manager rating");
            review.ManagerRating = decimal.Round(mr, 2);
        }
        else if (computedManagerRating is { } cmr)
        {
            review.ManagerRating = cmr;
        }
        else
        {
            throw new BusinessRuleException("performance.rating_required", "Provide goal manager scores or an overall manager rating (1–5).");
        }

        if (input.FinalRating is { } fr)
        {
            ValidateScore(fr, "performance.rating", "Final rating");
            review.FinalRating = decimal.Round(fr, 2);
        }
        else
        {
            review.FinalRating = review.ManagerRating;
        }

        review.ManagerComments = Clean(input.ManagerComments, 2000);
        review.DevelopmentPlan = Clean(input.DevelopmentPlan, 2000);
        review.CompletedAt = DateTimeOffset.UtcNow;
        review.Status = PerformanceReviewStatus.Completed;

        audit.Add(actor.CompanyId, "performance.manager_review_completed", nameof(PerformanceReview), review.Id,
            new { review.SelfRating, review.ManagerRating, review.FinalRating });
        await db.SaveChangesAsync(ct);

        return (await ReviewViewsAsync(actor.CompanyId, [review], ct))[0];
    }

    private async Task<PerformanceReviewView> ApplySelfAssessmentCoreAsync(
        Guid companyId,
        PerformanceReview review,
        PerformanceCycle cycle,
        SelfAssessmentInput input,
        string auditAction,
        CancellationToken ct)
    {
        if (cycle.Status == PerformanceCycleStatus.Closed)
            throw new BusinessRuleException("performance.cycle_closed", "Cannot submit self-assessment in a closed cycle.");
        if (review.Status is not (PerformanceReviewStatus.GoalSetting or PerformanceReviewStatus.SelfReview))
            throw new BusinessRuleException("performance.state", $"Self-assessment can only be submitted in GoalSetting or SelfReview; current status is {review.Status}.");

        if (input.GoalScores is { Count: > 0 })
        {
            var goalsById = review.Goals.ToDictionary(g => g.Id);
            foreach (var gs in input.GoalScores)
            {
                if (!goalsById.TryGetValue(gs.GoalId, out var goal))
                    throw new BusinessRuleException("performance.goal", "One or more goal IDs do not belong to this review.");
                ValidateScore(gs.Score, "performance.score", "Goal self score");
                goal.SelfScore = decimal.Round(gs.Score, 2);
                if (gs.Comments is not null) goal.Comments = Clean(gs.Comments, 500);
            }
        }

        var computedSelfRating = ComputeWeightedScore(review.Goals, g => g.SelfScore);
        if (input.SelfRating is { } sr)
        {
            ValidateScore(sr, "performance.rating", "Self rating");
            review.SelfRating = decimal.Round(sr, 2);
        }
        else if (computedSelfRating is { } csr)
        {
            review.SelfRating = csr;
        }
        else
        {
            throw new BusinessRuleException("performance.rating_required", "Provide goal self scores or an overall self rating (1–5).");
        }

        review.SelfComments = Clean(input.SelfComments, 2000);
        review.SelfSubmittedAt = DateTimeOffset.UtcNow;
        review.Status = PerformanceReviewStatus.ManagerReview;

        audit.Add(companyId, auditAction, nameof(PerformanceReview), review.Id, new { review.SelfRating });
        await db.SaveChangesAsync(ct);

        return (await ReviewViewsAsync(companyId, [review], ct))[0];
    }

    private static List<PerformanceGoal> ValidateAndBuildGoals(IReadOnlyList<PerformanceGoalInput> inputs)
    {
        if (inputs.Count > 30)
            throw new BusinessRuleException("performance.goals_limit", "At most 30 KPI goals are allowed per review.");

        decimal totalWeight = 0;
        var goals = new List<PerformanceGoal>(inputs.Count);
        foreach (var g in inputs)
        {
            var title = Clean(g.Title, 200) ?? throw new BusinessRuleException("performance.goal_title", "Every KPI goal requires a title.");
            if (g.WeightPercent <= 0 || g.WeightPercent > 100)
                throw new BusinessRuleException("performance.goal_weight", "Goal weight must be greater than 0 and at most 100%.");
            totalWeight += g.WeightPercent;
            goals.Add(new PerformanceGoal
            {
                Title = title,
                Metric = Clean(g.Metric, 200),
                WeightPercent = decimal.Round(g.WeightPercent, 2),
                Comments = Clean(g.Comments, 500),
            });
        }

        if (totalWeight > 100.01m)
            throw new BusinessRuleException("performance.goal_weight", $"Total goal weight ({totalWeight:0.##}%) cannot exceed 100%.");

        return goals;
    }

    private static void ValidateScore(decimal score, string code, string label)
    {
        if (score < 1m || score > 5m)
            throw new BusinessRuleException(code, $"{label} must be between 1 and 5.");
    }

    private static decimal? ComputeWeightedScore(IReadOnlyList<PerformanceGoal> goals, Func<PerformanceGoal, decimal?> scoreSelector)
    {
        decimal weightedSum = 0;
        decimal weightTotal = 0;
        foreach (var g in goals)
        {
            if (scoreSelector(g) is { } s && g.WeightPercent > 0)
            {
                weightedSum += s * g.WeightPercent;
                weightTotal += g.WeightPercent;
            }
        }
        return weightTotal > 0 ? decimal.Round(weightedSum / weightTotal, 2) : null;
    }

    private async Task<(PerformanceReview Review, PerformanceCycle Cycle, Employee Employee)> LoadReviewForUpdateAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var review = await db.PerformanceReviews.Include(r => r.Goals)
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Performance review not found.");
        var emp = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == review.EmployeeId, ct);
        if (!actor.CanAccessBranch(emp.BranchId))
            throw new NotFoundException("Performance review not found.");
        var cycle = await db.PerformanceCycles.AsNoTracking().FirstAsync(c => c.Id == review.CycleId, ct);
        return (review, cycle, emp);
    }

    private async Task<List<PerformanceReviewView>> ReviewViewsAsync(Guid companyId, IReadOnlyList<PerformanceReview> list, CancellationToken ct)
    {
        if (list.Count == 0) return [];

        var cycleIds = list.Select(r => r.CycleId).Distinct().ToList();
        var cycles = await db.PerformanceCycles.AsNoTracking()
            .Where(c => cycleIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var empIds = list.Select(r => r.EmployeeId)
            .Concat(list.Where(r => r.ReviewerEmployeeId.HasValue).Select(r => r.ReviewerEmployeeId!.Value))
            .Distinct()
            .ToList();
        var emps = await db.Employees.AsNoTracking()
            .Where(e => empIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        var reviewIds = list.Select(r => r.Id).ToList();
        var goalsByReview = (await db.PerformanceGoals.AsNoTracking()
            .Where(g => reviewIds.Contains(g.ReviewId))
            .OrderByDescending(g => g.WeightPercent)
            .ThenBy(g => g.Title)
            .ToListAsync(ct))
            .ToLookup(g => g.ReviewId);

        var depts = await db.Departments.AsNoTracking().Where(d => d.CompanyId == companyId).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var desigs = await db.Designations.AsNoTracking().Where(d => d.CompanyId == companyId).ToDictionaryAsync(d => d.Id, d => d.Name, ct);

        return list.Select(r =>
        {
            var cycle = cycles[r.CycleId];
            var emp = emps[r.EmployeeId];
            var reviewer = r.ReviewerEmployeeId is { } rid && emps.TryGetValue(rid, out var revEmp) ? revEmp : null;
            return new PerformanceReviewView(
                r.Id,
                r.CycleId,
                cycle.Code,
                cycle.Name,
                cycle.Status,
                r.EmployeeId,
                emp.Code,
                emp.Name,
                emp.DepartmentId is { } did ? depts.GetValueOrDefault(did) : null,
                emp.DesignationId is { } gid ? desigs.GetValueOrDefault(gid) : null,
                r.ReviewerEmployeeId,
                reviewer?.Name,
                r.Status,
                r.SelfRating,
                r.SelfComments,
                r.ManagerRating,
                r.ManagerComments,
                r.FinalRating,
                r.DevelopmentPlan,
                r.SelfSubmittedAt,
                r.CompletedAt,
                goalsByReview[r.Id].Select(g => new PerformanceGoalView(g.Id, g.Title, g.Metric, g.WeightPercent, g.SelfScore, g.ManagerScore, g.Comments)).ToList(),
                r.CreatedAt);
        }).ToList();
    }

    // =========================================================================
    // 10.10 EMPLOYEE SELF-SERVICE (ESS)
    // =========================================================================

    /// <summary>HR administrative helper to explicitly link or unlink a company User to an Employee for ESS.</summary>
    public async Task<EssLinkResult> LinkEmployeeUserAsync(Actor actor, Guid employeeId, LinkEmployeeUserInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var emp = await db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Employee not found.");
        actor.RequireBranch(emp.BranchId);

        if (input.UserId is { } uid)
        {
            var isMember = await db.UserCompanyRoles.AsNoTracking()
                .AnyAsync(r => r.CompanyId == actor.CompanyId && r.UserId == uid, ct);
            if (!isMember)
                throw new BusinessRuleException("ess.user_not_member", "The user is not a member of this company.");
            var alreadyLinked = await db.Employees.AsNoTracking()
                .AnyAsync(e => e.CompanyId == actor.CompanyId && e.UserId == uid && e.Id != emp.Id, ct);
            if (alreadyLinked)
                throw new ConflictException("ess.user_already_linked", "This user is already linked to another employee.");
        }

        emp.UserId = input.UserId;
        audit.Add(actor.CompanyId, "ess.employee_user_linked", nameof(Employee), emp.Id, new { emp.Code, emp.UserId });
        await db.SaveChangesAsync(ct);

        return new EssLinkResult(emp.Id, emp.Code, emp.Name, emp.UserId);
    }

    private async Task<(User User, Employee? Employee)> ResolveEssContextAsync(Actor actor, CancellationToken ct)
    {
        actor.Require(Permissions.CompanyView);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actor.UserId, ct)
            ?? throw new NotFoundException("User account not found.");

        var emp = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.CompanyId == actor.CompanyId && e.UserId == actor.UserId, ct);

        if (emp is null && !string.IsNullOrWhiteSpace(user.Email))
        {
            var emailLower = user.Email.Trim().ToLowerInvariant();
            emp = await db.Employees.AsNoTracking()
                .Where(e => e.CompanyId == actor.CompanyId
                    && e.UserId == null
                    && e.WorkEmail != null
                    && e.WorkEmail.ToLower() == emailLower)
                .OrderBy(e => e.Status)
                .FirstOrDefaultAsync(ct);
        }

        return (user, emp);
    }

    private async Task<Employee> RequireEssEmployeeAsync(Actor actor, CancellationToken ct)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        if (emp is null)
            throw new BusinessRuleException("ess.not_linked", "Your account is not linked to an employee record in this company. Contact HR to link your employee profile.");
        return emp;
    }

    public async Task<EssProfileView> GetEssProfileAsync(Actor actor, CancellationToken ct = default)
    {
        var (user, emp) = await ResolveEssContextAsync(actor, ct);
        if (emp is null)
            return new EssProfileView(false, user.Email, user.FullName, null);

        var branchName = await db.Branches.AsNoTracking().Where(b => b.Id == emp.BranchId).Select(b => b.Name).FirstOrDefaultAsync(ct) ?? "";
        var deptName = emp.DepartmentId is { } did
            ? await db.Departments.AsNoTracking().Where(d => d.Id == did).Select(d => d.Name).FirstOrDefaultAsync(ct)
            : null;
        var desigName = emp.DesignationId is { } gid
            ? await db.Designations.AsNoTracking().Where(d => d.Id == gid).Select(d => d.Name).FirstOrDefaultAsync(ct)
            : null;
        var managerName = emp.ManagerId is { } mid
            ? await db.Employees.AsNoTracking().Where(m => m.Id == mid).Select(m => m.Name).FirstOrDefaultAsync(ct)
            : null;

        return new EssProfileView(
            true,
            user.Email,
            user.FullName,
            new EssEmployeeDetails(
                emp.Id,
                emp.Code,
                emp.Name,
                emp.BranchId,
                branchName,
                emp.DepartmentId,
                deptName,
                emp.DesignationId,
                desigName,
                emp.ManagerId,
                managerName,
                emp.EmploymentType,
                emp.DateOfJoining,
                emp.ConfirmationDate,
                emp.WorkEmail,
                emp.WorkPhone,
                emp.Status,
                emp.ExitDate));
    }

    public async Task<List<EssPayslipView>> GetEssPayslipsAsync(Actor actor, CancellationToken ct = default)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        if (emp is null) return [];

        // Strictly Approved (and paid) payroll runs only — Draft/PendingApproval/Cancelled are never shown to employees.
        var rows = await (from p in db.Payslips.AsNoTracking()
                          join r in db.PayrollRuns.AsNoTracking() on p.PayrollRunId equals r.Id
                          where r.CompanyId == actor.CompanyId
                              && p.EmployeeId == emp.Id
                              && r.Status == PayrollRunStatus.Approved
                          orderby r.Month descending
                          select new { p, r.Month }).Take(60).ToListAsync(ct);

        if (rows.Count == 0) return [];

        var slipIds = rows.Select(x => x.p.Id).ToList();
        var linesBySlip = (await db.PayslipLines.AsNoTracking()
            .Where(l => slipIds.Contains(l.PayslipId))
            .OrderBy(l => l.Kind)
            .ThenBy(l => l.LineNo)
            .ToListAsync(ct))
            .ToLookup(l => l.PayslipId);

        var payIds = rows.Where(x => x.p.SalaryPaymentId.HasValue).Select(x => x.p.SalaryPaymentId!.Value).Distinct().ToList();
        var payDates = payIds.Count == 0
            ? new Dictionary<Guid, DateOnly>()
            : await db.SalaryPayments.AsNoTracking()
                .Where(s => payIds.Contains(s.Id) && s.Status == SalaryPaymentStatus.Posted)
                .ToDictionaryAsync(s => s.Id, s => s.PaymentDate, ct);

        return rows.Select(x =>
        {
            DateOnly? paidOn = x.p.SalaryPaymentId is { } pid && payDates.TryGetValue(pid, out var pd) ? pd : null;
            return new EssPayslipView(
                x.p.Id,
                x.p.PayrollRunId,
                x.Month,
                x.p.DaysInMonth,
                x.p.PayableDays,
                x.p.LopDays,
                x.p.Gross,
                x.p.Deductions,
                x.p.AdvanceRecovery,
                x.p.Reimbursements,
                x.p.Net,
                x.p.SalaryPaymentId is not null && paidOn is not null,
                paidOn,
                linesBySlip[x.p.Id]
                    .Select(l => new PayslipLineView(l.Kind, l.Code, l.Name, l.FullAmount, l.Amount, l.Basis))
                    .ToList());
        }).ToList();
    }

    public async Task<EssLeaveOverview> GetEssLeaveAsync(Actor actor, CancellationToken ct = default)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        var activeTypes = await db.LeaveTypes.AsNoTracking()
            .Where(t => t.CompanyId == actor.CompanyId && t.IsActive)
            .OrderBy(t => t.Code)
            .Select(t => new EssLeaveTypeOption(t.Id, t.Code, t.Name, t.IsPaid, t.AllowHalfDay, t.AllowNegativeBalance))
            .ToListAsync(ct);

        if (emp is null)
            return new EssLeaveOverview(false, [], [], activeTypes);

        var paidTypes = await db.LeaveTypes.AsNoTracking()
            .Where(t => t.CompanyId == actor.CompanyId && t.IsPaid)
            .OrderBy(t => t.Code)
            .ToListAsync(ct);

        var ledger = await db.LeaveLedger.AsNoTracking()
            .Where(l => l.CompanyId == actor.CompanyId && l.EmployeeId == emp.Id)
            .GroupBy(l => l.LeaveTypeId)
            .Select(g => new { g.Key, Credit = g.Where(l => l.Days > 0).Sum(l => l.Days), Debit = g.Where(l => l.Days < 0).Sum(l => l.Days) })
            .ToDictionaryAsync(x => x.Key, ct);

        var pending = await db.LeaveApplications.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && a.EmployeeId == emp.Id && a.Status == LeaveStatus.Pending)
            .GroupBy(a => a.LeaveTypeId)
            .Select(g => new { g.Key, Days = g.Sum(a => a.Days) })
            .ToDictionaryAsync(x => x.Key, x => x.Days, ct);

        var balances = paidTypes.Where(t => t.IsActive || ledger.ContainsKey(t.Id)).Select(t =>
        {
            var credit = ledger.TryGetValue(t.Id, out var l) ? l.Credit : 0m;
            var debit = l is null ? 0m : -l.Debit;
            var pend = pending.GetValueOrDefault(t.Id);
            return new LeaveBalanceView(t.Id, t.Code, t.Name, credit, debit, credit - debit, pend, credit - debit - pend);
        }).ToList();

        var apps = await (from a in db.LeaveApplications.AsNoTracking()
                          join t in db.LeaveTypes.AsNoTracking() on a.LeaveTypeId equals t.Id
                          where a.CompanyId == actor.CompanyId && a.EmployeeId == emp.Id
                          orderby a.FromDate descending, a.CreatedAt descending
                          select new LeaveApplicationView(
                              a.Id, emp.Id, emp.Code, emp.Name, t.Id, t.Code, t.IsPaid,
                              a.FromDate, a.ToDate, a.HalfDayStart, a.HalfDayEnd, a.Days, a.Reason,
                              a.Status, a.CreatedBy, a.CreatedAt, a.DecidedBy, a.DecidedAt, a.DecisionNote))
            .Take(200)
            .ToListAsync(ct);

        return new EssLeaveOverview(true, balances, apps, activeTypes);
    }

    public async Task<LeaveApplicationView> ApplyEssLeaveAsync(Actor actor, EssLeaveApplyInput input, CancellationToken ct = default)
    {
        var emp = await RequireEssEmployeeAsync(actor, ct);
        if (emp.Status != EmployeeStatus.Active)
            throw new BusinessRuleException("ess.employee_exited", "Exited employees cannot submit leave requests.");
        if (input.FromDate == default || input.ToDate == default)
            throw new BusinessRuleException("leave.dates", "Start and end dates are required.");
        if (input.ToDate < input.FromDate)
            throw new BusinessRuleException("leave.dates", "The leave cannot end before it starts.");
        if (input.ToDate.DayNumber - input.FromDate.DayNumber > 366)
            throw new BusinessRuleException("leave.dates", "Submit leave longer than a year as separate applications.");
        if (input.FromDate == input.ToDate && input.HalfDayStart && input.HalfDayEnd)
            throw new BusinessRuleException("leave.half_day", "For a single half day, choose only one half.");

        var type = await db.LeaveTypes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == input.LeaveTypeId && t.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("leave.type", "Leave type not found.");
        if (!type.IsActive)
            throw new BusinessRuleException("leave.type", $"{type.Code} is inactive.");
        if ((input.HalfDayStart || input.HalfDayEnd) && !type.AllowHalfDay)
            throw new BusinessRuleException("leave.half_day", $"{type.Code} cannot be taken in half days.");
        if (input.FromDate < emp.DateOfJoining || (emp.ExitDate is { } ex && input.ToDate > ex))
            throw new BusinessRuleException("leave.employment", "The leave falls outside your employment dates.");

        var (startMonth, endMonth) = (MonthStart(input.FromDate), MonthStart(input.ToDate));
        var locked = await db.AttendanceMonths.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.IsLocked && m.Month >= startMonth && m.Month <= endMonth)
            .OrderBy(m => m.Month)
            .Select(m => (DateOnly?)m.Month)
            .FirstOrDefaultAsync(ct);
        if (locked is { } l)
            throw new BusinessRuleException("attendance.locked", $"Attendance for {l:MMMM yyyy} is locked.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employees WHERE id = {emp.Id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);

        var weeklyOffsRaw = await db.Companies.AsNoTracking()
            .Where(c => c.Id == actor.CompanyId)
            .Select(c => c.WeeklyOffDays)
            .FirstAsync(ct);
        var weeklyOffs = weeklyOffsRaw
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Enum.Parse<DayOfWeek>)
            .ToHashSet();
        var holidays = (await db.Holidays.AsNoTracking()
            .Where(h => h.CompanyId == actor.CompanyId
                && (h.BranchId == null || h.BranchId == emp.BranchId)
                && h.Date >= input.FromDate
                && h.Date <= input.ToDate)
            .Select(h => h.Date)
            .ToListAsync(ct)).ToHashSet();

        bool IsNonWorking(DateOnly d) => weeklyOffs.Contains(d.DayOfWeek) || holidays.Contains(d);

        var dayList = new List<(DateOnly Date, decimal Fraction)>();
        for (var d = input.FromDate; d <= input.ToDate; d = d.AddDays(1))
        {
            if (!type.CountNonWorkingDays && IsNonWorking(d)) continue;
            var half = (d == input.FromDate && input.HalfDayStart) || (d == input.ToDate && input.HalfDayEnd);
            dayList.Add((d, half ? 0.5m : 1m));
        }

        var totalDays = dayList.Sum(d => d.Fraction);
        if (totalDays <= 0)
            throw new BusinessRuleException("leave.no_days", "The period has no working days to take as leave.");

        var overlap = await db.LeaveApplications.AsNoTracking()
            .Where(a => a.EmployeeId == emp.Id
                && (a.Status == LeaveStatus.Pending || a.Status == LeaveStatus.Approved)
                && a.FromDate <= input.ToDate
                && a.ToDate >= input.FromDate)
            .OrderBy(a => a.FromDate)
            .FirstOrDefaultAsync(ct);
        if (overlap is not null)
            throw new BusinessRuleException("leave.overlap", $"Overlaps {overlap.Status.ToString().ToLowerInvariant()} leave from {overlap.FromDate:yyyy-MM-dd} to {overlap.ToDate:yyyy-MM-dd}.");

        var fullDays = dayList.Where(d => d.Fraction == 1m).Select(d => d.Date).ToList();
        if (fullDays.Count > 0 && await db.AttendanceEntries.AsNoTracking().AnyAsync(a => a.EmployeeId == emp.Id && fullDays.Contains(a.Date), ct))
            throw new BusinessRuleException("leave.marked", "Attendance is already marked on one or more of these days.");

        if (type.IsPaid && !type.AllowNegativeBalance)
        {
            var bal = await db.LeaveLedger.Where(x => x.EmployeeId == emp.Id && x.LeaveTypeId == type.Id).SumAsync(x => x.Days, ct);
            var pend = await db.LeaveApplications.Where(a => a.EmployeeId == emp.Id && a.LeaveTypeId == type.Id && a.Status == LeaveStatus.Pending).SumAsync(a => a.Days, ct);
            if (bal - pend < totalDays)
                throw new BusinessRuleException("leave.insufficient", $"{type.Code} available is {bal - pend} day(s); {totalDays} requested.");
        }

        var app = new LeaveApplication
        {
            CompanyId = actor.CompanyId,
            EmployeeId = emp.Id,
            LeaveTypeId = type.Id,
            FromDate = input.FromDate,
            ToDate = input.ToDate,
            HalfDayStart = input.HalfDayStart,
            HalfDayEnd = input.HalfDayEnd,
            Days = totalDays,
            Reason = Clean(input.Reason, 500),
            Status = LeaveStatus.Pending,
        };
        db.LeaveApplications.Add(app);
        audit.Add(actor.CompanyId, "ess.leave_applied", nameof(LeaveApplication), app.Id,
            new { EmployeeCode = emp.Code, type.Code, app.FromDate, app.ToDate, app.Days });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new LeaveApplicationView(
            app.Id, emp.Id, emp.Code, emp.Name, type.Id, type.Code, type.IsPaid,
            app.FromDate, app.ToDate, app.HalfDayStart, app.HalfDayEnd, app.Days, app.Reason,
            app.Status, app.CreatedBy, app.CreatedAt, app.DecidedBy, app.DecidedAt, app.DecisionNote);
    }

    public async Task<EssAttendanceView> GetEssAttendanceAsync(Actor actor, DateOnly? month, CancellationToken ct = default)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        var start = MonthStart(month ?? Today);
        var end = MonthEnd(start);
        if (emp is null)
            return new EssAttendanceView(false, start, [], 0, 0, 0, 0);

        var entries = await db.AttendanceEntries.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && a.EmployeeId == emp.Id && a.Date >= start && a.Date <= end)
            .OrderBy(a => a.Date)
            .Select(a => new AttendanceDayView(a.Date, a.Status, a.Notes))
            .ToListAsync(ct);

        return new EssAttendanceView(
            true,
            start,
            entries,
            entries.Count(e => e.Status == AttendanceStatus.Present),
            entries.Count(e => e.Status == AttendanceStatus.Absent),
            entries.Count(e => e.Status == AttendanceStatus.HalfDay),
            entries.Count(e => e.Status == AttendanceStatus.OnDuty));
    }

    public async Task<EssReimbursementsView> GetEssReimbursementsAsync(Actor actor, CancellationToken ct = default)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        var expenseAccounts = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId
                && a.IsActive
                && !a.IsGroup
                && a.Type == AccountType.Expense
                && a.Subtype != AccountSubtype.Payable
                && a.Subtype != AccountSubtype.Receivable
                && a.Subtype != AccountSubtype.Cash
                && a.Subtype != AccountSubtype.Bank
                && a.Subtype != AccountSubtype.Inventory)
            .OrderBy(a => a.Code)
            .Select(a => new EssExpenseAccountOption(a.Id, a.Code, a.Name))
            .ToListAsync(ct);

        if (emp is null)
            return new EssReimbursementsView(false, [], expenseAccounts);

        var claims = await db.Reimbursements.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.EmployeeId == emp.Id)
            .OrderByDescending(r => r.ClaimDate)
            .ThenByDescending(r => r.CreatedAt)
            .Take(200)
            .Select(r => new ReimbursementView(
                r.Id, emp.Id, emp.Code, emp.Name, r.ClaimDate, r.Description, r.Amount,
                r.ExpenseAccountId, r.Status, r.PayrollRunId, r.DecisionNote, r.CreatedBy, r.CreatedAt))
            .ToListAsync(ct);

        return new EssReimbursementsView(true, claims, expenseAccounts);
    }

    public async Task<ReimbursementView> SubmitEssReimbursementAsync(Actor actor, EssReimbursementInput input, CancellationToken ct = default)
    {
        var emp = await RequireEssEmployeeAsync(actor, ct);
        if (emp.Status != EmployeeStatus.Active)
            throw new BusinessRuleException("ess.employee_exited", "Exited employees cannot submit reimbursement claims.");

        var desc = Clean(input.Description, 300) ?? throw new BusinessRuleException("reimbursement.description", "Describe the expense claim.");
        if (!Money(input.Amount))
            throw new BusinessRuleException("reimbursement.amount", "Enter a positive amount with up to 2 decimals.");
        if (input.ClaimDate == default)
            throw new BusinessRuleException("reimbursement.date", "Claim date is required.");
        if (input.ClaimDate < emp.DateOfJoining || (emp.ExitDate is { } ex && input.ClaimDate > ex))
            throw new BusinessRuleException("reimbursement.date", "The claim date falls outside your employment dates.");

        Account? account;
        if (input.ExpenseAccountId is { } accId)
        {
            account = await db.Accounts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == accId && a.CompanyId == actor.CompanyId, ct);
            if (account is null || account.IsGroup || !account.IsActive || account.Type != AccountType.Expense
                || account.Subtype is AccountSubtype.Payable or AccountSubtype.Receivable or AccountSubtype.Cash or AccountSubtype.Bank or AccountSubtype.Inventory)
                throw new BusinessRuleException("reimbursement.account", "Choose an active expense ledger.");
        }
        else
        {
            account = await db.Accounts.AsNoTracking()
                .Where(a => a.CompanyId == actor.CompanyId && a.IsActive && !a.IsGroup && a.Type == AccountType.Expense
                    && a.Subtype != AccountSubtype.Payable && a.Subtype != AccountSubtype.Receivable
                    && a.Subtype != AccountSubtype.Cash && a.Subtype != AccountSubtype.Bank && a.Subtype != AccountSubtype.Inventory)
                .OrderBy(a => a.Code)
                .FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException("reimbursement.account", "No active expense ledger is configured in the chart of accounts.");
        }

        var claim = new Reimbursement
        {
            CompanyId = actor.CompanyId,
            EmployeeId = emp.Id,
            ClaimDate = input.ClaimDate,
            Description = desc,
            Amount = input.Amount,
            ExpenseAccountId = account.Id,
            Status = ReimbursementStatus.Pending,
        };
        db.Reimbursements.Add(claim);
        audit.Add(actor.CompanyId, "ess.reimbursement_submitted", nameof(Reimbursement), claim.Id,
            new { EmployeeCode = emp.Code, claim.ClaimDate, claim.Amount });
        await db.SaveChangesAsync(ct);

        return new ReimbursementView(
            claim.Id, emp.Id, emp.Code, emp.Name, claim.ClaimDate, claim.Description, claim.Amount,
            claim.ExpenseAccountId, claim.Status, claim.PayrollRunId, claim.DecisionNote, claim.CreatedBy, claim.CreatedAt);
    }

    public async Task<List<TrainingRecordView>> GetEssTrainingAsync(Actor actor, CancellationToken ct = default)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        if (emp is null) return [];

        var today = Today;
        var rows = await (from r in db.TrainingRecords.AsNoTracking()
                          join c in db.TrainingCourses.AsNoTracking() on r.CourseId equals c.Id
                          where r.CompanyId == actor.CompanyId && r.EmployeeId == emp.Id
                          orderby r.CompletedOn descending
                          select new { r, CCode = c.Code, CName = c.Name })
            .Take(200)
            .ToListAsync(ct);

        return rows.Select(x => new TrainingRecordView(
            x.r.Id,
            emp.Id,
            emp.Code,
            emp.Name,
            x.r.CourseId,
            x.CCode,
            x.CName,
            x.r.CompletedOn,
            x.r.Passed,
            x.r.ExpiresOn,
            x.r.Trainer,
            x.r.CertificateNo,
            x.r.Notes,
            x.r.IsVoided,
            x.r.VoidReason,
            x.r.IsVoided ? "Voided"
                : !x.r.Passed ? "Failed"
                : x.r.ExpiresOn is { } d && d < today ? "Expired"
                : x.r.ExpiresOn is { } d2 && d2 <= today.AddDays(30) ? "Expiring"
                : "Valid")).ToList();
    }

    public async Task<List<PerformanceReviewView>> GetEssReviewsAsync(Actor actor, CancellationToken ct = default)
    {
        var (_, emp) = await ResolveEssContextAsync(actor, ct);
        if (emp is null) return [];

        var reviews = await db.PerformanceReviews.AsNoTracking()
            .Include(r => r.Goals)
            .Where(r => r.CompanyId == actor.CompanyId && r.EmployeeId == emp.Id)
            .OrderByDescending(r => r.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        return await ReviewViewsAsync(actor.CompanyId, reviews, ct);
    }

    public async Task<PerformanceReviewView> SubmitEssSelfAssessmentAsync(Actor actor, Guid reviewId, SelfAssessmentInput input, CancellationToken ct = default)
    {
        var emp = await RequireEssEmployeeAsync(actor, ct);
        var review = await db.PerformanceReviews.Include(r => r.Goals)
            .FirstOrDefaultAsync(r => r.Id == reviewId && r.CompanyId == actor.CompanyId && r.EmployeeId == emp.Id, ct)
            ?? throw new NotFoundException("Performance review not found.");
        var cycle = await db.PerformanceCycles.AsNoTracking().FirstAsync(c => c.Id == review.CycleId, ct);

        return await ApplySelfAssessmentCoreAsync(actor.CompanyId, review, cycle, input, "ess.self_assessment_submitted", ct);
    }
}
