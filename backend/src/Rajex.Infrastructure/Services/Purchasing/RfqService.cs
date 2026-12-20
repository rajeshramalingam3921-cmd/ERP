using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record RfqInput(Guid RequisitionId, DateOnly RfqDate, DateOnly ResponseDueDate, decimal TechnicalWeight, decimal MinimumTechnicalScore,
    [MaxLength(2000)] string? Terms, [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(50)] List<Guid> SupplierIds);
public record RfqScoreInput(Guid SupplierId, decimal? TechnicalScore, [MaxLength(1000)] string? Notes, bool Declined);
public record RfqEvaluationInput([Required, MaxLength(50)] List<RfqScoreInput> Scores);
public record RfqAwardInput(Guid SupplierId, DateOnly? OrderDate, [MaxLength(500)] string? Reason);
public record RfqCancelBody([Required, MaxLength(500)] string Reason);

public record RfqLineView(int LineNo, string Description, decimal Quantity, string Uom);
public record RfqSupplierView(Guid SupplierId, string Code, string Name, string? Address, string? Gstin, string? Email, string? Phone, decimal? TechnicalScore,
    string? EvaluationNotes, bool Declined);
public record RfqView(Guid Id, string? Number, Guid BranchId, Guid RequisitionId, string? RequisitionNumber, DateOnly? RequiredBy, DateOnly RfqDate,
    DateOnly ResponseDueDate, RfqStatus Status, decimal TechnicalWeight, decimal MinimumTechnicalScore, string? Terms, string? Notes, DateTimeOffset? IssuedAt,
    Guid? AwardedQuotationId, DateTimeOffset? AwardedAt, string? AwardReason, string? CancelReason, DateTimeOffset CreatedAt,
    IReadOnlyList<RfqLineView> Lines, IReadOnlyList<RfqSupplierView> Suppliers);
public record RfqEvaluationRow(Guid SupplierId, string SupplierName, string Standing, Guid? QuotationId, string? QuotationNumber, DateOnly? QuotationDate,
    bool Late, DateOnly? ValidUntil, decimal? TaxableAmount, decimal? TotalAmount, bool CoversAllLines, int? MaxDeliveryDays, decimal? TechnicalScore,
    decimal? CommercialScore, decimal? WeightedScore, int? Rank, string? EvaluationNotes);
public record RfqEvaluation(Guid RfqId, RfqStatus Status, decimal TechnicalWeight, decimal MinimumTechnicalScore, DateOnly AsOf, Guid? BestSupplierId,
    IReadOnlyList<RfqEvaluationRow> Rows);

/// <summary>
/// Requests for quotation: an approved requisition sent to several suppliers, the responses (recorded as supplier quotations) scored on
/// technical merit and price, and the award, which selects the winning quotation through <see cref="SupplierQuotationService"/> (a draft
/// purchase order follows the normal approval). Awarding to anyone but the best-ranked supplier needs a written reason. Nothing is posted.
/// </summary>
public class RfqService(RajexDbContext db, PurchasingSupport support, SupplierQuotationService quotations, AuditWriter audit)
{
    public const string DocType = "RFQ";
    public const string Prefix = "RFQ";
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<IReadOnlyList<RfqView>> ListAsync(Actor actor, RfqStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.Rfqs.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
        if (status is { } s) q = q.Where(r => r.Status == s);
        var ids = await q.OrderByDescending(r => r.RfqDate).ThenByDescending(r => r.CreatedAt).Take(200).Select(r => r.Id).ToListAsync(ct);
        return await ViewsAsync(ids, ct);
    }

