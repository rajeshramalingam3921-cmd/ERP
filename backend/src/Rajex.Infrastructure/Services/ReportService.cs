using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record TrialBalanceRow(Guid AccountId, string Code, string Name, AccountType Type, decimal OpeningDebit, decimal OpeningCredit,
    decimal PeriodDebit, decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit);
public record TrialBalance(DateOnly From, DateOnly To, Guid? BranchId, IReadOnlyList<TrialBalanceRow> Rows,
    decimal TotalOpeningDebit, decimal TotalOpeningCredit, decimal TotalPeriodDebit, decimal TotalPeriodCredit,
    decimal TotalClosingDebit, decimal TotalClosingCredit, bool IsBalanced);

public record LedgerEntry(Guid JournalId, string? Number, DateOnly Date, string Narration, string? Description, string SourceType,
    Guid? SourceId, decimal Debit, decimal Credit, decimal Balance);
public record AccountLedger(Guid AccountId, string Code, string Name, AccountType Type, DateOnly From, DateOnly To,
    decimal OpeningBalance, IReadOnlyList<LedgerEntry> Entries, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance);

public record StatementLine(Guid AccountId, string Code, string Name, string? GroupName, decimal Amount);
public record ProfitAndLoss(DateOnly From, DateOnly To, Guid? BranchId, IReadOnlyList<StatementLine> Income, IReadOnlyList<StatementLine> Expenses,
    decimal TotalIncome, decimal TotalExpenses, decimal NetProfit);
public record BalanceSheet(DateOnly AsOf, Guid? BranchId, IReadOnlyList<StatementLine> Assets, IReadOnlyList<StatementLine> Liabilities,
    IReadOnlyList<StatementLine> Equity, decimal RetainedProfitPriorYears, decimal ProfitCurrentYear,
    decimal TotalAssets, decimal TotalLiabilities, decimal TotalEquity, bool IsBalanced);

public record MonthlyTrend(string Month, decimal Income, decimal Expenses);
public record RecentJournal(Guid Id, string? Number, DateOnly Date, string Narration, JournalStatus Status, decimal Amount);
public record Dashboard(DateOnly From, DateOnly To, decimal CashBalance, decimal BankBalance, decimal Receivables, decimal Payables,
    decimal Income, decimal Expenses, decimal NetProfit, int PendingApprovals, int Drafts, IReadOnlyList<MonthlyTrend> Trend,
    IReadOnlyList<RecentJournal> Recent, IReadOnlyList<StatementLine> TopExpenses);

/// <summary>
/// All figures are computed from posted ledger lines (journals in Posted or Reversed status — a reversal is its own
/// offsetting journal). Nothing is cached, so every report reconciles to the ledger by construction.
/// </summary>
public class ReportService(RajexDbContext db)
{
    private record Sum(Guid AccountId, decimal Debit, decimal Credit);

    /// <summary>Which year-end closing journals to leave out: none (trial balance, ledger), all (profit and loss), or one year's (balance sheet).</summary>
    private sealed record ClosingFilter(bool All, Guid? Year)
    {
        public static readonly ClosingFilter None = new(false, null);
        public static readonly ClosingFilter Every = new(true, null);
    }

