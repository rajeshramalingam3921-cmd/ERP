using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services;

public record YearEndAccountLine(Guid AccountId, string Code, string Name, AccountType Type, decimal Balance);
public record YearEndBranchLine(Guid BranchId, string Code, string Name, decimal NetProfit, int Ledgers);
public record YearEndPreview(Guid FinancialYearId, string FinancialYear, DateOnly ClosingDate, FinancialYearStatus YearStatus, bool ClosingPeriodOpen,
    Guid? RetainedEarningsAccountId, string? RetainedEarningsAccount, List<YearEndAccountLine> Accounts, List<YearEndBranchLine> Branches,
    decimal TotalIncome, decimal TotalExpenses, decimal NetProfit, int PendingJournals, Guid? PendingClosingId, [property: ServerText] List<string> Blockers);
public record YearEndJournalRef(Guid Id, string? Number, Guid BranchId, string BranchName, JournalStatus Status, decimal Amount);
public record YearEndClosingView(Guid Id, Guid FinancialYearId, string FinancialYear, DateOnly ClosingDate, YearEndClosingStatus Status, decimal Amount,
    Guid RetainedEarningsAccountId, string RetainedEarningsAccount, Guid? CreatedBy, string? CreatedByName, DateTimeOffset CreatedAt,
    Guid? ApprovedBy, string? ApprovedByName, DateTimeOffset? ApprovedAt, DateTimeOffset? PostedAt, string? RejectionReason,
    string? ReversalReason, DateTimeOffset? ReversedAt, List<YearEndJournalRef> Journals);
public record YearEndRequest(Guid FinancialYearId, Guid? RetainedEarningsAccountId);

/// <summary>
/// Year-end closing: moves the year's income and expense balances to retained earnings through system journals dated on the
/// last day of the year, one per branch. Balances are computed again when the closing is posted, so an entry posted between the
/// request and the approval is included. Each closing carries only what remains unclosed, so a later closing picks up late entries.
/// </summary>
public class YearEndService(RajexDbContext db, AuditWriter audit, JournalService journals)
{
    private sealed record Net(Guid BranchId, Guid AccountId, decimal Balance);

