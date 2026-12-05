using Rajex.Domain.Common;

namespace Rajex.Domain.Banking;

/// <summary>
/// A bank statement imported for one bank ledger. Statements of a ledger follow each other: each starts after the previous one
/// ends and opens with its closing balance. Lines never change after import; a statement can be removed only while it is the
/// latest one and none of its lines is matched.
/// </summary>
public class BankStatement : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BankAccountId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal ClosingBalance { get; set; }
    public string? FileName { get; set; }
    /// <summary>SHA-256 of the imported lines, so the same file is not imported twice.</summary>
    public string ContentHash { get; set; } = "";
    public List<BankStatementLine> Lines { get; set; } = [];
}

/// <summary>One transaction on the statement. Amount is from the bank's side of our account: deposits positive, withdrawals negative.</summary>
public class BankStatementLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StatementId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid BankAccountId { get; set; }
    public int LineNo { get; set; }
    public DateOnly TransactionDate { get; set; }
    public string Description { get; set; } = "";
    public string? Reference { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Running balance printed on the statement, when the file has one.</summary>
    public decimal? Balance { get; set; }
}

/// <summary>
/// A reconciliation match: statement lines and bank-ledger journal lines that are the same money. Their totals are equal (checked
/// by the database at commit). A match may hold only journal lines when they cancel out, such as an entry and its reversal.
/// </summary>
public class BankMatch : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BankAccountId { get; set; }
    public decimal Amount { get; set; }
    public bool Suggested { get; set; }
    public List<BankMatchStatementLine> StatementLines { get; set; } = [];
    public List<BankMatchJournalLine> JournalLines { get; set; } = [];
}

public class BankMatchStatementLine
{
    public Guid MatchId { get; set; }
    public Guid StatementLineId { get; set; }
}

public class BankMatchJournalLine
{
    public Guid MatchId { get; set; }
    public Guid JournalLineId { get; set; }
}
