using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

/// <summary>A journal taken over from another system.</summary>
internal sealed record ImportedJournal(DateOnly Date, JournalType Type, string Narration, string? Reference, IReadOnlyList<JournalLineInput> Lines);
public record JournalInput(Guid BranchId, DateOnly JournalDate, string Narration, string? Reference, JournalType Type, IReadOnlyList<JournalLineInput> Lines,
    DateOnly? AutoReverseOn = null);
public record AutoReversalRow(Guid JournalId, string? Number, Guid BranchId, DateOnly JournalDate, DateOnly AutoReverseOn, string Narration, decimal Amount, bool Due);
public record AutoReversalDone(Guid JournalId, string? Number, Guid ReversalId, string? ReversalNumber, DateOnly ReversalDate);
public record AutoReversalFailed(Guid JournalId, string? Number, DateOnly AutoReverseOn, string Code, [property: ServerText] string Message);
public record AutoReversalRun(DateOnly AsOf, IReadOnlyList<AutoReversalDone> Reversed, IReadOnlyList<AutoReversalFailed> Failed);
public record JournalFilter(JournalStatus? Status, Guid? BranchId, DateOnly? From, DateOnly? To, string? Search, Guid? AccountId);

public record JournalCreateResult(Journal Journal, bool Replayed);

public class JournalService(RajexDbContext db, AuditWriter audit, SequenceService sequences, WorkflowService workflow)
{
    public const string DocumentType = "JOURNAL";
    public const string Prefix = "JV";
    public const string ManualSource = "ManualJournal";
    /// <summary>Opening balances and vouchers taken over from a Tally backup.</summary>
    public const string TallySource = "TallyImport";

    // ------------------------------------------------------------------ queries

    public async Task<Paged<Journal>> ListAsync(Actor actor, JournalFilter f, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalView);
        var q = db.Journals.AsNoTracking().Where(j => j.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(j => scope.Contains(j.BranchId));
        if (f.Status is { } s) q = q.Where(j => j.Status == s);
        if (f.BranchId is { } b) q = q.Where(j => j.BranchId == b);
        if (f.From is { } from) q = q.Where(j => j.JournalDate >= from);
        if (f.To is { } to) q = q.Where(j => j.JournalDate <= to);
        if (f.AccountId is { } acc) q = q.Where(j => j.Lines.Any(l => l.AccountId == acc));
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var term = $"%{f.Search.Trim()}%";
            q = q.Where(j => EF.Functions.ILike(j.Narration, term) || (j.Number != null && EF.Functions.ILike(j.Number, term)) || (j.Reference != null && EF.Functions.ILike(j.Reference, term)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(j => j.JournalDate).ThenByDescending(j => j.CreatedAt)
            .Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<Journal>(items, page.SafePage, page.SafeSize, total);
    }

    public async Task<Journal> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalView);
        var j = await db.Journals.AsNoTracking().Include(x => x.Lines.OrderBy(l => l.LineNo))
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Journal not found.");
        if (!actor.CanAccessBranch(j.BranchId)) throw new NotFoundException("Journal not found.");
        return j;
    }

    // ------------------------------------------------------------------ draft lifecycle

    /// <summary>Creates a draft. A repeated request with the same idempotency key returns the original journal.</summary>
    public async Task<JournalCreateResult> CreateDraftAsync(Actor actor, JournalInput input, string? idempotencyKey, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalCreate);
        if (input.Type is JournalType.Reversal or JournalType.System)
            throw new BusinessRuleException("journal.type", "Reversal and system journals are created by the system only.");

        if (idempotencyKey is not null)
        {
            var existing = await FindByKeyAsync(actor.CompanyId, idempotencyKey, ct);
            if (existing is not null) return new JournalCreateResult(existing, true);
        }