    public async Task<YearEndPreview> PreviewAsync(Actor actor, Guid yearId, Guid? retainedEarningsId, CancellationToken ct = default)
    {
        RequireView(actor);
        var fy = await YearAsync(actor, yearId, ct);
        var nets = await NetsAsync(db, actor.CompanyId, fy, ct);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && (a.Type == AccountType.Income || a.Type == AccountType.Expense))
            .ToDictionaryAsync(a => a.Id, ct);
        var branches = await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).ToDictionaryAsync(b => b.Id, ct);
        var re = await RetainedEarningsAsync(actor.CompanyId, retainedEarningsId, required: false, ct);
        var lastPeriod = await db.AccountingPeriods.AsNoTracking().FirstOrDefaultAsync(p => p.FinancialYearId == fy.Id && p.StartDate <= fy.EndDate && p.EndDate >= fy.EndDate, ct);
        var pendingJournals = await PendingJournalsAsync(actor.CompanyId, fy, ct);
        var pendingClosing = await db.YearEndClosings.AsNoTracking().Where(c => c.FinancialYearId == fy.Id && c.Status == YearEndClosingStatus.PendingApproval)
            .Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);

        var accountLines = nets.GroupBy(n => n.AccountId).Select(g => (a: accounts[g.Key], bal: g.Sum(x => x.Balance))).Where(x => x.bal != 0)
            .Select(x => new YearEndAccountLine(x.a.Id, x.a.Code, x.a.Name, x.a.Type, x.a.Type == AccountType.Income ? -x.bal : x.bal))
            .OrderBy(x => x.Type).ThenBy(x => x.Code).ToList();
        var branchLines = nets.GroupBy(n => n.BranchId).Select(g => new YearEndBranchLine(g.Key, branches[g.Key].Code, branches[g.Key].Name,
            -g.Sum(x => x.Balance), g.Count(x => x.Balance != 0))).Where(b => b.Ledgers > 0).OrderBy(b => b.Code).ToList();
        var income = accountLines.Where(l => l.Type == AccountType.Income).Sum(l => l.Balance);
        var expenses = accountLines.Where(l => l.Type == AccountType.Expense).Sum(l => l.Balance);

        var blockers = new List<string>();
        if (fy.Status != FinancialYearStatus.Open) blockers.Add("The financial year is closed.");
        if (lastPeriod?.Status != PeriodStatus.Open) blockers.Add($"The period containing {fy.EndDate:dd MMM yyyy} must be open to post the closing entries.");
        if (pendingJournals > 0) blockers.Add($"{pendingJournals} journal(s) dated in this year are awaiting approval.");
        if (pendingClosing is not null) blockers.Add("A closing for this year is already awaiting approval.");
        if (re is null) blockers.Add("No active retained earnings ledger is set up.");
        if (accountLines.Count == 0) blockers.Add("Every income and expense ledger is already closed for this year.");
        foreach (var b in branchLines.Where(b => !branches[b.BranchId].IsActive)) blockers.Add($"Branch {b.Code} is inactive; reactivate it to post its closing entry.");
        foreach (var a in accountLines.Where(l => !accounts[l.AccountId].IsActive)) blockers.Add($"Ledger {a.Code} {a.Name} is inactive; reactivate it to close it.");

        return new YearEndPreview(fy.Id, fy.Code, fy.EndDate, fy.Status, lastPeriod?.Status == PeriodStatus.Open, re?.Id, re is null ? null : $"{re.Code} · {re.Name}",
            accountLines, branchLines, income, expenses, income - expenses, pendingJournals, pendingClosing, blockers);
    }

    public async Task<List<YearEndClosingView>> ListAsync(Actor actor, Guid? yearId, CancellationToken ct = default)
    {
        RequireView(actor);
        var q = db.YearEndClosings.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId);
        if (yearId is { } y) q = q.Where(c => c.FinancialYearId == y);
        var ids = await q.OrderByDescending(c => c.CreatedAt).Select(c => c.Id).Take(100).ToListAsync(ct);
        var list = new List<YearEndClosingView>();
        foreach (var id in ids) list.Add(await ViewAsync(actor.CompanyId, id, ct));
        return list;
    }

    public async Task<YearEndClosingView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireView(actor);
        if (!await db.YearEndClosings.AnyAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)) throw new NotFoundException("Closing not found.");
        return await ViewAsync(actor.CompanyId, id, ct);
    }

    /// <summary>
    /// Requests the closing. Where the company requires journal approval it waits for a second user; otherwise it is posted at once.
    /// A retried request with the same idempotency key returns the first result.
    /// </summary>
    public async Task<YearEndClosingView> RequestAsync(Actor actor, YearEndRequest input, string? idempotencyKey, CancellationToken ct = default)
    {
        actor.Require(Permissions.FinancialYearManage);
        RequireAllBranches(actor);
        var key = PurchasingSupport.Clean(idempotencyKey, 100);
        if (key is not null && await db.YearEndClosings.AsNoTracking().FirstOrDefaultAsync(c => c.CompanyId == actor.CompanyId && c.IdempotencyKey == key, ct) is { } prior)
            return await ViewAsync(actor.CompanyId, prior.Id, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var fy = await YearAsync(actor, input.FinancialYearId, ct);
        await LockYearAsync(fy.Id, ct);
        if (key is not null && await db.YearEndClosings.AsNoTracking().FirstOrDefaultAsync(c => c.CompanyId == actor.CompanyId && c.IdempotencyKey == key, ct) is { } raced)
            return await ViewAsync(actor.CompanyId, raced.Id, ct);
        if (await db.YearEndClosings.AnyAsync(c => c.FinancialYearId == fy.Id && c.Status == YearEndClosingStatus.PendingApproval, ct))
            throw new ConflictException("year_end.pending", "A closing for this year is already awaiting approval.");
        var re = (await RetainedEarningsAsync(actor.CompanyId, input.RetainedEarningsAccountId, required: true, ct))!;
        await EnsureCanCloseAsync(actor.CompanyId, fy, ct);

        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var c = new YearEndClosing
        {
            CompanyId = actor.CompanyId, FinancialYearId = fy.Id, RetainedEarningsAccountId = re.Id, IdempotencyKey = key,
            Status = YearEndClosingStatus.PendingApproval,
        };
        db.YearEndClosings.Add(c);
        audit.Add(actor.CompanyId, "year_end.requested", nameof(YearEndClosing), c.Id, new { fy.Code, retainedEarnings = re.Code });
        await db.SaveChangesAsync(ct);
        if (!company.RequireJournalApproval) await PostAsync(actor, c, fy, ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(actor.CompanyId, c.Id, ct);
    }

    public async Task<YearEndClosingView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalApprove);
        RequireAllBranches(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == YearEndClosingStatus.Posted) return await ViewAsync(actor.CompanyId, id, ct); // repeated approval
        if (c.Status != YearEndClosingStatus.PendingApproval)
            throw new BusinessRuleException("year_end.state", $"Only a closing awaiting approval can be approved (current: {c.Status}).");
        if (c.CreatedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve a closing you requested.");
        var fy = await db.FinancialYears.FirstAsync(f => f.Id == c.FinancialYearId, ct);
        await LockYearAsync(fy.Id, ct);
        await EnsureCanCloseAsync(actor.CompanyId, fy, ct);
        c.ApprovedBy = actor.UserId; c.ApprovedAt = DateTimeOffset.UtcNow;
        await PostAsync(actor, c, fy, ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(actor.CompanyId, id, ct);
    }

    public async Task<YearEndClosingView> RejectAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalApprove);
        RequireAllBranches(actor);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("year_end.reason", "Give a reason for rejecting the closing.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == YearEndClosingStatus.Rejected) return await ViewAsync(actor.CompanyId, id, ct);
        if (c.Status != YearEndClosingStatus.PendingApproval)
            throw new BusinessRuleException("year_end.state", $"Only a closing awaiting approval can be rejected (current: {c.Status}).");
        if (c.CreatedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot reject a closing you requested.");
        c.Status = YearEndClosingStatus.Rejected; c.RejectionReason = why;
        audit.Add(actor.CompanyId, "year_end.rejected", nameof(YearEndClosing), c.Id, new { reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(actor.CompanyId, id, ct);
    }

    /// <summary>Reverses a posted closing: each closing journal gets a reversal dated on the year end. The year must still be open.</summary>
    public async Task<YearEndClosingView> ReverseAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.FinancialYearManage);
        actor.Require(Permissions.JournalReverse);
        RequireAllBranches(actor);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("year_end.reason", "Give a reason for reversing the closing.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == YearEndClosingStatus.Reversed) return await ViewAsync(actor.CompanyId, id, ct);
        if (c.Status != YearEndClosingStatus.Posted)
            throw new BusinessRuleException("year_end.state", $"Only a posted closing can be reversed (current: {c.Status}).");
        var fy = await db.FinancialYears.FirstAsync(f => f.Id == c.FinancialYearId, ct);
        if (fy.Status != FinancialYearStatus.Open)
            throw new BusinessRuleException("year_end.year_closed", "The financial year is closed; its closing entries cannot be reversed.");
        await LockYearAsync(fy.Id, ct);
        var ids = await db.Journals.Where(j => j.CompanyId == actor.CompanyId && j.SourceType == YearEndClosing.SourceType && j.SourceId == c.Id
                                               && j.Type != JournalType.Reversal && j.Status == JournalStatus.Posted).Select(j => j.Id).ToListAsync(ct);
        foreach (var jid in ids) await journals.ReverseSystemJournalAsync(actor, jid, fy.EndDate, $"Year-end closing reversed: {why}", ct);
        c.Status = YearEndClosingStatus.Reversed; c.ReversalReason = why; c.ReversedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "year_end.reversed", nameof(YearEndClosing), c.Id, new { reason = why, journals = ids.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(actor.CompanyId, id, ct);
    }

    /// <summary>Income and expense balances of the year still unclosed, per branch and ledger. Used by the year close check too.</summary>
    internal static async Task<bool> HasUnclosedProfitAsync(RajexDbContext db, Guid companyId, FinancialYear fy, CancellationToken ct) =>
        (await NetsAsync(db, companyId, fy, ct)).Any(n => n.Balance != 0);

    // ------------------------------------------------------------------ helpers

    private async Task PostAsync(Actor actor, YearEndClosing c, FinancialYear fy, CancellationToken ct)
    {
        var nets = (await NetsAsync(db, actor.CompanyId, fy, ct)).Where(n => n.Balance != 0).ToList();
        if (nets.Count == 0) throw new BusinessRuleException("year_end.nothing", "Every income and expense ledger is already closed for this year.");
        decimal profit = 0;
        foreach (var branch in nets.GroupBy(n => n.BranchId))
        {
            var lines = branch.OrderBy(n => n.AccountId)
                .Select(n => new JournalLineInput(n.AccountId, n.Balance < 0 ? -n.Balance : 0, n.Balance > 0 ? n.Balance : 0, "Year-end closing", null, null, null))
                .ToList();
            var toRetained = -branch.Sum(n => n.Balance); // credit to retained earnings when positive (profit)
            if (toRetained != 0)
                lines.Add(new JournalLineInput(c.RetainedEarningsAccountId, toRetained < 0 ? -toRetained : 0, toRetained > 0 ? toRetained : 0,
                    toRetained > 0 ? "Profit for the year" : "Loss for the year", null, null, null));
            profit += toRetained;
            await journals.PostSystemJournalAsync(actor, branch.Key, fy.EndDate, $"Year-end closing {fy.Code}: income and expenses to retained earnings",
                fy.Code, YearEndClosing.SourceType, c.Id, lines, ct);
        }
        c.Status = YearEndClosingStatus.Posted; c.Amount = profit; c.PostedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "year_end.posted", nameof(YearEndClosing), c.Id, new { fy.Code, profit, branches = nets.Select(n => n.BranchId).Distinct().Count() });
        await db.SaveChangesAsync(ct);
    }

    private static async Task<List<Net>> NetsAsync(RajexDbContext db, Guid companyId, FinancialYear fy, CancellationToken ct)
    {
        var ids = db.Accounts.Where(a => a.CompanyId == companyId && (a.Type == AccountType.Income || a.Type == AccountType.Expense)).Select(a => a.Id);
        var rows = await (from l in db.JournalLines
                          join j in db.Journals on l.JournalId equals j.Id
                          where j.CompanyId == companyId && Journal.LedgerStatuses.Contains(j.Status)
                                && j.JournalDate >= fy.StartDate && j.JournalDate <= fy.EndDate && ids.Contains(l.AccountId)
                          group l by new { j.BranchId, l.AccountId } into g
                          select new { g.Key.BranchId, g.Key.AccountId, Net = g.Sum(x => x.Debit - x.Credit) }).ToListAsync(ct);
        return rows.Select(r => new Net(r.BranchId, r.AccountId, r.Net)).ToList();
    }

    private async Task EnsureCanCloseAsync(Guid companyId, FinancialYear fy, CancellationToken ct)
    {
        if (fy.Status != FinancialYearStatus.Open) throw new BusinessRuleException("year_end.year_closed", "The financial year is closed.");
        var pending = await PendingJournalsAsync(companyId, fy, ct);
        if (pending > 0)
            throw new BusinessRuleException("year_end.pending_journals", $"{pending} journal(s) dated in this year are awaiting approval. Approve or reject them first.");
        if (!await HasUnclosedProfitAsync(db, companyId, fy, ct))
            throw new BusinessRuleException("year_end.nothing", "Every income and expense ledger is already closed for this year.");
    }

    private Task<int> PendingJournalsAsync(Guid companyId, FinancialYear fy, CancellationToken ct) =>
        db.Journals.CountAsync(j => j.CompanyId == companyId && j.Status == JournalStatus.PendingApproval && j.JournalDate >= fy.StartDate && j.JournalDate <= fy.EndDate, ct);

    private async Task<Account?> RetainedEarningsAsync(Guid companyId, Guid? id, bool required, CancellationToken ct)
    {
        Account? a;
        if (id is { } given)
        {
            a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == given && x.CompanyId == companyId, ct);
            if (a is null || a.Type != AccountType.Equity || a.IsGroup || !a.IsActive)
                throw new BusinessRuleException("year_end.retained_earnings", "Choose an active equity ledger for retained earnings.");
            return a;
        }
        a = await db.Accounts.AsNoTracking().Where(x => x.CompanyId == companyId && x.Subtype == AccountSubtype.RetainedEarnings && !x.IsGroup && x.IsActive)
            .OrderBy(x => x.Code).FirstOrDefaultAsync(ct);
        if (a is null && required) throw new BusinessRuleException("year_end.retained_earnings", "No active retained earnings ledger is set up; choose an equity ledger.");
        return a;
    }

    private async Task<FinancialYear> YearAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.FinancialYears.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && f.CompanyId == actor.CompanyId, ct)
        ?? throw new NotFoundException("Financial year not found.");

    private Task LockYearAsync(Guid yearId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('year_end'), hashtext({yearId.ToString()}))", ct);

    private async Task<YearEndClosing> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM year_end_closings WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        return await db.YearEndClosings.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Closing not found.");
    }

    private static void RequireView(Actor actor)
    {
        if (!actor.Has(Permissions.FinancialYearManage) && !actor.Has(Permissions.JournalApprove))
            throw new ForbiddenException("You do not have permission to view year-end closings.");
    }

    private static void RequireAllBranches(Actor actor)
    {
        if (actor.BranchScope is not null)
            throw new ForbiddenException("Year-end closing covers every branch; it needs a user with access to all branches.");
    }

    private async Task<YearEndClosingView> ViewAsync(Guid companyId, Guid id, CancellationToken ct)
    {
        var c = await db.YearEndClosings.AsNoTracking().FirstAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        var fy = await db.FinancialYears.AsNoTracking().FirstAsync(f => f.Id == c.FinancialYearId, ct);
        var re = await db.Accounts.AsNoTracking().FirstAsync(a => a.Id == c.RetainedEarningsAccountId, ct);
        var userIds = new[] { c.CreatedBy ?? Guid.Empty, c.ApprovedBy ?? Guid.Empty };
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var js = await (from j in db.Journals.AsNoTracking()
                        join b in db.Branches on j.BranchId equals b.Id
                        where j.CompanyId == companyId && j.SourceType == YearEndClosing.SourceType && j.SourceId == c.Id
                        orderby j.CreatedAt
                        select new YearEndJournalRef(j.Id, j.Number, j.BranchId, b.Name, j.Status, j.TotalDebit)).ToListAsync(ct);
        return new YearEndClosingView(c.Id, fy.Id, fy.Code, fy.EndDate, c.Status, c.Amount, re.Id, $"{re.Code} · {re.Name}", c.CreatedBy,
            c.CreatedBy is { } cb ? users.GetValueOrDefault(cb) : null, c.CreatedAt, c.ApprovedBy, c.ApprovedBy is { } a ? users.GetValueOrDefault(a) : null, c.ApprovedAt,
            c.PostedAt, c.RejectionReason, c.ReversalReason, c.ReversedAt, js);
    }
}
