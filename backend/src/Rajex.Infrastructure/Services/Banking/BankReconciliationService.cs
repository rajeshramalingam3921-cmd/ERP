using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Banking;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Banking;

public record BankAccountSummary(Guid Id, string Code, string Name, bool IsActive, decimal BookBalance, decimal? StatementBalance, DateOnly? StatementsFrom,
    DateOnly? StatementsTo, int Statements, int UnmatchedStatementLines, int UnmatchedBookLines);
public record StatementImportInput(Guid BankAccountId, string? FileName, string Csv, StatementMapping Mapping, decimal? OpeningBalance, decimal? ClosingBalance);
public record StatementPreviewInput(Guid BankAccountId, string Csv, StatementMapping? Mapping, decimal? OpeningBalance, decimal? ClosingBalance);
public record StatementPreview(List<string[]> Sample, int TotalRows, List<ParsedStatementLine> Lines, int LineCount, DateOnly? From, DateOnly? To,
    decimal? OpeningBalance, decimal? ClosingBalance, decimal Deposits, decimal Withdrawals, decimal? PreviousClosing, DateOnly? PreviousTo,
    [property: ServerText] List<string> Errors, int SkippedRows, bool Reversed, string[] DateFormats);
public record StatementSummary(Guid Id, Guid BankAccountId, DateOnly FromDate, DateOnly ToDate, decimal OpeningBalance, decimal ClosingBalance, string? FileName,
    int Lines, int MatchedLines, DateTimeOffset CreatedAt, string? CreatedByName, bool CanDelete);
public record StatementLineView(Guid Id, Guid StatementId, int LineNo, DateOnly Date, string Description, string? Reference, decimal Amount, decimal? Balance, Guid? MatchId);
public record BookLineView(Guid JournalLineId, Guid JournalId, string? Number, DateOnly Date, string Narration, string? Description, string? Reference,
    string BranchCode, string SourceType, decimal Amount, Guid? MatchId);
public record MatchView(Guid Id, decimal Amount, bool Suggested, DateTimeOffset CreatedAt, string? CreatedByName, List<StatementLineView> StatementLines, List<BookLineView> BookLines);
public record ReconciliationWorkspace(Guid BankAccountId, DateOnly From, DateOnly To, List<StatementLineView> StatementLines, List<BookLineView> BookLines, List<MatchView> Matches);
public record MatchSuggestion(Guid StatementLineId, Guid JournalLineId, int Score, [property: ServerText] string Reason);
public record MatchInput(Guid BankAccountId, List<Guid>? StatementLineIds, List<Guid>? JournalLineIds, bool Suggested = false);
public record SuggestionPair(Guid StatementLineId, Guid JournalLineId);
public record AcceptSuggestionsInput(Guid BankAccountId, List<SuggestionPair> Pairs);
public record ReconItem(DateOnly Date, string Description, string? Reference, decimal Amount, Guid? JournalId, Guid? StatementLineId);
public record BankReconciliationStatement(Guid BankAccountId, string Code, string Name, DateOnly AsOf, DateOnly? ReconciliationStart, DateOnly? StatementsTo,
    decimal BookBalance, List<ReconItem> DepositsNotCredited, List<ReconItem> PaymentsNotPresented, List<ReconItem> BankCreditsNotInBooks,
    List<ReconItem> BankDebitsNotInBooks, decimal OpeningDifference, decimal CalculatedBankBalance, decimal? StatementBalance, decimal? Difference, [property: ServerText] string Basis);
public record BankingProviderStatus(string Name, bool IsConfigured, [property: ServerText] string Message);
public record FetchStatementInput(Guid BankAccountId, DateOnly From, DateOnly To);

/// <summary>
/// Bank reconciliation: statements imported per bank ledger (in sequence, each opening with the previous closing balance), matched
/// with the ledger's posted journal lines, and the reconciliation statement for any date. Bank ledgers are company-wide, so every
/// operation needs access to all branches. Matching never changes the ledger.
/// </summary>
public class BankReconciliationService(RajexDbContext db, AuditWriter audit, IBankingProvider provider)
{
    private const int SuggestDays = 7;

    // ------------------------------------------------------------------ accounts and statements

