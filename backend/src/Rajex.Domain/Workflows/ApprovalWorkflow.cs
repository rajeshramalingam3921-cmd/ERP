using Rajex.Domain.Common;

namespace Rajex.Domain.Workflows;

public enum ApprovalDecision { Approved, Rejected }

/// <summary>
/// An approval chain: the roles that approve a document of one type one after another, for amounts from <see cref="MinAmount"/> up to and
/// including <see cref="MaxAmount"/>.
/// </summary>
public class ApprovalWorkflow : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>Target document type: Journal, PurchaseRequisition, PurchaseOrder, SupplierInvoice, PaymentProposal, SalesOrder, StockAdjustment, ProductionOrder.</summary>
    public string DocumentType { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ApprovalWorkflowStep> Steps { get; set; } = [];
}

public class ApprovalWorkflowStep
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkflowId { get; set; }
    public int StepOrder { get; set; }
    public Guid RoleId { get; set; }
    public string Label { get; set; } = "";
}

/// <summary>
/// One decision in an approval chain. Never changed or deleted (the database refuses it). Whether it still counts is worked out from the
/// chain and the document as they are now.
/// </summary>
public class DocumentApprovalRecord : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public Guid WorkflowId { get; set; }
    public int StepOrder { get; set; }
    public Guid RoleId { get; set; }
    /// <summary>What the step was called when it was decided. Null in entries from before chains decided on documents: those never count.</summary>
    public string? Label { get; set; }
    public Guid DecidedBy { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public ApprovalDecision Decision { get; set; }
    public string? Comment { get; set; }
}

/// <summary>Out-of-office approval delegation from one active user to another within a company, for a date window and optional document type.</summary>
public class ApprovalDelegation : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid DelegatorUserId { get; set; }
    public Guid DelegateUserId { get; set; }
    /// <summary>Null covers every chained document type; otherwise one supported DocumentType.</summary>
    public string? DocumentType { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }
    public string? Reason { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
}
