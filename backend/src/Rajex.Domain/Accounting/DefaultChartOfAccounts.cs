namespace Rajex.Domain.Accounting;

public record AccountTemplate(string Code, string Name, AccountType Type, string? ParentCode, bool IsGroup, AccountSubtype Subtype = AccountSubtype.None,
    CashFlowCategory? CashFlow = null);

/// <summary>
/// Starter chart of accounts for an Indian business. Companies can add, rename and deactivate accounts afterwards.
/// Tax ledgers are created as plain ledgers; tax computation is part of the GST phase.
/// </summary>
public static class DefaultChartOfAccounts
{
    public static readonly IReadOnlyList<AccountTemplate> Accounts =
    [
        new("1000", "Assets", AccountType.Asset, null, true),
        new("1100", "Current Assets", AccountType.Asset, "1000", true),
        new("1110", "Cash in Hand", AccountType.Asset, "1100", false, AccountSubtype.Cash),
        new("1120", "Bank Accounts", AccountType.Asset, "1100", true),
        new("1121", "Primary Bank Account", AccountType.Asset, "1120", false, AccountSubtype.Bank),
        new("1130", "Trade Receivables (Sundry Debtors)", AccountType.Asset, "1100", false, AccountSubtype.Receivable),
        new("1140", "Inventory", AccountType.Asset, "1100", false, AccountSubtype.Inventory),
        new("1145", "Goods in Transit", AccountType.Asset, "1100", false, AccountSubtype.GoodsInTransit),
        new("1146", "Landed Cost Clearing", AccountType.Asset, "1100", false, AccountSubtype.LandedCostClearing),
        new("1148", "Work in Progress (Manufacturing)", AccountType.Asset, "1100", false, AccountSubtype.WorkInProgress),
        new("1149", "Stock with Job Worker", AccountType.Asset, "1100", false, AccountSubtype.JobWorkStock),
        new("1150", "Advances and Prepayments", AccountType.Asset, "1100", false),
        new("1160", "GST Input Tax Credit", AccountType.Asset, "1100", true),
        new("1161", "Input CGST", AccountType.Asset, "1160", false, AccountSubtype.InputCgst),
        new("1162", "Input SGST", AccountType.Asset, "1160", false, AccountSubtype.InputSgst),
        new("1163", "Input IGST", AccountType.Asset, "1160", false, AccountSubtype.InputIgst),
        new("1170", "TDS Receivable", AccountType.Asset, "1100", false, AccountSubtype.TdsReceivable),
        new("1200", "Non-Current Assets", AccountType.Asset, "1000", true),
        new("1210", "Property, Plant and Equipment", AccountType.Asset, "1200", false, CashFlow: CashFlowCategory.Investing),
        new("1220", "Accumulated Depreciation", AccountType.Asset, "1200", false, CashFlow: CashFlowCategory.Operating),

        new("2000", "Liabilities", AccountType.Liability, null, true),
        new("2100", "Current Liabilities", AccountType.Liability, "2000", true),
        new("2110", "Trade Payables (Sundry Creditors)", AccountType.Liability, "2100", false, AccountSubtype.Payable),
        new("2120", "GST Output Tax", AccountType.Liability, "2100", true),
        new("2121", "Output CGST", AccountType.Liability, "2120", false, AccountSubtype.OutputCgst),
        new("2122", "Output SGST", AccountType.Liability, "2120", false, AccountSubtype.OutputSgst),
        new("2123", "Output IGST", AccountType.Liability, "2120", false, AccountSubtype.OutputIgst),
        new("2130", "TDS Payable", AccountType.Liability, "2100", false, AccountSubtype.TdsPayable),
        new("2135", "TCS Payable", AccountType.Liability, "2100", false, AccountSubtype.TcsPayable),
        new("2140", "Salaries Payable", AccountType.Liability, "2100", false),
        new("2150", "Other Current Liabilities", AccountType.Liability, "2100", false),
        new("2160", "Goods Received Not Invoiced", AccountType.Liability, "2100", false, AccountSubtype.GrniClearing),
        new("2200", "Non-Current Liabilities", AccountType.Liability, "2000", true),
        new("2210", "Long-term Borrowings", AccountType.Liability, "2200", false, CashFlow: CashFlowCategory.Financing),

        new("3000", "Equity", AccountType.Equity, null, true),
        new("3100", "Share Capital / Owner's Capital", AccountType.Equity, "3000", false),
        new("3200", "Retained Earnings", AccountType.Equity, "3000", false, AccountSubtype.RetainedEarnings),
        new("3300", "Opening Balance Adjustment", AccountType.Equity, "3000", false, AccountSubtype.OpeningBalance),

        new("4000", "Income", AccountType.Income, null, true),
        new("4100", "Sales Revenue", AccountType.Income, "4000", false),
        new("4200", "Service Revenue", AccountType.Income, "4000", false),
        new("4300", "Other Income", AccountType.Income, "4000", false),
        new("4310", "Foreign Exchange Gain / Loss", AccountType.Income, "4000", false, AccountSubtype.ForexGainLoss),
        new("4400", "Interest Income", AccountType.Income, "4000", false),

        new("5000", "Expenses", AccountType.Expense, null, true),
        new("5100", "Cost of Goods Sold", AccountType.Expense, "5000", false, AccountSubtype.CostOfGoodsSold),
        new("5110", "Inventory Adjustments", AccountType.Expense, "5000", false, AccountSubtype.InventoryAdjustment),
        new("5200", "Purchases", AccountType.Expense, "5000", false),
        new("5210", "Purchase Price Variance", AccountType.Expense, "5000", false, AccountSubtype.PurchasePriceVariance),
        new("5300", "Salaries and Wages", AccountType.Expense, "5000", false),
        new("5400", "Rent", AccountType.Expense, "5000", false),
        new("5500", "Utilities", AccountType.Expense, "5000", false),
        new("5600", "Depreciation", AccountType.Expense, "5000", false),
        new("5700", "Bank Charges", AccountType.Expense, "5000", false),
        new("5800", "Office and Administrative Expenses", AccountType.Expense, "5000", false),
        new("5900", "Interest Expense", AccountType.Expense, "5000", false),
    ];
}
