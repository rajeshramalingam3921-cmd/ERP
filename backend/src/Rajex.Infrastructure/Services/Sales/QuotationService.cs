using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record QuotationInput(Guid BranchId, Guid CustomerId, Guid? SalespersonId, [MaxLength(2)] string? PlaceOfSupply, DateOnly QuoteDate,
    DateOnly? ValidUntil, [MaxLength(2000)] string? Terms, [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<SalesLineInput> Lines);

public record QuotationView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, Guid? SalespersonId, DateOnly QuoteDate,
    DateOnly? ValidUntil, bool IsExpired, QuotationStatus Status, string? PlaceOfSupply, bool IsInterState, decimal DiscountAmount, decimal TaxableAmount,
    decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount, string? Terms, string? Notes, string? LostReason, Guid? SalesOrderId, string? SalesOrderNumber,
    Guid? CreatedBy, DateTimeOffset CreatedAt, IReadOnlyList<SalesLineView> Lines);

public class QuotationService(RajexDbContext db, SalesSupport support, AuditWriter audit)
{
    public const string DocType = "SALES_QUOTATION";
    public const string Prefix = "QT";

    public async Task<Paged<QuotationView>> ListAsync(Actor actor, QuotationStatus? status, Guid? customerId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.SalesQuotations.AsNoTracking().Include(x => x.Lines).Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (status is { } s) q = q.Where(x => x.Status == s);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.QuoteDate).ThenByDescending(x => x.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<QuotationView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<QuotationView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var x = await db.SalesQuotations.AsNoTracking().Include(q => q.Lines).FirstOrDefaultAsync(q => q.Id == id && q.CompanyId == actor.CompanyId, ct);
        if (x is null || !actor.CanAccessBranch(x.BranchId)) throw new NotFoundException("Quotation not found.");
        return (await ViewsAsync([x], ct))[0];
    }

    public async Task<(QuotationView View, bool Replayed)> CreateAsync(Actor actor, QuotationInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        if (key is not null && await db.SalesQuotations.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = new SalesQuotation { CompanyId = actor.CompanyId, Status = QuotationStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, q, input, ct);
        q.Number = await support.NumberAsync(actor.CompanyId, q.BranchId, q.QuoteDate, DocType, Prefix, ct);
        db.SalesQuotations.Add(q);
        audit.Add(actor.CompanyId, "quotation.created", nameof(SalesQuotation), q.Id, new { q.Number, q.TotalAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SalesQuotations.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([q], ct))[0], false);
    }

    public async Task<QuotationView> UpdateAsync(Actor actor, Guid id, QuotationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = await LockAsync(actor, id, ct);
        if (q.Status != QuotationStatus.Draft) throw new BusinessRuleException("quotation.not_editable", $"A {q.Status} quotation cannot be edited.");
        if (input.BranchId != q.BranchId) throw new BusinessRuleException("quotation.branch", "The branch of a numbered quotation cannot change.");
        db.SalesQuotationLines.RemoveRange(q.Lines);
        await db.SaveChangesAsync(ct);
        q.Lines.Clear();
        await ApplyAsync(actor, q, input, ct);
        audit.Add(actor.CompanyId, "quotation.updated", nameof(SalesQuotation), q.Id, new { q.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([q], ct))[0];
    }

    /// <summary>Marks the quotation as sent to the customer; it can then be converted to a sales order.</summary>
    public Task<QuotationView> SendAsync(Actor actor, Guid id, CancellationToken ct = default) =>
        TransitionAsync(actor, id, Permissions.SalesCreate, QuotationStatus.Draft, QuotationStatus.Sent, "quotation.sent", null, ct);

    public Task<QuotationView> LostAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default) =>
        TransitionAsync(actor, id, Permissions.SalesCreate, QuotationStatus.Sent, QuotationStatus.Lost, "quotation.lost",
            SalesSupport.Clean(reason, 500) ?? throw new BusinessRuleException("quotation.reason_required", "Say why the quotation was lost."), ct);

    public async Task<QuotationView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = await LockAsync(actor, id, ct);
        if (q.Status == QuotationStatus.Cancelled) return (await ViewsAsync([q], ct))[0];
        if (q.Status is not (QuotationStatus.Draft or QuotationStatus.Sent))
            throw new BusinessRuleException("quotation.state", $"A {q.Status} quotation cannot be cancelled.");
        q.Status = QuotationStatus.Cancelled;
        audit.Add(actor.CompanyId, "quotation.cancelled", nameof(SalesQuotation), q.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([q], ct))[0];
    }

