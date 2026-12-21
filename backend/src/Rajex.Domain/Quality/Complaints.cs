using Rajex.Domain.Common;

namespace Rajex.Domain.Quality;

public enum ComplaintParty { Customer, Supplier }
public enum ComplaintStatus { Open, Investigating, Resolved, Cancelled }

/// <summary>
/// A quality complaint (8.9) from a customer about what we supplied, or raised by us against a supplier. It is investigated (root cause),
/// may raise a non-conformance for the defective material, and is resolved with what was done for the complainant.
/// </summary>
public class QualityComplaint : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public ComplaintParty Party { get; set; }
    public Guid? CustomerId { get; set; }
    public Guid? SupplierId { get; set; }
    public Guid? ItemId { get; set; }
    /// <summary>The complainant's or our document the complaint is about (invoice, delivery, GRN, batch), as text.</summary>
    public string? Reference { get; set; }
    public DateOnly ReceivedDate { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public NcrSeverity Severity { get; set; }
    public decimal? QuantityAffected { get; set; }
    public ComplaintStatus Status { get; set; }
    public string? RootCause { get; set; }
    public Guid? NonConformanceId { get; set; }
    public string? Resolution { get; set; }
    public DateOnly? ResolvedDate { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
}
