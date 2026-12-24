using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record DunningCandidate(Guid CustomerId, string CustomerCode, string CustomerName, string? Email, string? Phone, int Invoices, decimal Overdue,
    int OldestDaysOverdue, int? LastLevel, DateOnly? LastNoticeDate, int NextLevel, [property: ServerText] string? Blocked, DateOnly? PromiseDate);
public record DunningRunInput(Guid BranchId, DateOnly NoticeDate, [MaxLength(DunningService.MaxCustomers)] List<Guid> CustomerIds, int MinDaysOverdue = 1,
    int IntervalDays = 7);
public record DunningNoticeLineView(Guid SalesInvoiceId, string InvoiceNumber, DateOnly InvoiceDate, DateOnly DueDate, int DaysOverdue, decimal Outstanding,
    decimal OutstandingNow);
public record DunningNoticeView(Guid Id, string Number, Guid BranchId, Guid CustomerId, string CustomerName, string? CustomerAddress, string? CustomerEmail,
    DateOnly NoticeDate, int Level, decimal TotalOverdue, decimal OutstandingNow, DunningNoticeStatus Status, DateTimeOffset CreatedAt, Guid? CreatedBy,
    DateTimeOffset? CancelledAt, string? CancelReason, IReadOnlyList<DunningNoticeLineView> Lines);
public record DunningRunResult(IReadOnlyList<DunningNoticeView> Issued, [property: ServerText] IReadOnlyList<string> Skipped);
public record CollectionNoteInput(DateOnly NoteDate, CollectionNoteKind Kind, [MaxLength(1000)] string Note, Guid? SalesInvoiceId = null,
    DateOnly? PromiseDate = null, decimal? PromiseAmount = null);
public record CollectionNoteView(Guid Id, DateOnly NoteDate, CollectionNoteKind Kind, string Note, Guid? SalesInvoiceId, string? InvoiceNumber,
    DateOnly? PromiseDate, decimal? PromiseAmount, bool PromiseBroken, Guid? CreatedBy, DateTimeOffset CreatedAt);
public record OverdueInvoiceView(Guid SalesInvoiceId, string? Number, DateOnly InvoiceDate, DateOnly DueDate, int DaysOverdue, decimal Outstanding);
public record CustomerCollectionView(Guid CustomerId, string Code, string Name, string? Email, string? Phone, DateOnly AsOf, decimal Overdue,
    IReadOnlyList<OverdueInvoiceView> OverdueInvoices, IReadOnlyList<DunningNoticeView> Notices, IReadOnlyList<CollectionNoteView> Notes);

/// <summary>
/// Dunning and collection follow-up. A run issues one reminder per chosen customer listing its overdue invoices; the level escalates from the
/// customer's last issued notice (1 → 2 → 3) once the interval has passed, and restarts at 1 after 90 quiet days. Customers with a promise to
/// pay that is not yet due are held back. Notices are never deleted; one sent in error is cancelled with a reason. Nothing is emailed: the notice
/// is printed or sent by the user.
/// </summary>
public class DunningService(RajexDbContext db, SalesSupport support, SalesInvoiceService invoices, AuditWriter audit)
{
    public const int MaxCustomers = 500;
    public const int MaxLevel = 3;
    public const int RestartAfterDays = 90;
    public const string DocType = "DUNNING_NOTICE";
    public const string Prefix = "RM";

