using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Planning;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services;

public record BudgetLineInput(Guid AccountId, DateOnly Month, decimal Amount);
public record BudgetInput(Guid FinancialYearId, Guid? BranchId, string Name, string? Notes, IReadOnlyList<BudgetLineInput>? Lines);
public record BudgetUpdateInput(string Name, string? Notes, IReadOnlyList<BudgetLineInput>? Lines);

public record BudgetSummary(Guid Id, Guid FinancialYearId, string FinancialYear, Guid? BranchId, string? BranchName, string Name, int Revision,
    Guid? SupersedesId, BudgetStatus Status, decimal Income, decimal Expenses, decimal Net, DateTimeOffset CreatedAt, Guid? CreatedBy,
    Guid? SubmittedBy, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, string? RejectionReason);
public record BudgetAccountRow(Guid AccountId, string Code, string Name, AccountType Type, IReadOnlyList<decimal> Months, decimal Total);
public record BudgetView(BudgetSummary Summary, string? Notes, IReadOnlyList<DateOnly> Months, IReadOnlyList<BudgetAccountRow> Rows);

public record BudgetRef(Guid Id, string Name, int Revision, Guid? BranchId);
public record BudgetVarianceRow(Guid AccountId, string Code, string Name, AccountType Type, decimal Budget, decimal Actual, decimal Variance,
    decimal? VariancePercent, bool Favourable);
public record BudgetMonth(DateOnly Month, decimal IncomeBudget, decimal IncomeActual, decimal ExpenseBudget, decimal ExpenseActual);
public record BudgetVsActual(Guid FinancialYearId, string FinancialYear, DateOnly From, DateOnly To, Guid? BranchId, IReadOnlyList<BudgetRef> Budgets,
    [property: ServerText] string Basis, IReadOnlyList<BudgetVarianceRow> Rows, IReadOnlyList<BudgetMonth> Months,
    decimal IncomeBudget, decimal IncomeActual, decimal ExpenseBudget, decimal ExpenseActual, decimal NetBudget, decimal NetActual);

/// <summary>
/// Budgets per financial year, company-wide or per branch, with monthly amounts on income and expense ledgers. Prepared and submitted by
/// one user and approved by another; a change to an approved budget is a new revision that replaces it only once approved. Submitted and
/// approved budgets are frozen by database triggers. Budgets post nothing to the ledger.
/// </summary>
public class BudgetService(RajexDbContext db, AuditWriter audit)
{
    private const int MaxLines = 5000;

    // ---------------- Reads

