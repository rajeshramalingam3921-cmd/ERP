using Rajex.Domain.Common;

namespace Rajex.Domain.Manufacturing;

public enum ChangeRequestStatus { Draft, Submitted, Accepted, Rejected, Cancelled }

/// <summary>
/// An engineering change request (ECR, 15): a problem or improvement raised against a product, before any BOM change is designed.
/// Draft → Submitted → Accepted or Rejected by a PLM approver who did not raise it. An accepted request is linked to the engineering change
/// order (ECO) that carries it out.
/// </summary>
public class EngineeringChangeRequest : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid ItemId { get; set; }
    public Guid? BomId { get; set; }
    public string Title { get; set; } = "";
    public string Problem { get; set; } = "";
    public string? ProposedChange { get; set; }
    public EngineeringChangePriority Priority { get; set; }
    public ChangeRequestStatus Status { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? EngineeringChangeId { get; set; }
    public uint Version { get; set; }
}

public enum ProductDesignStatus { InDesign, UnderReview, Released, Obsolete }

/// <summary>
/// A product design record (15): the design of a product at one revision, its specification and the controlled documents (drawings) behind
/// it. InDesign → UnderReview → Released by a PLM approver who did not submit it, or back to InDesign with a reason. Releasing a revision makes
/// the product's earlier released revision Obsolete. A released design is changed only by starting the next revision.
/// </summary>
public class ProductDesign : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public int Revision { get; set; }
    public string Title { get; set; } = "";
    public string? Specification { get; set; }
    public List<Guid> DocumentIds { get; set; } = [];
    public ProductDesignStatus Status { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public string? ReviewNote { get; set; }
    public uint Version { get; set; }
}