        await ValidateInputAsync(actor, input, ct);
        var j = new Journal
        {
            CompanyId = actor.CompanyId, Status = JournalStatus.Draft, IdempotencyKey = idempotencyKey, SourceType = "ManualJournal",
        };
        j.SourceId = j.Id;
        Apply(j, input);
        db.Journals.Add(j);
        audit.Add(actor.CompanyId, "journal.created", nameof(Journal), j.Id, new { j.JournalDate, j.TotalDebit, lines = j.Lines.Count });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (idempotencyKey is not null && IsUniqueViolation(ex))
        {
            // A concurrent request with the same key won the race: return its result.
            db.ChangeTracker.Clear();
            var winner = await FindByKeyAsync(actor.CompanyId, idempotencyKey, ct);
            if (winner is not null) return new JournalCreateResult(winner, true);
            throw;
        }
        return new JournalCreateResult(j, false);
    }

    public async Task<Journal> UpdateDraftAsync(Actor actor, Guid id, JournalInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalCreate);
        if (input.Type is JournalType.Reversal or JournalType.System)
            throw new BusinessRuleException("journal.type", "Reversal and system journals are created by the system only.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await LockAsync(actor, id, ct);
        if (!j.IsEditable) throw new BusinessRuleException("journal.not_editable", $"A {j.Status} journal cannot be edited.");
        await ValidateInputAsync(actor, input, ct);
        db.JournalLines.RemoveRange(j.Lines);
        await db.SaveChangesAsync(ct);
        j.Lines.Clear();
        Apply(j, input);
        audit.Add(actor.CompanyId, "journal.updated", nameof(Journal), j.Id, new { j.JournalDate, j.TotalDebit, lines = j.Lines.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return j;
    }

    public async Task<Journal> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await LockAsync(actor, id, ct);
        if (j.Status == JournalStatus.PendingApproval) return j; // idempotent
        if (j.Status != JournalStatus.Draft) throw new BusinessRuleException("journal.state", $"Only drafts can be submitted (current: {j.Status}).");
        await ResolveOpenPeriodAsync(actor.CompanyId, j.JournalDate, lockForPosting: false, ct);
        j.Status = JournalStatus.PendingApproval; j.SubmittedBy = actor.UserId; j.SubmittedAt = DateTimeOffset.UtcNow; j.RejectionReason = null;
        audit.Add(actor.CompanyId, "journal.submitted", nameof(Journal), j.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return j;
    }

    public async Task<Journal> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(Journal), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("journal.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await LockAsync(actor, id, ct);
        if (j.Status != JournalStatus.PendingApproval) throw new BusinessRuleException("journal.state", $"Only journals awaiting approval can be rejected (current: {j.Status}).");
        EnsureNotMaker(actor, j);
        await workflow.RejectAsync(actor, nameof(Journal), j.Id, reason, ct);
        j.Status = JournalStatus.Draft; j.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "journal.rejected", nameof(Journal), j.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return j;
    }

    public async Task<Journal> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await LockAsync(actor, id, ct);
        if (j.Status == JournalStatus.Cancelled) return j;
        if (j.Status is not (JournalStatus.Draft or JournalStatus.PendingApproval))
            throw new BusinessRuleException("journal.state", "Posted journals cannot be cancelled; reverse them instead.");
        j.Status = JournalStatus.Cancelled;
        audit.Add(actor.CompanyId, "journal.cancelled", nameof(Journal), j.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return j;
    }

    // ------------------------------------------------------------------ posting

    /// <summary>
    /// Approver (a different user from the maker) approves a submitted journal; it is posted in the same transaction. Under an approval chain that
    /// happens with the last step; before it the journal keeps waiting.
    /// </summary>
    public async Task<Journal> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(Journal), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await LockAsync(actor, id, ct);
        if (j.Status == JournalStatus.Posted && j.ApprovedBy == actor.UserId) return j; // repeated request
        if (j.Status != JournalStatus.PendingApproval)
            throw new BusinessRuleException("journal.state", $"Only journals awaiting approval can be approved (current: {j.Status}).");
        EnsureNotMaker(actor, j);
        if (await workflow.ApproveAsync(actor, nameof(Journal), j.Id, note, ct))
        {
            if (!actor.HasUnlimitedApproval && (actor.ApprovalLimit is null || j.TotalDebit > actor.ApprovalLimit))
                throw new ForbiddenException($"Journal value {j.TotalDebit:0.00} exceeds your approval limit.");
            j.ApprovedBy = actor.UserId; j.ApprovedAt = DateTimeOffset.UtcNow;
            await PostInternalAsync(actor, j, ct);
        }
        else await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return j;
    }

    /// <summary>Direct posting, allowed only when neither the company nor an approval chain asks for approval.</summary>
    public async Task<Journal> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalPost);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var j = await LockAsync(actor, id, ct);
        if (j.Status == JournalStatus.Posted) return j; // repeated request
        var requiresApproval = await db.Companies.Where(c => c.Id == actor.CompanyId).Select(c => c.RequireJournalApproval).FirstAsync(ct);
        if (requiresApproval)
            throw new BusinessRuleException("journal.approval_required", "This company requires approval: submit the journal for approval instead.");
        if (j.Status != JournalStatus.Draft)
            throw new BusinessRuleException("journal.state", $"Only drafts can be posted (current: {j.Status}).");
        if (await workflow.AppliesAsync(actor.CompanyId, nameof(Journal), j.TotalDebit, ct))
            throw new BusinessRuleException("journal.approval_required", "An approval chain applies to this journal: submit it for approval instead.");
        await PostInternalAsync(actor, j, ct);
        await tx.CommitAsync(ct);
        return j;
    }

    /// <summary>Creates and posts an offsetting journal, then marks the original as reversed. Nothing is deleted or overwritten.</summary>
    public async Task<Journal> ReverseAsync(Actor actor, Guid id, DateOnly reversalDate, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalReverse);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("journal.reason_required", "A reversal reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var original = await LockAsync(actor, id, ct);
        // An imported Tally voucher has no document in the ERP that could be cancelled instead.
        if (original.SourceType is not (ManualSource or TallySource))
            throw new BusinessRuleException("journal.system_source",
                $"This journal was posted by a {original.SourceType} document; cancel that document instead so both stay consistent.");
        var rev = await ReverseCoreAsync(actor, original, reversalDate, reason, ct);
        await tx.CommitAsync(ct);
        return rev;
    }

    // ------------------------------------------------------------------ accruals (auto-reversal)

    /// <summary>Posted manual journals marked to reverse and not yet reversed; <c>Due</c> when the reversal date is on or before <paramref name="asOf"/>.</summary>
    public async Task<IReadOnlyList<AutoReversalRow>> PendingAutoReversalsAsync(Actor actor, DateOnly asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalView);
        var q = db.Journals.AsNoTracking().Where(j => j.CompanyId == actor.CompanyId && j.Status == JournalStatus.Posted && j.AutoReverseOn != null
            && j.SourceType == ManualSource);
        if (actor.BranchScope is { } scope) q = q.Where(j => scope.Contains(j.BranchId));
        return await q.OrderBy(j => j.AutoReverseOn).ThenBy(j => j.Number)
            .Select(j => new AutoReversalRow(j.Id, j.Number, j.BranchId, j.JournalDate, j.AutoReverseOn!.Value, j.Narration, j.TotalDebit, j.AutoReverseOn <= asOf))
            .Take(1000).ToListAsync(ct);
    }

    /// <summary>
    /// Posts the reversal of every accrual due on or before <paramref name="asOf"/>, each dated on its own auto-reversal date and each in its own
    /// transaction, so one closed period does not block the rest. Re-running is safe: a reversed journal is no longer pending.
    /// </summary>
    public async Task<AutoReversalRun> RunAutoReversalsAsync(Actor actor, DateOnly asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalReverse);
        if (asOf > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
            throw new BusinessRuleException("journal.auto_reverse_future", "Reversals can be run up to today only.");
        var due = (await PendingAutoReversalsAsync(actor, asOf, ct)).Where(r => r.Due).ToList();
        var done = new List<AutoReversalDone>();
        var failed = new List<AutoReversalFailed>();
        foreach (var r in due)
        {
            try
            {
                var rev = await ReverseAsync(actor, r.JournalId, r.AutoReverseOn, "Automatic reversal of accrual", ct);
                done.Add(new AutoReversalDone(r.JournalId, r.Number, rev.Id, rev.Number, rev.JournalDate));
            }
            catch (BusinessRuleException ex)
            {
                db.ChangeTracker.Clear();
                failed.Add(new AutoReversalFailed(r.JournalId, r.Number, r.AutoReverseOn, ex.Code, ex.Message));
            }
        }
        audit.Add(actor.CompanyId, "journal.auto_reversal_run", nameof(Journal), null, new { asOf, reversed = done.Count, failed = failed.Count });
        await db.SaveChangesAsync(ct);
        return new AutoReversalRun(asOf, done, failed);
    }

    /// <summary>
    /// Reverses a journal posted by a source document (GRN, supplier invoice, payment). The caller owns the transaction
    /// and has already checked the caller's permission on the source document.
    /// </summary>
    internal async Task<Journal> ReverseSystemJournalAsync(Actor actor, Guid journalId, DateOnly reversalDate, string reason, CancellationToken ct)
    {
        var original = await LockAsync(actor, journalId, ct);
        return await ReverseCoreAsync(actor, original, reversalDate, reason, ct);
    }

    /// <summary>
    /// Creates and posts a journal on behalf of a source document. The caller owns the transaction, has authorised the
    /// action and built balanced lines; the same validation as manual posting (accounts, parties, open period) still runs.
    /// </summary>
    internal async Task<Journal> PostSystemJournalAsync(Actor actor, Guid branchId, DateOnly date, string narration, string? reference,
        string sourceType, Guid sourceId, IReadOnlyList<JournalLineInput> lines, CancellationToken ct)
    {
        var j = new Journal
        {
            CompanyId = actor.CompanyId, Status = JournalStatus.Draft, Type = JournalType.System,
            SourceType = sourceType, SourceId = sourceId,
        };
        Apply(j, new JournalInput(branchId, date, narration.Truncate(1000), reference?.Truncate(100), JournalType.System, lines));
        db.Journals.Add(j);
        await db.SaveChangesAsync(ct);
        await PostInternalAsync(actor, j, ct);
        return j;
    }

    /// <summary>
    /// Creates and posts many journals taken over from another system, numbered in the given order. The caller owns the transaction, has authorised the import, has
    /// checked the accounts and parties of the lines and writes one audit entry for all. The lines, the open period and the balance (also by the database) are checked
    /// as for any other journal. <paramref name="posted"/> is told how many are posted so far.
    /// </summary>
    internal async Task PostImportedAsync(Actor actor, Guid branchId, IReadOnlyList<ImportedJournal> journals, Action<int> posted, CancellationToken ct)
    {
        var periods = new Dictionary<DateOnly, (AccountingPeriod Period, FinancialYear Year)>();
        foreach (var date in journals.Select(j => j.Date).Distinct().Order())
            periods[date] = periods.Values.FirstOrDefault(p => p.Period.StartDate <= date && p.Period.EndDate >= date) is { Period: not null } known
                ? known : await ResolveOpenPeriodAsync(actor.CompanyId, date, lockForPosting: true, ct);
        var numbers = new Dictionary<Guid, Queue<string>>();
        foreach (var year in journals.GroupBy(j => periods[j.Date].Year.Id))
            numbers[year.Key] = new(await sequences.NextManyAsync(actor.CompanyId, branchId, year.Key, DocumentType, Prefix, year.Count(), ct));

        var done = 0;
        foreach (var some in journals.Chunk(200))
        {
            foreach (var x in some)
            {
                JournalRules.ValidateLines(x.Lines);
                var (period, year) = periods[x.Date];
                var j = new Journal
                {
                    CompanyId = actor.CompanyId, Status = JournalStatus.Draft, SourceType = TallySource,
                    FinancialYearId = year.Id, PeriodId = period.Id, Number = numbers[year.Id].Dequeue(),
                };
                Apply(j, new JournalInput(branchId, x.Date, x.Narration.Truncate(1000), x.Reference?.Truncate(100), x.Type, x.Lines));
                db.Journals.Add(j);
            }
            await db.SaveChangesAsync(ct);
            var ids = db.ChangeTracker.Entries<Journal>().Select(e => e.Entity.Id).ToList();
            db.ChangeTracker.Clear();
            var now = DateTimeOffset.UtcNow;
            await db.Journals.Where(j => ids.Contains(j.Id)).ExecuteUpdateAsync(u => u
                .SetProperty(j => j.Status, JournalStatus.Posted).SetProperty(j => j.PostedBy, actor.UserId).SetProperty(j => j.PostedAt, now), ct);
            posted(done += some.Length);
        }
    }

    private IQueryable<Journal> Imported(Guid companyId) => db.Journals.Where(j => j.CompanyId == companyId && j.SourceType == TallySource);

    /// <summary>Refuses unless the books hold nothing but journals taken over from another system, all in open periods.</summary>
    internal async Task RequireImportedRemovableAsync(Actor actor, bool lockPeriods, CancellationToken ct)
    {
        if (await db.Journals.AnyAsync(j => j.CompanyId == actor.CompanyId && j.SourceType != TallySource && (j.Number != null || Journal.LedgerStatuses.Contains(j.Status)), ct))
            throw new BusinessRuleException("tally_backup.other_entries", "This company has other entries since the import, so the import cannot be undone.");
        foreach (var date in await Imported(actor.CompanyId).GroupBy(j => j.PeriodId).Select(g => g.Min(j => j.JournalDate)).OrderBy(d => d).ToListAsync(ct))
            await ResolveOpenPeriodAsync(actor.CompanyId, date, lockPeriods, ct);
    }

    /// <summary>
    /// Deletes the journals taken over from another system and gives their numbers back. Posted journals are never deleted otherwise: the database allows it for these
    /// only, and only while the transaction names the company. The caller owns the transaction, has authorised the removal and writes the audit entry.
    /// </summary>
    internal async Task<int> RemoveImportedAsync(Actor actor, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Imported journals must be removed inside a transaction.");
        // Nobody gets a number in this company until the transaction ends, so no entry can follow the check below.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM document_sequences WHERE company_id = {actor.CompanyId} FOR UPDATE", ct);
        await RequireImportedRemovableAsync(actor, lockPeriods: true, ct);
        var series = await Imported(actor.CompanyId).GroupBy(j => new { j.BranchId, j.FinancialYearId }).Select(g => new { g.Key.BranchId, g.Key.FinancialYearId, Count = g.LongCount(j => j.Number != null) }).ToListAsync(ct);
        foreach (var s in series) actor.RequireBranch(s.BranchId);

        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('rajex.undo_tally_import', {actor.CompanyId.ToString()}, true)", ct);
        await db.JournalLines.Where(l => Imported(actor.CompanyId).Any(j => j.Id == l.JournalId)).ExecuteDeleteAsync(ct);
        var removed = await Imported(actor.CompanyId).ExecuteDeleteAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('rajex.undo_tally_import', '', true)", ct);
        foreach (var s in series)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE document_sequences SET last_number = last_number - {s.Count}, updated_at = now()
                WHERE company_id = {actor.CompanyId} AND branch_id = {s.BranchId} AND financial_year_id = {s.FinancialYearId} AND document_type = {DocumentType}
                """, ct);
        return removed;
    }

    private async Task<Journal> ReverseCoreAsync(Actor actor, Journal original, DateOnly reversalDate, string reason, CancellationToken ct)
    {
        if (original.Status == JournalStatus.Reversed && original.ReversedById is { } existingId)
            return await db.Journals.Include(x => x.Lines).FirstAsync(x => x.Id == existingId, ct); // repeated request
        if (original.Status != JournalStatus.Posted)
            throw new BusinessRuleException("journal.state", $"Only posted journals can be reversed (current: {original.Status}).");
        if (original.Type == JournalType.Reversal)
            throw new BusinessRuleException("journal.reverse_reversal", "A reversal entry cannot itself be reversed.");
        if (reversalDate < original.JournalDate)
            throw new BusinessRuleException("journal.reversal_date", "The reversal date cannot be before the original journal date.");

        var rev = new Journal
        {
            CompanyId = actor.CompanyId, Status = JournalStatus.Draft, Type = JournalType.Reversal, BranchId = original.BranchId,
            JournalDate = reversalDate, Narration = $"Reversal of {original.Number}: {reason.Trim()}".Truncate(1000),
            Reference = original.Number, SourceType = original.SourceType, SourceId = original.SourceId, ReversalOfId = original.Id,
        };
        AddLines(rev, JournalRules.ReversalOf(original.Lines));
        db.Journals.Add(rev);
        await db.SaveChangesAsync(ct);
        await PostInternalAsync(actor, rev, ct);

        original.Status = JournalStatus.Reversed;
        original.ReversedById = rev.Id;
        audit.Add(actor.CompanyId, "journal.reversed", nameof(Journal), original.Id, new { reversal = rev.Id, rev.Number, reason });
        await db.SaveChangesAsync(ct);
        return rev;
    }

    private async Task PostInternalAsync(Actor actor, Journal j, CancellationToken ct)
    {
        // Re-validate everything at posting time: accounts may have been deactivated since the draft was saved.
        var lines = j.Lines.OrderBy(l => l.LineNo)
            .Select(l => new JournalLineInput(l.AccountId, l.Debit, l.Credit, l.Description, l.CostCentreId, l.PartyType, l.PartyId, l.InternalOrderId)).ToList();
        JournalRules.ValidateLines(lines);
        // A reversal may hit an internal order that has since been completed or closed: it only undoes an earlier posting.
        await ValidateReferencesAsync(actor.CompanyId, j.BranchId, lines, ct, reversal: j.Type == JournalType.Reversal);
        if (j.Type is not (JournalType.System or JournalType.Reversal)) await EnsureNoInventoryLedgerAsync(actor.CompanyId, lines, ct);
        var (period, fy) = await ResolveOpenPeriodAsync(actor.CompanyId, j.JournalDate, lockForPosting: true, ct);

        j.FinancialYearId = fy.Id;
        j.PeriodId = period.Id;
        j.Number = await sequences.NextAsync(actor.CompanyId, j.BranchId, fy.Id, DocumentType, Prefix, ct);
        j.Status = JournalStatus.Posted;
        j.PostedBy = actor.UserId;
        j.PostedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "journal.posted", nameof(Journal), j.Id, new { j.Number, j.TotalDebit, j.JournalDate });
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ helpers

    private Task<Journal?> FindByKeyAsync(Guid companyId, string key, CancellationToken ct) =>
        db.Journals.Include(x => x.Lines.OrderBy(l => l.LineNo)).FirstOrDefaultAsync(x => x.CompanyId == companyId && x.IdempotencyKey == key, ct);

    /// <summary>Loads a journal with a row lock so concurrent approve/post/reverse requests serialise.</summary>
    private async Task<Journal> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM journals WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var j = await db.Journals.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Journal not found.");
        if (!actor.CanAccessBranch(j.BranchId)) throw new NotFoundException("Journal not found.");
        return j;
    }

    private static void EnsureNotMaker(Actor actor, Journal j)
    {
        if (j.CreatedBy == actor.UserId || j.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or reject a journal you created or submitted.");
    }

    private async Task<(AccountingPeriod Period, FinancialYear Year)> ResolveOpenPeriodAsync(Guid companyId, DateOnly date, bool lockForPosting, CancellationToken ct)
    {
        var period = await db.AccountingPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.CompanyId == companyId && p.StartDate <= date && p.EndDate >= date, ct)
            ?? throw new BusinessRuleException("period.missing", $"No accounting period exists for {date:yyyy-MM-dd}. Create the financial year first.");
        if (lockForPosting)
        {
            // Shared lock: blocks a concurrent period close until this posting commits.
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM accounting_periods WHERE id = {period.Id} FOR SHARE", ct);
            period = await db.AccountingPeriods.AsNoTracking().FirstAsync(p => p.Id == period.Id, ct);
        }
        if (period.Status != PeriodStatus.Open)
            throw new BusinessRuleException("period.closed", $"The accounting period {period.Name} is closed.");
        var fy = await db.FinancialYears.AsNoTracking().FirstAsync(f => f.Id == period.FinancialYearId, ct);
        if (fy.Status != FinancialYearStatus.Open)
            throw new BusinessRuleException("period.fy_closed", $"Financial year {fy.Code} is closed.");
        return (period, fy);
    }

    private async Task ValidateInputAsync(Actor actor, JournalInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Narration)) throw new BusinessRuleException("journal.narration_required", "Narration is required.");
        if (input.AutoReverseOn is { } rev)
        {
            if (input.Type != JournalType.Manual)
                throw new BusinessRuleException("journal.auto_reverse_type", "Only manual journals can be set to reverse automatically.");
            if (rev <= input.JournalDate)
                throw new BusinessRuleException("journal.auto_reverse_date", "The auto-reversal date must be after the journal date.");
            if (rev.DayNumber - input.JournalDate.DayNumber > 366)
                throw new BusinessRuleException("journal.auto_reverse_date", "The auto-reversal date must be within a year of the journal date.");
        }
        actor.RequireBranch(input.BranchId);
        JournalRules.ValidateLines(input.Lines);
        await ValidateReferencesAsync(actor.CompanyId, input.BranchId, input.Lines, ct);
        await EnsureNoInventoryLedgerAsync(actor.CompanyId, input.Lines, ct);
        if (!await db.AccountingPeriods.AnyAsync(p => p.CompanyId == actor.CompanyId && p.StartDate <= input.JournalDate && p.EndDate >= input.JournalDate, ct))
            throw new BusinessRuleException("period.missing", $"No accounting period exists for {input.JournalDate:yyyy-MM-dd}. Create the financial year first.");
    }

    /// <summary>
    /// Inventory ledgers carry the value of the stock records, so only stock documents (receipts, deliveries, adjustments, returns)
    /// may post to them. A manual journal would make the ledger disagree with the stock valuation.
    /// </summary>
    private async Task EnsureNoInventoryLedgerAsync(Guid companyId, IReadOnlyList<JournalLineInput> lines, CancellationToken ct)
    {
        var ids = lines.Select(l => l.AccountId).Distinct().ToList();
        var inv = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && ids.Contains(a.Id) && (a.Subtype == AccountSubtype.Inventory || a.Subtype == AccountSubtype.GoodsInTransit))
            .Select(a => a.Code + " " + a.Name).FirstOrDefaultAsync(ct);
        if (inv is not null)
            throw new BusinessRuleException("journal.inventory_account", $"{inv} is an inventory ledger; record stock through goods receipts, deliveries or stock adjustments instead of a journal.");
    }

    /// <summary>Every referenced branch, account and cost centre must belong to the same company and be usable.</summary>
    private async Task ValidateReferencesAsync(Guid companyId, Guid branchId, IReadOnlyList<JournalLineInput> lines, CancellationToken ct, bool reversal = false)
    {
        if (!await db.Branches.AnyAsync(b => b.Id == branchId && b.CompanyId == companyId && b.IsActive, ct))
            throw new BusinessRuleException("journal.branch", "Branch not found or inactive.");

        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accountIds.Contains(a.Id) && a.CompanyId == companyId)
            .ToDictionaryAsync(a => a.Id, ct);
        for (var i = 0; i < lines.Count; i++)
        {
            if (!accounts.TryGetValue(lines[i].AccountId, out var acc))
                throw new BusinessRuleException("journal.account", $"Line {i + 1}: account not found.");
            if (acc.IsGroup) throw new BusinessRuleException("journal.group_account", $"Line {i + 1}: {acc.Code} {acc.Name} is a group; post to a ledger account.");
            if (!acc.IsActive) throw new BusinessRuleException("journal.inactive_account", $"Line {i + 1}: account {acc.Code} is inactive.");
            if ((lines[i].PartyType is null) != (lines[i].PartyId is null))
                throw new BusinessRuleException("journal.party", $"Line {i + 1}: party type and party must be given together.");
            // Control accounts carry a sub-ledger: every payable line must name its supplier so the sub-ledger reconciles.
            if (acc.Subtype == AccountSubtype.Payable && lines[i].PartyType != PartyType.Supplier)
                throw new BusinessRuleException("journal.party_required", $"Line {i + 1}: {acc.Code} {acc.Name} is a payables control account; select the supplier.");
            if (acc.Subtype == AccountSubtype.Receivable && lines[i].PartyType != PartyType.Customer)
                throw new BusinessRuleException("journal.party_required", $"Line {i + 1}: {acc.Code} {acc.Name} is a receivables control account; select the customer.");
        }

        var supplierIds = lines.Where(l => l.PartyType == PartyType.Supplier).Select(l => l.PartyId!.Value).Distinct().ToList();
        if (supplierIds.Count > 0)
        {
            var found = await db.Suppliers.CountAsync(s => supplierIds.Contains(s.Id) && s.CompanyId == companyId, ct);
            if (found != supplierIds.Count) throw new BusinessRuleException("journal.party", "A supplier on this journal was not found.");
        }
        var customerIds = lines.Where(l => l.PartyType == PartyType.Customer).Select(l => l.PartyId!.Value).Distinct().ToList();
        if (customerIds.Count > 0)
        {
            var found = await db.Customers.CountAsync(c => customerIds.Contains(c.Id) && c.CompanyId == companyId, ct);
            if (found != customerIds.Count) throw new BusinessRuleException("journal.party", "A customer on this journal was not found.");
        }
        var employeeIds = lines.Where(l => l.PartyType == PartyType.Employee).Select(l => l.PartyId!.Value).Distinct().ToList();
        if (employeeIds.Count > 0)
        {
            var found = await db.Employees.CountAsync(e => employeeIds.Contains(e.Id) && e.CompanyId == companyId, ct);
            if (found != employeeIds.Count) throw new BusinessRuleException("journal.party", "An employee on this journal was not found.");
        }

        var ccIds = lines.Where(l => l.CostCentreId is not null).Select(l => l.CostCentreId!.Value).Distinct().ToList();
        if (ccIds.Count > 0)
        {
            var found = await db.CostCentres.CountAsync(c => ccIds.Contains(c.Id) && c.CompanyId == companyId && c.IsActive, ct);
            if (found != ccIds.Count) throw new BusinessRuleException("journal.cost_centre", "A cost centre was not found or is inactive.");
        }

        var orderIds = lines.Where(l => l.InternalOrderId is not null).Select(l => l.InternalOrderId!.Value).Distinct().ToList();
        if (orderIds.Count > 0)
        {
            var orders = await db.InternalOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id) && o.CompanyId == companyId).ToListAsync(ct);
            if (orders.Count != orderIds.Count) throw new BusinessRuleException("journal.internal_order", "An internal order on this journal was not found.");
            if (!reversal && orders.FirstOrDefault(o => o.Status != InternalOrderStatus.Released) is { } closed)
                throw new BusinessRuleException("journal.internal_order_status", $"Internal order {closed.Code} is {closed.Status} and does not accept postings; release it first.");
            var accIds = lines.Where(l => l.InternalOrderId is not null).Select(l => l.AccountId).Distinct().ToList();
            if (await db.Accounts.AnyAsync(a => accIds.Contains(a.Id) && a.Type != AccountType.Expense && a.Type != AccountType.Income, ct))
                throw new BusinessRuleException("journal.internal_order_account", "Internal orders collect income and expenses only; remove the order from balance-sheet lines.");
        }
    }

    private static void Apply(Journal j, JournalInput input)
    {
        j.BranchId = input.BranchId;
        j.JournalDate = input.JournalDate;
        j.Narration = input.Narration.Trim();
        j.Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim();
        j.Type = input.Type;
        j.AutoReverseOn = input.AutoReverseOn;
        AddLines(j, input.Lines);
    }

    private static void AddLines(Journal j, IReadOnlyList<JournalLineInput> lines)
    {
        var n = 0;
        foreach (var l in lines)
            j.Lines.Add(new JournalLine
            {
                JournalId = j.Id, CompanyId = j.CompanyId, LineNo = ++n, AccountId = l.AccountId, CostCentreId = l.CostCentreId, InternalOrderId = l.InternalOrderId,
                Debit = l.Debit, Credit = l.Credit, Description = string.IsNullOrWhiteSpace(l.Description) ? null : l.Description.Trim().Truncate(500),
                PartyType = l.PartyId is null ? null : l.PartyType, PartyId = l.PartyType is null ? null : l.PartyId,
            });
        var (dr, cr) = JournalRules.Totals(lines);
        j.TotalDebit = dr;
        j.TotalCredit = cr;
    }

    private static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

internal static class StringExtensions
{
    public static string Truncate(this string s, int max) => s.Length <= max ? s : s[..max];
}
