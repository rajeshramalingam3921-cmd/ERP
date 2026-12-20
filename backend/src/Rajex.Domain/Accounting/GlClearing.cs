using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

public enum GlClearingStatus { Active, Reversed }

/// <summary>
/// Open-item clearing of a balance-sheet ledger (suspense, clearing, advances, deposits): a set of posted journal lines on one account whose
/// debits and credits net to zero is marked as cleared. What is left uncleared explains the account's balance. Nothing is posted; a clearing
/// can be undone (reversed) with a reason, which opens its lines again.
/// </summary>
public class GlClearing : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid AccountId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly ClearingDate { get; set; }
    public GlClearingStatus Status { get; set; }
    /// <summary>Total debits cleared (equals total credits).</summary>
    public decimal Amount { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? ReversedBy { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public string? ReversalReason { get; set; }
    public List<GlClearingLine> Lines { get; set; } = [];
}

public class GlClearingLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClearingId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid JournalLineId { get; set; }
    /// <summary>Debit − credit of the journal line.</summary>
    public decimal Amount { get; set; }
    /// <summary>True while the clearing is active; one journal line is in at most one active clearing (unique index).</summary>
    public bool Active { get; set; } = true;
}
