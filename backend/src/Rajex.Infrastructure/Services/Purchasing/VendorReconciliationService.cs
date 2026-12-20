using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record VendorStatementLineInput(DateOnly Date, [MaxLength(100)] string? Reference, [MaxLength(300)] string? Description, decimal Debit, decimal Credit);
public record VendorReconciliationInput(Guid SupplierId, DateOnly FromDate, DateOnly ToDate, decimal StatementBalance, [MaxLength(1000)] string? Notes,
    [Required, MaxLength(2000)] List<VendorStatementLineInput> Lines);
public record VendorMatchInput(Guid? JournalLineId);

public enum StatementMatch { Matched, AmountDifference, OnlyInStatement }
public record VendorStatementLineView(Guid Id, int LineNo, DateOnly Date, string? Reference, string? Description, decimal Debit, decimal Credit,
    StatementMatch Match, Guid? JournalLineId, string? JournalNumber, DateOnly? LedgerDate, decimal? LedgerAmount, decimal Difference, bool ManualMatch);
public record VendorLedgerEntryView(Guid JournalLineId, Guid JournalId, string? JournalNumber, DateOnly Date, string Narration, string? DocumentNumber,
    decimal Debit, decimal Credit, bool Matched);
public record VendorReconciliationView(Guid Id, string Number, Guid SupplierId, string SupplierCode, string SupplierName, DateOnly FromDate, DateOnly ToDate,
    VendorReconciliationStatus Status, string? Notes, decimal StatementBalance, decimal LedgerOpening, decimal LedgerClosing, decimal Difference,
    decimal OnlyInStatement, decimal OnlyInLedger, decimal AmountDifferences, decimal Unexplained, IReadOnlyList<VendorStatementLineView> Lines,
    IReadOnlyList<VendorLedgerEntryView> UnmatchedLedger, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);
public record VendorReconciliationRow(Guid Id, string Number, Guid SupplierId, string SupplierName, DateOnly FromDate, DateOnly ToDate,
    VendorReconciliationStatus Status, decimal StatementBalance, DateTimeOffset CreatedAt);

