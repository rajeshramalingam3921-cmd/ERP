using Rajex.Domain.Common;

namespace Rajex.Domain.Ehs;

public enum IncidentKind { Injury, NearMiss, PropertyDamage, Environmental, Fire, Other }
public enum IncidentSeverity { Minor, Moderate, Major, Fatal }
/// <summary>Reported (open) → UnderInvestigation → Closed; or Cancelled (logged in error).</summary>
public enum IncidentStatus { Reported, UnderInvestigation, Closed, Cancelled }

public enum EhsActionSource { Incident, Inspection, Environmental }
public enum EhsActionStatus { Open, Done, Cancelled }

public enum PermitKind { HotWork, ConfinedSpace, WorkAtHeight, Electrical, Excavation, General }
/// <summary>Draft → Requested → Approved (work may start inside the validity window) → Closed; Requested → Rejected; Draft / Requested / Approved → Cancelled.</summary>
public enum PermitStatus { Draft, Requested, Approved, Closed, Rejected, Cancelled }

public enum SafetyInspectionStatus { Draft, Completed, Cancelled }
public enum ChecklistResult { Pass, Fail, NotApplicable }

public enum EnvironmentalCategory { Air, Water, Noise, Waste, Energy, Other }

/// <summary>
/// A safety or environmental incident: an injury, near miss, damage, spill or fire. It is investigated (root cause), corrective actions are
/// tracked in <see cref="EhsAction"/>, and it is closed by someone holding the EHS approval permission once every action is finished.
/// </summary>
public class EhsIncident : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public IncidentKind Kind { get; set; }
    public IncidentSeverity Severity { get; set; }
    public IncidentStatus Status { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateOnly ReportedDate { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string? Location { get; set; }
    public string? ImmediateAction { get; set; }
    /// <summary>The injured (or involved) employee, if any.</summary>
    public Guid? EmployeeId { get; set; }
    public Guid? EquipmentId { get; set; }
    public string? InjuryNature { get; set; }
    public string? BodyPart { get; set; }
    /// <summary>The injury kept the person off work for at least one shift after the day of the incident.</summary>
    public bool LostTime { get; set; }
    public int LostDays { get; set; }
    /// <summary>Must be notified to the authorities under the applicable law; the company decides, the system only records it.</summary>
    public bool Reportable { get; set; }
    public string? AuthorityReference { get; set; }
    public string? RootCause { get; set; }
    public Guid? InvestigationStartedBy { get; set; }
    public DateTimeOffset? InvestigationStartedAt { get; set; }
    public string? ClosureNote { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
}

/// <summary>A corrective or preventive action raised from an incident, a failed inspection item or an environmental exceedance.</summary>
public class EhsAction : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public EhsActionSource Source { get; set; }
    public Guid SourceId { get; set; }
    public string Description { get; set; } = "";
    public string? Owner { get; set; }
    public DateOnly? DueDate { get; set; }
    public EhsActionStatus Status { get; set; }
    public string? Outcome { get; set; }
    public Guid? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public uint Version { get; set; }
}

/// <summary>Permit to work for hazardous work. Approved by someone other than the requester; valid only inside its window.</summary>
public class EhsPermit : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    /// <summary>Assigned when requested.</summary>
    public string? Number { get; set; }
    public PermitKind Kind { get; set; }
    public PermitStatus Status { get; set; }
    public string Location { get; set; } = "";
    public Guid? EquipmentId { get; set; }
    public Guid? WorkOrderId { get; set; }
    public string Description { get; set; } = "";
    public string? Hazards { get; set; }
    public string? Precautions { get; set; }
    public string? Workers { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset ValidTo { get; set; }
    public Guid? RequestedBy { get; set; }
    public DateTimeOffset? RequestedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ApprovalNote { get; set; }
    public string? RejectReason { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string? ClosureNote { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
}

/// <summary>A reusable safety checklist; its items are copied onto every inspection made from it.</summary>
public class EhsChecklist : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<EhsChecklistItem> Items { get; set; } = [];
}

public class EhsChecklistItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChecklistId { get; set; }
    public int LineNo { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>A safety inspection of an area against a checklist. Completing it raises an action for every failed item.</summary>
public class EhsInspection : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public Guid ChecklistId { get; set; }
    public DateOnly InspectionDate { get; set; }
    public string Area { get; set; } = "";
    public string? Inspector { get; set; }
    public SafetyInspectionStatus Status { get; set; }
    public string? Notes { get; set; }
    public Guid? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<EhsInspectionItem> Items { get; set; } = [];
}

public class EhsInspectionItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InspectionId { get; set; }
    public int LineNo { get; set; }
    public string Text { get; set; } = "";
    public ChecklistResult? Result { get; set; }
    public string? Remarks { get; set; }
    public Guid? ActionId { get; set; }
}

/// <summary>Something measured for environmental compliance (stack emission, effluent pH, noise, waste…), with optional limits.</summary>
public class EhsParameter : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public EnvironmentalCategory Category { get; set; }
    public string Unit { get; set; } = "";
    public decimal? LowerLimit { get; set; }
    public decimal? UpperLimit { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>
/// One measurement, entered by a person (a lab report, a meter read by hand). Nothing is read from machines or sensors.
/// The limits in force are copied onto the reading so later limit changes do not rewrite history. Readings are corrected by cancelling.
/// </summary>
public class EhsReading : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ParameterId { get; set; }
    public DateOnly ReadingDate { get; set; }
    public decimal Value { get; set; }
    public decimal? LowerLimit { get; set; }
    public decimal? UpperLimit { get; set; }
    public bool Exceeded { get; set; }
    public string? Location { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public Guid? ActionId { get; set; }
    public bool Cancelled { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
}
