using Rajex.Domain.Common;

namespace Rajex.Domain.Enterprise;

// -------------------- Job Work / Subcontracting (GST Section 143 / ITC-04) --------------------

public enum JobWorkStatus { Draft, Dispatched, PartiallyReceived, Completed, Cancelled }
public enum JobWorkMaterialKind { Input, CapitalGoods }

public class JobWorkOrder : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public Guid SupplierId { get; set; }
    public Guid SourceWarehouseId { get; set; }
    public Guid TargetWarehouseId { get; set; }
    public Guid FinishedItemId { get; set; }
    public decimal PlannedOutputQty { get; set; }
    public decimal ReceivedOutputQty { get; set; }
    public DateOnly DispatchDate { get; set; }
    public JobWorkMaterialKind MaterialKind { get; set; } = JobWorkMaterialKind.Input;
    /// <summary>Statutory GST Sec 143 return deadline: 1 year for inputs, 3 years for capital goods.</summary>
    public DateOnly StatutoryReturnBy { get; set; }
    public JobWorkStatus Status { get; set; } = JobWorkStatus.Draft;
    public Guid? DispatchJournalId { get; set; }
    public decimal TotalDispatchedCost { get; set; }
    public decimal TotalReceivedCost { get; set; }
    public decimal TotalProcessingCharges { get; set; }
    public Guid? ProcessingExpenseAccountId { get; set; }
    public string? Notes { get; set; }
    public List<JobWorkIssueLine> Lines { get; set; } = [];
    public List<JobWorkReceipt> Receipts { get; set; } = [];
}

public class JobWorkIssueLine : Entity
{
    public Guid JobWorkOrderId { get; set; }
    public int LineNo { get; set; }
    public Guid ItemId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public string? Notes { get; set; }
}

public class JobWorkReceipt : Entity
{
    public Guid JobWorkOrderId { get; set; }
    public string ReceiptNumber { get; set; } = "";
    public DateOnly ReceiptDate { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal ScrapQuantity { get; set; }
    public decimal ProcessingCharges { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public Guid? JournalId { get; set; }
    public string? Notes { get; set; }
}

// -------------------- Project / Job Costing --------------------

public enum ProjectStatus { Planned, Active, OnHold, Completed, Cancelled }

public class Project : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? CustomerId { get; set; }
    public Guid? CostCentreId { get; set; }
    public ProjectStatus Status { get; set; } = ProjectStatus.Active;
    public DateOnly StartDate { get; set; }
    public DateOnly? TargetEndDate { get; set; }
    public DateOnly? ActualEndDate { get; set; }
    public decimal ContractValue { get; set; }
    public decimal BudgetCost { get; set; }
    public string? Notes { get; set; }
    public List<ProjectMilestone> Milestones { get; set; } = [];
}

public class ProjectMilestone : Entity
{
    public Guid ProjectId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly DueDate { get; set; }
    public decimal BillingAmount { get; set; }
    public bool IsCompleted { get; set; }
    public DateOnly? CompletedOn { get; set; }
    public Guid? SalesInvoiceId { get; set; }
    public string? Notes { get; set; }
}
