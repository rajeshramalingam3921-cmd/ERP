using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services.Overview;

public record TrialBalanceGroup(AccountType Type, decimal Debit, decimal Credit);
public record AgingBuckets(DateOnly AsOf, decimal NotDue, decimal Days1To30, decimal Days31To60, decimal Days61To90, decimal Over90, decimal Total);
public record DueBill(Guid SupplierInvoiceId, string? Number, string SupplierName, DateOnly DueDate, int DaysOverdue, decimal Outstanding);
/// <summary>Revenue and cost of goods sold as the financial-ratios report classifies them; Other is everything else in the profit and loss
/// (other income less operating and other expenses), so Gross profit + Other = Net profit.</summary>
public record PnlFigures(decimal Revenue, decimal CostOfGoodsSold, decimal GrossProfit, decimal Other, decimal NetProfit, decimal? NetMarginPercent);
public record BudgetPoint(string Month, decimal Actual, decimal? Budget);
/// <summary>State is done, pending or na (not applicable).</summary>
public record CloseStep(string Key, string Label, string State, [property: ServerText] string Detail, string? Link);
public record FinanceOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, DateOnly TrialBalanceFrom, IReadOnlyList<TrialBalanceGroup> TrialBalance,
    decimal TrialBalanceDebit, decimal TrialBalanceCredit, bool TrialBalanceBalanced, AgingBuckets? Payables, AgingBuckets? Receivables,
    IReadOnlyList<DueBill>? PaymentsDue, decimal PaymentsDueTotal, decimal CashBalance, decimal BankBalance, PnlFigures Month, PnlFigures YearToDate,
    DateOnly YearFrom, IReadOnlyList<BudgetPoint> ExpenseVsBudget, bool HasBudget, IReadOnlyList<CloseStep> PeriodClose);

