using Rajex.Domain.Common;

namespace Rajex.Domain.Manufacturing;

/// <summary>A superseded version of a BOM: its components and output quantity as they were until the next version.</summary>
public class BomRevision : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BomId { get; set; }
    public int Revision { get; set; }
    public decimal OutputQuantity { get; set; }
    /// <summary>What replaced it: an engineering change number, or "Direct edit".</summary>
    public string SupersededBy { get; set; } = "";
    public Guid? EngineeringChangeId { get; set; }
    public List<BomRevisionLine> Lines { get; set; } = [];
}

public class BomRevisionLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BomRevisionId { get; set; }
    public int LineNo { get; set; }
    public Guid ComponentItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal ScrapPercent { get; set; }
}

public enum EngineeringChangeStatus { Draft, Submitted, Approved, Rejected, Implemented, Cancelled }
public enum EngineeringChangePriority { Normal, Urgent }

/// <summary>
/// Engineering change request/order for one BOM: the proposed components and output quantity, why, and from when.
/// Draft → Submitted → Approved (by someone else) → Implemented, which makes the proposal the BOM's next revision.
/// </summary>
public class EngineeringChange : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid BomId { get; set; }
    /// <summary>The BOM revision the proposal was made against; implementing refuses if the BOM has moved on.</summary>
    public int BaseRevision { get; set; }
    public string Title { get; set; } = "";
    public string Reason { get; set; } = "";
    public EngineeringChangePriority Priority { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public decimal ProposedOutputQuantity { get; set; }
    public EngineeringChangeStatus Status { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? ImplementedBy { get; set; }
    public DateTimeOffset? ImplementedAt { get; set; }
    public int? ResultingRevision { get; set; }
    public uint Version { get; set; }
    public List<EngineeringChangeLine> Lines { get; set; } = [];
}

public class EngineeringChangeLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EngineeringChangeId { get; set; }
    public int LineNo { get; set; }
    public Guid ComponentItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal ScrapPercent { get; set; }
    public string? Notes { get; set; }
}
