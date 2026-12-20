using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services;

public record GlClearingInput(Guid AccountId, DateOnly ClearingDate, IReadOnlyList<Guid> JournalLineIds, [MaxLength(1000)] string? Notes);
public record GlClearingReverseBody([Required, MaxLength(500)] string Reason);
public record GlOpenItem(Guid JournalLineId, Guid JournalId, string? JournalNumber, DateOnly Date, string Narration, string? Reference, string? Description,
    decimal Debit, decimal Credit, int AgeDays, string? PartyType, Guid? PartyId);
public record GlAgeBucket(string Label, decimal Amount, int Count);
public record GlOpenItemsReport(Guid AccountId, string AccountCode, string AccountName, DateOnly AsOf, decimal Balance, decimal OpenDebit, decimal OpenCredit,
    int ClearedCount, IReadOnlyList<GlAgeBucket> Ageing, IReadOnlyList<GlOpenItem> Items, bool Truncated);
public record GlClearingSuggestion(string Basis, string Label, decimal Amount, IReadOnlyList<Guid> JournalLineIds);
public record GlClearingLineView(Guid JournalLineId, Guid JournalId, string? JournalNumber, DateOnly Date, string Narration, string? Reference, decimal Debit, decimal Credit);
public record GlClearingView(Guid Id, string Number, Guid AccountId, string AccountCode, string AccountName, DateOnly ClearingDate, GlClearingStatus Status,
    decimal Amount, string? Notes, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ReversedBy, DateTimeOffset? ReversedAt, string? ReversalReason,
    IReadOnlyList<GlClearingLineView> Lines);

