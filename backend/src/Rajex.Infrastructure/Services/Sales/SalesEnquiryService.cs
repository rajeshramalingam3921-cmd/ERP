using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record SalesEnquiryLineInput(Guid? ItemId, [MaxLength(500)] string? Description, decimal Quantity, [MaxLength(20)] string? Uom, decimal? TargetRate);
public record SalesEnquiryInput(Guid BranchId, DateOnly EnquiryDate, Guid? CustomerId, [MaxLength(200)] string? ProspectName, [MaxLength(100)] string? ContactName,
    [MaxLength(30)] string? ContactPhone, [MaxLength(150)] string? ContactEmail, [MaxLength(20)] string? Source, [Required, MaxLength(200)] string Subject,
    DateOnly? RequiredBy, Guid? SalespersonId, [MaxLength(2000)] string? Notes, [Required, MinLength(1), MaxLength(100)] List<SalesEnquiryLineInput> Lines);
public record SalesEnquiryCloseInput([Required, MaxLength(500)] string Reason);
public record SalesEnquiryLineView(Guid Id, int LineNo, Guid? ItemId, string? ItemCode, string Description, decimal Quantity, string Uom, decimal? TargetRate);
public record SalesEnquiryView(Guid Id, string? Number, Guid BranchId, DateOnly EnquiryDate, Guid? CustomerId, string? CustomerName, string? ProspectName,
    string? ContactName, string? ContactPhone, string? ContactEmail, string Source, string Subject, DateOnly? RequiredBy, Guid? SalespersonId, string? SalespersonName,
    EnquiryStatus Status, Guid? QuotationId, string? QuotationNumber, QuotationStatus? QuotationStatus, decimal? QuotationTotal, string? CloseReason, string? Notes,
    bool Overdue, DateTimeOffset CreatedAt, IReadOnlyList<SalesEnquiryLineView> Lines);
public record SalesEnquirySummary(int Open, int Overdue, int Quoted, int Lost);
public record SalesEnquiryList(SalesEnquirySummary Summary, IReadOnlyList<SalesEnquiryView> Rows);

/// <summary>
/// Sales enquiries (5.2): a request for prices from a customer or a prospect, recorded before a quotation. "Prepare quotation" creates an
/// ordinary draft quotation (same rules, pricing and tax as any quotation) and links it; the enquiry is then Quoted. An open enquiry may
/// instead be closed as Lost or Cancelled with a reason. Branch scope applies throughout.
/// </summary>
public class SalesEnquiryService(RajexDbContext db, SalesSupport support, QuotationService quotations, AuditWriter audit)
{
    public const string DocType = "SALES_ENQUIRY";
    public const string Prefix = "ENQ";
    public static readonly string[] Sources = ["Phone", "Email", "Visit", "Website", "Tender", "Other"];
    private const int MaxRows = 500;

