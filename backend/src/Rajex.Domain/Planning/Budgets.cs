using Rajex.Domain.Common;

namespace Rajex.Domain.Planning;

/// <summary>Draft → PendingApproval → Approved; an approved budget is replaced only by approving a revision (it becomes Superseded).</summary>
public enum BudgetStatus { Draft, PendingApproval, Approved, Superseded }

/// <summary>
/// A budget for one financial year, for the whole company (BranchId null) or one branch: monthly amounts per income or expense ledger.
/// Each revision is a new row (Revision 1, 2, …) linked to the one it replaces, so approved figures are never overwritten.
/// </summary>
public class Budget : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid FinancialYearId { get; set; }
    public Guid? BranchId { get; set; }
    public string Name { get; set; } = "";
    public int Revision { get; set; } = 1;
    public Guid? SupersedesId { get; set; }
    public BudgetStatus Status { get; set; }
    public string? Notes { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public uint Version { get; set; }
    public List<BudgetLine> Lines { get; set; } = [];
}

/// <summary>Amount for one ledger and one month (the first day of the month). Income and expense amounts are both entered as positive
/// expected figures in the ledger's natural direction.</summary>
public class BudgetLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BudgetId { get; set; }
    public Guid AccountId { get; set; }
    public DateOnly Month { get; set; }
    public decimal Amount { get; set; }
}