/// <summary>
/// Open-item reconciliation of balance-sheet ledgers such as suspense, clearing accounts, staff advances and deposits. Posted journal lines on one
/// account that net to zero are cleared together; the uncleared lines always add up to the account balance, so they explain it. Payables,
/// receivables and bank ledgers have their own reconciliations and are refused. Nothing is posted: a correction is a normal journal, which
/// then clears against the item it corrects.
/// </summary>
public class GlClearingService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "GL_CLEARING";
    public const string Prefix = "GLC";
    public const int MaxOpenItems = 5000;
    public const int MaxLines = 500;

    private static readonly AccountSubtype[] OwnReconciliation = [AccountSubtype.Payable, AccountSubtype.Receivable, AccountSubtype.Bank];

    private sealed class Row
    {
        public Guid LineId { get; init; }
        public Guid JournalId { get; init; }
        public string? Number { get; init; }
        public DateOnly Date { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public int LineNo { get; init; }
        public string Narration { get; init; } = "";
        public string? Reference { get; init; }
        public string? Description { get; init; }
        public decimal Debit { get; init; }
        public decimal Credit { get; init; }
        public Domain.Purchasing.PartyType? PartyType { get; init; }
        public Guid? PartyId { get; init; }
    }

    private static void RequireView(Actor actor) { actor.Require(Permissions.AccountsView); actor.Require(Permissions.JournalView); }

    /// <summary>Open-item management covers the whole ledger across branches.</summary>
    private static void RequireAllBranches(Actor actor)
    {
        if (actor.BranchScope is not null)
            throw new ForbiddenException("Account reconciliation covers the whole ledger; it needs access to all branches.");
    }

    private async Task<Account> AccountAsync(Actor actor, Guid accountId, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == accountId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("gl_clearing.account", "Account not found.");
        if (a.IsGroup) throw new BusinessRuleException("gl_clearing.account", "Choose a ledger account, not a group.");
        if (!Account.IsBalanceSheet(a.Type))
            throw new BusinessRuleException("gl_clearing.account_pnl", "Only balance-sheet accounts carry open items; income and expense accounts close to retained earnings.");
        if (OwnReconciliation.Contains(a.Subtype))
            throw new BusinessRuleException("gl_clearing.account_subledger",
                $"{a.Code} is a {a.Subtype.ToString().ToLowerInvariant()} ledger; use its own reconciliation (supplier / customer ageing, bank reconciliation).");
        return a;
    }

    private IQueryable<Row> Lines(Guid companyId, Guid accountId) =>
        from l in db.JournalLines.AsNoTracking()
        join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
        where l.CompanyId == companyId && l.AccountId == accountId && j.CompanyId == companyId && Journal.LedgerStatuses.Contains(j.Status)
        select new Row
        {
            LineId = l.Id, JournalId = j.Id, Number = j.Number, Date = j.JournalDate, CreatedAt = j.CreatedAt, LineNo = l.LineNo, Narration = j.Narration,
            Reference = j.Reference, Description = l.Description, Debit = l.Debit, Credit = l.Credit, PartyType = l.PartyType, PartyId = l.PartyId,
        };

    /// <summary>Journal lines of the account cleared by an active clearing dated on or before <paramref name="asOf"/>.</summary>
    private IQueryable<Guid> ClearedIds(Guid companyId, Guid accountId, DateOnly asOf) =>
        from cl in db.GlClearingLines.AsNoTracking()
        join c in db.GlClearings.AsNoTracking() on cl.ClearingId equals c.Id
        where c.CompanyId == companyId && c.AccountId == accountId && cl.Active && c.Status == GlClearingStatus.Active && c.ClearingDate <= asOf
        select cl.JournalLineId;

    public async Task<GlOpenItemsReport> OpenItemsAsync(Actor actor, Guid accountId, DateOnly asOf, CancellationToken ct = default)
    {
        RequireView(actor);
        RequireAllBranches(actor);
        var a = await AccountAsync(actor, accountId, ct);
        var all = Lines(actor.CompanyId, a.Id).Where(r => r.Date <= asOf);
        var balance = await all.SumAsync(r => r.Debit - r.Credit, ct);
        var cleared = ClearedIds(actor.CompanyId, a.Id, asOf);
        var open = all.Where(r => !cleared.Contains(r.LineId));
        var count = await open.CountAsync(ct);
        var rows = await open.OrderBy(r => r.Date).ThenBy(r => r.CreatedAt).ThenBy(r => r.LineNo).Take(MaxOpenItems).ToListAsync(ct);
        var openDebit = await open.SumAsync(r => r.Debit, ct);
        var openCredit = await open.SumAsync(r => r.Credit, ct);
        var clearedCount = await db.GlClearings.CountAsync(c => c.CompanyId == actor.CompanyId && c.AccountId == a.Id && c.Status == GlClearingStatus.Active && c.ClearingDate <= asOf, ct);

        var items = rows.Select(r => new GlOpenItem(r.LineId, r.JournalId, r.Number, r.Date, r.Narration, r.Reference, r.Description, r.Debit, r.Credit,
            asOf.DayNumber - r.Date.DayNumber, r.PartyType?.ToString(), r.PartyId)).ToList();
        (string Label, int Min, int Max)[] buckets = [("0–30 days", 0, 30), ("31–60 days", 31, 60), ("61–90 days", 61, 90), ("91–180 days", 91, 180), ("Over 180 days", 181, int.MaxValue)];
        var ageing = buckets.Select(b =>
        {
            var inB = items.Where(i => i.AgeDays >= b.Min && i.AgeDays <= b.Max).ToList();
            return new GlAgeBucket(b.Label, inB.Sum(i => i.Debit - i.Credit), inB.Count);
        }).ToList();
        return new GlOpenItemsReport(a.Id, a.Code, a.Name, asOf, balance, openDebit, openCredit, clearedCount, ageing, items, count > MaxOpenItems);
    }

    /// <summary>
    /// Groups of open items that net to zero: first by the same journal reference, then single debit/credit pairs of the same amount
    /// (same party preferred, oldest first). Suggestions only; the user confirms each.
    /// </summary>
    public async Task<IReadOnlyList<GlClearingSuggestion>> SuggestAsync(Actor actor, Guid accountId, DateOnly asOf, CancellationToken ct = default)
    {
        var report = await OpenItemsAsync(actor, accountId, asOf, ct);
        var used = new HashSet<Guid>();
        var result = new List<GlClearingSuggestion>();
        foreach (var g in report.Items.Where(i => Normalize(i.Reference) is { Length: > 0 }).GroupBy(i => Normalize(i.Reference)!))
        {
            if (g.Count() < 2 || g.Sum(i => i.Debit - i.Credit) != 0 || g.All(i => i.Debit > 0) || g.All(i => i.Credit > 0)) continue;
            result.Add(new GlClearingSuggestion("Reference", g.First().Reference!, g.Sum(i => i.Debit), g.Select(i => i.JournalLineId).ToList()));
            foreach (var i in g) used.Add(i.JournalLineId);
        }
        var credits = report.Items.Where(i => i.Credit > 0 && !used.Contains(i.JournalLineId)).ToList();
        foreach (var d in report.Items.Where(i => i.Debit > 0 && !used.Contains(i.JournalLineId)))
        {
            var match = credits.Where(c => c.Credit == d.Debit && !used.Contains(c.JournalLineId))
                .OrderByDescending(c => c.PartyId != null && c.PartyId == d.PartyId).ThenBy(c => Math.Abs(c.Date.DayNumber - d.Date.DayNumber)).FirstOrDefault();
            if (match is null) continue;
            used.Add(d.JournalLineId); used.Add(match.JournalLineId);
            result.Add(new GlClearingSuggestion("Amount", $"{d.JournalNumber ?? d.Date.ToString("yyyy-MM-dd")} ↔ {match.JournalNumber ?? match.Date.ToString("yyyy-MM-dd")}",
                d.Debit, [d.JournalLineId, match.JournalLineId]));
            if (result.Count >= 200) break;
        }
        return result;
    }

    private static string? Normalize(string? s) => s is null ? null : new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public async Task<(GlClearingView View, bool Replayed)> ClearAsync(Actor actor, GlClearingInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalPost);
        RequireAllBranches(actor);
        if (key is not null && await db.GlClearings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        var a = await AccountAsync(actor, input.AccountId, ct);
        var ids = (input.JournalLineIds ?? []).Distinct().ToList();
        if (ids.Count < 2) throw new BusinessRuleException("gl_clearing.lines", "Choose at least two items to clear.");
        if (ids.Count > MaxLines) throw new BusinessRuleException("gl_clearing.lines", $"Clear at most {MaxLines} items at a time.");
        if (input.ClearingDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1))
            throw new BusinessRuleException("gl_clearing.date", "The clearing date cannot be in the future.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialise clearings of one account, so two users cannot clear the same items at once.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM accounts WHERE id = {a.Id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var rows = await Lines(actor.CompanyId, a.Id).Where(r => ids.Contains(r.LineId)).ToListAsync(ct);
        if (rows.Count != ids.Count)
            throw new BusinessRuleException("gl_clearing.line", "Every item must be a posted entry on this account.");
        if (rows.Max(r => r.Date) > input.ClearingDate)
            throw new BusinessRuleException("gl_clearing.date", "The clearing date must be on or after the latest item cleared.");
        var taken = await db.GlClearingLines.AsNoTracking().Where(l => l.Active && ids.Contains(l.JournalLineId)).CountAsync(ct);
        if (taken > 0) throw new BusinessRuleException("gl_clearing.taken", "Some of these items are already cleared.");
        var net = rows.Sum(r => r.Debit - r.Credit);
        if (net != 0)
            throw new BusinessRuleException("gl_clearing.unbalanced", $"The items do not net to zero (difference {net:0.00}); post the correction first and include it.");

        var c = new GlClearing
        {
            CompanyId = actor.CompanyId, AccountId = a.Id, ClearingDate = input.ClearingDate, Status = GlClearingStatus.Active,
            Amount = rows.Sum(r => r.Debit), Notes = PurchasingSupport.Clean(input.Notes, 1000), IdempotencyKey = key,
            Number = await support.NumberAsync(actor.CompanyId, await HeadOfficeAsync(actor, ct), input.ClearingDate, DocType, Prefix, ct),
        };
        foreach (var r in rows)
            c.Lines.Add(new GlClearingLine { ClearingId = c.Id, CompanyId = actor.CompanyId, JournalLineId = r.LineId, Amount = r.Debit - r.Credit });
        db.GlClearings.Add(c);
        audit.Add(actor.CompanyId, "gl_clearing.created", nameof(GlClearing), c.Id, new { c.Number, account = a.Code, c.ClearingDate, c.Amount, items = rows.Count });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.GlClearings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } won)
                return (await GetAsync(actor, won.Id, ct), true);
            throw new BusinessRuleException("gl_clearing.taken", "Some of these items are already cleared.");
        }
        await tx.CommitAsync(ct);
        return (await GetAsync(actor, c.Id, ct), false);
    }

    /// <summary>Undoes a clearing: its items are open again. The clearing stays on record as reversed.</summary>
    public async Task<GlClearingView> ReverseAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalPost);
        RequireAllBranches(actor);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("gl_clearing.reason", "Give a reason for undoing the clearing.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM gl_clearings WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var c = await db.GlClearings.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Clearing not found.");
        if (c.Status == GlClearingStatus.Reversed) return await GetAsync(actor, id, ct);
        c.Status = GlClearingStatus.Reversed; c.ReversedBy = actor.UserId; c.ReversedAt = DateTimeOffset.UtcNow; c.ReversalReason = why;
        // The database opens the lines again (trigger rajex_gl_clearing_reversed) in the same statement as the status change.
        audit.Add(actor.CompanyId, "gl_clearing.reversed", nameof(GlClearing), c.Id, new { c.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<IReadOnlyList<GlClearingView>> ListAsync(Actor actor, Guid? accountId, CancellationToken ct = default)
    {
        RequireView(actor);
        RequireAllBranches(actor);
        var q = db.GlClearings.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId);
        if (accountId is { } aid) q = q.Where(c => c.AccountId == aid);
        var ids = await q.OrderByDescending(c => c.ClearingDate).ThenByDescending(c => c.CreatedAt).Take(200).Select(c => c.Id).ToListAsync(ct);
        return await ViewsAsync(actor, ids, ct);
    }

    public async Task<GlClearingView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireView(actor);
        RequireAllBranches(actor);
        return (await ViewsAsync(actor, [id], ct)).FirstOrDefault() ?? throw new NotFoundException("Clearing not found.");
    }

    private async Task<List<GlClearingView>> ViewsAsync(Actor actor, List<Guid> ids, CancellationToken ct)
    {
        var list = await db.GlClearings.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == actor.CompanyId && ids.Contains(c.Id)).ToListAsync(ct);
        var accIds = list.Select(c => c.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var lineIds = list.SelectMany(c => c.Lines).Select(l => l.JournalLineId).ToList();
        var lines = await (from l in db.JournalLines.AsNoTracking()
                           join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                           where lineIds.Contains(l.Id)
                           select new GlClearingLineView(l.Id, j.Id, j.Number, j.JournalDate, j.Narration, j.Reference, l.Debit, l.Credit)).ToDictionaryAsync(x => x.JournalLineId, ct);
        return ids.Select(id => list.FirstOrDefault(c => c.Id == id)).Where(c => c is not null).Select(c => new GlClearingView(c!.Id, c.Number, c.AccountId,
            accounts[c.AccountId].Code, accounts[c.AccountId].Name, c.ClearingDate, c.Status, c.Amount, c.Notes, c.CreatedBy, c.CreatedAt, c.ReversedBy, c.ReversedAt,
            c.ReversalReason, c.Lines.Select(l => lines[l.JournalLineId]).OrderBy(l => l.Date).ToList())).ToList();
    }

    private async Task<Guid> HeadOfficeAsync(Actor actor, CancellationToken ct) =>
        await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).OrderByDescending(b => b.IsHeadOffice).ThenBy(b => b.Code).Select(b => b.Id).FirstAsync(ct);
}
