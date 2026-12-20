using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

public enum JournalStatus { Draft, PendingApproval, Posted, Reversed, Cancelled }
public enum JournalType { Manual, Opening, Reversal, System }

public class Journal : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    /// <summary>Assigned from the branch document sequence when the journal is posted.</summary>
    public string? Number { get; set; }
    public DateOnly JournalDate { get; set; }
    public JournalType Type { get; set; }
    public JournalStatus Status { get; set; }
    public string Narration { get; set; } = "";
    public string? Reference { get; set; }
    /// <summary>Source document that caused this posting, e.g. "ManualJournal", "SalesInvoice".</summary>
    public string SourceType { get; set; } = "ManualJournal";
    public Guid? SourceId { get; set; }
    public Guid? FinancialYearId { get; set; }
    public Guid? PeriodId { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public Guid? ReversalOfId { get; set; }
    public Guid? ReversedById { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public string? RejectionReason { get; set; }
    /// <summary>
    /// Accrual: the date this manual journal is to be reversed. Set on the draft; once posted it is fixed (database guard). The reversal is posted
    /// by an accountant's "run due reversals" action, never silently in the background.
    /// </summary>
    public DateOnly? AutoReverseOn { get; set; }
    /// <summary>Optimistic concurrency token (PostgreSQL xmin).</summary>
    public uint Version { get; set; }
    public List<JournalLine> Lines { get; set; } = [];

    public bool IsEditable => Status == JournalStatus.Draft;
    /// <summary>Posted and reversed journals both affect the ledger (a reversal is a separate offsetting journal).</summary>
    public static readonly JournalStatus[] LedgerStatuses = [JournalStatus.Posted, JournalStatus.Reversed];
}

public class JournalLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JournalId { get; set; }
    public Guid CompanyId { get; set; }
    public int LineNo { get; set; }
    public Guid AccountId { get; set; }
    public Guid? CostCentreId { get; set; }
    /// <summary>Internal order collecting this cost or revenue (must be Released when posted).</summary>
    public Guid? InternalOrderId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Description { get; set; }
    /// <summary>Sub-ledger party (supplier/customer). Required on payables lines so sub-ledgers reconcile to control accounts.</summary>
    public Purchasing.PartyType? PartyType { get; set; }
    public Guid? PartyId { get; set; }
}