    private async Task<QuotationView> TransitionAsync(Actor actor, Guid id, string permission, QuotationStatus from, QuotationStatus to, string action, string? reason, CancellationToken ct)
    {
        actor.Require(permission);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = await LockAsync(actor, id, ct);
        if (q.Status == to) return (await ViewsAsync([q], ct))[0];
        if (q.Status != from) throw new BusinessRuleException("quotation.state", $"Only {from} quotations can be marked {to} (current: {q.Status}).");
        q.Status = to;
        if (to == QuotationStatus.Lost) q.LostReason = reason;
        audit.Add(actor.CompanyId, action, nameof(SalesQuotation), q.Id, reason is null ? null : new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([q], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, SalesQuotation q, QuotationInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, input.CustomerId, requireActive: true, ct);
        if (input.ValidUntil is { } vu && vu < input.QuoteDate) throw new BusinessRuleException("quotation.dates", "Valid-until cannot be before the quotation date.");
        var (pos, inter) = await support.SupplyAsync(actor.CompanyId, branch, customer, input.PlaceOfSupply, ct);
        q.BranchId = branch.Id; q.CustomerId = customer.Id; q.SalespersonId = await support.SalespersonAsync(actor.CompanyId, input.SalespersonId ?? customer.SalespersonId, ct);
        q.PlaceOfSupply = pos; q.IsInterState = inter; q.QuoteDate = input.QuoteDate; q.ValidUntil = input.ValidUntil;
        q.Terms = SalesSupport.Clean(input.Terms, 2000); q.Notes = SalesSupport.Clean(input.Notes, 1000);
        var lines = await support.BuildLinesAsync(actor.CompanyId, input.Lines, inter, _ => new SalesQuotationLine { QuotationId = q.Id }, ct);
        q.Lines.AddRange(lines);
        await support.CheckTaxAsync(actor.CompanyId, customer, input.QuoteDate, lines, taxInvoice: false, ct);
        SalesSupport.Totals(q, lines);
        if (q.TotalAmount <= 0) throw new BusinessRuleException("quotation.zero", "The quotation total must be greater than zero.");
    }

    private async Task<SalesQuotation> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("sales_quotations", id, ct);
        var q = await db.SalesQuotations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (q is null || !actor.CanAccessBranch(q.BranchId)) throw new NotFoundException("Quotation not found.");
        return q;
    }

    private async Task<List<QuotationView>> ViewsAsync(IReadOnlyList<SalesQuotation> list, CancellationToken ct)
    {
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var ids = list.Select(x => x.Id).ToList();
        var orders = await db.SalesOrders.AsNoTracking().Where(o => o.QuotationId != null && ids.Contains(o.QuotationId.Value) && o.Status != SalesOrderStatus.Cancelled)
            .Select(o => new { QuotationId = o.QuotationId!.Value, o.Id, o.Number }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return list.Select(q =>
        {
            var o = orders.FirstOrDefault(x => x.QuotationId == q.Id);
            return new QuotationView(q.Id, q.Number, q.BranchId, q.CustomerId, names.GetValueOrDefault(q.CustomerId, ""), q.SalespersonId, q.QuoteDate, q.ValidUntil,
                q.Status is QuotationStatus.Draft or QuotationStatus.Sent && q.ValidUntil < today, q.Status, q.PlaceOfSupply, q.IsInterState, q.DiscountAmount,
                q.TaxableAmount, q.Cgst, q.Sgst, q.Igst, q.TotalAmount, q.Terms, q.Notes, q.LostReason, o?.Id, o?.Number, q.CreatedBy, q.CreatedAt,
                q.Lines.OrderBy(l => l.LineNo).Select(l => SalesSupport.View(l)).ToList());
        }).ToList();
    }
}
