using Rajex.Domain.Common;

namespace Rajex.Domain.Quality;

public enum InspectionOrigin { Incoming, InProcess, Final, Other }
public enum InspectionStatus { Open, Accepted, PartiallyAccepted, Rejected, Cancelled }
public enum CharacteristicKind { Measured, PassFail }
public enum CharacteristicResult { Pending, Pass, Fail }
public enum NcrSeverity { Minor, Major, Critical }
public enum NcrStatus { Open, Closed, Cancelled }
public enum NcrDisposition { None, UseAsIs, Rework, Scrap, ReturnToSupplier }
public enum CapaKind { Corrective, Preventive }
public enum CapaStatus { Open, Done }
public enum GaugeStatus { Active, OutOfCalibration, Retired }

/// <summary>What to check on an item: copied onto every inspection lot for that item.</summary>
public class InspectionPlanCharacteristic
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid ItemId { get; set; }
    public int Sequence { get; set; }
    public string Name { get; set; } = "";
    public CharacteristicKind Kind { get; set; }
    public decimal? LowerLimit { get; set; }
    public decimal? UpperLimit { get; set; }
    public string? Unit { get; set; }
}

/// <summary>A quantity of one item to inspect (from a goods receipt, a production order or ad hoc) and the usage decision taken on it.</summary>
public class InspectionLot : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public InspectionOrigin Origin { get; set; }
    public Guid? GoodsReceiptId { get; set; }
    public Guid? ProductionOrderId { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Where the inspected stock lies; null for in-process lots with no stock behind them.</summary>
    public Guid? WarehouseId { get; set; }
    /// <summary>Quantity of the lot sitting in quality stock until the usage decision.</summary>
    public decimal HeldQuantity { get; set; }
    /// <summary>Created by the system when an inspection-required item was received.</summary>
    public bool Automatic { get; set; }
    /// <summary>Rejected quantity the usage decision moved into blocked stock.</summary>
    public decimal BlockedQuantity { get; set; }
    /// <summary>Rejected quantity later released from blocked stock by quality (use as is or after rework).</summary>
    public decimal ReleasedFromBlocked { get; set; }
    public decimal Quantity { get; set; }
    public decimal SampleSize { get; set; }
    public DateOnly InspectionDate { get; set; }
    public InspectionStatus Status { get; set; }
    public decimal AcceptedQuantity { get; set; }
    public decimal RejectedQuantity { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<InspectionCharacteristic> Characteristics { get; set; } = [];
}

public class InspectionCharacteristic
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LotId { get; set; }
    public int LineNo { get; set; }
    public string Name { get; set; } = "";
    public CharacteristicKind Kind { get; set; }
    public decimal? LowerLimit { get; set; }
    public decimal? UpperLimit { get; set; }
    public string? Unit { get; set; }
    public decimal? MeasuredValue { get; set; }
    public bool? Passed { get; set; }
    public CharacteristicResult Result { get; set; }
    public string? Remarks { get; set; }
}

/// <summary>A non-conformance report: what went wrong, its root cause, what is done with the goods, and the CAPA actions.</summary>
public class NonConformance : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid? InspectionLotId { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? SupplierId { get; set; }
    public decimal? Quantity { get; set; }
    public DateOnly ReportedDate { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public NcrSeverity Severity { get; set; }
    public NcrStatus Status { get; set; }
    public NcrDisposition Disposition { get; set; }
    public string? RootCause { get; set; }
    public string? ClosureNote { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public List<CapaAction> Actions { get; set; } = [];
}

public class CapaAction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NcrId { get; set; }
    public int LineNo { get; set; }
    public CapaKind Kind { get; set; }
    public string Description { get; set; } = "";
    public string? Owner { get; set; }
    public DateOnly? DueDate { get; set; }
    public CapaStatus Status { get; set; }
    public string? Outcome { get; set; }
    public Guid? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>A measuring instrument that must be calibrated at a fixed interval.</summary>
public class Gauge : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Location { get; set; }
    public int IntervalDays { get; set; }
    public DateOnly? LastCalibrated { get; set; }
    public GaugeStatus Status { get; set; }
    public string? Notes { get; set; }
}

public class CalibrationRecord : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid GaugeId { get; set; }
    public DateOnly CalibrationDate { get; set; }
    public bool Passed { get; set; }
    public string? CertificateNo { get; set; }
    public string? PerformedBy { get; set; }
    public string? Notes { get; set; }
}
