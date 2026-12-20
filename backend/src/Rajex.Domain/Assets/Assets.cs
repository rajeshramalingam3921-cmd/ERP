using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;

namespace Rajex.Domain.Assets;

/// <summary>StraightLine: (net book value − residual) spread over the remaining useful life. WrittenDownValue: an annual rate on the net book value.</summary>
public enum DepreciationMethod { StraightLine, WrittenDownValue }

/// <summary>
/// A class of assets. Holds the ledgers and the default book depreciation for new assets, and — kept separate from the books — the
/// tax block's dated written-down-value rates. No statutory rates are built in; the company enters the rates that apply to it.
/// </summary>
public class AssetCategory : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid AssetAccountId { get; set; }
    public Guid AccumulatedDepreciationAccountId { get; set; }
    public Guid DepreciationExpenseAccountId { get; set; }
    public Guid DisposalGainAccountId { get; set; }
    public Guid DisposalLossAccountId { get; set; }
    public DepreciationMethod DefaultMethod { get; set; }
    public int? DefaultUsefulLifeMonths { get; set; }
    public decimal? DefaultWdvRate { get; set; }
    public decimal DefaultResidualPercent { get; set; }
    /// <summary>Tax: additions put to use for fewer days than this in a tax year get half the rate; null = no such rule.</summary>
    public int? TaxHalfRateDaysThreshold { get; set; }
    /// <summary>Tax written-down value of the block brought in from before the system, as at the start of <see cref="TaxOpeningYearStart"/>.</summary>
    public decimal TaxOpeningWdv { get; set; }
    public DateOnly? TaxOpeningYearStart { get; set; }
    public bool IsActive { get; set; } = true;
    public List<AssetCategoryTaxRate> TaxRates { get; set; } = [];
    public uint Version { get; set; }
}

public class AssetCategoryTaxRate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AssetCategoryId { get; set; }
    /// <summary>First day of the tax year from which the rate applies.</summary>
    public DateOnly EffectiveFrom { get; set; }
    public decimal Rate { get; set; }
}

public enum AssetStatus { Draft, Capitalised, Disposed }

/// <summary>
/// A fixed asset. Cost and depreciation history live in <see cref="AssetBookEntry"/> rows; the running totals here are kept in step
/// for quick checks. Depreciation settings may be revised; revisions apply prospectively from the next undepreciated month.
/// </summary>
public class FixedAsset : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid CategoryId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? SerialNumber { get; set; }
    public string? Location { get; set; }
    public Guid? CustodianId { get; set; }
    public Guid? SupplierId { get; set; }
    public DateOnly? AcquisitionDate { get; set; }
    /// <summary>Date put to use; depreciation starts here.</summary>
    public DateOnly? CapitalisationDate { get; set; }
    public decimal Cost { get; set; }
    public decimal AccumulatedDepreciation { get; set; }
    public decimal ResidualValue { get; set; }
    public DepreciationMethod Method { get; set; }
    public int? UsefulLifeMonths { get; set; }
    public decimal? WdvRate { get; set; }
    /// <summary>Last month (first day) whose depreciation is posted; null = none yet.</summary>
    public DateOnly? DepreciatedTo { get; set; }
    /// <summary>Months of useful life already consumed (a part month counts as one).</summary>
    public int MonthsDepreciated { get; set; }
    public AssetStatus Status { get; set; }
    public DateOnly? DisposalDate { get; set; }
    public uint Version { get; set; }
}

public enum AssetTransactionType { Capitalisation, Transfer, Impairment, Disposal, Revision }
public enum AssetTransactionStatus { Pending, Posted, Rejected, Cancelled }

