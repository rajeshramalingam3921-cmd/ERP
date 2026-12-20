using Rajex.Domain.Common;

namespace Rajex.Domain.Ehs;

public enum IncidentKind { SafetyIncident, NearMiss, EnvironmentalIncident }
public enum IncidentSeverity { Low, Medium, High, Critical }
public enum IncidentStatus { Reported, UnderInvestigation, ActionAssigned, Closed }

/// <summary>Safety incident, near-miss or environmental incident (Modules 16.1 & 16.2). Confidential injury details are restricted to ehs.approve.</summary>
public class SafetyIncident : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public IncidentKind Kind { get; set; } = IncidentKind.SafetyIncident;
    public DateTimeOffset OccurredAt { get; set; }
    public string Location { get; set; } = "";
    public IncidentSeverity Severity { get; set; } = IncidentSeverity.Medium;
    public bool InjuryReported { get; set; }
    public bool PropertyDamage { get; set; }
    /// <summary>When true, confidential medical/injury notes are redacted unless the caller holds ehs.approve.</summary>
    public bool IsConfidential { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? ConfidentialInjuryDetails { get; set; }
    public string? RootCause { get; set; }
    public string? InvestigationNotes { get; set; }
    public IncidentStatus Status { get; set; } = IncidentStatus.Reported;
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public enum HazardStatus { Open, Controlled, Closed }

/// <summary>Workplace hazard and 5x5 risk assessment matrix record (Module 16.3).</summary>
public class HazardRisk : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Area { get; set; } = "";
    public string Hazard { get; set; } = "";
    public int Likelihood { get; set; } = 3;
    public int Severity { get; set; } = 3;
    public string? Controls { get; set; }
    public int ResidualLikelihood { get; set; } = 2;
    public int ResidualSeverity { get; set; } = 2;
    public DateOnly? ReviewDueDate { get; set; }
    public HazardStatus Status { get; set; } = HazardStatus.Open;
}

public enum SafetyInspectionStatus { Scheduled, Completed, ActionRequired }

/// <summary>Scheduled or completed workplace safety inspection with checklist results (Module 16.4).</summary>
public class SafetyInspection : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Area { get; set; } = "";
    public DateOnly ScheduledDate { get; set; }
    public DateOnly? CompletedDate { get; set; }
    public string? InspectorName { get; set; }
    public string ChecklistJson { get; set; } = "[]";
    public string? Findings { get; set; }
    public bool? Passed { get; set; }
    public SafetyInspectionStatus Status { get; set; } = SafetyInspectionStatus.Scheduled;
}

public enum EhsCapaType { Corrective, Preventive }
public enum EhsCapaStatus { Open, InProgress, VerificationPending, Closed }

/// <summary>EHS Corrective and Preventive Action linked to an incident, hazard or inspection (Module 16.5).</summary>
public class EhsCapa : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public EhsCapaType ActionType { get; set; } = EhsCapaType.Corrective;
    public Guid? IncidentId { get; set; }
    public Guid? InspectionId { get; set; }
    public Guid? HazardId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public DateOnly DueDate { get; set; }
    public IncidentSeverity Priority { get; set; } = IncidentSeverity.Medium;
    public EhsCapaStatus Status { get; set; } = EhsCapaStatus.Open;
    public string? CompletionNotes { get; set; }
    public string? VerificationNotes { get; set; }
    public Guid? VerifiedBy { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }
}

public enum EnvironmentalCategory { Waste, Emissions, Water, HazardousMaterial, SafetyPermit }
public enum PermitStatus { Active, RenewalPending, Expired, Closed }

/// <summary>Environmental compliance permit or monitoring record with expiry tracking (Module 16.7).</summary>
public class EnvironmentalPermit : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string PermitNumber { get; set; } = "";
    public string Name { get; set; } = "";
    public string Authority { get; set; } = "";
    public EnvironmentalCategory Category { get; set; } = EnvironmentalCategory.SafetyPermit;
    public DateOnly IssueDate { get; set; }
    public DateOnly ExpiryDate { get; set; }
    public string? MeasurementSummary { get; set; }
    public PermitStatus Status { get; set; } = PermitStatus.Active;
    public string? Notes { get; set; }
}
