using Rajex.Domain.Common;

namespace Rajex.Domain.Workflows;

public enum ApprovalDecision { Approved, Rejected }

/// <summary>
/// Configurable multi-level approval workflow (SAP-style release strategy) per document type and amount threshold.
/// </summary>
public class ApprovalWorkflow : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>Target document type: Journal, PurchaseOrder, SupplierInvoice, SalesOrder, ProductionOrder.</summary>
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

/// <summary>Immutable log of each approval step recorded on a specific business document.</summary>
public class DocumentApprovalRecord : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public Guid WorkflowId { get; set; }
    public int StepOrder { get; set; }
    public Guid RoleId { get; set; }
    public Guid DecidedBy { get; set; }
    public DateTimeOffset DecidedAt { get; set; }
    public ApprovalDecision Decision { get; set; }
    public string? Comment { get; set; }
}
