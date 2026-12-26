using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record CashFlowLine(Guid AccountId, string Code, string Name, CashFlowCategory Category, bool DefaultRule, decimal Amount);
public record CashAccountMovement(Guid AccountId, string Code, string Name, decimal Opening, decimal Closing);
public record CashFlowDirectRow(string SourceType, string Label, decimal Receipts, decimal Payments, int Journals);
public record CashFlowStatement(DateOnly From, DateOnly To, Guid? BranchId,
    decimal NetProfit, List<CashFlowLine> Operating, decimal OperatingTotal, List<CashFlowLine> Investing, decimal InvestingTotal,
    List<CashFlowLine> Financing, decimal FinancingTotal, decimal NetChange,
    decimal OpeningCash, decimal ClosingCash, List<CashAccountMovement> CashAccounts, bool Reconciles,
    List<CashFlowDirectRow> Direct, decimal DirectReceipts, decimal DirectPayments, string Basis);

/// <summary>
/// Cash flow statement from posted ledger lines. Indirect method: net profit, then the change in every other balance-sheet ledger, in
/// the section set on the ledger or by the default rule. Direct method: each journal's net effect on cash and bank ledgers, grouped by
/// the kind of document that posted it. Both must equal the change in cash and bank balances; <see cref="CashFlowStatement.Reconciles"/>
/// reports whether they do. Year-end closing journals are left out: they move profit to retained earnings and do not touch cash.
/// </summary>
public class CashFlowService(RajexDbContext db)
{
    private const int MaxDays = 732;

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["CustomerReceipt"] = "Receipts from customers",
        ["SupplierPayment"] = "Payments to suppliers",
        ["SalaryPayment"] = "Salary payments",
        ["EmployeeAdvance"] = "Salary advances",
        ["FinalSettlementPayment"] = "Final settlement payments",
        ["TdsChallan"] = "TDS deposited",
        ["AssetTransaction"] = "Fixed asset purchases and sales",
        ["SalesInvoice"] = "Cash sales",
        ["SupplierInvoice"] = "Supplier bills settled in cash",
        ["CustomerNote"] = "Customer credit and debit notes",
        ["CustomerRefund"] = "Refunds to customers",
        ["PayrollRun"] = "Payroll",
        ["ManualJournal"] = "Manual journals",
        ["TallyImport"] = "Tally import",
    };

    public async Task<CashFlowStatement> StatementAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > MaxDays) throw new BusinessRuleException("report.dates", "Choose a period of at most two years.");
        if (branchId is { } b)
        {
            actor.RequireBranch(b);
            if (!await db.Branches.AnyAsync(x => x.Id == b && x.CompanyId == actor.CompanyId, ct)) throw new NotFoundException("Branch not found.");
        }

        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).ToDictionaryAsync(a => a.Id, ct);
        var assetLedgers = (await db.AssetCategories.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).Select(c => c.AssetAccountId).ToListAsync(ct)).ToHashSet();
        var depreciationLedgers = (await db.AssetCategories.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId)
            .Select(c => c.AccumulatedDepreciationAccountId).ToListAsync(ct)).ToHashSet();
        static bool IsCash(Account a) => a.Subtype is AccountSubtype.Cash or AccountSubtype.Bank;

        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && j.SourceType != YearEndClosing.SourceType);
        if (branchId is { } br) journals = journals.Where(j => j.BranchId == br);
        else if (actor.BranchScope is { } scope) journals = journals.Where(j => scope.Contains(j.BranchId));

        var period = await (from l in db.JournalLines join j in journals on l.JournalId equals j.Id
                            where j.JournalDate >= @from && j.JournalDate <= to
                            group l by l.AccountId into g
                            select new { g.Key, Net = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Net, ct);
        var cashIds = accounts.Values.Where(IsCash).Select(a => a.Id).ToList();
        var openingBalances = await (from l in db.JournalLines join j in journals on l.JournalId equals j.Id
                                     where j.JournalDate < @from && cashIds.Contains(l.AccountId)
                                     group l by l.AccountId into g
                                     select new { g.Key, Net = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Net, ct);

        // Indirect method.
        decimal netProfit = 0;
        var lines = new List<CashFlowLine>();
        foreach (var (id, net) in period)
        {
            var a = accounts[id];
            if (a.Type is AccountType.Income or AccountType.Expense) { netProfit -= net; continue; }
            if (IsCash(a) || net == 0) continue;
            var category = a.CashFlowCategory ?? DefaultCategory(a, assetLedgers, depreciationLedgers);
            lines.Add(new CashFlowLine(a.Id, a.Code, a.Name, category, a.CashFlowCategory is null, -net));
        }
        List<CashFlowLine> Section(CashFlowCategory c) => lines.Where(l => l.Category == c).OrderBy(l => l.Code).ToList();
        var operating = Section(CashFlowCategory.Operating);
        var investing = Section(CashFlowCategory.Investing);
        var financing = Section(CashFlowCategory.Financing);
        var operatingTotal = netProfit + operating.Sum(l => l.Amount);
        var investingTotal = investing.Sum(l => l.Amount);
        var financingTotal = financing.Sum(l => l.Amount);
        var netChange = operatingTotal + investingTotal + financingTotal;

        var cashAccounts = accounts.Values.Where(a => IsCash(a) && !a.IsGroup)
            .Select(a =>
            {
                var o = openingBalances.GetValueOrDefault(a.Id);
                return new CashAccountMovement(a.Id, a.Code, a.Name, o, o + period.GetValueOrDefault(a.Id));
            })
            .Where(m => m.Opening != 0 || m.Closing != 0 || accounts[m.AccountId].IsActive).OrderBy(m => m.Code).ToList();
        var openingCash = cashAccounts.Sum(c => c.Opening);
        var closingCash = cashAccounts.Sum(c => c.Closing);

        // Direct method: each journal's net effect on cash, grouped by the document type that posted it. Transfers between cash
        // and bank ledgers net to zero within their journal and drop out.
        var perJournal = await (from l in db.JournalLines join j in journals on l.JournalId equals j.Id
                                where j.JournalDate >= @from && j.JournalDate <= to && cashIds.Contains(l.AccountId)
                                group l by new { j.Id, j.SourceType } into g
                                select new { g.Key.SourceType, Net = g.Sum(x => x.Debit - x.Credit) }).ToListAsync(ct);
        var direct = perJournal.Where(x => x.Net != 0).GroupBy(x => x.SourceType)
            .Select(g => new CashFlowDirectRow(g.Key, Labels.GetValueOrDefault(g.Key, g.Key), g.Where(x => x.Net > 0).Sum(x => x.Net),
                -g.Where(x => x.Net < 0).Sum(x => x.Net), g.Count()))
            .OrderByDescending(r => r.Receipts - r.Payments).ToList();
        var receipts = direct.Sum(r => r.Receipts);
        var payments = direct.Sum(r => r.Payments);

        var reconciles = netChange == closingCash - openingCash && receipts - payments == closingCash - openingCash;
        const string basis = "Posted journals in the period, year-end closing entries excluded. Cash means ledgers of subtype cash or bank. " +
                             "Ledgers without a section of their own follow the default rule: equity is financing, fixed-asset ledgers of asset " +
                             "categories are investing, and everything else is operating.";
        return new CashFlowStatement(from, to, branchId, netProfit, operating, operatingTotal, investing, investingTotal, financing, financingTotal,
            netChange, openingCash, closingCash, cashAccounts, reconciles, direct, receipts, payments, basis);
    }

    private static CashFlowCategory DefaultCategory(Account a, HashSet<Guid> assetLedgers, HashSet<Guid> depreciationLedgers)
    {
        if (a.Type == AccountType.Equity) return CashFlowCategory.Financing;
        if (assetLedgers.Contains(a.Id) && !depreciationLedgers.Contains(a.Id)) return CashFlowCategory.Investing;
        return CashFlowCategory.Operating;
    }
}