    public async Task<RfqView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var r = await db.Rfqs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("RFQ not found.");
        return (await ViewsAsync([id], ct))[0];
    }

    public async Task<(RfqView View, bool Replayed)> CreateAsync(Actor actor, RfqInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (key is not null && await db.Rfqs.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        var req = await RequisitionAsync(actor, input.RequisitionId, ct);
        var r = new Rfq { CompanyId = actor.CompanyId, BranchId = req.BranchId, RequisitionId = req.Id, Status = RfqStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, r, input, ct);
        db.Rfqs.Add(r);
        audit.Add(actor.CompanyId, "rfq.created", nameof(Rfq), r.Id, new { requisition = req.Number, suppliers = r.Suppliers.Count });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            if (key is not null && await db.Rfqs.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } won)
                return (await GetAsync(actor, won.Id, ct), true);
            throw new BusinessRuleException("rfq.live", $"Requisition {req.Number} already has an open RFQ.");
        }
        return (await GetAsync(actor, r.Id, ct), false);
    }

    public async Task<RfqView> UpdateAsync(Actor actor, Guid id, RfqInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RfqStatus.Draft) throw new BusinessRuleException("rfq.state", $"An {r.Status.ToString().ToLowerInvariant()} RFQ cannot be edited.");
        if (input.RequisitionId != r.RequisitionId) throw new BusinessRuleException("rfq.fixed", "The requisition of an RFQ cannot change.");
        await ApplyAsync(actor, r, input, ct);
        audit.Add(actor.CompanyId, "rfq.updated", nameof(Rfq), r.Id, new { suppliers = r.Suppliers.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<RfqView> IssueAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == RfqStatus.Issued) return await GetAsync(actor, id, ct);
        if (r.Status != RfqStatus.Draft) throw new BusinessRuleException("rfq.state", $"This RFQ is {r.Status}.");
        if (r.Suppliers.Count < 2) throw new BusinessRuleException("rfq.suppliers", "Invite at least two suppliers to quote.");
        var req = await RequisitionAsync(actor, r.RequisitionId, ct);
        if (r.ResponseDueDate < Today) throw new BusinessRuleException("rfq.due_date", "The response date has passed; change it before issuing.");
        r.Number = await support.NumberAsync(actor.CompanyId, r.BranchId, r.RfqDate, DocType, Prefix, ct);
        r.Status = RfqStatus.Issued; r.IssuedBy = actor.UserId; r.IssuedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "rfq.issued", nameof(Rfq), r.Id, new { r.Number, requisition = req.Number, suppliers = r.Suppliers.Count, r.ResponseDueDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Records the technical scores (and declines) of an issued RFQ.</summary>
    public async Task<RfqEvaluation> ScoreAsync(Actor actor, Guid id, RfqEvaluationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status != RfqStatus.Issued) throw new BusinessRuleException("rfq.state", "Scores are recorded while the RFQ is issued.");
        foreach (var s in input.Scores ?? [])
        {
            var line = r.Suppliers.FirstOrDefault(x => x.SupplierId == s.SupplierId)
                ?? throw new BusinessRuleException("rfq.supplier", "That supplier was not invited to this RFQ.");
            if (s.TechnicalScore is { } t && (t < 0 || t > 100 || decimal.Round(t, 2) != t))
                throw new BusinessRuleException("rfq.score", "Technical scores are 0 to 100.");
            line.TechnicalScore = s.Declined ? null : s.TechnicalScore;
            line.EvaluationNotes = PurchasingSupport.Clean(s.Notes, 1000);
            line.Declined = s.Declined;
        }
        audit.Add(actor.CompanyId, "rfq.scored", nameof(Rfq), r.Id, new { scores = r.Suppliers.Select(x => new { x.SupplierId, x.TechnicalScore, x.Declined }) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await EvaluateAsync(actor, id, ct);
    }

    /// <summary>
    /// Each invited supplier's standing: commercial score = lowest taxable value among complete, valid, technically qualified quotations ÷ this one's × 100;
    /// weighted = technical × weight + commercial × (100 − weight). Ranked only with a complete, valid quotation and a technical score at or
    /// above the minimum.
    /// </summary>
    public async Task<RfqEvaluation> EvaluateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var view = await GetAsync(actor, id, ct);
        var r = await db.Rfqs.AsNoTracking().Include(x => x.Suppliers).FirstAsync(x => x.Id == id, ct);
        var reqLineIds = await db.PurchaseRequisitions.AsNoTracking().Where(q => q.Id == r.RequisitionId).SelectMany(q => q.Lines.Select(l => l.Id)).ToListAsync(ct);
        var sids = r.Suppliers.Select(s => s.SupplierId).ToList();
        var quotes = (await db.SupplierQuotations.AsNoTracking().Include(q => q.Lines)
                .Where(q => q.RequisitionId == r.RequisitionId && sids.Contains(q.SupplierId) && q.Status != SupplierQuotationStatus.Cancelled).ToListAsync(ct))
            .GroupBy(q => q.SupplierId).ToDictionary(g => g.Key, g => g.OrderByDescending(q => q.CreatedAt).First());
        var asOf = r.Status == RfqStatus.Awarded && r.AwardedAt is { } at ? DateOnly.FromDateTime(at.UtcDateTime) : Today;
        bool Complete(SupplierQuotation q) => reqLineIds.All(l => q.Lines.Any(x => x.RequisitionLineId == l));
        bool Valid(SupplierQuotation q) => q.ValidUntil >= asOf || q.Status == SupplierQuotationStatus.Selected;
        // Price is compared among technically qualified bidders only.
        bool Qualified(Guid sid) => r.Suppliers.First(x => x.SupplierId == sid) is { Declined: false, TechnicalScore: { } t } && t >= r.MinimumTechnicalScore;
        var pool = quotes.Values.Where(q => Complete(q) && Valid(q) && q.TaxableAmount > 0 && Qualified(q.SupplierId)).ToList();
        decimal? lowest = pool.Count == 0 ? null : pool.Min(q => q.TaxableAmount);

        var rows = view.Suppliers.Select(s =>
        {
            var line = r.Suppliers.First(x => x.SupplierId == s.SupplierId);
            quotes.TryGetValue(s.SupplierId, out var q);
            decimal? commercial = q is not null && pool.Contains(q) && lowest is { } lo ? decimal.Round(lo * 100m / q.TaxableAmount, 2) : null;
            string standing;
            decimal? weighted = null;
            if (line.Declined) standing = "Declined";
            else if (q is null) standing = "NoResponse";
            else if (!Complete(q)) standing = "Partial";
            else if (!Valid(q)) standing = "Expired";
            else if (line.TechnicalScore is null) standing = "PendingTechnical";
            else if (line.TechnicalScore < r.MinimumTechnicalScore) standing = "Disqualified";
            else
            {
                standing = "Ranked";
                weighted = decimal.Round((line.TechnicalScore.Value * r.TechnicalWeight + commercial!.Value * (100m - r.TechnicalWeight)) / 100m, 2);
            }
            return new RfqEvaluationRow(s.SupplierId, s.Name, standing, q?.Id, q?.Number, q?.QuotationDate, q is not null && q.QuotationDate > r.ResponseDueDate,
                q?.ValidUntil, q?.TaxableAmount, q?.TotalAmount, q is not null && Complete(q), q is null || q.Lines.Count == 0 ? null : q.Lines.Max(l => l.DeliveryDays),
                line.TechnicalScore, commercial, weighted, null, line.EvaluationNotes);
        }).ToList();
        var ranked = rows.Where(x => x.WeightedScore is not null)
            .OrderByDescending(x => x.WeightedScore).ThenBy(x => x.TaxableAmount).ThenBy(x => x.MaxDeliveryDays).ToList();
        rows = rows.Select(x => x.WeightedScore is null ? x : x with { Rank = ranked.IndexOf(x) + 1 })
            .OrderBy(x => x.Rank ?? int.MaxValue).ThenBy(x => x.SupplierName).ToList();
        return new RfqEvaluation(r.Id, r.Status, r.TechnicalWeight, r.MinimumTechnicalScore, asOf, ranked.FirstOrDefault()?.SupplierId, rows);
    }

    public async Task<RfqView> AwardAsync(Actor actor, Guid id, RfqAwardInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        var current = await GetAsync(actor, id, ct);
        var eval = await EvaluateAsync(actor, id, ct);
        var row = eval.Rows.FirstOrDefault(x => x.SupplierId == input.SupplierId) ?? throw new BusinessRuleException("rfq.supplier", "That supplier was not invited to this RFQ.");
        if (current.Status == RfqStatus.Awarded)
        {
            if (current.AwardedQuotationId == row.QuotationId) return current;
            throw new BusinessRuleException("rfq.state", "This RFQ is already awarded.");
        }
        if (current.Status != RfqStatus.Issued) throw new BusinessRuleException("rfq.state", $"This RFQ is {current.Status}.");
        if (row.Standing != "Ranked" || row.QuotationId is not { } quotationId)
            throw new BusinessRuleException("rfq.not_eligible", $"{row.SupplierName} cannot be awarded ({StandingText(row.Standing)}).");
        var reason = PurchasingSupport.Clean(input.Reason, 500);
        if (row.Rank != 1 && reason is null)
            throw new BusinessRuleException("rfq.award_reason", $"{row.SupplierName} is ranked {row.Rank}; give the reason for not awarding the best-ranked supplier.");

        // Selecting the quotation raises the draft purchase order (it is idempotent, so a retry after a failure below is safe).
        await quotations.SelectAsync(actor, quotationId, new SelectQuotationInput(input.OrderDate), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == RfqStatus.Issued)
        {
            r.Status = RfqStatus.Awarded; r.AwardedQuotationId = quotationId; r.AwardedBy = actor.UserId; r.AwardedAt = DateTimeOffset.UtcNow; r.AwardReason = reason;
            audit.Add(actor.CompanyId, "rfq.awarded", nameof(Rfq), r.Id, new { r.Number, supplier = row.SupplierName, row.Rank, row.WeightedScore, reason });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<RfqView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("rfq.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await LockAsync(actor, id, ct);
        if (r.Status == RfqStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (r.Status == RfqStatus.Awarded) throw new BusinessRuleException("rfq.state", "An awarded RFQ has a purchase order; cancel the order instead.");
        r.Status = RfqStatus.Cancelled; r.CancelReason = why;
        audit.Add(actor.CompanyId, "rfq.cancelled", nameof(Rfq), r.Id, new { r.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private static string StandingText(string s) => s switch
    {
        "Declined" => "declined to quote", "NoResponse" => "no quotation recorded", "Partial" => "the quotation does not cover every line",
        "Expired" => "the quotation has expired", "PendingTechnical" => "technical score not entered", "Disqualified" => "below the minimum technical score",
        _ => s,
    };

    private async Task<PurchaseRequisition> RequisitionAsync(Actor actor, Guid requisitionId, CancellationToken ct)
    {
        var req = await db.PurchaseRequisitions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == requisitionId && r.CompanyId == actor.CompanyId, ct);
        if (req is null || !actor.CanAccessBranch(req.BranchId)) throw new BusinessRuleException("rfq.requisition", "Requisition not found.");
        if (req.Status != RequisitionStatus.Approved)
            throw new BusinessRuleException("rfq.requisition", $"Requisition {req.Number ?? "(draft)"} is {req.Status}; RFQs are sent for approved requisitions.");
        return req;
    }

    private async Task ApplyAsync(Actor actor, Rfq r, RfqInput input, CancellationToken ct)
    {
        if (input.ResponseDueDate < input.RfqDate) throw new BusinessRuleException("rfq.dates", "The response date cannot be before the RFQ date.");
        if (input.TechnicalWeight is < 0 or > 100 || input.MinimumTechnicalScore is < 0 or > 100)
            throw new BusinessRuleException("rfq.weights", "The technical weight and minimum score are 0 to 100.");
        var ids = (input.SupplierIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw new BusinessRuleException("rfq.suppliers", "Invite at least one supplier.");
        var found = await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && ids.Contains(s.Id) && s.IsActive).Select(s => s.Id).ToListAsync(ct);
        if (found.Count != ids.Count) throw new BusinessRuleException("rfq.supplier", "A supplier was not found or is inactive.");
        r.RfqDate = input.RfqDate; r.ResponseDueDate = input.ResponseDueDate;
        r.TechnicalWeight = input.TechnicalWeight; r.MinimumTechnicalScore = input.MinimumTechnicalScore;
        r.Terms = PurchasingSupport.Clean(input.Terms, 2000); r.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        foreach (var gone in r.Suppliers.Where(s => !ids.Contains(s.SupplierId)).ToList())
        {
            r.Suppliers.Remove(gone);
            db.RfqSuppliers.Remove(gone);
        }
        foreach (var sid in ids.Where(sid => r.Suppliers.All(s => s.SupplierId != sid)))
        {
            var line = new RfqSupplier { RfqId = r.Id, SupplierId = sid };
            r.Suppliers.Add(line);
            if (db.Entry(r).State != EntityState.Detached) db.Entry(line).State = EntityState.Added;
        }
    }

    private async Task<Rfq> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("rfqs", id, ct);
        var r = await db.Rfqs.Include(x => x.Suppliers).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (r is null || !actor.CanAccessBranch(r.BranchId)) throw new NotFoundException("RFQ not found.");
        return r;
    }

    private async Task<List<RfqView>> ViewsAsync(List<Guid> ids, CancellationToken ct)
    {
        var list = await db.Rfqs.AsNoTracking().Include(r => r.Suppliers).Where(r => ids.Contains(r.Id)).ToListAsync(ct);
        var reqIds = list.Select(r => r.RequisitionId).Distinct().ToList();
        var reqs = await db.PurchaseRequisitions.AsNoTracking().Include(q => q.Lines).Where(q => reqIds.Contains(q.Id)).ToDictionaryAsync(q => q.Id, ct);
        var sids = list.SelectMany(r => r.Suppliers).Select(s => s.SupplierId).Distinct().ToList();
        var sups = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        return ids.Select(id => list.FirstOrDefault(r => r.Id == id)).Where(r => r is not null).Select(r =>
        {
            var req = reqs[r!.RequisitionId];
            return new RfqView(r.Id, r.Number, r.BranchId, r.RequisitionId, req.Number, req.RequiredBy, r.RfqDate, r.ResponseDueDate, r.Status, r.TechnicalWeight,
                r.MinimumTechnicalScore, r.Terms, r.Notes, r.IssuedAt, r.AwardedQuotationId, r.AwardedAt, r.AwardReason, r.CancelReason, r.CreatedAt,
                req.Lines.OrderBy(l => l.LineNo).Select(l => new RfqLineView(l.LineNo, l.Description, l.Quantity, l.Uom)).ToList(),
                r.Suppliers.Select(s => sups[s.SupplierId]).OrderBy(s => s.Name).Select(s =>
                {
                    var line = r.Suppliers.First(x => x.SupplierId == s.Id);
                    return new RfqSupplierView(s.Id, s.Code, s.Name, s.Address, s.Gstin, s.Email, s.Phone, line.TechnicalScore, line.EvaluationNotes, line.Declined);
                }).ToList());
        }).ToList();
    }
}
