using Rajex.Domain.Common;

namespace Rajex.Domain.Crm;

public enum LeadStage { New, Contacted, Qualified, Proposal, Won, Lost }
public enum TicketPriority { Low, Medium, High, Urgent }
public enum TicketStatus { Open, InProgress, Resolved, Closed }

/// <summary>SAP SD / CRM sales lead and opportunity pipeline record.</summary>
public class Lead : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? CompanyName { get; set; }
    public string? ContactName { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? StateCode { get; set; }
    public string? Gstin { get; set; }
    public string? Source { get; set; }
    public LeadStage Stage { get; set; } = LeadStage.New;
    public decimal ExpectedValue { get; set; }
    /// <summary>Win probability 0–100% used for weighted pipeline reporting.</summary>
    public int ProbabilityPercent { get; set; } = 20;
    public DateOnly? ExpectedCloseDate { get; set; }
    public Guid? SalespersonId { get; set; }
    public Guid? CampaignId { get; set; }
    public Guid? ConvertedCustomerId { get; set; }
    public string? LostReason { get; set; }
    public string? Notes { get; set; }
    public List<LeadActivity> Activities { get; set; } = [];
}

public enum CampaignStatus { Planned, Active, Completed, Cancelled }

/// <summary>Marketing or outreach campaign linked to CRM leads for ROI tracking.</summary>
public class CrmCampaign : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Channel { get; set; } = "Direct";
    public string? AudienceSegment { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal Budget { get; set; }
    public decimal ActualSpend { get; set; }
    public CampaignStatus Status { get; set; } = CampaignStatus.Planned;
    public string? Notes { get; set; }
}

public class LeadActivity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LeadId { get; set; }
    public DateTimeOffset ActivityAt { get; set; }
    public string Kind { get; set; } = "Note";
    public string Summary { get; set; } = "";
    public DateOnly? NextFollowUp { get; set; }
    public Guid? LoggedBy { get; set; }
}

/// <summary>After-sales support, AMC, and warranty service ticket linked to a customer and optional item/serial.</summary>
public class ServiceTicket : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public Guid CustomerId { get; set; }
    public Guid? ItemId { get; set; }
    public string? SerialNumber { get; set; }
    public string Subject { get; set; } = "";
    public string? Description { get; set; }
    public string? ContractRef { get; set; }
    /// <summary>The warranty or AMC the ticket is served under, when one covers it.</summary>
    public Guid? ServiceContractId { get; set; }
    public TicketPriority Priority { get; set; } = TicketPriority.Medium;
    public TicketStatus Status { get; set; } = TicketStatus.Open;
    public DateOnly OpenedOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public DateOnly? ResolvedOn { get; set; }
    public string? ResolutionNotes { get; set; }
    public Guid? AssignedToUserId { get; set; }
}