    private IQueryable<JournalLine> LedgerLines(Actor actor, Guid? branchId, ClosingFilter? closing = null)
    {
        if (branchId is { } b) actor.RequireBranch(b);
        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status));
        if (closing?.All == true) journals = journals.Where(j => j.SourceType != YearEndClosing.SourceType);
        else if (closing?.Year is { } y) journals = journals.Where(j => !(j.SourceType == YearEndClosing.SourceType && j.FinancialYearId == y));
        if (branchId is { } bid) journals = journals.Where(j => j.BranchId == bid);
        else if (actor.BranchScope is { } scope) journals = journals.Where(j => scope.Contains(j.BranchId));
        return from l in db.JournalLines join j in journals on l.JournalId equals j.Id select l;
    }

    private async Task<Dictionary<Guid, Sum>> SumsAsync(Actor actor, Guid? branchId, DateOnly? from, DateOnly? to, CancellationToken ct, ClosingFilter? closing = null)
    {
        var q = from l in LedgerLines(actor, branchId, closing) join j in db.Journals on l.JournalId equals j.Id select new { l, j.JournalDate };
        if (from is { } f) q = q.Where(x => x.JournalDate >= f);
        if (to is { } t) q = q.Where(x => x.JournalDate <= t);
        return await q.GroupBy(x => x.l.AccountId)
            .Select(g => new Sum(g.Key, g.Sum(x => x.l.Debit), g.Sum(x => x.l.Credit)))
            .ToDictionaryAsync(s => s.AccountId, ct);
    }

    private Task<List<Account>> AccountsAsync(Guid companyId, CancellationToken ct) =>
        db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId).OrderBy(a => a.Code).ToListAsync(ct);

    private static (decimal Dr, decimal Cr) Split(decimal net) => net >= 0 ? (net, 0m) : (0m, -net);

    public async Task<TrialBalance> TrialBalanceAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var accounts = await AccountsAsync(actor.CompanyId, ct);
        var opening = await SumsAsync(actor, branchId, null, from.AddDays(-1), ct);
        var period = await SumsAsync(actor, branchId, from, to, ct);

        var rows = new List<TrialBalanceRow>();
        foreach (var a in accounts.Where(a => !a.IsGroup))
        {
            var o = opening.GetValueOrDefault(a.Id); var p = period.GetValueOrDefault(a.Id);
            if (o is null && p is null) continue;
            var oNet = (o?.Debit ?? 0) - (o?.Credit ?? 0);
            var (od, oc) = Split(oNet);
            var (cd, cc) = Split(oNet + (p?.Debit ?? 0) - (p?.Credit ?? 0));
            rows.Add(new TrialBalanceRow(a.Id, a.Code, a.Name, a.Type, od, oc, p?.Debit ?? 0, p?.Credit ?? 0, cd, cc));
        }
        decimal S(Func<TrialBalanceRow, decimal> f) => rows.Sum(f);
        var tb = new TrialBalance(from, to, branchId, rows, S(r => r.OpeningDebit), S(r => r.OpeningCredit), S(r => r.PeriodDebit), S(r => r.PeriodCredit),
            S(r => r.ClosingDebit), S(r => r.ClosingCredit), false);
        return tb with { IsBalanced = tb.TotalOpeningDebit == tb.TotalOpeningCredit && tb.TotalPeriodDebit == tb.TotalPeriodCredit && tb.TotalClosingDebit == tb.TotalClosingCredit };
    }

    public async Task<AccountLedger> LedgerAsync(Actor actor, Guid accountId, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == accountId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Account not found.");
        var sign = Account.IsDebitNormal(a.Type) ? 1 : -1;
        var lines = LedgerLines(actor, branchId).Where(l => l.AccountId == accountId);

        var openingQ = from l in lines join j in db.Journals on l.JournalId equals j.Id where j.JournalDate < @from select l.Debit - l.Credit;
        var opening = sign * await openingQ.SumAsync(ct);

        var rows = await (from l in lines join j in db.Journals on l.JournalId equals j.Id
                          where j.JournalDate >= @from && j.JournalDate <= to
                          orderby j.JournalDate, j.PostedAt, l.LineNo
                          select new { j.Id, j.Number, j.JournalDate, j.Narration, l.Description, j.SourceType, j.SourceId, l.Debit, l.Credit })
                         .Take(5000).ToListAsync(ct);
        var balance = opening;
        var entries = rows.Select(r =>
        {
            balance += sign * (r.Debit - r.Credit);
            return new LedgerEntry(r.Id, r.Number, r.JournalDate, r.Narration, r.Description, r.SourceType, r.SourceId, r.Debit, r.Credit, balance);
        }).ToList();
        return new AccountLedger(a.Id, a.Code, a.Name, a.Type, from, to, opening, entries, entries.Sum(e => e.Debit), entries.Sum(e => e.Credit), balance);
    }

    public async Task<ProfitAndLoss> ProfitAndLossAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var accounts = await AccountsAsync(actor.CompanyId, ct);
        var sums = await SumsAsync(actor, branchId, from, to, ct, ClosingFilter.Every);
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        List<StatementLine> Lines(AccountType t, int sign) => accounts
            .Where(a => a.Type == t && !a.IsGroup && sums.ContainsKey(a.Id))
            .Select(a => new StatementLine(a.Id, a.Code, a.Name, a.ParentId is { } p ? names.GetValueOrDefault(p) : null, sign * (sums[a.Id].Debit - sums[a.Id].Credit)))
            .Where(l => l.Amount != 0).ToList();
        var income = Lines(AccountType.Income, -1);
        var expenses = Lines(AccountType.Expense, 1);
        var ti = income.Sum(l => l.Amount); var te = expenses.Sum(l => l.Amount);
        return new ProfitAndLoss(from, to, branchId, income, expenses, ti, te, ti - te);
    }

    public async Task<BalanceSheet> BalanceSheetAsync(Actor actor, DateOnly asOf, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var accounts = await AccountsAsync(actor.CompanyId, ct);
        // The year's own closing entry is left out so its profit shows as current-year profit; earlier years' closings are in retained earnings.
        var fy = await db.FinancialYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == actor.CompanyId && f.StartDate <= asOf && f.EndDate >= asOf, ct);
        var closing = new ClosingFilter(false, fy?.Id);
        var sums = await SumsAsync(actor, branchId, null, asOf, ct, closing);
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        decimal Net(Account a) => sums.TryGetValue(a.Id, out var s) ? s.Debit - s.Credit : 0;
        List<StatementLine> Lines(AccountType t, int sign) => accounts
            .Where(a => a.Type == t && !a.IsGroup && Net(a) != 0)
            .Select(a => new StatementLine(a.Id, a.Code, a.Name, a.ParentId is { } p ? names.GetValueOrDefault(p) : null, sign * Net(a))).ToList();

        // Unclosed profit: income/expense balances not yet transferred to retained earnings.
        var yearStart = fy?.StartDate ?? asOf;
        var priorSums = await SumsAsync(actor, branchId, null, yearStart.AddDays(-1), ct, closing);
        decimal PnlNet(Dictionary<Guid, Sum> s) => -accounts.Where(a => a.Type is AccountType.Income or AccountType.Expense)
            .Sum(a => s.TryGetValue(a.Id, out var x) ? x.Debit - x.Credit : 0);
        var totalPnl = PnlNet(sums);
        var prior = PnlNet(priorSums);

        var assets = Lines(AccountType.Asset, 1);
        var liabilities = Lines(AccountType.Liability, -1);
        var equity = Lines(AccountType.Equity, -1);
        var ta = assets.Sum(l => l.Amount); var tl = liabilities.Sum(l => l.Amount);
        var te = equity.Sum(l => l.Amount) + totalPnl;
        return new BalanceSheet(asOf, branchId, assets, liabilities, equity, prior, totalPnl - prior, ta, tl, te, ta == tl + te);
    }

    public async Task<Dashboard> DashboardAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var accounts = await AccountsAsync(actor.CompanyId, ct);
        var cumulative = await SumsAsync(actor, branchId, null, to, ct);
        decimal Balance(AccountSubtype st, int sign) => accounts.Where(a => a.Subtype == st)
            .Sum(a => cumulative.TryGetValue(a.Id, out var s) ? sign * (s.Debit - s.Credit) : 0);

        var pnl = await ProfitAndLossAsync(actor, from, to, branchId, ct);

        // Monthly income/expense trend for the selected range (max 24 months).
        var types = accounts.Where(a => a.Type is AccountType.Income or AccountType.Expense).ToDictionary(a => a.Id, a => a.Type);
        var monthly = await (from l in LedgerLines(actor, branchId, ClosingFilter.Every) join j in db.Journals on l.JournalId equals j.Id
                             where j.JournalDate >= @from && j.JournalDate <= to
                             group l by new { j.JournalDate.Year, j.JournalDate.Month, l.AccountId } into g
                             select new { g.Key.Year, g.Key.Month, g.Key.AccountId, Net = g.Sum(x => x.Debit - x.Credit) }).ToListAsync(ct);
        var trend = new List<MonthlyTrend>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to && trend.Count < 24; m = m.AddMonths(1))
        {
            var rows = monthly.Where(x => x.Year == m.Year && x.Month == m.Month && types.ContainsKey(x.AccountId)).ToList();
            trend.Add(new MonthlyTrend(m.ToString("MMM yy", System.Globalization.CultureInfo.InvariantCulture),
                -rows.Where(r => types[r.AccountId] == AccountType.Income).Sum(r => r.Net),
                rows.Where(r => types[r.AccountId] == AccountType.Expense).Sum(r => r.Net)));
        }

        var jq = db.Journals.AsNoTracking().Where(j => j.CompanyId == actor.CompanyId);
        if (branchId is { } b) jq = jq.Where(j => j.BranchId == b);
        else if (actor.BranchScope is { } scope) jq = jq.Where(j => scope.Contains(j.BranchId));
        var pending = await jq.CountAsync(j => j.Status == JournalStatus.PendingApproval, ct);
        var drafts = await jq.CountAsync(j => j.Status == JournalStatus.Draft, ct);
        var recent = await jq.Where(j => j.Status != JournalStatus.Cancelled).OrderByDescending(j => j.CreatedAt).Take(8)
            .Select(j => new RecentJournal(j.Id, j.Number, j.JournalDate, j.Narration, j.Status, j.TotalDebit)).ToListAsync(ct);

        return new Dashboard(from, to, Balance(AccountSubtype.Cash, 1), Balance(AccountSubtype.Bank, 1), Balance(AccountSubtype.Receivable, 1),
            Balance(AccountSubtype.Payable, -1), pnl.TotalIncome, pnl.TotalExpenses, pnl.NetProfit, pending, drafts, trend, recent,
            pnl.Expenses.OrderByDescending(e => e.Amount).Take(5).ToList());
    }
}
