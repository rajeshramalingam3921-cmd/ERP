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

public enum VehicleStatus { Active, Maintenance, Inactive }

/// <summary>Company-owned or carrier-operated vehicle with permit, insurance and fitness expiry tracking.</summary>
public class Vehicle : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string RegistrationNo { get; set; } = "";
    public string VehicleType { get; set; } = "Truck";
    public decimal? CapacityKg { get; set; }
    public bool OwnFleet { get; set; } = true;
    public Guid? CarrierId { get; set; }
    public string? DriverName { get; set; }
    public string? DriverPhone { get; set; }
    public DateOnly? PermitExpiry { get; set; }
    public DateOnly? InsuranceExpiry { get; set; }
    public DateOnly? FitnessExpiry { get; set; }
    public VehicleStatus Status { get; set; } = VehicleStatus.Active;
    public string? Notes { get; set; }
}

public enum TripStatus { Planned, Dispatched, Completed, Cancelled }

/// <summary>Route and trip sheet linking a vehicle, driver, stops, odometer readings, expenses and shipments.</summary>
public class TripSheet : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public Guid? VehicleId { get; set; }
    public Guid? CarrierId { get; set; }
    public string? DriverName { get; set; }
    public string? DriverPhone { get; set; }
    public DateOnly PlannedDate { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string Origin { get; set; } = "";
    public string Destination { get; set; } = "";
    public string? RouteStops { get; set; }
    public decimal? OdometerStart { get; set; }
    public decimal? OdometerEnd { get; set; }
    public decimal FuelCost { get; set; }
    public decimal TollAndOtherCost { get; set; }
    public string? DelayNotes { get; set; }
    public TripStatus Status { get; set; } = TripStatus.Planned;
    public List<TripShipment> Shipments { get; set; } = [];
}

public class TripShipment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TripSheetId { get; set; }
    public Guid ShipmentId { get; set; }
}
