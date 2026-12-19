using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record CostCentreAccountLine(Guid AccountId, string AccountCode, string AccountName, AccountType Type, decimal Amount);
public record CostCentrePnlSummary(Guid? CostCentreId, string Code, string Name, bool IsProfitCentre,
    decimal Income, decimal Expense, decimal NetProfit, decimal? MarginPercent, IReadOnlyList<CostCentreAccountLine> Lines);
public record CostCentrePnlReport(DateOnly From, DateOnly To, Guid? BranchId, decimal TotalIncome, decimal TotalExpense, decimal NetProfit,
    IReadOnlyList<CostCentrePnlSummary> CostCentres);

/// <summary>SAP CO-style Cost Centre / Profit Centre P&amp;L reporting reconciled to main P&amp;L totals.</summary>
public class CostCentreReportService(RajexDbContext db)
{
    public async Task<CostCentrePnlReport> ProfitAndLossAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, Guid? costCentreId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (branchId is { } bid) actor.RequireBranch(bid);

        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && !a.IsGroup && (a.Type == AccountType.Income || a.Type == AccountType.Expense))
            .ToDictionaryAsync(a => a.Id, ct);
        var ccs = await db.CostCentres.AsNoTracking()
            .Where(c => c.CompanyId == actor.CompanyId)
            .OrderBy(c => c.Code).ToDictionaryAsync(c => c.Id, ct);

        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                where j.CompanyId == actor.CompanyId
                      && Journal.LedgerStatuses.Contains(j.Status)
                      && j.SourceType != "YearEndClosing"
                      && j.JournalDate >= @from && j.JournalDate <= to
                      && (a.Type == AccountType.Income || a.Type == AccountType.Expense)
                select new { j.BranchId, l.CostCentreId, l.AccountId, l.Debit, l.Credit };

        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (branchId is { } b) q = q.Where(x => x.BranchId == b);
        if (costCentreId is { } cid) q = q.Where(x => x.CostCentreId == cid);

        var grouped = await q.GroupBy(x => new { x.CostCentreId, x.AccountId })
            .Select(g => new { g.Key.CostCentreId, g.Key.AccountId, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToListAsync(ct);

        var summaries = new List<CostCentrePnlSummary>();
        foreach (var g in grouped.GroupBy(x => x.CostCentreId))
        {
            var cc = g.Key is { } id && ccs.TryGetValue(id, out var found) ? found : null;
            var lines = new List<CostCentreAccountLine>();
            decimal inc = 0, exp = 0;
            foreach (var row in g)
            {
                if (!accounts.TryGetValue(row.AccountId, out var acc)) continue;
                var amt = acc.Type == AccountType.Income ? (row.Credit - row.Debit) : (row.Debit - row.Credit);
                if (amt == 0) continue;
                if (acc.Type == AccountType.Income) inc += amt; else exp += amt;
                lines.Add(new(acc.Id, acc.Code, acc.Name, acc.Type, amt));
            }
            if (lines.Count == 0) continue;
            var net = inc - exp;
            decimal? margin = inc > 0 ? Math.Round(net / inc * 100m, 2) : null;
            summaries.Add(new(g.Key, cc?.Code ?? "UNALLOC", cc?.Name ?? "Unallocated (no cost centre)", cc?.IsProfitCentre ?? false,
                inc, exp, net, margin, lines.OrderBy(l => l.Type).ThenBy(l => l.AccountCode).ToList()));
        }

        summaries = summaries.OrderBy(s => s.CostCentreId is null ? 1 : 0).ThenBy(s => s.Code).ToList();
        var ti = summaries.Sum(s => s.Income);
        var te = summaries.Sum(s => s.Expense);
        return new(from, to, branchId, ti, te, ti - te, summaries);
    }
}