/// <summary>
/// The Finance &amp; Accounting overview. Every figure comes from an existing report run for the chosen month: balance sheet, financial
/// ratios, trial balance, aging, the payment due list, the dashboard trend and budget versus actual. Nothing is estimated.
/// </summary>
public class FinanceOverviewService(RajexDbContext db, ReportService reports, FinancialRatiosService ratios, PurchaseReportService purchaseReports,
    SalesReportService salesReports, PaymentProposalService proposals, BudgetService budgets)
{
    public async Task<FinanceOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);

        // Month-end balance sheet and the month's ratios for each trend month.
        var assets = new List<decimal?>(); var liabilities = new List<decimal?>(); var equity = new List<decimal?>();
        var current = new List<decimal?>(); var profit = new List<decimal?>();
        FinancialRatios? monthRatios = null;
        foreach (var m in p.MonthStarts)
        {
            var end = OverviewSupport.End(m);
            var bs = await reports.BalanceSheetAsync(actor, end, null, ct);
            assets.Add(bs.TotalAssets); liabilities.Add(bs.TotalLiabilities); equity.Add(bs.TotalEquity);
            var r = await ratios.RatiosAsync(actor, m, end, null, ct);
            current.Add(r.Ratios.FirstOrDefault(x => x.Key == "current")?.Value);
            profit.Add(r.Basis.NetProfit);
            monthRatios = r;
        }
        var kpis = new List<Kpi>
        {
            OverviewSupport.FromTrend("assets", "Total assets", "inr", assets, "As at the month end"),
            OverviewSupport.FromTrend("liabilities", "Total liabilities", "inr", liabilities, "As at the month end"),
            OverviewSupport.FromTrend("equity", "Shareholders' equity", "inr", equity, "Includes profit to date"),
            OverviewSupport.FromTrend("current-ratio", "Current ratio", "ratio", current, "Current assets ÷ current liabilities"),
            OverviewSupport.FromTrend("net-profit", "Net profit (month)", "inr", profit),
        };

        // Trial balance from the start of the financial year that holds the month end.
        var fy = await db.FinancialYears.AsNoTracking()
            .FirstOrDefaultAsync(f => f.CompanyId == actor.CompanyId && f.StartDate <= p.To && f.EndDate >= p.To, ct);
        var yearFrom = fy?.StartDate ?? p.From;
        var tb = await reports.TrialBalanceAsync(actor, yearFrom, p.To, null, ct);
        var groups = Enum.GetValues<AccountType>().Select(t => new TrialBalanceGroup(t,
            tb.Rows.Where(r => r.Type == t).Sum(r => r.ClosingDebit), tb.Rows.Where(r => r.Type == t).Sum(r => r.ClosingCredit))).ToList();

        // Aging and dues are as at the month end, or today for the current month.
        var asOf = p.To < today ? p.To : today;
        AgingBuckets? payables = null, receivables = null;
        IReadOnlyList<DueBill>? due = null;
        decimal dueTotal = 0;
        if (actor.Has(Permissions.PurchaseView))
        {
            var a = await purchaseReports.SupplierAgingAsync(actor, asOf, ct);
            payables = new AgingBuckets(asOf, a.TotalNotDue, a.TotalDays1To30, a.TotalDays31To60, a.TotalDays61To90, a.TotalOver90, a.TotalOpenInvoices);
            var bills = await proposals.DueListAsync(actor, today.AddDays(15), null, null, ct);
            dueTotal = bills.Sum(b => b.Outstanding);
            due = bills.Take(8).Select(b => new DueBill(b.SupplierInvoiceId, b.Number, b.SupplierName, b.DueDate, b.DaysOverdue, b.Outstanding)).ToList();
        }
        if (actor.Has(Permissions.SalesView))
        {
            var a = await salesReports.CustomerAgingAsync(actor, asOf, ct);
            receivables = new AgingBuckets(asOf, a.TotalNotDue, a.TotalDays1To30, a.TotalDays31To60, a.TotalDays61To90, a.TotalOver90, a.TotalOpenInvoices);
        }

        var dash = await reports.DashboardAsync(actor, p.MonthStarts[0], p.To, null, ct);
        var ytd = await ratios.RatiosAsync(actor, yearFrom, p.To, null, ct);

        // Expenses by month against the approved budget of the financial year, where one exists.
        var budgetByMonth = new Dictionary<(int, int), decimal>();
        var hasBudget = false;
        if (fy is not null && actor.Has(Permissions.BudgetView))
        {
            var first = p.MonthStarts.First(m => m >= new DateOnly(fy.StartDate.Year, fy.StartDate.Month, 1));
            var bva = await budgets.VersusActualAsync(actor, fy.Id, first, p.From, null, ct);
            hasBudget = bva.Budgets.Count > 0;
            if (hasBudget) foreach (var bm in bva.Months) budgetByMonth[(bm.Month.Year, bm.Month.Month)] = bm.ExpenseBudget;
        }
        var expenseVsBudget = p.MonthStarts.Select((m, i) => new BudgetPoint(p.Months[i], dash.Trend.ElementAtOrDefault(i)?.Expenses ?? 0,
            budgetByMonth.TryGetValue((m.Year, m.Month), out var b) ? b : null)).ToList();

        var close = await PeriodCloseAsync(actor, p, tb.IsBalanced, ct);
        return new FinanceOverview(p, kpis, yearFrom, groups, tb.TotalClosingDebit, tb.TotalClosingCredit, tb.IsBalanced, payables, receivables, due, dueTotal,
            dash.CashBalance, dash.BankBalance, Pnl(monthRatios!.Basis), Pnl(ytd.Basis), yearFrom, expenseVsBudget, hasBudget, close);
    }

    private static PnlFigures Pnl(RatioBasis b)
    {
        var gross = b.Revenue - b.CostOfGoodsSold;
        return new PnlFigures(b.Revenue, b.CostOfGoodsSold, gross, b.NetProfit - gross, b.NetProfit, OverviewSupport.Percent(b.NetProfit, b.Revenue));
    }

    /// <summary>Month-end close steps worked out from the books; nothing here is ticked by hand.</summary>
    private async Task<List<CloseStep>> PeriodCloseAsync(Actor actor, OverviewPeriod p, bool tbBalanced, CancellationToken ct)
    {
        var c = actor.CompanyId;
        var scope = actor.BranchScope;
        var steps = new List<CloseStep>();

        var open = await db.Journals.CountAsync(j => j.CompanyId == c && j.JournalDate >= p.From && j.JournalDate <= p.To
            && (j.Status == JournalStatus.Draft || j.Status == JournalStatus.PendingApproval) && (scope == null || scope.Contains(j.BranchId)), ct);
        steps.Add(new CloseStep("journals", "Post all journals", open == 0 ? "done" : "pending",
            open == 0 ? "No draft or pending journals dated in the month." : $"{open} journal(s) dated in the month are still draft or pending approval.", "journals"));

        var statements = await db.BankStatements.AnyAsync(s => s.CompanyId == c && s.FromDate <= p.To, ct);
        if (!statements) steps.Add(new CloseStep("bank", "Bank reconciliation", "na", "No bank statements have been imported.", "bank"));
        else
        {
            var unmatched = await db.BankStatementLines.CountAsync(l => l.CompanyId == c && l.TransactionDate <= p.To
                && !db.BankMatchStatementLines.Any(m => m.StatementLineId == l.Id), ct);
            steps.Add(new CloseStep("bank", "Bank reconciliation", unmatched == 0 ? "done" : "pending",
                unmatched == 0 ? "Every statement line up to the month end is matched." : $"{unmatched} statement line(s) up to the month end are not matched.", "bank"));
        }

        var hasAssets = await db.FixedAssets.AnyAsync(a => a.CompanyId == c && a.Status == AssetStatus.Capitalised, ct);
        if (!hasAssets) steps.Add(new CloseStep("depreciation", "Fixed asset depreciation", "na", "No capitalised assets.", "depreciation"));
        else
        {
            var run = await db.DepreciationRuns.AsNoTracking().Where(r => r.CompanyId == c && r.Month >= p.From && r.Month <= p.To && r.Status != DepreciationRunStatus.Reversed)
                .OrderByDescending(r => r.Status).Select(r => (DepreciationRunStatus?)r.Status).FirstOrDefaultAsync(ct);
            steps.Add(new CloseStep("depreciation", "Fixed asset depreciation", run == DepreciationRunStatus.Posted ? "done" : "pending",
                run switch { DepreciationRunStatus.Posted => "Depreciation for the month is posted.", DepreciationRunStatus.Draft => "The month's depreciation run is a draft.",
                    _ => "No depreciation run for the month." }, "depreciation"));
        }

        steps.Add(new CloseStep("trial-balance", "Trial balance agrees", tbBalanced ? "done" : "pending",
            tbBalanced ? "Debits equal credits." : "Debits and credits differ; see the trial balance.", "reports/trial-balance"));

        var period = await db.AccountingPeriods.AsNoTracking().Where(x => x.CompanyId == c && x.StartDate <= p.To && x.EndDate >= p.From)
            .OrderBy(x => x.StartDate).ToListAsync(ct);
        if (period.Count == 0) steps.Add(new CloseStep("period", "Close the period", "na", "No accounting period covers this month.", "year-end"));
        else
        {
            var closed = period.All(x => x.Status == PeriodStatus.Closed);
            steps.Add(new CloseStep("period", "Close the period", closed ? "done" : "pending",
                closed ? "The accounting period is closed." : "The accounting period is open.", "year-end"));
        }
        return steps;
    }
}
