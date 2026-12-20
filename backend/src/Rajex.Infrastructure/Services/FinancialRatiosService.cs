using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record FinancialRatio(string Key, string Group, string Name, decimal? Value, string Unit, string Formula, decimal Numerator, decimal Denominator,
    string? Note = null);
public record RatioBasis(decimal CurrentAssets, decimal CashAndBank, decimal Inventory, decimal Receivables, decimal CurrentLiabilities, decimal Payables,
    decimal Debt, decimal Equity, decimal TotalAssets, decimal Revenue, decimal CostOfGoodsSold, decimal NetProfit, decimal CreditPurchases, int PeriodDays);
public record FinancialRatios(DateOnly From, DateOnly To, Guid? BranchId, IReadOnlyList<FinancialRatio> Ratios, RatioBasis Basis);

/// <summary>
/// Standard financial ratios from the ledger: the balance sheet as at the period end and the profit and loss for the period.
/// Current vs non-current follows each account's cash-flow category (the same setting the cash-flow statement uses): balance-sheet
/// accounts in Operating are working capital, Investing assets are non-current, and Financing liabilities are borrowings (debt).
/// Long-term loans therefore need their account set to Financing. A ratio whose denominator is zero is shown as not available, never as 0.
/// </summary>
public class FinancialRatiosService(RajexDbContext db, ReportService reports)
{
    private static readonly AccountSubtype[] InventorySubtypes =
        [AccountSubtype.Inventory, AccountSubtype.WorkInProgress, AccountSubtype.GoodsInTransit, AccountSubtype.JobWorkStock];

    public async Task<FinancialRatios> RatiosAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a period of up to a year.");
        if (branchId is { } b && !actor.CanAccessBranch(b)) throw new ForbiddenException("You do not have access to this branch.");

