using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

public enum YearEndClosingStatus { PendingApproval, Posted, Rejected, Reversed }

/// <summary>
/// Transfer of a financial year's profit or loss to retained earnings. When posted it creates one system journal per branch, dated on
/// the last day of the year (source type <see cref="SourceType"/>), that brings every income and expense ledger of that branch to zero
/// for the year. Requested by one user and, where the company requires journal approval, approved by another.
/// </summary>
public class YearEndClosing : Entity, ICompanyOwned
{
    public const string SourceType = "YearEndClosing";

    public Guid CompanyId { get; set; }
    public Guid FinancialYearId { get; set; }
    public Guid RetainedEarningsAccountId { get; set; }
    public YearEndClosingStatus Status { get; set; }
    /// <summary>Net profit (negative for a loss) transferred, computed when posted.</summary>
    public decimal Amount { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public string? RejectionReason { get; set; }
    public string? ReversalReason { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public uint Version { get; set; }
}
