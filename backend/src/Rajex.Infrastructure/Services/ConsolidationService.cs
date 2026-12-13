using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record EliminationEntry(string AccountCode, decimal Amount, string? Description);
public record ConsolidationRequest(IReadOnlyList<Guid> CompanyIds, string ReportType, DateOnly From, DateOnly To,
    IReadOnlyList<EliminationEntry>? Eliminations = null);
public record ConsolidatedCompanyHeader(Guid Id, string Code, string Name);
public record ConsolidatedRow(string AccountCode, string AccountName, AccountType Type,
    IReadOnlyDictionary<Guid, decimal> ByCompany, decimal CombinedTotal, decimal Elimination, decimal ConsolidatedNet);
public record ConsolidationReport(string ReportType, DateOnly From, DateOnly To,
    IReadOnlyList<ConsolidatedCompanyHeader> Companies, IReadOnlyList<ConsolidatedRow> Rows,
    decimal TotalIncome, decimal TotalExpense, decimal NetProfit, decimal TotalAssets, decimal TotalLiabilitiesAndEquity);

/// <summary>
/// SAP Group Reporting / Tally Group Company: Multi-Company Financial Consolidation
/// across companies where the signed-in user holds reports.view, with inter-company elimination support.
/// </summary>
public class ConsolidationService(RajexDbContext db)
{
    public async Task<ConsolidationReport> ConsolidateAsync(Guid userId, ConsolidationRequest req, CancellationToken ct = default)
    {
        if (req.CompanyIds is not { Count: >= 1 })
            throw new BusinessRuleException("consolidation.companies", "Select at least one company to consolidate.");
        if (req.To < req.From)
            throw new BusinessRuleException("consolidation.dates", "'To' date must be on or after 'from' date.");
        var kind = (req.ReportType ?? "ProfitAndLoss").Trim();
        if (kind is not ("TrialBalance" or "ProfitAndLoss" or "BalanceSheet"))
            throw new BusinessRuleException("consolidation.type", "ReportType must be TrialBalance, ProfitAndLoss, or BalanceSheet.");

        var requestedIds = req.CompanyIds.Distinct().ToList();
        var isSystemAdmin = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.IsActive).Select(u => u.IsSystemAdmin).FirstOrDefaultAsync(ct);

        // Enforce strict per-company membership & reports.view permission (or SystemAdmin).
        if (!isSystemAdmin)
        {
            var memberships = await db.UserCompanyRoles.AsNoTracking()
                .Where(uc => uc.UserId == userId && requestedIds.Contains(uc.CompanyId))
                .ToListAsync(ct);
            if (memberships.Select(m => m.CompanyId).Distinct().Count() != requestedIds.Count)
                throw new ForbiddenException("You do not have access to all requested companies.");

            var roleIds = memberships.Select(m => m.RoleId).Distinct().ToList();
            var permittedRoles = (await db.RolePermissions.AsNoTracking()
                .Where(rp => roleIds.Contains(rp.RoleId) && rp.Permission == Permissions.ReportsView)
                .Select(rp => rp.RoleId).ToListAsync(ct)).ToHashSet();
            if (memberships.Any(m => !permittedRoles.Contains(m.RoleId)))
                throw new ForbiddenException("Consolidation requires 'reports.view' permission in every selected company.");
        }

        var companies = await db.Companies.AsNoTracking().Where(c => requestedIds.Contains(c.Id)).OrderBy(c => c.Code).ToListAsync(ct);
        if (companies.Count != requestedIds.Count)
            throw new NotFoundException("One or more requested companies were not found.");

        var headers = companies.Select(c => new ConsolidatedCompanyHeader(c.Id, c.Code, c.Name)).ToList();

        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                where requestedIds.Contains(j.CompanyId) && j.Status == JournalStatus.Posted && !a.IsGroup
                select new { j.CompanyId, j.JournalDate, j.SourceType, a.Code, a.Name, a.Type, l.Debit, l.Credit };

