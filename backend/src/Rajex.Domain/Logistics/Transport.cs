using Rajex.Domain.Common;

namespace Rajex.Domain.Logistics;

public enum TransportMode { Road, Rail, Air, Sea, Courier }

/// <summary>A transporter or courier the company ships with.</summary>
public class Carrier : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public TransportMode Mode { get; set; }
    /// <summary>GSTIN of a registered transporter (also used as the transporter id on e-way bills).</summary>
    public string? Gstin { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum ShipmentStatus { Planned, InTransit, Delivered, Cancelled }
public enum FreightTerms { Paid, ToPay }

/// <summary>
/// A transport order: one vehicle or consignment carrying one or more dispatched deliveries.
/// Freight is recorded for planning and reporting; the transporter's bill is booked through purchasing.
/// </summary>
public class Shipment : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid CarrierId { get; set; }
    public DateOnly PlannedDate { get; set; }
    public DateOnly ExpectedDeliveryDate { get; set; }
    public string? VehicleNumber { get; set; }
    public string? DriverName { get; set; }
    public string? DriverPhone { get; set; }
    /// <summary>Lorry receipt / AWB / docket number.</summary>
    public string? LrNumber { get; set; }
    public decimal FreightAmount { get; set; }
    public FreightTerms FreightTerms { get; set; }
    public ShipmentStatus Status { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public DateOnly? DeliveredOn { get; set; }
    public string? PodReceivedBy { get; set; }
    public string? PodNote { get; set; }
    public string? CancelReason { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
    public List<ShipmentDelivery> Deliveries { get; set; } = [];
}

public class ShipmentDelivery
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ShipmentId { get; set; }
    public Guid DeliveryId { get; set; }
    /// <summary>False once the shipment is cancelled, so the delivery can go on another shipment.</summary>
    public bool Active { get; set; } = true;
}