        var bs = await reports.BalanceSheetAsync(actor, to, branchId, ct);
        var pl = await reports.ProfitAndLossAsync(actor, from, to, branchId, ct);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).ToDictionaryAsync(a => a.Id, ct);
        var fixedAssets = (await db.AssetCategories.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId)
            .Select(c => new { c.AssetAccountId, c.AccumulatedDepreciationAccountId }).ToListAsync(ct))
            .SelectMany(x => new[] { x.AssetAccountId, x.AccumulatedDepreciationAccountId }).ToHashSet();
        CashFlowCategory Category(Account a) => a.CashFlowCategory
            ?? (a.Type == AccountType.Equity ? CashFlowCategory.Financing : fixedAssets.Contains(a.Id) ? CashFlowCategory.Investing : CashFlowCategory.Operating);
        bool Is(StatementLine l, Func<Account, bool> f) => accounts.TryGetValue(l.AccountId, out var a) && f(a);

        var currentAssets = bs.Assets.Where(l => Is(l, a => Category(a) == CashFlowCategory.Operating)).Sum(l => l.Amount);
        var cash = bs.Assets.Where(l => Is(l, a => a.Subtype is AccountSubtype.Cash or AccountSubtype.Bank)).Sum(l => l.Amount);
        var inventory = bs.Assets.Where(l => Is(l, a => InventorySubtypes.Contains(a.Subtype))).Sum(l => l.Amount);
        var receivables = bs.Assets.Where(l => Is(l, a => a.Subtype == AccountSubtype.Receivable)).Sum(l => l.Amount);
        var currentLiabilities = bs.Liabilities.Where(l => Is(l, a => Category(a) == CashFlowCategory.Operating)).Sum(l => l.Amount);
        var payables = bs.Liabilities.Where(l => Is(l, a => a.Subtype == AccountSubtype.Payable)).Sum(l => l.Amount);
        var debt = bs.Liabilities.Where(l => Is(l, a => Category(a) == CashFlowCategory.Financing)).Sum(l => l.Amount);
        var equity = bs.TotalEquity;
        var revenue = pl.TotalIncome;
        var cogs = pl.Expenses.Where(l => Is(l, a => a.Subtype == AccountSubtype.CostOfGoodsSold)).Sum(l => l.Amount);
        var net = pl.NetProfit;

        var bills = db.SupplierInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SupplierInvoiceStatus.Posted
            && i.PostingDate >= from && i.PostingDate <= to);
        if (branchId is { } br) bills = bills.Where(i => i.BranchId == br);
        else if (actor.BranchScope is { } scope) bills = bills.Where(i => scope.Contains(i.BranchId));
        var purchases = await bills.SumAsync(i => (decimal?)i.TotalAmount, ct) ?? 0m;
        var days = to.DayNumber - from.DayNumber + 1;

        static decimal? Div(decimal n, decimal d, int dp = 2) => d == 0 ? null : Math.Round(n / d, dp, MidpointRounding.AwayFromZero);
        static decimal? Pct(decimal n, decimal d) => d == 0 ? null : Math.Round(n * 100m / d, 2, MidpointRounding.AwayFromZero);
        decimal? Days(decimal bal, decimal flow) => flow == 0 ? null : Math.Round(bal / flow * days, 0, MidpointRounding.AwayFromZero);

        var ratios = new List<FinancialRatio>
        {
            new("current", "Liquidity", "Current ratio", Div(currentAssets, currentLiabilities), "x", "Current assets ÷ current liabilities", currentAssets, currentLiabilities),
            new("quick", "Liquidity", "Quick ratio", Div(currentAssets - inventory, currentLiabilities), "x", "(Current assets − inventory) ÷ current liabilities", currentAssets - inventory, currentLiabilities),
            new("cash", "Liquidity", "Cash ratio", Div(cash, currentLiabilities), "x", "Cash and bank ÷ current liabilities", cash, currentLiabilities),
            new("debt_equity", "Leverage", "Debt to equity", Div(debt, equity), "x", "Borrowings (Financing liabilities) ÷ equity", debt, equity,
                equity < 0 ? "Equity is negative." : null),
            new("equity_ratio", "Leverage", "Equity ratio", Pct(equity, bs.TotalAssets), "%", "Equity ÷ total assets", equity, bs.TotalAssets),
            new("gross_margin", "Profitability", "Gross margin", Pct(revenue - cogs, revenue), "%", "(Income − cost of goods sold) ÷ income", revenue - cogs, revenue),
            new("net_margin", "Profitability", "Net profit margin", Pct(net, revenue), "%", "Net profit ÷ income", net, revenue),
            new("roe", "Profitability", "Return on equity", Pct(net, equity), "%", "Net profit for the period ÷ closing equity (not annualised)", net, equity,
                equity <= 0 ? "Not meaningful when equity is zero or negative." : null),
            new("roa", "Profitability", "Return on assets", Pct(net, bs.TotalAssets), "%", "Net profit for the period ÷ total assets (not annualised)", net, bs.TotalAssets),
            new("debtor_days", "Efficiency", "Debtor days", Days(receivables, revenue), "days", $"Receivables ÷ income × {days} days", receivables, revenue,
                "Receivables include GST; income does not."),
            new("creditor_days", "Efficiency", "Creditor days", Days(payables, purchases), "days", $"Payables ÷ posted supplier bills × {days} days", payables, purchases),
            new("inventory_days", "Efficiency", "Inventory days", Days(inventory, cogs), "days", $"Inventory ÷ cost of goods sold × {days} days", inventory, cogs),
        };
        if (equity <= 0) ratios[3] = ratios[3] with { Value = null };
        if (equity <= 0) ratios[7] = ratios[7] with { Value = null };
        return new FinancialRatios(from, to, branchId, ratios,
            new RatioBasis(currentAssets, cash, inventory, receivables, currentLiabilities, payables, debt, equity, bs.TotalAssets, revenue, cogs, net, purchases, days));
    }
}