        q = kind switch
        {
            "ProfitAndLoss" => q.Where(x => x.SourceType != "YearEndClosing" && x.JournalDate >= req.From && x.JournalDate <= req.To
                && (x.Type == AccountType.Income || x.Type == AccountType.Expense)),
            "BalanceSheet" => q.Where(x => x.JournalDate <= req.To && (x.Type == AccountType.Asset || x.Type == AccountType.Liability || x.Type == AccountType.Equity)),
            _ => q.Where(x => x.JournalDate >= req.From && x.JournalDate <= req.To),
        };

        var grouped = await q.GroupBy(x => new { x.CompanyId, x.Code, x.Name, x.Type })
            .Select(g => new { g.Key.CompanyId, g.Key.Code, g.Key.Name, g.Key.Type, Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .ToListAsync(ct);

        var elimMap = (req.Eliminations ?? [])
            .Where(e => !string.IsNullOrWhiteSpace(e.AccountCode))
            .GroupBy(e => e.AccountCode.Trim().ToUpperInvariant())
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        // Merge across companies by account Code (standard chart-of-accounts consolidation key).
        var rows = new List<ConsolidatedRow>();
        foreach (var g in grouped.GroupBy(x => x.Code.ToUpperInvariant()).OrderBy(x => x.Key))
        {
            var first = g.First();
            var byCo = headers.ToDictionary(h => h.Id, _ => 0m);
            foreach (var item in g)
            {
                var natural = item.Type is AccountType.Asset or AccountType.Expense
                    ? (item.Debit - item.Credit)
                    : (item.Credit - item.Debit);
                byCo[item.CompanyId] += natural;
            }
            var combined = byCo.Values.Sum();
            var elim = elimMap.GetValueOrDefault(g.Key, 0m);
            var net = combined + elim;
            if (combined == 0 && elim == 0) continue;
            rows.Add(new(first.Code, first.Name, first.Type, byCo, combined, elim, net));
        }

        // For Balance Sheet, also compute current-period retained net profit across selected companies so Assets == Liabilities + Equity.
        decimal totalIncome = rows.Where(r => r.Type == AccountType.Income).Sum(r => r.ConsolidatedNet);
        decimal totalExpense = rows.Where(r => r.Type == AccountType.Expense).Sum(r => r.ConsolidatedNet);
        decimal netProfit = totalIncome - totalExpense;

        if (kind == "BalanceSheet")
        {
            var pnl = await (from l in db.JournalLines.AsNoTracking()
                             join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                             join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                             where requestedIds.Contains(j.CompanyId) && j.Status == JournalStatus.Posted && j.JournalDate <= req.To
                                   && (a.Type == AccountType.Income || a.Type == AccountType.Expense)
                             group new { a.Type, l.Debit, l.Credit } by j.CompanyId into g
                             select new
                             {
                                 CompanyId = g.Key,
                                 Profit = g.Where(x => x.Type == AccountType.Income).Sum(x => x.Credit - x.Debit)
                                        - g.Where(x => x.Type == AccountType.Expense).Sum(x => x.Debit - x.Credit),
                             }).ToListAsync(ct);
            var profitByCo = headers.ToDictionary(h => h.Id, h => pnl.FirstOrDefault(p => p.CompanyId == h.Id)?.Profit ?? 0m);
            var profitTotal = profitByCo.Values.Sum();
            if (profitTotal != 0)
            {
                rows.Add(new("3999", "Current Period Profit / (Loss)", AccountType.Equity, profitByCo, profitTotal, 0m, profitTotal));
                netProfit = profitTotal;
            }
        }

        var totalAssets = rows.Where(r => r.Type == AccountType.Asset).Sum(r => r.ConsolidatedNet);
        var totalLiabEq = rows.Where(r => r.Type is AccountType.Liability or AccountType.Equity).Sum(r => r.ConsolidatedNet);

        return new(kind, req.From, req.To, headers, rows, totalIncome, totalExpense, netProfit, totalAssets, totalLiabEq);
    }
}