    public async Task<SalesEnquiryList> ListAsync(Actor actor, EnquiryStatus? status, Guid? customerId, string? search, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var all = db.SalesEnquiries.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) all = all.Where(x => scope.Contains(x.BranchId));
        var today = Today;
        var summary = new SalesEnquirySummary(
            await all.CountAsync(x => x.Status == EnquiryStatus.Open, ct),
            await all.CountAsync(x => x.Status == EnquiryStatus.Open && x.RequiredBy < today, ct),
            await all.CountAsync(x => x.Status == EnquiryStatus.Quoted, ct),
            await all.CountAsync(x => x.Status == EnquiryStatus.Lost, ct));
        var q = all.Include(x => x.Lines).AsQueryable();
        if (status is { } s) q = q.Where(x => x.Status == s);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        if (PurchasingSupport.Clean(search, 100) is { } term)
        {
            var like = $"%{term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            q = q.Where(x => EF.Functions.ILike(x.Subject, like) || EF.Functions.ILike(x.Number!, like) || EF.Functions.ILike(x.ProspectName ?? "", like));
        }
        var rows = await q.OrderByDescending(x => x.EnquiryDate).ThenByDescending(x => x.CreatedAt).Take(MaxRows).ToListAsync(ct);
        return new SalesEnquiryList(summary, await ViewsAsync(rows, ct));
    }

    public async Task<SalesEnquiryView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var x = await db.SalesEnquiries.AsNoTracking().Include(e => e.Lines).FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == actor.CompanyId, ct);
        if (x is null || !actor.CanAccessBranch(x.BranchId)) throw new NotFoundException("Enquiry not found.");
        return (await ViewsAsync([x], ct))[0];
    }

    public async Task<(SalesEnquiryView View, bool Replayed)> CreateAsync(Actor actor, SalesEnquiryInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        if (key is not null && await db.SalesEnquiries.AsNoTracking().Include(e => e.Lines).FirstOrDefaultAsync(e => e.CompanyId == actor.CompanyId && e.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync([prior], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = new SalesEnquiry { CompanyId = actor.CompanyId, Status = EnquiryStatus.Open, IdempotencyKey = key };
        await ApplyAsync(actor, e, input, ct);
        e.Number = await support.NumberAsync(actor.CompanyId, e.BranchId, e.EnquiryDate, DocType, Prefix, ct);
        db.SalesEnquiries.Add(e);
        audit.Add(actor.CompanyId, "sales_enquiry.created", nameof(SalesEnquiry), e.Id, new { e.Number, e.CustomerId, e.ProspectName, lines = e.Lines.Count });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SalesEnquiries.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([e], ct))[0], false);
    }

    public async Task<SalesEnquiryView> UpdateAsync(Actor actor, Guid id, SalesEnquiryInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LockAsync(actor, id, ct);
        if (e.Status != EnquiryStatus.Open) throw new BusinessRuleException("enquiry.closed", $"A {e.Status} enquiry cannot be changed.");
        if (input.BranchId != e.BranchId) throw new BusinessRuleException("enquiry.branch", "The branch of a numbered enquiry cannot change.");
        db.SalesEnquiryLines.RemoveRange(e.Lines);
        await db.SaveChangesAsync(ct);
        e.Lines.Clear();
        await ApplyAsync(actor, e, input, ct);
        e.UpdatedAt = DateTimeOffset.UtcNow; e.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "sales_enquiry.updated", nameof(SalesEnquiry), e.Id, new { e.Number, lines = e.Lines.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    public Task<SalesEnquiryView> LostAsync(Actor actor, Guid id, SalesEnquiryCloseInput input, CancellationToken ct = default) =>
        CloseAsync(actor, id, EnquiryStatus.Lost, input.Reason, ct);

    public Task<SalesEnquiryView> CancelAsync(Actor actor, Guid id, SalesEnquiryCloseInput input, CancellationToken ct = default) =>
        CloseAsync(actor, id, EnquiryStatus.Cancelled, input.Reason, ct);

    /// <summary>
    /// Creates a draft quotation from the enquiry and links it. Safe to repeat: the quotation is created under a key fixed to the
    /// enquiry, so a retry or a double click returns the same quotation instead of making a second one.
    /// </summary>
    public async Task<(SalesEnquiryView Enquiry, QuotationView Quotation)> QuoteAsync(Actor actor, Guid id, QuotationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        var e = await db.SalesEnquiries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (e is null || !actor.CanAccessBranch(e.BranchId)) throw new NotFoundException("Enquiry not found.");
        if (e.Status == EnquiryStatus.Quoted && e.QuotationId is { } done)
            return (await GetAsync(actor, id, ct), await quotations.GetAsync(actor, done, ct));
        if (e.Status != EnquiryStatus.Open) throw new BusinessRuleException("enquiry.closed", $"A {e.Status} enquiry cannot be quoted.");
        if (input.BranchId != e.BranchId) throw new BusinessRuleException("enquiry.branch", "Quote from the enquiry's branch.");
        if (e.CustomerId is { } cust && input.CustomerId != cust) throw new BusinessRuleException("enquiry.customer", "Quote to the enquiry's customer.");

        var (quote, _) = await quotations.CreateAsync(actor, input, $"enquiry:{id}", ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(actor, id, ct);
        if (locked.Status == EnquiryStatus.Open)
        {
            locked.Status = EnquiryStatus.Quoted;
            locked.QuotationId = quote.Id;
            locked.CustomerId ??= quote.CustomerId;
            locked.UpdatedAt = DateTimeOffset.UtcNow; locked.UpdatedBy = actor.UserId;
            audit.Add(actor.CompanyId, "sales_enquiry.quoted", nameof(SalesEnquiry), locked.Id, new { locked.Number, quotation = quote.Number });
            await db.SaveChangesAsync(ct);
        }
        else if (locked.QuotationId != quote.Id)
            throw new BusinessRuleException("enquiry.closed", $"The enquiry was closed as {locked.Status} meanwhile; draft quotation {quote.Number} was made and can be cancelled.");
        await tx.CommitAsync(ct);
        return ((await ViewsAsync([locked], ct))[0], quote);
    }

    private async Task<SalesEnquiryView> CloseAsync(Actor actor, Guid id, EnquiryStatus to, string? reason, CancellationToken ct)
    {
        actor.Require(Permissions.SalesCreate);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("enquiry.reason", "Give the reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LockAsync(actor, id, ct);
        if (e.Status == to) { await tx.CommitAsync(ct); return (await ViewsAsync([e], ct))[0]; }
        if (e.Status != EnquiryStatus.Open) throw new BusinessRuleException("enquiry.closed", $"A {e.Status} enquiry cannot be closed again.");
        e.Status = to; e.CloseReason = why; e.UpdatedAt = DateTimeOffset.UtcNow; e.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, to == EnquiryStatus.Lost ? "sales_enquiry.lost" : "sales_enquiry.cancelled", nameof(SalesEnquiry), e.Id, new { e.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, SalesEnquiry e, SalesEnquiryInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        e.BranchId = input.BranchId;
        e.EnquiryDate = input.EnquiryDate;
        if (input.CustomerId is { } cid) { await support.CustomerAsync(actor.CompanyId, cid, true, ct); e.CustomerId = cid; e.ProspectName = null; }
        else
        {
            e.CustomerId = null;
            e.ProspectName = PurchasingSupport.Clean(input.ProspectName, 200)
                ?? throw new BusinessRuleException("enquiry.party", "Choose the customer or give the prospect's name.");
        }
        e.ContactName = PurchasingSupport.Clean(input.ContactName, 100);
        e.ContactPhone = PurchasingSupport.Clean(input.ContactPhone, 30);
        e.ContactEmail = PurchasingSupport.Clean(input.ContactEmail, 150);
        var source = PurchasingSupport.Clean(input.Source, 20) ?? "Phone";
        e.Source = Sources.FirstOrDefault(s => s.Equals(source, StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessRuleException("enquiry.source", $"Source must be one of {string.Join(", ", Sources)}.");
        e.Subject = PurchasingSupport.Clean(input.Subject, 200) ?? throw new BusinessRuleException("enquiry.subject", "Give the enquiry a subject.");
        if (input.RequiredBy is { } rb && rb < input.EnquiryDate) throw new BusinessRuleException("enquiry.required_by", "The required-by date is before the enquiry date.");
        e.RequiredBy = input.RequiredBy;
        e.SalespersonId = await support.SalespersonAsync(actor.CompanyId, input.SalespersonId, ct);
        e.Notes = PurchasingSupport.Clean(input.Notes, 2000);

        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("enquiry.lines", "Add at least one line.");
        var itemIds = input.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var unitIds = items.Values.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new BusinessRuleException("enquiry.quantity", $"Line {n}: the quantity must be more than zero (up to 3 decimals).");
            if (l.TargetRate is { } tr && (tr < 0 || decimal.Round(tr, 4) != tr)) throw new BusinessRuleException("enquiry.rate", $"Line {n}: the target rate cannot be negative.");
            Domain.Inventory.Item? item = null;
            if (l.ItemId is { } iid && !items.TryGetValue(iid, out item)) throw new BusinessRuleException("enquiry.item", $"Line {n}: item not found.");
            var desc = PurchasingSupport.Clean(l.Description, 500) ?? item?.Name ?? throw new BusinessRuleException("enquiry.description", $"Line {n}: describe what is wanted or choose an item.");
            e.Lines.Add(new SalesEnquiryLine
            {
                EnquiryId = e.Id, LineNo = n, ItemId = item?.Id, Description = desc, Quantity = l.Quantity,
                Uom = PurchasingSupport.Clean(l.Uom, 20) ?? (item is null ? null : units.GetValueOrDefault(item.UnitId)) ?? "NOS", TargetRate = l.TargetRate,
            });
        }
    }

    private async Task<SalesEnquiry> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_enquiries WHERE id = {id} FOR UPDATE", ct);
        var e = await db.SalesEnquiries.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (e is null || !actor.CanAccessBranch(e.BranchId)) throw new NotFoundException("Enquiry not found.");
        return e;
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<List<SalesEnquiryView>> ViewsAsync(IReadOnlyList<SalesEnquiry> rows, CancellationToken ct)
    {
        var custIds = rows.Where(r => r.CustomerId is not null).Select(r => r.CustomerId!.Value).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var spIds = rows.Where(r => r.SalespersonId is not null).Select(r => r.SalespersonId!.Value).Distinct().ToList();
        var people = await db.Salespersons.AsNoTracking().Where(s => spIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var qIds = rows.Where(r => r.QuotationId is not null).Select(r => r.QuotationId!.Value).ToList();
        var quotes = await db.SalesQuotations.AsNoTracking().Where(q => qIds.Contains(q.Id))
            .Select(q => new { q.Id, q.Number, q.Status, q.TotalAmount }).ToDictionaryAsync(q => q.Id, ct);
        var itemIds = rows.SelectMany(r => r.Lines).Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var codes = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code, ct);
        var today = Today;
        return rows.Select(r =>
        {
            var qt = r.QuotationId is { } qid && quotes.TryGetValue(qid, out var found) ? found : null;
            return new SalesEnquiryView(r.Id, r.Number, r.BranchId, r.EnquiryDate, r.CustomerId, r.CustomerId is { } c ? customers.GetValueOrDefault(c) : null, r.ProspectName,
                r.ContactName, r.ContactPhone, r.ContactEmail, r.Source, r.Subject, r.RequiredBy, r.SalespersonId,
                r.SalespersonId is { } sp ? people.GetValueOrDefault(sp) : null, r.Status, r.QuotationId, qt?.Number, qt?.Status, qt?.TotalAmount, r.CloseReason, r.Notes,
                r.Status == EnquiryStatus.Open && r.RequiredBy < today, r.CreatedAt,
                r.Lines.OrderBy(l => l.LineNo).Select(l => new SalesEnquiryLineView(l.Id, l.LineNo, l.ItemId, l.ItemId is { } i ? codes.GetValueOrDefault(i) : null,
                    l.Description, l.Quantity, l.Uom, l.TargetRate)).ToList());
        }).ToList();
    }
}