/// <summary>
/// A requested change to an asset, posted when a second person approves it. Fields used depend on the type:
/// Capitalisation — Amount (cost), CreditAccountId (+ supplier party for a payables ledger), OpeningAccumulated/OpeningDepreciatedTo for
/// assets brought in part-depreciated; Transfer — ToBranchId/ToLocation/ToCustodianId (+ ClearingAccountId between branches);
/// Impairment — Amount, ExpenseAccountId; Disposal — Amount (proceeds), ProceedsAccountId (+ customer party for receivables);
/// Revision — new Method/UsefulLifeMonths/WdvRate/ResidualValue from the next undepreciated month.
/// </summary>
public class AssetTransaction : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public AssetTransactionType Type { get; set; }
    public AssetTransactionStatus Status { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Guid? CreditAccountId { get; set; }
    public Guid? ProceedsAccountId { get; set; }
    public Guid? ExpenseAccountId { get; set; }
    public Guid? ClearingAccountId { get; set; }
    public PartyType? PartyType { get; set; }
    public Guid? PartyId { get; set; }
    public decimal OpeningAccumulated { get; set; }
    public DateOnly? OpeningDepreciatedTo { get; set; }
    public int OpeningMonthsDepreciated { get; set; }
    public Guid? ToBranchId { get; set; }
    public string? ToLocation { get; set; }
    public Guid? ToCustodianId { get; set; }
    public bool ClearCustodian { get; set; }
    public DepreciationMethod? Method { get; set; }
    public int? UsefulLifeMonths { get; set; }
    public decimal? WdvRate { get; set; }
    public decimal? ResidualValue { get; set; }
    public string? Notes { get; set; }
    /// <summary>Filled at posting: depreciation charged up to the disposal date, and the gain (positive) or loss.</summary>
    public decimal DepreciationCharged { get; set; }
    public decimal GainLoss { get; set; }
    public List<Guid> JournalIds { get; set; } = [];
    public string? IdempotencyKey { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public uint Version { get; set; }
}

public enum DepreciationRunStatus { Draft, Posted, Reversed }

/// <summary>Book depreciation for the company up to a month, prepared by one user and posted by another (one journal per branch).</summary>
public class DepreciationRun : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public DateOnly Month { get; set; }
    public DepreciationRunStatus Status { get; set; }
    public decimal Total { get; set; }
    public List<Guid> JournalIds { get; set; } = [];
    public string? IdempotencyKey { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public string? ReversalReason { get; set; }
    public List<DepreciationLine> Lines { get; set; } = [];
    public uint Version { get; set; }
}

/// <summary>One asset's depreciation in a run: the months FromMonth..Month (a catch-up when an asset was capitalised in an earlier month).</summary>
public class DepreciationLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DepreciationRunId { get; set; }
    public Guid AssetId { get; set; }
    public Guid BranchId { get; set; }
    public DateOnly FromMonth { get; set; }
    public int Months { get; set; }
    public decimal OpeningNbv { get; set; }
    public decimal Amount { get; set; }
    /// <summary>The asset's values before posting, restored if the run is reversed.</summary>
    public DateOnly? PreviousDepreciatedTo { get; set; }
    public int PreviousMonthsDepreciated { get; set; }
}

public enum AssetBookEntryKind { Capitalisation, OpeningDepreciation, Depreciation, Impairment, Disposal, Reversal }

/// <summary>Append-only history of an asset's cost and accumulated depreciation; the asset register as at any date sums these.</summary>
public class AssetBookEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; set; }
    public DateOnly Date { get; set; }
    public AssetBookEntryKind Kind { get; set; }
    public decimal CostChange { get; set; }
    public decimal DepreciationChange { get; set; }
    public decimal ImpairmentChange { get; set; }
    public string SourceType { get; set; } = "";
    public Guid SourceId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public enum AssetVerificationStatus { Open, Completed, Cancelled }
public enum AssetVerificationResult { Pending, Found, NotFound }
public enum AssetCondition { Good, Damaged, Idle, Obsolete }

/// <summary>
/// Physical verification of fixed assets: a count sheet of the capitalised assets of a branch (optionally one location), snapshotting where
/// each asset should be, who holds it and its book value. Results are recorded line by line; completing it freezes the sheet. Nothing is
/// posted: discrepancies are followed up through the normal asset transactions (transfer, impairment, disposal), each with its own approval.
/// </summary>
public class AssetVerification : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly VerificationDate { get; set; }
    /// <summary>Only assets recorded at this location (null = the whole branch).</summary>
    public string? Location { get; set; }
    public string? Notes { get; set; }
    public AssetVerificationStatus Status { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<AssetVerificationLine> Lines { get; set; } = [];
}

public class AssetVerificationLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VerificationId { get; set; }
    public int LineNo { get; set; }
    public Guid AssetId { get; set; }
    public string? ExpectedLocation { get; set; }
    public Guid? ExpectedCustodianId { get; set; }
    public decimal NetBookValue { get; set; }
    public AssetVerificationResult Result { get; set; }
    public AssetCondition? Condition { get; set; }
    public string? FoundLocation { get; set; }
    public string? Remarks { get; set; }
    public Guid? CheckedBy { get; set; }
    public DateTimeOffset? CheckedAt { get; set; }
}
