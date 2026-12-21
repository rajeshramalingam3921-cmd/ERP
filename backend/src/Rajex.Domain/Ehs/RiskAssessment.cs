using Rajex.Domain.Common;

namespace Rajex.Domain.Ehs;

/// <summary>Draft → Submitted → Approved (in force until its review date) or back to Draft with a reason; Approved → Superseded by a later revision; Draft / Submitted → Cancelled.</summary>
public enum RiskAssessmentStatus { Draft, Submitted, Approved, Superseded, Cancelled }

/// <summary>
/// A hazard identification and risk assessment (HIRA, 16) for an activity or area. Each line rates a hazard by likelihood × severity (1–5 each,
/// so 1–25) before and after controls. A line rated 15 or more must name additional controls and must come down to a lower residual rating.
/// It is approved by an EHS approver who did not submit it.
/// </summary>
public class RiskAssessment : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public string Activity { get; set; } = "";
    public string? Area { get; set; }
    public string? Team { get; set; }
    public DateOnly AssessedOn { get; set; }
    public DateOnly? ReviewDue { get; set; }
    public RiskAssessmentStatus Status { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ReturnReason { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>The approved assessment this one revises; it becomes Superseded when this one is approved.</summary>
    public Guid? RevisionOfId { get; set; }
    public uint Version { get; set; }
    public List<RiskAssessmentLine> Lines { get; set; } = [];
}

public class RiskAssessmentLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AssessmentId { get; set; }
    public int LineNo { get; set; }
    public string Hazard { get; set; } = "";
    public string? Consequence { get; set; }
    public string? ExistingControls { get; set; }
    public int Likelihood { get; set; }
    public int Severity { get; set; }
    public string? AdditionalControls { get; set; }
    public int? ResidualLikelihood { get; set; }
    public int? ResidualSeverity { get; set; }
    public string? Owner { get; set; }
    public DateOnly? TargetDate { get; set; }

    public int Rating => Likelihood * Severity;
    public int? ResidualRating => ResidualLikelihood * ResidualSeverity;
}
