using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

public enum VendorReconciliationStatus { Open, Completed, Cancelled }

/// <summary>
/// A supplier's statement of account entered against our payables ledger for that supplier and period. Statement lines are matched to our
/// ledger entries (journal lines on the payables control with this supplier as party); what stays unmatched explains the difference between
/// the balance the supplier claims and our books. Completing freezes it. It never posts anything.
/// </summary>
public class VendorReconciliation : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid SupplierId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    /// <summary>Closing balance on the supplier's statement as at <see cref="ToDate"/>: positive = the supplier says we owe them.</summary>
    public decimal StatementBalance { get; set; }
    public string? Notes { get; set; }
    public VendorReconciliationStatus Status { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedBy { get; set; }
    public string? IdempotencyKey { get; set; }
    public List<VendorStatementLine> Lines { get; set; } = [];
}

/// <summary>
/// One line of the supplier's statement, as the supplier shows it: Debit = they billed us (raises what we owe), Credit = payment or
/// credit note they recorded (lowers it). MatchedJournalLineId is our ledger entry it corresponds to; ManualMatch marks a user's choice,
/// which re-matching keeps.
/// </summary>
public class VendorStatementLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReconciliationId { get; set; }
    public int LineNo { get; set; }
    public DateOnly Date { get; set; }
    public string? Reference { get; set; }
    public string? Description { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public Guid? MatchedJournalLineId { get; set; }
    public bool ManualMatch { get; set; }
}
