using Rajex.Domain.Common;

namespace Rajex.Domain.Banking;

public enum ContraKind { CashDeposit, CashWithdrawal, BankTransfer, CashTransfer }
public enum ContraStatus { Draft, PendingApproval, Posted, Cancelled }

/// <summary>
/// Money moved between the company's own cash and bank ledgers: Dr the receiving ledger / Cr the paying ledger. The kind follows
/// from the two ledgers (cash → bank is a deposit, bank → cash a withdrawal, bank → bank a transfer).
/// </summary>
public class ContraVoucher : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public DateOnly VoucherDate { get; set; }
    public ContraKind Kind { get; set; }
    public Guid FromAccountId { get; set; }
    public Guid ToAccountId { get; set; }
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public ContraStatus Status { get; set; }
    public Guid? JournalId { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
}