/// <summary>
/// Supplier statement reconciliation. The supplier's statement lines are matched to our payables-ledger entries for that supplier and period:
/// first by bill number (the statement reference against the supplier invoice number, ignoring case and punctuation), then by amount on the
/// same side within a week. The difference between the supplier's balance and ours is explained by what is only in their statement, only in
/// our books, and amount differences on matched bills; anything left is unexplained (for example an opening-balance difference).
/// Works on the whole supplier ledger, so it needs access to every branch. It posts nothing.
/// </summary>
public class VendorReconciliationService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "VENDOR_RECON";
    public const string Prefix = "VR";
    private const int DateWindowDays = 7;

    private static void RequireAllBranches(Actor actor)
    {
        if (actor.BranchScope is not null)
            throw new ForbiddenException("Supplier reconciliation covers the whole supplier ledger; it needs access to all branches.");
    }

    public async Task<IReadOnlyList<VendorReconciliationRow>> ListAsync(Actor actor, Guid? supplierId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        RequireAllBranches(actor);
        var q = db.VendorReconciliations.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (supplierId is { } s) q = q.Where(r => r.SupplierId == s);
        return await q.OrderByDescending(r => r.ToDate).ThenByDescending(r => r.CreatedAt).Take(500)
            .Select(r => new VendorReconciliationRow(r.Id, r.Number, r.SupplierId, db.Suppliers.Where(x => x.Id == r.SupplierId).Select(x => x.Name).First(),
                r.FromDate, r.ToDate, r.Status, r.StatementBalance, r.CreatedAt)).ToListAsync(ct);
    }

    public async Task<VendorReconciliationView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        RequireAllBranches(actor);
        var r = await db.VendorReconciliations.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Reconciliation not found.");
        return await ViewAsync(actor, r, ct);
    }

    public async Task<(VendorReconciliationView View, bool Replayed)> CreateAsync(Actor actor, VendorReconciliationInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        RequireAllBranches(actor);
        if (key is not null && await db.VendorReconciliations.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: false, ct);
        Validate(input);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = new VendorReconciliation
        {
            CompanyId = actor.CompanyId, SupplierId = input.SupplierId, FromDate = input.FromDate, ToDate = input.ToDate, StatementBalance = input.StatementBalance,
            Notes = PurchasingSupport.Clean(input.Notes, 1000), Status = VendorReconciliationStatus.Open, IdempotencyKey = key,
            Number = await support.NumberAsync(actor.CompanyId, await HeadOfficeAsync(actor, ct), input.ToDate, DocType, Prefix, ct),
        };
        AddLines(r, input.Lines);
        await AutoMatchAsync(actor, r, ct);
        db.VendorReconciliations.Add(r);
        audit.Add(actor.CompanyId, "vendor_reconciliation.created", nameof(VendorReconciliation), r.Id, new { r.Number, r.SupplierId, lines = r.Lines.Count, r.StatementBalance });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var won = await db.VendorReconciliations.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (await GetAsync(actor, won.Id, ct), true);
        }
        await tx.CommitAsync(ct);
        return (await GetAsync(actor, r.Id, ct), false);
    }

    /// <summary>Replaces the statement lines and balance of an open reconciliation and matches again (manual matches on unchanged lines are lost).</summary>
    public async Task<VendorReconciliationView> UpdateAsync(Actor actor, Guid id, VendorReconciliationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        RequireAllBranches(actor);
        Validate(input);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (input.SupplierId != r.SupplierId) throw new BusinessRuleException("vendor_recon.supplier", "The supplier of a reconciliation cannot change.");
        db.VendorStatementLines.RemoveRange(r.Lines);
        await db.SaveChangesAsync(ct);
        r.Lines.Clear();
        r.FromDate = input.FromDate; r.ToDate = input.ToDate; r.StatementBalance = input.StatementBalance; r.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        AddLines(r, input.Lines);
        foreach (var l in r.Lines) db.Entry(l).State = EntityState.Added;
        await AutoMatchAsync(actor, r, ct);
        audit.Add(actor.CompanyId, "vendor_reconciliation.updated", nameof(VendorReconciliation), r.Id, new { lines = r.Lines.Count, r.StatementBalance });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Pins a statement line to one of our ledger entries (same supplier, period and side), or clears it with null.</summary>
    public async Task<VendorReconciliationView> MatchAsync(Actor actor, Guid id, Guid lineId, VendorMatchInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        RequireAllBranches(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        var line = r.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new NotFoundException("Statement line not found.");
        if (input.JournalLineId is { } jl)
        {
            var entry = (await LedgerAsync(actor, r, ct)).FirstOrDefault(e => e.LineId == jl)
                ?? throw new BusinessRuleException("vendor_recon.entry", "That entry is not in this supplier's ledger for the period.");
            if ((line.Debit > 0) != (entry.Credit > 0))
                throw new BusinessRuleException("vendor_recon.side", "A bill on the statement matches a bill in our books, and a payment a payment.");
            if (r.Lines.FirstOrDefault(l => l.MatchedJournalLineId == jl && l.Id != line.Id) is { } other)
            {
                if (other.ManualMatch) throw new BusinessRuleException("vendor_recon.taken", $"That entry is already matched to statement line {other.LineNo}.");
                other.MatchedJournalLineId = null;   // an automatic match gives way to the user's choice
                await db.SaveChangesAsync(ct);
            }
            line.MatchedJournalLineId = jl; line.ManualMatch = true;
        }
        else { line.MatchedJournalLineId = null; line.ManualMatch = false; }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<VendorReconciliationView> CompleteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        RequireAllBranches(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct, allowClosed: true);
        if (r.Status == VendorReconciliationStatus.Completed) return await GetAsync(actor, id, ct);
        if (r.Status != VendorReconciliationStatus.Open) throw new BusinessRuleException("vendor_recon.state", $"This reconciliation is {r.Status}.");
        r.Status = VendorReconciliationStatus.Completed; r.CompletedAt = DateTimeOffset.UtcNow; r.CompletedBy = actor.UserId;
        var view = await ViewAsync(actor, r, ct);
        audit.Add(actor.CompanyId, "vendor_reconciliation.completed", nameof(VendorReconciliation), r.Id, new { r.Number, view.Difference, view.Unexplained });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<VendorReconciliationView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        RequireAllBranches(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct, allowClosed: true);
        if (r.Status == VendorReconciliationStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (r.Status != VendorReconciliationStatus.Open) throw new BusinessRuleException("vendor_recon.state", $"This reconciliation is {r.Status}.");
        r.Status = VendorReconciliationStatus.Cancelled;
        audit.Add(actor.CompanyId, "vendor_reconciliation.cancelled", nameof(VendorReconciliation), r.Id, new { r.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    // ------------------------------------------------------------------ helpers

    private static void Validate(VendorReconciliationInput input)
    {
        if (input.ToDate < input.FromDate) throw new BusinessRuleException("vendor_recon.dates", "'To' date must be on or after 'from' date.");
        if (input.ToDate.DayNumber - input.FromDate.DayNumber > 366) throw new BusinessRuleException("vendor_recon.dates", "Reconcile up to a year at a time.");
        if (decimal.Round(input.StatementBalance, 2) != input.StatementBalance || Math.Abs(input.StatementBalance) > JournalRules.MaxLineAmount)
            throw new BusinessRuleException("vendor_recon.balance", "The statement balance must be an amount with at most 2 decimals.");
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (l.Debit < 0 || l.Credit < 0 || (l.Debit > 0) == (l.Credit > 0) || decimal.Round(l.Debit, 2) != l.Debit || decimal.Round(l.Credit, 2) != l.Credit
                || l.Debit > JournalRules.MaxLineAmount || l.Credit > JournalRules.MaxLineAmount)
                throw new BusinessRuleException("vendor_recon.line", $"Statement line {n}: enter either a debit or a credit amount.");
            if (l.Date < input.FromDate || l.Date > input.ToDate)
                throw new BusinessRuleException("vendor_recon.line_date", $"Statement line {n} is dated outside the period.");
        }
    }

    private static void AddLines(VendorReconciliation r, IEnumerable<VendorStatementLineInput> lines)
    {
        var n = 0;
        foreach (var l in lines)
            r.Lines.Add(new VendorStatementLine
            {
                ReconciliationId = r.Id, LineNo = ++n, Date = l.Date, Reference = PurchasingSupport.Clean(l.Reference, 100),
                Description = PurchasingSupport.Clean(l.Description, 300), Debit = l.Debit, Credit = l.Credit,
            });
    }

    private async Task<Guid> HeadOfficeAsync(Actor actor, CancellationToken ct) =>
        await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).OrderByDescending(b => b.IsHeadOffice).ThenBy(b => b.Code).Select(b => b.Id).FirstAsync(ct);

    private async Task<VendorReconciliation> LockAsync(Actor actor, Guid id, CancellationToken ct, bool allowClosed = false)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM vendor_reconciliations WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var r = await db.VendorReconciliations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Reconciliation not found.");
        if (!allowClosed && r.Status != VendorReconciliationStatus.Open)
            throw new BusinessRuleException("vendor_recon.state", $"This reconciliation is {r.Status} and can no longer be changed.");
        return r;
    }

    private sealed record Entry(Guid LineId, Guid JournalId, string? Number, DateOnly Date, string Narration, string SourceType, Guid? SourceId,
        decimal Debit, decimal Credit, string? DocumentNumber, string? NormalizedDocument);

    /// <summary>Our payables-ledger entries for the supplier in the period (all branches), with the supplier bill number where there is one.</summary>
    private async Task<List<Entry>> LedgerAsync(Actor actor, VendorReconciliation r, CancellationToken ct)
    {
        var rows = await (from l in db.JournalLines.AsNoTracking()
                          join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                          join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                          where j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && a.Subtype == AccountSubtype.Payable
                                && l.PartyType == PartyType.Supplier && l.PartyId == r.SupplierId && j.JournalDate >= r.FromDate && j.JournalDate <= r.ToDate
                          orderby j.JournalDate, j.CreatedAt, l.LineNo
                          select new { l.Id, JournalId = j.Id, j.Number, j.JournalDate, j.Narration, j.SourceType, j.SourceId, l.Debit, l.Credit })
            .ToListAsync(ct);
        var invoiceIds = rows.Where(x => x.SourceType == SupplierInvoiceService.Source && x.SourceId != null).Select(x => x.SourceId!.Value).Distinct().ToList();
        var bills = await db.SupplierInvoices.AsNoTracking().Where(i => invoiceIds.Contains(i.Id))
            .Select(i => new { i.Id, i.SupplierInvoiceNumber, i.NormalizedNumber }).ToDictionaryAsync(i => i.Id, ct);
        return rows.Select(x =>
        {
            var bill = x.SourceId is { } sid && bills.TryGetValue(sid, out var b) ? b : null;
            return new Entry(x.Id, x.JournalId, x.Number, x.JournalDate, x.Narration, x.SourceType, x.SourceId, x.Debit, x.Credit, bill?.SupplierInvoiceNumber, bill?.NormalizedNumber);
        }).ToList();
    }

    private static decimal Amount(VendorStatementLine l) => l.Debit > 0 ? l.Debit : l.Credit;
    private static decimal Amount(Entry e) => e.Credit > 0 ? e.Credit : e.Debit;
    private static bool SameSide(VendorStatementLine l, Entry e) => (l.Debit > 0) == (e.Credit > 0);

    /// <summary>Clears automatic matches and matches again; manual matches stay.</summary>
    private async Task AutoMatchAsync(Actor actor, VendorReconciliation r, CancellationToken ct)
    {
        var ledger = await LedgerAsync(actor, r, ct);
        foreach (var l in r.Lines.Where(l => !l.ManualMatch)) l.MatchedJournalLineId = null;
        var used = r.Lines.Where(l => l.MatchedJournalLineId != null).Select(l => l.MatchedJournalLineId!.Value).ToHashSet();
        // 1. By bill number (amounts may differ: that is reported, not hidden).
        foreach (var l in r.Lines.Where(l => l.MatchedJournalLineId == null && l.Debit > 0 && l.Reference != null))
        {
            var key = PurchaseRules.NormalizeInvoiceNumber(l.Reference!);
            var hit = ledger.Where(e => !used.Contains(e.LineId) && e.Credit > 0 && e.NormalizedDocument == key)
                .OrderBy(e => Amount(e) == l.Debit ? 0 : 1).ThenBy(e => Math.Abs(e.Date.DayNumber - l.Date.DayNumber)).FirstOrDefault();
            if (hit is null) continue;
            l.MatchedJournalLineId = hit.LineId; used.Add(hit.LineId);
        }
        // 2. Same side, same amount, closest date within the window.
        foreach (var l in r.Lines.Where(l => l.MatchedJournalLineId == null).OrderBy(l => l.Date))
        {
            var hit = ledger.Where(e => !used.Contains(e.LineId) && SameSide(l, e) && Amount(e) == Amount(l) && Math.Abs(e.Date.DayNumber - l.Date.DayNumber) <= DateWindowDays)
                .OrderBy(e => Math.Abs(e.Date.DayNumber - l.Date.DayNumber)).FirstOrDefault();
            if (hit is null) continue;
            l.MatchedJournalLineId = hit.LineId; used.Add(hit.LineId);
        }
    }

    private async Task<VendorReconciliationView> ViewAsync(Actor actor, VendorReconciliation r, CancellationToken ct)
    {
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == r.SupplierId, ct);
        var ledger = await LedgerAsync(actor, r, ct);
        var byId = ledger.ToDictionary(e => e.LineId);
        var opening = await (from l in db.JournalLines
                             join j in db.Journals on l.JournalId equals j.Id
                             join a in db.Accounts on l.AccountId equals a.Id
                             where j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && a.Subtype == AccountSubtype.Payable
                                   && l.PartyType == PartyType.Supplier && l.PartyId == r.SupplierId && j.JournalDate < r.FromDate
                             select (decimal?)(l.Credit - l.Debit)).SumAsync(ct) ?? 0m;
        var closing = opening + ledger.Sum(e => e.Credit - e.Debit);

        var lines = r.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            Entry? e = l.MatchedJournalLineId is { } id && byId.TryGetValue(id, out var x) ? x : null;
            var theirs = l.Debit - l.Credit;
            var ours = e is null ? 0m : e.Credit - e.Debit;
            var match = e is null ? StatementMatch.OnlyInStatement : theirs == ours ? StatementMatch.Matched : StatementMatch.AmountDifference;
            return new VendorStatementLineView(l.Id, l.LineNo, l.Date, l.Reference, l.Description, l.Debit, l.Credit, match, e?.LineId, e?.Number, e?.Date,
                e is null ? null : Amount(e), e is null ? theirs : theirs - ours, l.ManualMatch);
        }).ToList();
        var matched = lines.Where(l => l.JournalLineId != null).Select(l => l.JournalLineId!.Value).ToHashSet();
        var unmatched = ledger.Where(e => !matched.Contains(e.LineId))
            .Select(e => new VendorLedgerEntryView(e.LineId, e.JournalId, e.Number, e.Date, e.Narration, e.DocumentNumber, e.Debit, e.Credit, false)).ToList();
        var onlyStatement = lines.Where(l => l.Match == StatementMatch.OnlyInStatement).Sum(l => l.Debit - l.Credit);
        var onlyLedger = unmatched.Sum(e => e.Credit - e.Debit);
        var amountDiff = lines.Where(l => l.Match == StatementMatch.AmountDifference).Sum(l => l.Difference);
        var difference = r.StatementBalance - closing;
        var unexplained = difference - onlyStatement + onlyLedger - amountDiff;
        return new VendorReconciliationView(r.Id, r.Number, r.SupplierId, supplier.Code, supplier.Name, r.FromDate, r.ToDate, r.Status, r.Notes, r.StatementBalance,
            opening, closing, difference, onlyStatement, onlyLedger, amountDiff, unexplained, lines, unmatched, r.CreatedAt, r.CompletedAt);
    }
}
