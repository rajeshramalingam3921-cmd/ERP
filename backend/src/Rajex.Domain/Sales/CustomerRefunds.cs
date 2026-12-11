using Rajex.Domain.Purchasing;

namespace Rajex.Domain.Sales;

public enum RefundSource { Receipt, CreditNote }
public enum RefundStatus { Draft, PendingApproval, Posted, Cancelled }

/// <summary>
/// Money paid back to a customer out of an unapplied receipt (advance or overpayment) or a credit note: Dr customer receivable /
/// Cr bank or cash. It can never exceed what is left of its source, nor the customer's credit balance.
/// </summary>
public class CustomerRefund : SalesDocument
{
    public DateOnly RefundDate { get; set; }
    public RefundSource Source { get; set; }
    public Guid? CustomerReceiptId { get; set; }
    public Guid? CustomerNoteId { get; set; }
    /// <summary>Bank or cash ledger the money is paid from.</summary>
    public Guid PaidFromAccountId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode Mode { get; set; }
    public string? Reference { get; set; }
    public RefundStatus Status { get; set; }
    public Guid? JournalId { get; set; }
}
