using Rajex.Domain.Common;

namespace Rajex.Domain.Hr;

public enum JobRequisitionStatus { Draft, Submitted, Approved, Open, Closed, Cancelled }
public enum CandidateStage { Applied, Screening, Interview, Offer, Hired, Rejected, Withdrawn }

/// <summary>Manpower / job requisition for recruitment (Module 10.2).</summary>
public class JobRequisition : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public Guid? DepartmentId { get; set; }
    public Guid? DesignationId { get; set; }
    public int Openings { get; set; } = 1;
    public EmploymentType EmploymentType { get; set; } = EmploymentType.Permanent;
    public decimal? BudgetCtcMin { get; set; }
    public decimal? BudgetCtcMax { get; set; }
    public DateOnly? TargetJoinDate { get; set; }
    public string? Justification { get; set; }
    public string? JobDescription { get; set; }
    public JobRequisitionStatus Status { get; set; } = JobRequisitionStatus.Draft;
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public List<CandidateApplication> Candidates { get; set; } = [];
}

/// <summary>Candidate application progressing through screening, interview, offer and conversion to Employee.</summary>
public class CandidateApplication : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid RequisitionId { get; set; }
    public string CandidateName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string? Source { get; set; }
    public decimal? ExperienceYears { get; set; }
    public decimal? ExpectedCtc { get; set; }
    public CandidateStage Stage { get; set; } = CandidateStage.Applied;
    public DateTimeOffset? InterviewAt { get; set; }
    public string? InterviewerName { get; set; }
    public int? InterviewRating { get; set; }
    public string? InterviewFeedback { get; set; }
    public decimal? OfferedCtc { get; set; }
    public DateOnly? OfferedJoinDate { get; set; }
    public string? Notes { get; set; }
    /// <summary>Set once the hired candidate is converted into an Employee record.</summary>
    public Guid? ConvertedEmployeeId { get; set; }
}

public enum PerformanceCycleStatus { Draft, Active, Closed }
public enum PerformanceReviewStatus { GoalSetting, SelfReview, ManagerReview, Completed }

/// <summary>Appraisal cycle (e.g. FY 2026-27 Annual Review) for Module 10.8.</summary>
public class PerformanceCycle : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public PerformanceCycleStatus Status { get; set; } = PerformanceCycleStatus.Draft;
    public string? Notes { get; set; }
}

/// <summary>Individual employee appraisal within a performance cycle, supporting KPI goals, self-assessment and manager review.</summary>
public class PerformanceReview : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid CycleId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid? ReviewerEmployeeId { get; set; }
    public PerformanceReviewStatus Status { get; set; } = PerformanceReviewStatus.GoalSetting;
    public decimal? SelfRating { get; set; }
    public string? SelfComments { get; set; }
    public decimal? ManagerRating { get; set; }
    public string? ManagerComments { get; set; }
    public decimal? FinalRating { get; set; }
    public string? DevelopmentPlan { get; set; }
    public DateTimeOffset? SelfSubmittedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public List<PerformanceGoal> Goals { get; set; } = [];
}

public class PerformanceGoal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReviewId { get; set; }
    public string Title { get; set; } = "";
    public string? Metric { get; set; }
    public decimal WeightPercent { get; set; } = 25;
    public decimal? SelfScore { get; set; }
    public decimal? ManagerScore { get; set; }
    public string? Comments { get; set; }
}