    public async Task<List<BankAccountSummary>> AccountsAsync(Actor actor, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankView);
        var accounts = await BankAccountsQuery(actor.CompanyId).OrderBy(a => a.Code).ToListAsync(ct);
        var ids = accounts.Select(a => a.Id).ToList();
        var books = await (from l in db.JournalLines join j in db.Journals on l.JournalId equals j.Id
                           where j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && ids.Contains(l.AccountId)
                           group l by l.AccountId into g select new { g.Key, Net = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Net, ct);
        var stmts = await db.BankStatements.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).GroupBy(s => s.BankAccountId)
            .Select(g => new { g.Key, Count = g.Count(), From = g.Min(s => s.FromDate), To = g.Max(s => s.ToDate) }).ToDictionaryAsync(x => x.Key, ct);
        var last = await db.BankStatements.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId)
            .GroupBy(s => s.BankAccountId).Select(g => g.OrderByDescending(s => s.ToDate).Select(s => new { s.BankAccountId, s.ClosingBalance }).First())
            .ToDictionaryAsync(x => x.BankAccountId, x => x.ClosingBalance, ct);
        var unmatchedS = await db.BankStatementLines.Where(l => l.CompanyId == actor.CompanyId && !db.BankMatchStatementLines.Any(m => m.StatementLineId == l.Id))
            .GroupBy(l => l.BankAccountId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var unmatchedB = await (from l in db.JournalLines join j in db.Journals on l.JournalId equals j.Id
                                where j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && ids.Contains(l.AccountId)
                                      && !db.BankMatchJournalLines.Any(m => m.JournalLineId == l.Id)
                                group l by l.AccountId into g select new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return accounts.Select(a =>
        {
            var s = stmts.GetValueOrDefault(a.Id);
            return new BankAccountSummary(a.Id, a.Code, a.Name, a.IsActive, books.GetValueOrDefault(a.Id), s is null ? null : last.GetValueOrDefault(a.Id),
                s?.From, s?.To, s?.Count ?? 0, unmatchedS.GetValueOrDefault(a.Id), unmatchedB.GetValueOrDefault(a.Id));
        }).ToList();
    }

    public async Task<List<StatementSummary>> StatementsAsync(Actor actor, Guid accountId, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankView);
        await AccountAsync(actor, accountId, ct);
        var list = await db.BankStatements.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.BankAccountId == accountId)
            .OrderByDescending(s => s.ToDate)
            .Select(s => new
            {
                s.Id, s.BankAccountId, s.FromDate, s.ToDate, s.OpeningBalance, s.ClosingBalance, s.FileName, s.CreatedAt, s.CreatedBy,
                Lines = s.Lines.Count, Matched = s.Lines.Count(l => db.BankMatchStatementLines.Any(m => m.StatementLineId == l.Id)),
            }).ToListAsync(ct);
        var names = await UserNamesAsync(list.Select(x => x.CreatedBy), ct);
        return list.Select((s, i) => new StatementSummary(s.Id, s.BankAccountId, s.FromDate, s.ToDate, s.OpeningBalance, s.ClosingBalance, s.FileName, s.Lines,
            s.Matched, s.CreatedAt, s.CreatedBy is { } u ? names.GetValueOrDefault(u) : null, i == 0 && s.Matched == 0)).ToList();
    }

    public async Task<List<StatementLineView>> StatementLinesAsync(Actor actor, Guid statementId, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankView);
        if (!await db.BankStatements.AnyAsync(s => s.Id == statementId && s.CompanyId == actor.CompanyId, ct)) throw new NotFoundException("Statement not found.");
        return (await StatementLineViews(db.BankStatementLines.Where(l => l.StatementId == statementId)).ToListAsync(ct)).OrderBy(l => l.LineNo).ToList();
    }

    /// <summary>Reads the file with the mapping without saving anything; with no mapping returns only the first rows to choose columns from.</summary>
    public async Task<StatementPreview> PreviewAsync(Actor actor, StatementPreviewInput input, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        await AccountAsync(actor, input.BankAccountId, ct);
        if (input.Csv.Length > StatementCsv.MaxChars) throw new BusinessRuleException("statement.too_large", "The file is larger than 2 MB.");
        var rows = StatementCsv.Rows(input.Csv.TrimStart('﻿'));
        var prev = await LatestAsync(input.BankAccountId, ct);
        if (input.Mapping is null)
            return new StatementPreview(rows.Take(15).ToList(), rows.Count, [], 0, null, null, null, null, 0, 0, prev?.ClosingBalance, prev?.ToDate, [], 0, false, StatementCsv.DateFormats);
        var parsed = StatementCsv.Parse(input.Csv, input.Mapping);
        var errors = parsed.Errors.ToList();
        decimal? opening = null, closing = null;
        if (parsed.Lines.Count > 0)
            try { (opening, closing) = Balances(parsed.Lines, input.OpeningBalance, input.ClosingBalance); }
            catch (BusinessRuleException e) { errors.Add(e.Message); }
        if (parsed.Lines.Count > 0 && prev is not null)
            try { Continuity(prev, parsed.Lines[0].Date, opening); }
            catch (BusinessRuleException e) { errors.Add(e.Message); }
        return new StatementPreview(rows.Take(15).ToList(), rows.Count, parsed.Lines.Take(500).ToList(), parsed.Lines.Count, parsed.Lines.FirstOrDefault()?.Date,
            parsed.Lines.LastOrDefault()?.Date, opening, closing, parsed.Lines.Where(l => l.Amount > 0).Sum(l => l.Amount),
            -parsed.Lines.Where(l => l.Amount < 0).Sum(l => l.Amount), prev?.ClosingBalance, prev?.ToDate, errors, parsed.SkippedRows, parsed.Reversed, StatementCsv.DateFormats);
    }

    public async Task<StatementSummary> ImportAsync(Actor actor, StatementImportInput input, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        var parsed = StatementCsv.Parse(input.Csv, input.Mapping);
        if (parsed.Errors.Count > 0)
            throw new BusinessRuleException("statement.invalid", string.Join(" ", parsed.Errors.Take(10)) + (parsed.Errors.Count > 10 ? $" (and {parsed.Errors.Count - 10} more)" : ""));
        return await SaveAsync(actor, input.BankAccountId, input.FileName, parsed.Lines, input.OpeningBalance, input.ClosingBalance, ct);
    }

    public BankingProviderStatus ProviderStatus(Actor actor)
    {
        Require(actor, Permissions.BankView);
        return new BankingProviderStatus(provider.Name, provider.IsConfigured,
            provider.IsConfigured ? $"Statements can be fetched through {provider.Name}." : UnconfiguredBankingProvider.Message);
    }

    /// <summary>Fetches a statement from the configured banking connection and imports it like a file. Refused when none is configured.</summary>
    public async Task<StatementSummary> FetchAsync(Actor actor, FetchStatementInput input, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        var account = await AccountAsync(actor, input.BankAccountId, ct);
        if (input.To < input.From) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var feed = await provider.FetchStatementAsync(account.Code, input.From, input.To, ct);
        var lines = feed.Lines.Select((l, i) => new ParsedStatementLine(i + 1, l.Date, l.Description, l.Reference, l.Amount, l.Balance)).Where(l => l.Amount != 0).ToList();
        return await SaveAsync(actor, input.BankAccountId, $"{provider.Name} {input.From:yyyy-MM-dd}..{input.To:yyyy-MM-dd}", lines, feed.OpeningBalance, feed.ClosingBalance, ct);
    }

    /// <summary>Removes the latest statement of a ledger, only while none of its lines is matched.</summary>
    public async Task DeleteStatementAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await db.BankStatements.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Statement not found.");
        await LockAccountAsync(s.BankAccountId, ct);
        var latest = await LatestAsync(s.BankAccountId, ct);
        if (latest!.Id != s.Id) throw new BusinessRuleException("statement.not_latest", "Only the latest statement of a bank ledger can be removed.");
        if (await db.BankStatementLines.AnyAsync(l => l.StatementId == id && db.BankMatchStatementLines.Any(m => m.StatementLineId == l.Id), ct))
            throw new BusinessRuleException("statement.matched", "Unmatch this statement's lines before removing it.");
        db.BankStatements.Remove(s);
        audit.Add(actor.CompanyId, "bank_statement.deleted", nameof(BankStatement), s.Id, new { s.BankAccountId, s.FromDate, s.ToDate, s.FileName });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // ------------------------------------------------------------------ matching

    public async Task<ReconciliationWorkspace> WorkspaceAsync(Actor actor, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankView);
        await AccountAsync(actor, accountId, ct);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > 732) throw new BusinessRuleException("report.dates", "Choose a period of at most two years.");
        var stmt = await StatementLineViews(db.BankStatementLines.Where(l => l.CompanyId == actor.CompanyId && l.BankAccountId == accountId
                && l.TransactionDate >= from && l.TransactionDate <= to && !db.BankMatchStatementLines.Any(m => m.StatementLineId == l.Id)))
            .ToListAsync(ct);
        stmt = stmt.OrderBy(l => l.Date).ThenBy(l => l.LineNo).Take(2000).ToList();
        var book = (await BookLineViews(actor.CompanyId, accountId, from, to, unmatchedOnly: true).ToListAsync(ct))
            .OrderBy(b => b.Date).ThenBy(b => b.Number).Take(2000).ToList();
        var matchIds = await db.BankMatches.Where(m => m.CompanyId == actor.CompanyId && m.BankAccountId == accountId
                && (m.StatementLines.Any(x => db.BankStatementLines.Any(l => l.Id == x.StatementLineId && l.TransactionDate >= from && l.TransactionDate <= to))
                    || m.JournalLines.Any(x => db.JournalLines.Any(jl => jl.Id == x.JournalLineId && db.Journals.Any(j => j.Id == jl.JournalId && j.JournalDate >= from && j.JournalDate <= to)))))
            .OrderByDescending(m => m.CreatedAt).Select(m => m.Id).Take(300).ToListAsync(ct);
        return new ReconciliationWorkspace(accountId, from, to, stmt, book, await MatchViewsAsync(actor.CompanyId, accountId, matchIds, ct));
    }

    /// <summary>
    /// One-to-one suggestions between unmatched statement and ledger lines of the same amount within a week, best first: closer dates
    /// and a shared reference (journal number, reference or a cheque/UTR number in the narration) score higher. Nothing is matched.
    /// </summary>
    public async Task<List<MatchSuggestion>> SuggestAsync(Actor actor, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankView);
        await AccountAsync(actor, accountId, ct);
        var stmt = await db.BankStatementLines.AsNoTracking().Where(l => l.CompanyId == actor.CompanyId && l.BankAccountId == accountId
            && l.TransactionDate >= from && l.TransactionDate <= to && !db.BankMatchStatementLines.Any(m => m.StatementLineId == l.Id)).ToListAsync(ct);
        var lo = from.AddDays(-SuggestDays); var hi = to.AddDays(SuggestDays);
        var book = await BookLineViews(actor.CompanyId, accountId, lo, hi, unmatchedOnly: true).ToListAsync(ct);
        var byAmount = book.ToLookup(b => b.Amount);
        var candidates = new List<MatchSuggestion>();
        foreach (var s in stmt)
            foreach (var b in byAmount[s.Amount])
            {
                var days = Math.Abs(s.TransactionDate.DayNumber - b.Date.DayNumber);
                if (days > SuggestDays) continue;
                var text = $"{s.Description} {s.Reference}".ToUpperInvariant();
                var token = new[] { b.Number, b.Reference }.Concat(Tokens(b.Narration)).Concat(Tokens(b.Description))
                    .FirstOrDefault(t => t is { Length: >= 4 } && text.Contains(t.ToUpperInvariant()));
                var score = 60 - days * 5 + (token is null ? 0 : 40);
                var reason = (days == 0 ? "Same amount and date" : $"Same amount, {days} day(s) apart") + (token is null ? "" : $"; reference {token}");
                candidates.Add(new MatchSuggestion(s.Id, b.JournalLineId, score, reason));
            }
        var usedS = new HashSet<Guid>(); var usedB = new HashSet<Guid>();
        var result = new List<MatchSuggestion>();
        foreach (var c in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.StatementLineId))
            if (!usedS.Contains(c.StatementLineId) && !usedB.Contains(c.JournalLineId)) { usedS.Add(c.StatementLineId); usedB.Add(c.JournalLineId); result.Add(c); }
        return result;
    }

    public async Task<MatchView> MatchAsync(Actor actor, MatchInput input, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = await CreateMatchAsync(actor, input.BankAccountId, input.StatementLineIds ?? [], input.JournalLineIds ?? [], input.Suggested, ct);
        await tx.CommitAsync(ct);
        return (await MatchViewsAsync(actor.CompanyId, input.BankAccountId, [m.Id], ct)).Single();
    }

    /// <summary>Accepts suggested pairs together; if any pair is no longer valid nothing is matched.</summary>
    public async Task<int> AcceptAsync(Actor actor, AcceptSuggestionsInput input, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        if (input.Pairs.Count is 0 or > 1000) throw new BusinessRuleException("bank_match.count", "Choose between 1 and 1000 pairs.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var p in input.Pairs) await CreateMatchAsync(actor, input.BankAccountId, [p.StatementLineId], [p.JournalLineId], true, ct);
        await tx.CommitAsync(ct);
        return input.Pairs.Count;
    }

    public async Task UnmatchAsync(Actor actor, Guid matchId, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankReconcile);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var m = await db.BankMatches.Include(x => x.StatementLines).Include(x => x.JournalLines)
            .FirstOrDefaultAsync(x => x.Id == matchId && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Match not found.");
        await LockAccountAsync(m.BankAccountId, ct);
        db.BankMatches.Remove(m);
        audit.Add(actor.CompanyId, "bank_match.removed", nameof(BankMatch), m.Id, new
        {
            m.BankAccountId, m.Amount, statementLines = m.StatementLines.Select(x => x.StatementLineId), journalLines = m.JournalLines.Select(x => x.JournalLineId),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // ------------------------------------------------------------------ reconciliation statement

    /// <summary>
    /// The reconciliation statement on a date. An item is cleared when it is matched and every line of its match is dated on or
    /// before that date. Ledger lines before the first statement are taken as reconciled except through the opening difference
    /// (ledger balance less the first statement's opening balance), which shrinks as those older lines are matched.
    /// </summary>
    public async Task<BankReconciliationStatement> StatementAsync(Actor actor, Guid accountId, DateOnly asOf, CancellationToken ct = default)
    {
        Require(actor, Permissions.BankView);
        var account = await AccountAsync(actor, accountId, ct);
        var first = await db.BankStatements.AsNoTracking().Where(s => s.BankAccountId == accountId).OrderBy(s => s.FromDate).FirstOrDefaultAsync(ct);
        var lastTo = await db.BankStatements.Where(s => s.BankAccountId == accountId).MaxAsync(s => (DateOnly?)s.ToDate, ct);
        var start = first?.FromDate;

        var book = await BookLineViews(actor.CompanyId, accountId, to: asOf).ToListAsync(ct);
        var bookBalance = book.Sum(b => b.Amount);
        var stmt = await db.BankStatementLines.AsNoTracking().Where(l => l.BankAccountId == accountId && l.TransactionDate <= asOf).ToListAsync(ct);
        var matchS = await (from x in db.BankMatchStatementLines
                            join m in db.BankMatches on x.MatchId equals m.Id
                            join l in db.BankStatementLines on x.StatementLineId equals l.Id
                            where m.BankAccountId == accountId
                            select new { x.MatchId, x.StatementLineId, Date = l.TransactionDate }).ToListAsync(ct);
        var matchJ = await (from x in db.BankMatchJournalLines
                            join m in db.BankMatches on x.MatchId equals m.Id
                            join l in db.JournalLines on x.JournalLineId equals l.Id
                            join j in db.Journals on l.JournalId equals j.Id
                            where m.BankAccountId == accountId
                            select new { x.MatchId, x.JournalLineId, Date = j.JournalDate }).ToListAsync(ct);
        var latest = matchS.Select(x => (x.MatchId, x.Date)).Concat(matchJ.Select(x => (x.MatchId, x.Date)))
            .GroupBy(x => x.MatchId).ToDictionary(g => g.Key, g => g.Max(x => x.Date));
        var clearedS = matchS.Where(x => latest[x.MatchId] <= asOf).Select(x => x.StatementLineId).ToHashSet();
        var clearedJ = matchJ.Where(x => latest[x.MatchId] <= asOf).Select(x => x.JournalLineId).ToHashSet();

        List<ReconItem> outstanding = start is null ? [] : book.Where(b => b.Date >= start && !clearedJ.Contains(b.JournalLineId))
            .Select(b => new ReconItem(b.Date, b.Number is null ? b.Narration : $"{b.Number} · {b.Narration}", b.Reference, b.Amount, b.JournalId, null))
            .OrderBy(i => i.Date).ToList();
        var unrecorded = stmt.Where(s => !clearedS.Contains(s.Id)).OrderBy(s => s.TransactionDate).ThenBy(s => s.LineNo)
            .Select(s => new ReconItem(s.TransactionDate, s.Description, s.Reference, s.Amount, null, s.Id)).ToList();

        decimal openingDifference = 0, calculated = bookBalance;
        decimal? statementBalance = null;
        if (first is not null && asOf >= first.FromDate)
        {
            var bookBefore = book.Where(b => b.Date < first.FromDate).Sum(b => b.Amount);
            var preStartCleared = book.Where(b => b.Date < first.FromDate && clearedJ.Contains(b.JournalLineId)).Sum(b => b.Amount);
            openingDifference = bookBefore - first.OpeningBalance - preStartCleared;
            calculated = bookBalance - outstanding.Sum(i => i.Amount) + unrecorded.Sum(i => i.Amount) - openingDifference;
            statementBalance = first.OpeningBalance + stmt.Sum(s => s.Amount);
        }
        else { outstanding = []; unrecorded = []; }

        const string basis = "Ledger: posted journal lines on this bank ledger, all branches. Bank: imported statements. An item is cleared when it is matched " +
                             "and every line in its match is dated on or before the reconciliation date.";
        return new BankReconciliationStatement(account.Id, account.Code, account.Name, asOf, start, lastTo, bookBalance,
            outstanding.Where(i => i.Amount > 0).ToList(), outstanding.Where(i => i.Amount < 0).ToList(),
            unrecorded.Where(i => i.Amount > 0).ToList(), unrecorded.Where(i => i.Amount < 0).ToList(), openingDifference, calculated, statementBalance,
            statementBalance is null ? null : calculated - statementBalance, basis);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<BankMatch> CreateMatchAsync(Actor actor, Guid accountId, List<Guid> statementIds, List<Guid> journalLineIds, bool suggested, CancellationToken ct)
    {
        await AccountAsync(actor, accountId, ct);
        await LockAccountAsync(accountId, ct);
        statementIds = statementIds.Distinct().ToList(); journalLineIds = journalLineIds.Distinct().ToList();
        if (statementIds.Count + journalLineIds.Count < 2 || statementIds.Count + journalLineIds.Count > 200)
            throw new BusinessRuleException("bank_match.count", "A match needs at least two lines (and at most 200).");
        var s = await db.BankStatementLines.Where(l => statementIds.Contains(l.Id) && l.CompanyId == actor.CompanyId && l.BankAccountId == accountId).ToListAsync(ct);
        if (s.Count != statementIds.Count) throw new BusinessRuleException("bank_match.line", "A statement line was not found on this bank ledger.");
        var j = await (from l in db.JournalLines join jr in db.Journals on l.JournalId equals jr.Id
                       where journalLineIds.Contains(l.Id) && jr.CompanyId == actor.CompanyId && l.AccountId == accountId && Journal.LedgerStatuses.Contains(jr.Status)
                       select new { l.Id, Amount = l.Debit - l.Credit }).ToListAsync(ct);
        if (j.Count != journalLineIds.Count) throw new BusinessRuleException("bank_match.line", "A ledger line was not found as a posted entry on this bank ledger.");
        if (await db.BankMatchStatementLines.AnyAsync(x => statementIds.Contains(x.StatementLineId), ct)
            || await db.BankMatchJournalLines.AnyAsync(x => journalLineIds.Contains(x.JournalLineId), ct))
            throw new ConflictException("bank_match.already", "A line is already matched. Reload and try again.");
        var sTotal = s.Sum(x => x.Amount); var jTotal = j.Sum(x => x.Amount);
        if (sTotal != jTotal)
            throw new BusinessRuleException("bank_match.amount", $"The statement lines total {sTotal:0.00} and the ledger lines {jTotal:0.00}; a match must be equal.");
        if ((s.Count == 0 || j.Count == 0) && sTotal != 0)
            throw new BusinessRuleException("bank_match.one_side", "Lines from one side only can be matched together only when they cancel out.");
        var m = new BankMatch
        {
            CompanyId = actor.CompanyId, BankAccountId = accountId, Amount = sTotal, Suggested = suggested,
            StatementLines = statementIds.Select(id => new BankMatchStatementLine { StatementLineId = id }).ToList(),
            JournalLines = journalLineIds.Select(id => new BankMatchJournalLine { JournalLineId = id }).ToList(),
        };
        db.BankMatches.Add(m);
        audit.Add(actor.CompanyId, "bank_match.created", nameof(BankMatch), m.Id, new { accountId, m.Amount, suggested, statementIds, journalLineIds });
        await db.SaveChangesAsync(ct);
        return m;
    }

    private async Task<StatementSummary> SaveAsync(Actor actor, Guid accountId, string? fileName, List<ParsedStatementLine> lines, decimal? opening, decimal? closing,
        CancellationToken ct)
    {
        await AccountAsync(actor, accountId, ct);
        if (lines.Count == 0) throw new BusinessRuleException("statement.empty", "The statement has no transactions.");
        var (o, c) = Balances(lines, opening, closing);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockAccountAsync(accountId, ct);
        var hash = Hash(lines);
        if (await db.BankStatements.AnyAsync(s => s.BankAccountId == accountId && s.ContentHash == hash, ct))
            throw new ConflictException("statement.duplicate", "This statement has already been imported.");
        var prev = await LatestAsync(accountId, ct);
        if (prev is not null) Continuity(prev, lines[0].Date, o);
        var st = new BankStatement
        {
            CompanyId = actor.CompanyId, BankAccountId = accountId, FromDate = lines[0].Date, ToDate = lines[^1].Date, OpeningBalance = o, ClosingBalance = c,
            FileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim().Length > 200 ? fileName.Trim()[..200] : fileName.Trim(), ContentHash = hash,
        };
        st.Lines = lines.Select((l, i) => new BankStatementLine
        {
            StatementId = st.Id, CompanyId = actor.CompanyId, BankAccountId = accountId, LineNo = i + 1, TransactionDate = l.Date,
            Description = l.Description, Reference = l.Reference, Amount = l.Amount, Balance = l.Balance,
        }).ToList();
        db.BankStatements.Add(st);
        audit.Add(actor.CompanyId, "bank_statement.imported", nameof(BankStatement), st.Id, new { accountId, st.FromDate, st.ToDate, lines = lines.Count, o, c, st.FileName });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await StatementsAsync(actor, accountId, ct)).First(x => x.Id == st.Id);
    }

    /// <summary>Opening and closing balances from the running balance column, or as entered; they must agree with the lines.</summary>
    private static (decimal Opening, decimal Closing) Balances(List<ParsedStatementLine> lines, decimal? opening, decimal? closing)
    {
        var total = lines.Sum(l => l.Amount);
        if (lines.All(l => l.Balance is not null))
        {
            var o = lines[0].Balance!.Value - lines[0].Amount;
            var run = o;
            foreach (var l in lines)
            {
                run += l.Amount;
                if (run != l.Balance) throw new BusinessRuleException("statement.balance", $"Row {l.Row}: the balance {l.Balance:0.00} does not follow from the previous balance and the amount ({run:0.00}).");
            }
            if (opening is not null && opening != o) throw new BusinessRuleException("statement.balance", $"The opening balance entered differs from the file ({o:0.00}).");
            if (closing is not null && closing != run) throw new BusinessRuleException("statement.balance", $"The closing balance entered differs from the file ({run:0.00}).");
            return (o, run);
        }
        if (opening is null || closing is null)
            throw new BusinessRuleException("statement.balance", "The file has no balance column: enter the statement's opening and closing balances.");
        if (opening + total != closing)
            throw new BusinessRuleException("statement.balance", $"Opening {opening:0.00} plus the transactions ({total:0.00}) does not equal the closing balance {closing:0.00}.");
        return (opening.Value, closing.Value);
    }

    private static void Continuity(BankStatement prev, DateOnly firstDate, decimal? opening)
    {
        if (firstDate <= prev.ToDate)
            throw new BusinessRuleException("statement.continuity", $"The previous statement runs to {prev.ToDate:dd MMM yyyy}; this one must start after it.");
        if (opening is not null && opening != prev.ClosingBalance)
            throw new BusinessRuleException("statement.continuity", $"The opening balance {opening:0.00} does not equal the previous statement's closing balance {prev.ClosingBalance:0.00}.");
    }

    private static string Hash(List<ParsedStatementLine> lines)
    {
        var sb = new StringBuilder();
        foreach (var l in lines) sb.Append($"{l.Date:yyyy-MM-dd}|{l.Amount:0.00}|{l.Balance:0.00}|{l.Description}|{l.Reference}\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    private static IEnumerable<string> Tokens(string? text) =>
        (text ?? "").Split(new[] { ' ', '/', '-', ':', ',', '.', '#' }, StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length >= 5 && t.Any(char.IsDigit));

    private Task<BankStatement?> LatestAsync(Guid accountId, CancellationToken ct) =>
        db.BankStatements.AsNoTracking().Where(s => s.BankAccountId == accountId).OrderByDescending(s => s.ToDate).FirstOrDefaultAsync(ct);

    private IQueryable<Account> BankAccountsQuery(Guid companyId) =>
        db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && a.Subtype == AccountSubtype.Bank && !a.IsGroup);

    private async Task<Account> AccountAsync(Actor actor, Guid id, CancellationToken ct) =>
        await BankAccountsQuery(actor.CompanyId).FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Bank ledger not found.");

    private Task LockAccountAsync(Guid accountId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('bank_recon'), hashtext({accountId.ToString()}))", ct);

    private static void Require(Actor actor, string permission)
    {
        actor.Require(permission);
        if (actor.BranchScope is not null)
            throw new ForbiddenException("Bank ledgers are shared by all branches; bank reconciliation needs a user with access to all branches.");
    }

    private IQueryable<StatementLineView> StatementLineViews(IQueryable<BankStatementLine> q) =>
        q.AsNoTracking().Select(l => new StatementLineView(l.Id, l.StatementId, l.LineNo, l.TransactionDate, l.Description, l.Reference, l.Amount, l.Balance,
            db.BankMatchStatementLines.Where(m => m.StatementLineId == l.Id).Select(m => (Guid?)m.MatchId).FirstOrDefault()));

    /// <summary>Posted ledger lines of a bank ledger, filtered before projection so the database does the work.</summary>
    private IQueryable<BookLineView> BookLineViews(Guid companyId, Guid accountId, DateOnly? from = null, DateOnly? to = null, bool unmatchedOnly = false,
        List<Guid>? matchIds = null)
    {
        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals on l.JournalId equals j.Id
                where j.CompanyId == companyId && l.AccountId == accountId && Journal.LedgerStatuses.Contains(j.Status)
                select new { l, j };
        if (from is { } f) q = q.Where(x => x.j.JournalDate >= f);
        if (to is { } t) q = q.Where(x => x.j.JournalDate <= t);
        if (unmatchedOnly) q = q.Where(x => !db.BankMatchJournalLines.Any(m => m.JournalLineId == x.l.Id));
        if (matchIds is not null) q = q.Where(x => db.BankMatchJournalLines.Any(m => m.JournalLineId == x.l.Id && matchIds.Contains(m.MatchId)));
        return from x in q
               join b in db.Branches on x.j.BranchId equals b.Id
               let l = x.l
               let j = x.j
               select new BookLineView(l.Id, j.Id, j.Number, j.JournalDate, j.Narration, l.Description, j.Reference, b.Code, j.SourceType, l.Debit - l.Credit,
            db.BankMatchJournalLines.Where(m => m.JournalLineId == l.Id).Select(m => (Guid?)m.MatchId).FirstOrDefault());
    }

    private async Task<List<MatchView>> MatchViewsAsync(Guid companyId, Guid accountId, List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var matches = await db.BankMatches.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        var s = await StatementLineViews(db.BankStatementLines.Where(l => db.BankMatchStatementLines.Any(x => ids.Contains(x.MatchId) && x.StatementLineId == l.Id))).ToListAsync(ct);
        var b = await BookLineViews(companyId, accountId, matchIds: ids).ToListAsync(ct);
        var names = await UserNamesAsync(matches.Select(m => m.CreatedBy), ct);
        return matches.OrderByDescending(m => m.CreatedAt).Select(m => new MatchView(m.Id, m.Amount, m.Suggested, m.CreatedAt,
            m.CreatedBy is { } u ? names.GetValueOrDefault(u) : null,
            s.Where(x => x.MatchId == m.Id).OrderBy(x => x.Date).ToList(), b.Where(x => x.MatchId == m.Id).OrderBy(x => x.Date).ToList())).ToList();
    }

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }
}
