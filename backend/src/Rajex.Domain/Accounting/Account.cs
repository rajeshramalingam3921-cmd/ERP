using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

public enum AccountType { Asset, Liability, Equity, Income, Expense }

/// <summary>Cash-flow statement section of a balance-sheet account.</summary>
public enum CashFlowCategory { Operating, Investing, Financing }

/// <summary>Functional sub-classification used by reports and later modules (receivables, bank reconciliation, …).</summary>
public enum AccountSubtype
{
    None, Cash, Bank, Receivable, Payable, Inventory, TaxInput, TaxOutput, RetainedEarnings, OpeningBalance,
    InputCgst, InputSgst, InputIgst, OutputCgst, OutputSgst, OutputIgst,
    /// <summary>Goods received not invoiced: accrued at receipt, cleared by the supplier invoice.</summary>
    GrniClearing,
    /// <summary>Difference between invoice price and purchase-order price.</summary>
    PurchasePriceVariance,
    /// <summary>Cost of stock items dispatched to customers.</summary>
    CostOfGoodsSold,
    /// <summary>Stock count differences, write-offs and other inventory adjustments.</summary>
    InventoryAdjustment,
    /// <summary>Tax deducted at source from suppliers, payable to the government.</summary>
    TdsPayable,
    /// <summary>Tax deducted at source by customers, claimable against our income tax.</summary>
    TdsReceivable,
    /// <summary>Stock dispatched on a two-step transfer and not yet received.</summary>
    GoodsInTransit,
    /// <summary>Freight, duty and similar charges booked from bills, waiting to be apportioned to stock by landed-cost vouchers.</summary>
    LandedCostClearing,
    /// <summary>Tax collected at source on sales invoices, payable to the government.</summary>
    TcsPayable,
    /// <summary>Manufacturing work in progress: raw materials issued to open production orders.</summary>
    WorkInProgress,
    /// <summary>Realized foreign exchange gain or loss on multi-currency settlements.</summary>
    ForexGainLoss,
    /// <summary>Materials lying with external job-workers / subcontractors (GST Section 143 / ITC-04).</summary>
    JobWorkStock,
}

public class Account : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public AccountType Type { get; set; }
    public AccountSubtype Subtype { get; set; }
    public Guid? ParentId { get; set; }
    /// <summary>Group accounts organise the tree; only non-group (ledger) accounts accept postings.</summary>
    public bool IsGroup { get; set; }
    /// <summary>Created by the system template; cannot be deleted.</summary>
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Description { get; set; }
    /// <summary>Section of the cash-flow statement for a balance-sheet account; null means the default rule (see CashFlowRules).</summary>
    public CashFlowCategory? CashFlowCategory { get; set; }

    public static bool IsDebitNormal(AccountType t) => t is AccountType.Asset or AccountType.Expense;
    public static bool IsBalanceSheet(AccountType t) => t is AccountType.Asset or AccountType.Liability or AccountType.Equity;
}

public class CostCentre : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Profit centres are cost centres that also carry revenue.</summary>
    public bool IsProfitCentre { get; set; }
    /// <summary>The profit centre this cost centre reports to (enterprise controlling).</summary>
    public Guid? ProfitCentreId { get; set; }
    public bool IsActive { get; set; } = true;
}