    public async Task<List<BudgetSummary>> ListAsync(Actor actor, Guid? financialYearId, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetView);
        var q = db.Budgets.AsNoTracking().Include(b => b.Lines).Where(b => b.CompanyId == actor.CompanyId);
        if (financialYearId is { } fy) q = q.Where(b => b.FinancialYearId == fy);
        if (actor.BranchScope is { } scope) q = q.Where(b => b.BranchId != null && scope.Contains(b.BranchId.Value));
        var list = await q.OrderBy(b => b.BranchId).ThenByDescending(b => b.Revision).ToListAsync(ct);
        return await SummariesAsync(actor.CompanyId, list, ct);
    }

    public async Task<BudgetView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetView);
        var b = await db.Budgets.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (b is null || !CanSee(actor, b)) throw new NotFoundException("Budget not found.");
        return await ViewAsync(b, ct);
    }

    // ---------------- Changes

    public async Task<BudgetView> CreateAsync(Actor actor, BudgetInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetManage);
        var fy = await YearAsync(actor, input.FinancialYearId, ct);
        await CheckScopeAsync(actor, input.BranchId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockScopeAsync(actor.CompanyId, fy.Id, input.BranchId, ct);
        var existing = await db.Budgets.AsNoTracking()
            .Where(b => b.CompanyId == actor.CompanyId && b.FinancialYearId == fy.Id && b.BranchId == input.BranchId && b.Status != BudgetStatus.Superseded)
            .Select(b => b.Status).ToListAsync(ct);
        if (existing.Contains(BudgetStatus.Approved))
            throw new BusinessRuleException("budget.exists", "An approved budget already exists for this year and scope: revise it instead.");
        if (existing.Count > 0)
            throw new BusinessRuleException("budget.open", "A budget for this year and scope is already being prepared.");
        var b = new Budget
        {
            CompanyId = actor.CompanyId, FinancialYearId = fy.Id, BranchId = input.BranchId, Name = Name(input.Name),
            Notes = PurchasingSupport.Clean(input.Notes, 1000), Status = BudgetStatus.Draft, Revision = 1,
        };
        b.Lines = await LinesAsync(actor, fy, b.Id, input.Lines, ct);
        db.Budgets.Add(b);
        audit.Add(actor.CompanyId, "budget.created", nameof(Budget), b.Id, new { b.Name, fy.Code, b.BranchId, Total = b.Lines.Sum(l => l.Amount) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(b, ct);
    }

    public async Task<BudgetView> UpdateAsync(Actor actor, Guid id, BudgetUpdateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await LockAsync(actor, id, ct);
        if (b.Status != BudgetStatus.Draft) throw new BusinessRuleException("budget.not_editable", $"A {b.Status} budget cannot be edited.");
        var fy = await YearAsync(actor, b.FinancialYearId, ct);
        var lines = await LinesAsync(actor, fy, b.Id, input.Lines, ct);
        db.BudgetLines.RemoveRange(b.Lines);
        await db.SaveChangesAsync(ct);
        b.Lines = lines;
        db.BudgetLines.AddRange(lines);
        b.Name = Name(input.Name);
        b.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        audit.Add(actor.CompanyId, "budget.updated", nameof(Budget), b.Id, new { b.Name, Total = lines.Sum(l => l.Amount) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(b, ct);
    }

    public async Task DeleteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await LockAsync(actor, id, ct);
        if (b.Status != BudgetStatus.Draft) throw new BusinessRuleException("budget.not_editable", "Only draft budgets can be discarded.");
        db.BudgetLines.RemoveRange(b.Lines);
        await db.SaveChangesAsync(ct);
        db.Budgets.Remove(b);
        audit.Add(actor.CompanyId, "budget.discarded", nameof(Budget), b.Id, new { b.Name, b.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<BudgetView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await LockAsync(actor, id, ct);
        if (b.Status == BudgetStatus.PendingApproval) return await ViewAsync(b, ct);
        if (b.Status != BudgetStatus.Draft) throw new BusinessRuleException("budget.state", $"Only drafts can be submitted (current: {b.Status}).");
        if (b.Lines.Count == 0) throw new BusinessRuleException("budget.empty", "Enter at least one budget amount before submitting.");
        b.Status = BudgetStatus.PendingApproval;
        b.SubmittedBy = actor.UserId; b.SubmittedAt = DateTimeOffset.UtcNow; b.RejectionReason = null;
        audit.Add(actor.CompanyId, "budget.submitted", nameof(Budget), b.Id, new { b.Name, b.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(b, ct);
    }

    /// <summary>Approves a submitted budget; an earlier approved budget of the same year and scope becomes superseded.</summary>
    public async Task<BudgetView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await LockAsync(actor, id, ct);
        if (b.Status == BudgetStatus.Approved && b.ApprovedBy == actor.UserId) return await ViewAsync(b, ct);
        if (b.Status != BudgetStatus.PendingApproval) throw new BusinessRuleException("budget.state", $"Only budgets awaiting approval can be approved (current: {b.Status}).");
        EnsureNotMaker(actor, b);
        await LockScopeAsync(actor.CompanyId, b.FinancialYearId, b.BranchId, ct);
        var current = await db.Budgets.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.FinancialYearId == b.FinancialYearId
                                                                && x.BranchId == b.BranchId && x.Status == BudgetStatus.Approved, ct);
        var now = DateTimeOffset.UtcNow;
        if (current is not null)
        {
            current.Status = BudgetStatus.Superseded;
            current.SupersededAt = now;
            audit.Add(actor.CompanyId, "budget.superseded", nameof(Budget), current.Id, new { current.Revision, By = b.Id });
            await db.SaveChangesAsync(ct);
        }
        b.Status = BudgetStatus.Approved;
        b.ApprovedBy = actor.UserId; b.ApprovedAt = now;
        audit.Add(actor.CompanyId, "budget.approved", nameof(Budget), b.Id, new { b.Name, b.Revision, Total = b.Lines.Sum(l => l.Amount) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(b, ct);
    }

    public async Task<BudgetView> RejectAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("budget.reason_required", "A reason is required to return a budget.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var b = await LockAsync(actor, id, ct);
        if (b.Status != BudgetStatus.PendingApproval) throw new BusinessRuleException("budget.state", $"Only budgets awaiting approval can be returned (current: {b.Status}).");
        EnsureNotMaker(actor, b);
        b.Status = BudgetStatus.Draft;
        b.RejectionReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "budget.returned", nameof(Budget), b.Id, new { reason = b.RejectionReason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(b, ct);
    }

    /// <summary>Starts a revision of an approved budget: a new draft with the same amounts that replaces it once approved.</summary>
    public async Task<BudgetView> ReviseAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var src = await LockAsync(actor, id, ct);
        if (src.Status != BudgetStatus.Approved) throw new BusinessRuleException("budget.state", "Only the approved budget can be revised.");
        await LockScopeAsync(actor.CompanyId, src.FinancialYearId, src.BranchId, ct);
        if (await db.Budgets.AnyAsync(x => x.CompanyId == actor.CompanyId && x.FinancialYearId == src.FinancialYearId && x.BranchId == src.BranchId
                                           && (x.Status == BudgetStatus.Draft || x.Status == BudgetStatus.PendingApproval), ct))
            throw new BusinessRuleException("budget.open", "A revision of this budget is already being prepared.");
        var revision = await db.Budgets.Where(x => x.CompanyId == actor.CompanyId && x.FinancialYearId == src.FinancialYearId && x.BranchId == src.BranchId)
            .MaxAsync(x => x.Revision, ct) + 1;
        var b = new Budget
        {
            CompanyId = actor.CompanyId, FinancialYearId = src.FinancialYearId, BranchId = src.BranchId, Name = src.Name, Notes = src.Notes,
            Status = BudgetStatus.Draft, Revision = revision, SupersedesId = src.Id,
        };
        b.Lines = src.Lines.Select(l => new BudgetLine { BudgetId = b.Id, AccountId = l.AccountId, Month = l.Month, Amount = l.Amount }).ToList();
        db.Budgets.Add(b);
        audit.Add(actor.CompanyId, "budget.revision_started", nameof(Budget), b.Id, new { From = src.Id, b.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(b, ct);
    }

    // ---------------- Budget versus actual

    /// <summary>
    /// Budget against posted ledger amounts for whole months of one financial year. With a branch: that branch's approved budget. Without
    /// one: the approved company-wide budget for users who see every branch, otherwise the approved budgets of the branches the user sees,
    /// added together. Actuals cover the same branches. Accounts with actuals but no budget are listed with a zero budget.
    /// </summary>
    public async Task<BudgetVsActual> VersusActualAsync(Actor actor, Guid financialYearId, DateOnly? fromMonth, DateOnly? toMonth, Guid? branchId,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.BudgetView);
        actor.Require(Permissions.ReportsView);
        var fy = await YearAsync(actor, financialYearId, ct);
        if (branchId is { } br)
        {
            actor.RequireBranch(br);
            if (!await db.Branches.AnyAsync(x => x.Id == br && x.CompanyId == actor.CompanyId, ct)) throw new NotFoundException("Branch not found.");
        }
        var from = Month(fromMonth ?? fy.StartDate);
        var to = Month(toMonth ?? fy.EndDate);
        if (from < Month(fy.StartDate) || to > Month(fy.EndDate) || to < from)
            throw new BusinessRuleException("budget.months", "Choose months within the financial year, the first not after the last.");
        var end = to.AddMonths(1).AddDays(-1);

        var approved = db.Budgets.AsNoTracking().Include(b => b.Lines)
            .Where(b => b.CompanyId == actor.CompanyId && b.FinancialYearId == fy.Id && b.Status == BudgetStatus.Approved);
        List<Budget> budgets;
        string basis;
        if (branchId is { } bid)
        {
            budgets = await approved.Where(b => b.BranchId == bid).ToListAsync(ct);
            basis = budgets.Count > 0 ? "The branch's approved budget." : "No approved budget for this branch.";
        }
        else
        {
            var company = actor.BranchScope is null ? await approved.Where(b => b.BranchId == null).ToListAsync(ct) : [];
            if (company.Count > 0) { budgets = company; basis = "The approved company-wide budget."; }
            else
            {
                var q = approved.Where(b => b.BranchId != null);
                if (actor.BranchScope is { } scope) q = q.Where(b => scope.Contains(b.BranchId!.Value));
                budgets = await q.ToListAsync(ct);
                basis = budgets.Count > 0 ? $"The approved budgets of {budgets.Count} branch(es), added together." : "No approved budget for this year.";
            }
        }
        var lines = budgets.SelectMany(b => b.Lines).Where(l => l.Month >= from && l.Month <= to).ToList();

        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && j.JournalDate >= from && j.JournalDate <= end
                                          && j.SourceType != YearEndClosing.SourceType);
        if (branchId is { } b2) journals = journals.Where(j => j.BranchId == b2);
        else if (actor.BranchScope is { } scope2) journals = journals.Where(j => scope2.Contains(j.BranchId));
        var actuals = await (from l in db.JournalLines join j in journals on l.JournalId equals j.Id
                             join a in db.Accounts on l.AccountId equals a.Id
                             where a.Type == AccountType.Income || a.Type == AccountType.Expense
                             group l by new { l.AccountId, j.JournalDate.Year, j.JournalDate.Month } into g
                             select new { g.Key.AccountId, g.Key.Year, g.Key.Month, Net = g.Sum(x => x.Debit - x.Credit) }).ToListAsync(ct);

        var accountIds = lines.Select(l => l.AccountId).Concat(actuals.Select(a => a.AccountId)).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        // Natural sign: income is credit-positive, expense debit-positive.
        decimal Actual(Guid acc, int? y = null, int? m = null)
        {
            var sign = accounts[acc].Type == AccountType.Income ? -1 : 1;
            return sign * actuals.Where(a => a.AccountId == acc && (y is null || (a.Year == y && a.Month == m))).Sum(a => a.Net);
        }
        var rows = accountIds.Select(id =>
        {
            var a = accounts[id];
            var bud = lines.Where(l => l.AccountId == id).Sum(l => l.Amount);
            var act = Actual(id);
            var variance = act - bud;
            return new BudgetVarianceRow(id, a.Code, a.Name, a.Type, bud, act, variance,
                bud == 0 ? null : decimal.Round(variance / bud * 100, 1, MidpointRounding.AwayFromZero),
                a.Type == AccountType.Income ? variance >= 0 : variance <= 0);
        }).OrderBy(r => r.Type == AccountType.Income ? 0 : 1).ThenBy(r => r.Code).ToList();

        var months = new List<BudgetMonth>();
        for (var m = from; m <= to; m = m.AddMonths(1))
        {
            decimal B(AccountType t) => lines.Where(l => l.Month == m && accounts[l.AccountId].Type == t).Sum(l => l.Amount);
            decimal A(AccountType t) => accountIds.Where(id => accounts[id].Type == t).Sum(id => Actual(id, m.Year, m.Month));
            months.Add(new BudgetMonth(m, B(AccountType.Income), A(AccountType.Income), B(AccountType.Expense), A(AccountType.Expense)));
        }
        decimal Sum(AccountType t, Func<BudgetVarianceRow, decimal> f) => rows.Where(r => r.Type == t).Sum(f);
        var ib = Sum(AccountType.Income, r => r.Budget); var ia = Sum(AccountType.Income, r => r.Actual);
        var eb = Sum(AccountType.Expense, r => r.Budget); var ea = Sum(AccountType.Expense, r => r.Actual);
        return new BudgetVsActual(fy.Id, fy.Code, from, end, branchId, budgets.Select(b => new BudgetRef(b.Id, b.Name, b.Revision, b.BranchId)).ToList(),
            basis, rows, months, ib, ia, eb, ea, ib - eb, ia - ea);
    }

    // ---------------- Helpers

    private static DateOnly Month(DateOnly d) => new(d.Year, d.Month, 1);

    private static string Name(string? name) =>
        PurchasingSupport.Clean(name, 100) ?? throw new BusinessRuleException("budget.name", "Give the budget a name.");

    private static bool CanSee(Actor actor, Budget b) => b.BranchId is { } br ? actor.CanAccessBranch(br) : actor.BranchScope is null;

    private static void EnsureNotMaker(Actor actor, Budget b)
    {
        if (b.CreatedBy == actor.UserId || b.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or return a budget you prepared or submitted.");
    }

    private async Task<FinancialYear> YearAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.FinancialYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && f.CompanyId == actor.CompanyId, ct)
        ?? throw new NotFoundException("Financial year not found.");

    /// <summary>Company-wide budgets need access to every branch; a branch budget needs access to that branch.</summary>
    private async Task CheckScopeAsync(Actor actor, Guid? branchId, CancellationToken ct)
    {
        if (branchId is { } b)
        {
            actor.RequireBranch(b);
            if (!await db.Branches.AnyAsync(x => x.Id == b && x.CompanyId == actor.CompanyId, ct)) throw new NotFoundException("Branch not found.");
        }
        else if (actor.BranchScope is not null) throw new ForbiddenException("Only users with access to every branch can prepare a company-wide budget.");
    }

    private Task LockScopeAsync(Guid company, Guid fy, Guid? branch, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext('budget'), hashtext({company.ToString() + fy + (branch?.ToString() ?? "company")}))", ct);

    private async Task<Budget> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM budgets WHERE id = {id} FOR UPDATE", ct);
        var b = await db.Budgets.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (b is null || !CanSee(actor, b)) throw new NotFoundException("Budget not found.");
        return b;
    }

    private async Task<List<BudgetLine>> LinesAsync(Actor actor, FinancialYear fy, Guid budgetId, IReadOnlyList<BudgetLineInput>? input, CancellationToken ct)
    {
        input ??= [];
        if (input.Count > MaxLines) throw new BusinessRuleException("budget.lines", $"A budget can have at most {MaxLines} amounts.");
        var ids = input.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var seen = new HashSet<(Guid, DateOnly)>();
        var lines = new List<BudgetLine>();
        foreach (var l in input)
        {
            if (!accounts.TryGetValue(l.AccountId, out var a)) throw new BusinessRuleException("budget.account", "Unknown account in the budget.");
            if (a.IsGroup || a.Type is not (AccountType.Income or AccountType.Expense))
                throw new BusinessRuleException("budget.account", $"Account {a.Code} is not an income or expense ledger.");
            if (l.Month.Day != 1 || l.Month < Month(fy.StartDate) || l.Month > Month(fy.EndDate))
                throw new BusinessRuleException("budget.month", $"Budget months must be the first day of a month in financial year {fy.Code}.");
            if (l.Amount < 0) throw new BusinessRuleException("budget.amount", $"Budget amounts cannot be negative ({a.Code}, {l.Month:MMM yyyy}).");
            if (decimal.Round(l.Amount, 2) != l.Amount) throw new BusinessRuleException("budget.amount", "Budget amounts have at most two decimals.");
            if (!seen.Add((l.AccountId, l.Month))) throw new BusinessRuleException("budget.duplicate", $"Account {a.Code} has two amounts for {l.Month:MMM yyyy}.");
            if (l.Amount == 0) continue;
            lines.Add(new BudgetLine { BudgetId = budgetId, AccountId = l.AccountId, Month = l.Month, Amount = l.Amount });
        }
        return lines;
    }

    private async Task<List<BudgetSummary>> SummariesAsync(Guid companyId, IReadOnlyList<Budget> list, CancellationToken ct)
    {
        var years = await db.FinancialYears.AsNoTracking().Where(f => f.CompanyId == companyId).ToDictionaryAsync(f => f.Id, f => f.Code, ct);
        var branches = await db.Branches.AsNoTracking().Where(b => b.CompanyId == companyId).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var accIds = list.SelectMany(b => b.Lines).Select(l => l.AccountId).Distinct().ToList();
        var types = await db.Accounts.AsNoTracking().Where(a => accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Type, ct);
        return list.Select(b =>
        {
            var inc = b.Lines.Where(l => types[l.AccountId] == AccountType.Income).Sum(l => l.Amount);
            var exp = b.Lines.Where(l => types[l.AccountId] == AccountType.Expense).Sum(l => l.Amount);
            return new BudgetSummary(b.Id, b.FinancialYearId, years.GetValueOrDefault(b.FinancialYearId, ""), b.BranchId,
                b.BranchId is { } br ? branches.GetValueOrDefault(br) : null, b.Name, b.Revision, b.SupersedesId, b.Status, inc, exp, inc - exp,
                b.CreatedAt, b.CreatedBy, b.SubmittedBy, b.ApprovedBy, b.ApprovedAt, b.RejectionReason);
        }).ToList();
    }

    private async Task<BudgetView> ViewAsync(Budget b, CancellationToken ct)
    {
        var summary = (await SummariesAsync(b.CompanyId, [b], ct))[0];
        var fy = await db.FinancialYears.AsNoTracking().FirstAsync(f => f.Id == b.FinancialYearId, ct);
        var months = new List<DateOnly>();
        for (var m = Month(fy.StartDate); m <= fy.EndDate; m = m.AddMonths(1)) months.Add(m);
        var ids = b.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToListAsync(ct);
        var rows = accounts.OrderBy(a => a.Type == AccountType.Income ? 0 : 1).ThenBy(a => a.Code).Select(a =>
        {
            var amounts = months.Select(m => b.Lines.Where(l => l.AccountId == a.Id && l.Month == m).Sum(l => l.Amount)).ToList();
            return new BudgetAccountRow(a.Id, a.Code, a.Name, a.Type, amounts, amounts.Sum());
        }).ToList();
        return new BudgetView(summary, b.Notes, months, rows);
    }
}
