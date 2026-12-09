using Rajex.Domain.Common;

namespace Rajex.Domain.Tax;

/// <summary>How a customer is treated for GST. Decides the tax head and how documents appear in the outward register.</summary>
public enum CustomerGstTreatment { Registered, Unregistered, Sez, Overseas }

/// <summary>How a supplier is treated for GST. Only registered suppliers may charge GST on their invoices.</summary>
public enum SupplierGstTreatment { Registered, Unregistered, Composition, Overseas }

/// <summary>Who the deductee is; decides which TDS rate applies.</summary>
public enum DeducteeType { IndividualOrHuf, Other }

/// <summary>
/// How a TDS threshold works. FullAmountOnceExceeded: once a single transaction or the year's aggregate crosses the
/// threshold, TDS applies to the whole amount (including earlier amounts of the year not yet subjected to TDS).
/// ExcessOverThreshold: TDS applies only to the part of the year's aggregate above the threshold.
/// </summary>
public enum TdsThresholdMode { FullAmountOnceExceeded, ExcessOverThreshold }

/// <summary>A GST rate the company allows, valid between two dates. Used to validate document lines when enforcement is on.</summary>
public class GstRateSlab : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public decimal Rate { get; set; }
    public string? Description { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
}

/// <summary>A TDS section as configured by the company (for example "194C"). Rates live in dated rows.</summary>
public class TdsSection : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public TdsThresholdMode ThresholdMode { get; set; }
    /// <summary>TDS payable ledger for this section; null uses the company's TdsPayable ledger.</summary>
    public Guid? PayableAccountId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<TdsSectionRate> Rates { get; set; } = [];
    public uint Version { get; set; }
}

/// <summary>Rates and thresholds of a TDS section valid from a date. Percentages carry up to 3 decimals.</summary>
public class TdsSectionRate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TdsSectionId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal RateIndividual { get; set; }
    public decimal RateOther { get; set; }
    /// <summary>Rate when the deductee has no PAN on record.</summary>
    public decimal RateNoPan { get; set; }
    /// <summary>A single transaction above this attracts TDS (FullAmountOnceExceeded only); null = no single-transaction threshold.</summary>
    public decimal? SingleThreshold { get; set; }
    /// <summary>Financial-year aggregate threshold; null = no aggregate threshold.</summary>
    public decimal? AggregateThreshold { get; set; }
}

public enum TdsChallanStatus { Draft, PendingApproval, Posted, Cancelled }

/// <summary>Deposit of deducted TDS with the government: Dr TDS payable / Cr bank.</summary>
public class TdsChallan : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public DateOnly ChallanDate { get; set; }
    public Guid PaidFromAccountId { get; set; }
    /// <summary>Deposit for deductions made in this month (first day of the month).</summary>
    public DateOnly PeriodMonth { get; set; }
    public string? BsrCode { get; set; }
    public string? ChallanSerial { get; set; }
    public decimal Amount { get; set; }
    public TdsChallanStatus Status { get; set; }
    public Guid? JournalId { get; set; }
    public string? Notes { get; set; }
    public string? RejectionReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public List<TdsChallanLine> Lines { get; set; } = [];
    public uint Version { get; set; }
}

public class TdsChallanLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChallanId { get; set; }
    public int LineNo { get; set; }
    public Guid TdsSectionId { get; set; }
    public decimal Amount { get; set; }
}

public enum EInvoiceStatus { None, Active, Cancelled }
public enum EwayBillStatus { None, Active, Cancelled }
public enum GstPortalOperation { GenerateIrn, CancelIrn, GenerateEwayBill, CancelEwayBill }
/// <summary>Rejected: the portal/provider refused the request (data problem). Failed: it could not be reached or answered with an error.</summary>
public enum GstPortalOutcome { Succeeded, Rejected, Failed, NotConfigured }
public enum TransportMode { Road, Rail, Air, Ship }

/// <summary>Every call (or refused attempt) to the e-invoice / e-way bill provider, kept for audit. Holds no credentials.</summary>
public class GstPortalRequest : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid SalesInvoiceId { get; set; }
    public GstPortalOperation Operation { get; set; }
    public GstPortalOutcome Outcome { get; set; }
    public string Provider { get; set; } = "";
    /// <summary>IRN or e-way bill number returned or acted on.</summary>
    public string? Reference { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
    public int DurationMs { get; set; }
}
