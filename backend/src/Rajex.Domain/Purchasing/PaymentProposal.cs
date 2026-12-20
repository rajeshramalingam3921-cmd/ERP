namespace Rajex.Domain.Purchasing;

public enum PaymentProposalStatus { Draft, PendingApproval, Approved, Executed, Cancelled }

/// <summary>
/// A batch of supplier bills chosen from the due list to be paid together. It is approved once as a whole; executing it creates and posts one
/// supplier payment per supplier (allocated to the chosen bills) in a single transaction, so either every payment posts or none does.
/// </summary>
public class PaymentProposal : PurchaseDocument
{
    public DateOnly ProposalDate { get; set; }
    /// <summary>Date the payments will carry when executed.</summary>
    public DateOnly PaymentDate { get; set; }
    /// <summary>Bills due on or before this date were offered when the proposal was built.</summary>
    public DateOnly DueOnOrBefore { get; set; }
    public Guid PaidFromAccountId { get; set; }
    public PaymentMode Mode { get; set; }
    public PaymentProposalStatus Status { get; set; }
    public DateTimeOffset? ExecutedAt { get; set; }
    public Guid? ExecutedBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public List<PaymentProposalLine> Lines { get; set; } = [];
}

public class PaymentProposalLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProposalId { get; set; }
    public Guid SupplierId { get; set; }
    public Guid SupplierInvoiceId { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Set when the proposal is executed: the payment that settled this bill.</summary>
    public Guid? PaymentId { get; set; }
}