    public async Task<List<DunningCandidate>> CandidatesAsync(Actor actor, DateOnly asOf, Guid? branchId, int minDaysOverdue, int intervalDays,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        CheckRules(minDaysOverdue, intervalDays);
        var overdue = await OverdueAsync(actor, asOf, branchId, null, minDaysOverdue, ct);
        var cids = overdue.Select(o => o.Inv.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => cids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var last = await LastNoticesAsync(cids, asOf, ct);
        var promises = await OpenPromisesAsync(cids, asOf, ct);
        return overdue.GroupBy(o => o.Inv.CustomerId).Select(g =>
        {
            var c = customers[g.Key];
            var l = last.GetValueOrDefault(g.Key);
            var (next, blocked) = NextLevel(l, asOf, intervalDays);
            DateOnly? promise = promises.TryGetValue(g.Key, out var pd0) ? pd0 : null;
            if (blocked is null && promise is { } pd) blocked = $"Promised to pay by {pd:dd MMM yyyy}";
            if (blocked is null && !c.IsActive) blocked = "Customer is inactive";
            return new DunningCandidate(c.Id, c.Code, c.Name, c.Email, c.Phone, g.Count(), g.Sum(x => x.Outstanding), g.Max(x => x.Days),
                l?.Level, l?.NoticeDate, next, blocked, promise);
        }).OrderByDescending(x => x.OldestDaysOverdue).ThenBy(x => x.CustomerName).ToList();
    }

    /// <summary>Issues a notice to each chosen customer that is still eligible; the rest are reported as skipped with the reason.</summary>
    public async Task<DunningRunResult> RunAsync(Actor actor, DunningRunInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        CheckRules(input.MinDaysOverdue, input.IntervalDays);
        if (input.CustomerIds is not { Count: > 0 }) throw new BusinessRuleException("dunning.empty", "Choose at least one customer.");
        if (input.CustomerIds.Count > MaxCustomers) throw new BusinessRuleException("dunning.too_many", $"At most {MaxCustomers} customers per run.");
        if (key is { Length: > 100 }) throw new BusinessRuleException("dunning.key", "Idempotency key is too long.");
        await support.BranchAsync(actor, input.BranchId, ct);
        var ids = input.CustomerIds.Distinct().OrderBy(x => x).ToList();
        var issued = new List<DunningNotice>();
        var skipped = new List<string>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var cid in ids) await support.LockAsync("customers", cid, ct);
        var candidates = (await CandidatesAsync(actor, input.NoticeDate, input.BranchId, input.MinDaysOverdue, input.IntervalDays, ct)).ToDictionary(c => c.CustomerId);
        var names = await support.CustomerNamesAsync(ids, ct);
        foreach (var cid in ids)
        {
            var name = names.GetValueOrDefault(cid, "Unknown customer");
            var itemKey = key is null ? null : $"{key}:{cid:N}";
            if (itemKey is not null && await db.DunningNotices.AsNoTracking().Include(n => n.Lines)
                    .FirstOrDefaultAsync(n => n.CompanyId == actor.CompanyId && n.IdempotencyKey == itemKey, ct) is { } replay)
            {
                issued.Add(replay);
                continue;
            }
            if (!candidates.TryGetValue(cid, out var cand)) { skipped.Add($"{name}: nothing overdue"); continue; }
            if (cand.Blocked is { } why) { skipped.Add($"{name}: {why}"); continue; }
            if (await db.DunningNotices.AnyAsync(n => n.CustomerId == cid && n.NoticeDate == input.NoticeDate && n.Status == DunningNoticeStatus.Issued, ct))
            { skipped.Add($"{name}: already reminded on this date"); continue; }
            var rows = await OverdueAsync(actor, input.NoticeDate, input.BranchId, cid, input.MinDaysOverdue, ct);
            var n = new DunningNotice
            {
                CompanyId = actor.CompanyId, BranchId = input.BranchId, CustomerId = cid, NoticeDate = input.NoticeDate, Level = cand.NextLevel,
                Status = DunningNoticeStatus.Issued, IdempotencyKey = itemKey, TotalOverdue = rows.Sum(r => r.Outstanding),
                Number = await support.NumberAsync(actor.CompanyId, input.BranchId, input.NoticeDate, DocType, Prefix, ct),
            };
            foreach (var r in rows)
                n.Lines.Add(new DunningNoticeLine { NoticeId = n.Id, SalesInvoiceId = r.Inv.Id, InvoiceNumber = r.Inv.Number ?? "", InvoiceDate = r.Inv.InvoiceDate,
                    DueDate = r.Inv.DueDate, DaysOverdue = r.Days, Outstanding = r.Outstanding });
            db.DunningNotices.Add(n);
            audit.Add(actor.CompanyId, "dunning_notice.issued", nameof(DunningNotice), n.Id, new { n.Number, n.Level, n.TotalOverdue, invoices = n.Lines.Count });
            issued.Add(n);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var views = new List<DunningNoticeView>();
        foreach (var n in issued) views.Add(await ViewAsync(n, ct));
        return new DunningRunResult(views, skipped);
    }

    public async Task<Paged<DunningNoticeView>> ListAsync(Actor actor, Guid? customerId, DunningNoticeStatus? status, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.DunningNotices.AsNoTracking().Include(n => n.Lines).Where(n => n.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(n => scope.Contains(n.BranchId));
        if (customerId is { } c) q = q.Where(n => n.CustomerId == c);
        if (status is { } s) q = q.Where(n => n.Status == s);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(n => n.NoticeDate).ThenByDescending(n => n.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        var views = new List<DunningNoticeView>();
        foreach (var n in items) views.Add(await ViewAsync(n, ct));
        return new Paged<DunningNoticeView>(views, page.SafePage, page.SafeSize, total);
    }

    public async Task<DunningNoticeView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var n = await db.DunningNotices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Reminder not found.");
        return await ViewAsync(n, ct);
    }

    public async Task<DunningNoticeView> CancelAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("dunning.reason_required", "A reason is required to cancel a reminder.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await support.LockAsync("dunning_notices", id, ct);
        var n = await db.DunningNotices.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Reminder not found.");
        if (n.Status == DunningNoticeStatus.Issued)
        {
            n.Status = DunningNoticeStatus.Cancelled; n.CancelledAt = DateTimeOffset.UtcNow; n.CancelledBy = actor.UserId; n.CancelReason = reason.Trim()[..Math.Min(500, reason.Trim().Length)];
            audit.Add(actor.CompanyId, "dunning_notice.cancelled", nameof(DunningNotice), n.Id, new { n.Number, reason = n.CancelReason });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return await ViewAsync(n, ct);
    }

    public async Task<CustomerCollectionView> CustomerAsync(Actor actor, Guid customerId, DateOnly asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Customer not found.");
        var rows = await OverdueAsync(actor, asOf, null, customerId, 1, ct);
        var notices = await ListAsync(actor, customerId, null, new PageRequest(1, 50), ct);
        var notes = await db.CollectionNotes.AsNoTracking().Where(n => n.CompanyId == actor.CompanyId && n.CustomerId == customerId)
            .OrderByDescending(n => n.NoteDate).ThenByDescending(n => n.CreatedAt).Take(200).ToListAsync(ct);
        var noteViews = await NoteViewsAsync(notes, asOf, ct);
        return new CustomerCollectionView(c.Id, c.Code, c.Name, c.Email, c.Phone, asOf, rows.Sum(r => r.Outstanding),
            rows.Select(r => new OverdueInvoiceView(r.Inv.Id, r.Inv.Number, r.Inv.InvoiceDate, r.Inv.DueDate, r.Days, r.Outstanding)).ToList(), notices.Items, noteViews);
    }

    public async Task<CollectionNoteView> AddNoteAsync(Actor actor, Guid customerId, CollectionNoteInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        var c = await support.CustomerAsync(actor.CompanyId, customerId, requireActive: false, ct);
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("collection.kind", "Unknown note type.");
        if (string.IsNullOrWhiteSpace(input.Note)) throw new BusinessRuleException("collection.note", "Write what happened.");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (input.NoteDate > today.AddDays(1)) throw new BusinessRuleException("collection.date", "A follow-up note cannot be dated in the future.");
        if (input.Kind == CollectionNoteKind.Promise)
        {
            if (input.PromiseDate is not { } pd || pd < input.NoteDate) throw new BusinessRuleException("collection.promise_date", "A promise needs a date on or after the note date.");
            if (input.PromiseAmount is not { } pa || pa <= 0 || decimal.Round(pa, 2) != pa)
                throw new BusinessRuleException("collection.promise_amount", "A promise needs a positive amount with at most 2 decimals.");
        }
        else if (input.PromiseDate is not null || input.PromiseAmount is not null)
            throw new BusinessRuleException("collection.promise", "Only a promise-to-pay note carries a promise date and amount.");
        if (input.SalesInvoiceId is { } iid && !await db.SalesInvoices.AnyAsync(i => i.Id == iid && i.CompanyId == actor.CompanyId && i.CustomerId == c.Id, ct))
            throw new BusinessRuleException("collection.invoice", "The invoice was not found for this customer.");
        var n = new CollectionNote
        {
            CompanyId = actor.CompanyId, CustomerId = c.Id, SalesInvoiceId = input.SalesInvoiceId, NoteDate = input.NoteDate, Kind = input.Kind,
            Note = input.Note.Trim()[..Math.Min(1000, input.Note.Trim().Length)], PromiseDate = input.PromiseDate, PromiseAmount = input.PromiseAmount,
        };
        db.CollectionNotes.Add(n);
        audit.Add(actor.CompanyId, "collection_note.added", nameof(CollectionNote), n.Id, new { customer = c.Code, kind = n.Kind.ToString(), n.PromiseDate, n.PromiseAmount });
        await db.SaveChangesAsync(ct);
        return (await NoteViewsAsync([n], today, ct))[0];
    }

    // ------------------------------------------------------------------ helpers

    private static void CheckRules(int minDaysOverdue, int intervalDays)
    {
        if (minDaysOverdue is < 1 or > 365) throw new BusinessRuleException("dunning.min_days", "Minimum days overdue must be between 1 and 365.");
        if (intervalDays is < 1 or > 90) throw new BusinessRuleException("dunning.interval", "Days between reminders must be between 1 and 90.");
    }

    private static (int Next, string? Blocked) NextLevel(DunningNotice? last, DateOnly asOf, int intervalDays)
    {
        if (last is null || asOf.DayNumber - last.NoticeDate.DayNumber > RestartAfterDays) return (1, null);
        if (asOf.DayNumber - last.NoticeDate.DayNumber < intervalDays)
            return (last.Level, $"Reminded on {last.NoticeDate:dd MMM yyyy} (level {last.Level}); wait {intervalDays} days between reminders");
        return (Math.Min(MaxLevel, last.Level + 1), null);
    }

    private record OverdueRow(SalesInvoice Inv, int Days, decimal Outstanding);

    private async Task<List<OverdueRow>> OverdueAsync(Actor actor, DateOnly asOf, Guid? branchId, Guid? customerId, int minDays, CancellationToken ct)
    {
        var cutoff = asOf.AddDays(-minDays);
        var q = db.SalesInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SalesInvoiceStatus.Posted && i.DueDate <= cutoff);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (branchId is { } b) q = q.Where(i => i.BranchId == b);
        if (customerId is { } c) q = q.Where(i => i.CustomerId == c);
        var list = await q.OrderBy(i => i.DueDate).ThenBy(i => i.Number).Take(20_000).ToListAsync(ct);
        if (list.Count == 0) return [];
        var settled = await invoices.SettlementsAsync(list.Select(i => i.Id).ToList(), ct);
        return list.Select(i => new OverdueRow(i, asOf.DayNumber - i.DueDate.DayNumber, SalesInvoiceService.Outstanding(i, settled[i.Id])))
            .Where(r => r.Outstanding > 0).ToList();
    }

    private async Task<Dictionary<Guid, DunningNotice>> LastNoticesAsync(List<Guid> cids, DateOnly asOf, CancellationToken ct) =>
        (await db.DunningNotices.AsNoTracking().Where(n => cids.Contains(n.CustomerId) && n.Status == DunningNoticeStatus.Issued && n.NoticeDate <= asOf)
            .OrderByDescending(n => n.NoticeDate).ThenByDescending(n => n.Level).ToListAsync(ct))
        .GroupBy(n => n.CustomerId).ToDictionary(g => g.Key, g => g.First());

    /// <summary>Latest promise date per customer among promises not yet due.</summary>
    private async Task<Dictionary<Guid, DateOnly>> OpenPromisesAsync(List<Guid> cids, DateOnly asOf, CancellationToken ct) =>
        (await db.CollectionNotes.AsNoTracking().Where(n => cids.Contains(n.CustomerId) && n.Kind == CollectionNoteKind.Promise && n.PromiseDate >= asOf)
            .Select(n => new { n.CustomerId, n.PromiseDate }).ToListAsync(ct))
        .GroupBy(x => x.CustomerId).ToDictionary(g => g.Key, g => g.Max(x => x.PromiseDate!.Value));

    private async Task<List<CollectionNoteView>> NoteViewsAsync(List<CollectionNote> notes, DateOnly asOf, CancellationToken ct)
    {
        var iids = notes.Where(n => n.SalesInvoiceId != null).Select(n => n.SalesInvoiceId!.Value).Distinct().ToList();
        var nums = await db.SalesInvoices.AsNoTracking().Where(i => iids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
        // A promise is broken when its date has passed and the customer still has overdue invoices dated before the promise.
        var cids = notes.Where(n => n.Kind == CollectionNoteKind.Promise && n.PromiseDate < asOf).Select(n => n.CustomerId).Distinct().ToList();
        var stillOverdue = new HashSet<Guid>();
        foreach (var cid in cids)
        {
            var inv = await db.SalesInvoices.AsNoTracking().Where(i => i.CustomerId == cid && i.Status == SalesInvoiceStatus.Posted && i.DueDate < asOf).ToListAsync(ct);
            if (inv.Count == 0) continue;
            var s = await invoices.SettlementsAsync(inv.Select(i => i.Id).ToList(), ct);
            if (inv.Any(i => SalesInvoiceService.Outstanding(i, s[i.Id]) > 0)) stillOverdue.Add(cid);
        }
        return notes.Select(n => new CollectionNoteView(n.Id, n.NoteDate, n.Kind, n.Note, n.SalesInvoiceId,
            n.SalesInvoiceId is { } id ? nums.GetValueOrDefault(id) : null, n.PromiseDate, n.PromiseAmount,
            n.Kind == CollectionNoteKind.Promise && n.PromiseDate < asOf && stillOverdue.Contains(n.CustomerId), n.CreatedBy, n.CreatedAt)).ToList();
    }

    private async Task<DunningNoticeView> ViewAsync(DunningNotice n, CancellationToken ct)
    {
        var c = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == n.CustomerId, ct);
        var ids = n.Lines.Select(l => l.SalesInvoiceId).ToList();
        var inv = await db.SalesInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var settled = ids.Count == 0 ? [] : await invoices.SettlementsAsync(ids, ct);
        decimal Now(Guid id) => inv.TryGetValue(id, out var i) && i.Status == SalesInvoiceStatus.Posted ? Math.Max(0, SalesInvoiceService.Outstanding(i, settled[id])) : 0;
        var lines = n.Lines.OrderBy(l => l.DueDate).ThenBy(l => l.InvoiceNumber)
            .Select(l => new DunningNoticeLineView(l.SalesInvoiceId, l.InvoiceNumber, l.InvoiceDate, l.DueDate, l.DaysOverdue, l.Outstanding, Now(l.SalesInvoiceId))).ToList();
        return new DunningNoticeView(n.Id, n.Number, n.BranchId, n.CustomerId, c.Name, c.BillingAddress, c.Email, n.NoticeDate, n.Level,
            n.TotalOverdue, lines.Sum(l => l.OutstandingNow), n.Status, n.CreatedAt, n.CreatedBy, n.CancelledAt, n.CancelReason, lines);
    }
}
