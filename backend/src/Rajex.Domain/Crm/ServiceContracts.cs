using Rajex.Domain.Common;

namespace Rajex.Domain.Crm;

public enum ServiceContractKind { Warranty, Amc, ComprehensiveAmc }
public enum ServiceContractStatus { Draft, Active, Cancelled }

/// <summary>
/// A warranty or annual maintenance contract (AMC) for a customer: the period, the visits included and, optionally, the items and serial numbers covered.
/// The contract value is for reference; the customer is billed through a sales invoice.
/// </summary>
public class ServiceContract : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid CustomerId { get; set; }
    public ServiceContractKind Kind { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public decimal ContractValue { get; set; }
    /// <summary>Preventive or on-call visits included; null means unlimited.</summary>
    public int? VisitsIncluded { get; set; }
    /// <summary>Promised response time for a complaint, in hours.</summary>
    public int? ResponseHours { get; set; }
    public ServiceContractStatus Status { get; set; }
    public Guid? ActivatedBy { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public string? CancelReason { get; set; }
    public Guid? RenewedFromId { get; set; }
    public string? Notes { get; set; }
    public uint Version { get; set; }
    public List<ServiceContractItem> Items { get; set; } = [];
}

/// <summary>An item, or one serial number of it, that the contract covers. A contract with no lines covers all the customer's equipment.</summary>
public class ServiceContractItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ServiceContractId { get; set; }
    public Guid ItemId { get; set; }
    public string? SerialNumber { get; set; }
}
