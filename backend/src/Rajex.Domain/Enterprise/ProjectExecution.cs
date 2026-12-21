using Rajex.Domain.Common;

namespace Rajex.Domain.Enterprise;

public enum ProjectTaskStatus { Todo, InProgress, Blocked, Completed, Cancelled }
public enum ProjectPriority { Low, Medium, High, Critical }

/// <summary>Scheduled task within a project and optional WBS element (Module 14.2 & 14.3).</summary>
public class ProjectTask : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? WbsElementId { get; set; }
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public Guid? AssigneeEmployeeId { get; set; }
    public Guid? DependsOnTaskId { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal PlannedHours { get; set; }
    public decimal ActualHours { get; set; }
    public int PercentComplete { get; set; }
    public ProjectPriority Priority { get; set; } = ProjectPriority.Medium;
    public ProjectTaskStatus Status { get; set; } = ProjectTaskStatus.Todo;
}

public enum ProjectRiskKind { Risk, Issue }
public enum ProjectRiskStatus { Open, Mitigating, Escalated, Closed }

/// <summary>Project risk or issue register item with mitigation owner and escalation state (Module 14.6).</summary>
public class ProjectRiskIssue : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public ProjectRiskKind Kind { get; set; } = ProjectRiskKind.Risk;
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public ProjectPriority Severity { get; set; } = ProjectPriority.Medium;
    public int Likelihood { get; set; } = 3;
    public string? MitigationPlan { get; set; }
    public Guid? OwnerEmployeeId { get; set; }
    public DateOnly? DueDate { get; set; }
    public ProjectRiskStatus Status { get; set; } = ProjectRiskStatus.Open;
}

/// <summary>
/// An employee booked to a project for a period at a share of their time (14 Resource Allocations). An employee's active allocations may not
/// add up to more than 100% on any day. Allocations are cancelled with a reason, never deleted.
/// </summary>
public class ProjectAllocation : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid EmployeeId { get; set; }
    public string? Role { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public int Percent { get; set; }
    public string? Notes { get; set; }
    public bool IsCancelled { get; set; }
    public string? CancelReason { get; set; }
    public uint Version { get; set; }
}
