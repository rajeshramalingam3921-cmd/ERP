using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Quality;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Quality;

public record QualityComplaintInput(Guid BranchId, ComplaintParty Party, Guid? CustomerId, Guid? SupplierId, Guid? ItemId, [MaxLength(100)] string? Reference,
    DateOnly ReceivedDate, [Required, MaxLength(200)] string Title, [MaxLength(2000)] string? Description, NcrSeverity Severity, decimal? QuantityAffected);
public record ComplaintInvestigateInput([Required, MaxLength(2000)] string RootCause);
public record ComplaintResolveInput([Required, MaxLength(2000)] string Resolution, DateOnly ResolvedDate);
public record ComplaintCancelInput([Required, MaxLength(500)] string Reason);
public record QualityComplaintView(Guid Id, string? Number, Guid BranchId, ComplaintParty Party, Guid? CustomerId, Guid? SupplierId, string? PartyName,
    Guid? ItemId, string? ItemCode, string? ItemName, string? Reference, DateOnly ReceivedDate, string Title, string? Description, NcrSeverity Severity,
    decimal? QuantityAffected, ComplaintStatus Status, string? RootCause, Guid? NonConformanceId, string? NcrNumber, NcrStatus? NcrStatus, string? Resolution,
    DateOnly? ResolvedDate, string? CancelReason, int DaysOpen, DateTimeOffset CreatedAt);
public record QualityComplaintSummary(int Open, int Investigating, int Critical, int ResolvedInRange, decimal? AverageDaysToResolve);
public record ComplaintPartyChoice(Guid Id, string Code, string Name);
public record ComplaintPartyChoices(IReadOnlyList<ComplaintPartyChoice> Customers, IReadOnlyList<ComplaintPartyChoice> Suppliers);
public record QualityComplaintList(QualityComplaintSummary Summary, IReadOnlyList<QualityComplaintView> Rows);

/// <summary>
/// Quality complaints (8.9): a customer's complaint about what we supplied, or ours against a supplier. Open → Investigating (root cause
/// recorded) → Resolved (what was done); or Cancelled with a reason. "Raise NCR" opens a non-conformance for the defective material in the
/// same transaction and links it, so the defect follows the normal NCR/CAPA process. Viewing needs quality.view; every change quality.manage.
/// </summary>
public class QualityComplaintService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "QUALITY_COMPLAINT";
    public const string Prefix = "CMP";
    private const int MaxRows = 500;

    public async Task<QualityComplaintList> ListAsync(Actor actor, ComplaintStatus? status, ComplaintParty? party, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var all = db.QualityComplaints.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) all = all.Where(x => scope.Contains(x.BranchId));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? today.AddDays(-90);
        var end = to ?? today;
        if (end < start) throw new BusinessRuleException("report.range", "The end date is before the start date.");
        var resolved = await all.Where(x => x.Status == ComplaintStatus.Resolved && x.ResolvedDate >= start && x.ResolvedDate <= end)
            .Select(x => new { x.ReceivedDate, x.ResolvedDate }).ToListAsync(ct);
        var summary = new QualityComplaintSummary(
            await all.CountAsync(x => x.Status == ComplaintStatus.Open, ct),
            await all.CountAsync(x => x.Status == ComplaintStatus.Investigating, ct),
            await all.CountAsync(x => (x.Status == ComplaintStatus.Open || x.Status == ComplaintStatus.Investigating) && x.Severity == NcrSeverity.Critical, ct),
            resolved.Count,
            resolved.Count == 0 ? null : decimal.Round((decimal)resolved.Average(r => r.ResolvedDate!.Value.DayNumber - r.ReceivedDate.DayNumber), 1));
        var q = all;
        if (status is { } s) q = q.Where(x => x.Status == s);
        else q = q.Where(x => x.Status == ComplaintStatus.Open || x.Status == ComplaintStatus.Investigating || (x.ReceivedDate >= start && x.ReceivedDate <= end));
        if (party is { } p) q = q.Where(x => x.Party == p);
        var rows = await q.OrderByDescending(x => x.ReceivedDate).ThenByDescending(x => x.CreatedAt).Take(MaxRows).ToListAsync(ct);
        return new QualityComplaintList(summary, await ViewsAsync(rows, ct));
    }

    /// <summary>Active customers and suppliers (code and name only) to choose the complainant; quality staff may not have the customer list.</summary>
    public async Task<ComplaintPartyChoices> PartiesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var customers = await db.Customers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.IsActive).OrderBy(c => c.Name).Take(2000)
            .Select(c => new ComplaintPartyChoice(c.Id, c.Code, c.Name)).ToListAsync(ct);
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.IsActive).OrderBy(s => s.Name).Take(2000)
            .Select(s => new ComplaintPartyChoice(s.Id, s.Code, s.Name)).ToListAsync(ct);
        return new ComplaintPartyChoices(customers, suppliers);
    }

    public async Task<QualityComplaintView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var x = await db.QualityComplaints.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct);
        if (x is null || !actor.CanAccessBranch(x.BranchId)) throw new NotFoundException("Complaint not found.");
        return (await ViewsAsync([x], ct))[0];
    }

    public async Task<(QualityComplaintView View, bool Replayed)> CreateAsync(Actor actor, QualityComplaintInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        if (key is not null && await db.QualityComplaints.AsNoTracking().FirstOrDefaultAsync(c => c.CompanyId == actor.CompanyId && c.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync([prior], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = new QualityComplaint { CompanyId = actor.CompanyId, Status = ComplaintStatus.Open, IdempotencyKey = key };
        await ApplyAsync(actor, c, input, ct);
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, c.ReceivedDate, DocType, Prefix, ct);
        db.QualityComplaints.Add(c);
        audit.Add(actor.CompanyId, "complaint.created", nameof(QualityComplaint), c.Id, new { c.Number, c.Party, c.Severity });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return ((await ViewsAsync([await db.QualityComplaints.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct)], ct))[0], true);
        }
        return ((await ViewsAsync([c], ct))[0], false);
    }

    public async Task<QualityComplaintView> UpdateAsync(Actor actor, Guid id, QualityComplaintInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        EnsureActive(c);
        if (input.BranchId != c.BranchId) throw new BusinessRuleException("complaint.branch", "The branch of a numbered complaint cannot change.");
        await ApplyAsync(actor, c, input, ct);
        c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "complaint.updated", nameof(QualityComplaint), c.Id, new { c.Number, c.Severity });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<QualityComplaintView> InvestigateAsync(Actor actor, Guid id, ComplaintInvestigateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var cause = PurchasingSupport.Clean(input.RootCause, 2000) ?? throw new BusinessRuleException("complaint.root_cause", "Record the root cause found so far.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        EnsureActive(c);
        c.RootCause = cause; c.Status = ComplaintStatus.Investigating; c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "complaint.investigating", nameof(QualityComplaint), c.Id, new { c.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>Opens a non-conformance for the complaint's material and links it. Repeating returns the complaint with the NCR already linked.</summary>
    public async Task<QualityComplaintView> RaiseNcrAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.NonConformanceId is not null) { await tx.CommitAsync(ct); return (await ViewsAsync([c], ct))[0]; }
        EnsureActive(c);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var n = new NonConformance
        {
            CompanyId = c.CompanyId, BranchId = c.BranchId, ItemId = c.ItemId, SupplierId = c.Party == ComplaintParty.Supplier ? c.SupplierId : null,
            Quantity = c.QuantityAffected is > 0 ? c.QuantityAffected : null, ReportedDate = today, Title = Trim($"Complaint {c.Number}: {c.Title}", 200),
            Description = c.Description, Severity = c.Severity, Status = NcrStatus.Open, RootCause = c.RootCause,
        };
        n.Number = await support.NumberAsync(c.CompanyId, c.BranchId, today, QualityService.NcrDocType, "NCR", ct);
        db.NonConformances.Add(n);
        c.NonConformanceId = n.Id; c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "ncr.created", nameof(NonConformance), n.Id, new { n.Number, n.Severity, complaint = c.Number });
        audit.Add(actor.CompanyId, "complaint.ncr_raised", nameof(QualityComplaint), c.Id, new { c.Number, ncr = n.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<QualityComplaintView> ResolveAsync(Actor actor, Guid id, ComplaintResolveInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var resolution = PurchasingSupport.Clean(input.Resolution, 2000) ?? throw new BusinessRuleException("complaint.resolution", "Record what was done for the complainant.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == ComplaintStatus.Resolved) { await tx.CommitAsync(ct); return (await ViewsAsync([c], ct))[0]; }
        EnsureActive(c);
        if (c.RootCause is null) throw new BusinessRuleException("complaint.root_cause", "Record the root cause before resolving.");
        if (input.ResolvedDate < c.ReceivedDate) throw new BusinessRuleException("complaint.date", "The resolved date is before the complaint was received.");
        if (input.ResolvedDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("complaint.date", "The resolved date is in the future.");
        c.Resolution = resolution; c.ResolvedDate = input.ResolvedDate; c.Status = ComplaintStatus.Resolved; c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "complaint.resolved", nameof(QualityComplaint), c.Id, new { c.Number, c.ResolvedDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<QualityComplaintView> CancelAsync(Actor actor, Guid id, ComplaintCancelInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var why = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("complaint.reason", "Give the reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == ComplaintStatus.Cancelled) { await tx.CommitAsync(ct); return (await ViewsAsync([c], ct))[0]; }
        EnsureActive(c);
        c.CancelReason = why; c.Status = ComplaintStatus.Cancelled; c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "complaint.cancelled", nameof(QualityComplaint), c.Id, new { c.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    private static void EnsureActive(QualityComplaint c)
    {
        if (c.Status is not (ComplaintStatus.Open or ComplaintStatus.Investigating))
            throw new BusinessRuleException("complaint.closed", $"A {c.Status} complaint cannot be changed.");
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];

    private async Task ApplyAsync(Actor actor, QualityComplaint c, QualityComplaintInput input, CancellationToken ct)
    {
        actor.RequireBranch(input.BranchId);
        if (!await db.Branches.AnyAsync(b => b.Id == input.BranchId && b.CompanyId == actor.CompanyId && b.IsActive, ct))
            throw new BusinessRuleException("complaint.branch", "Branch not found or inactive.");
        if (!Enum.IsDefined(input.Party) || !Enum.IsDefined(input.Severity)) throw new BusinessRuleException("complaint.value", "Unknown party or severity.");
        c.BranchId = input.BranchId;
        c.Party = input.Party;
        if (input.Party == ComplaintParty.Customer)
        {
            var cid = input.CustomerId ?? throw new BusinessRuleException("complaint.party", "Choose the customer who complained.");
            if (!await db.Customers.AnyAsync(x => x.Id == cid && x.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("complaint.party", "Customer not found.");
            c.CustomerId = cid; c.SupplierId = null;
        }
        else
        {
            var sid = input.SupplierId ?? throw new BusinessRuleException("complaint.party", "Choose the supplier the complaint is against.");
            if (!await db.Suppliers.AnyAsync(x => x.Id == sid && x.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("complaint.party", "Supplier not found.");
            c.SupplierId = sid; c.CustomerId = null;
        }
        if (input.ItemId is { } iid && !await db.Items.AnyAsync(x => x.Id == iid && x.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("complaint.item", "Item not found.");
        c.ItemId = input.ItemId;
        if (input.QuantityAffected is { } q && (q <= 0 || decimal.Round(q, 3) != q)) throw new BusinessRuleException("complaint.quantity", "The quantity affected must be more than zero.");
        c.QuantityAffected = input.QuantityAffected;
        if (input.ReceivedDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("complaint.date", "The received date is in the future.");
        c.ReceivedDate = input.ReceivedDate;
        c.Reference = PurchasingSupport.Clean(input.Reference, 100);
        c.Title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("complaint.title", "Give the complaint a title.");
        c.Description = PurchasingSupport.Clean(input.Description, 2000);
        c.Severity = input.Severity;
    }

    private async Task<QualityComplaint> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM quality_complaints WHERE id = {id} FOR UPDATE", ct);
        var c = await db.QualityComplaints.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Complaint not found.");
        return c;
    }

    private async Task<List<QualityComplaintView>> ViewsAsync(IReadOnlyList<QualityComplaint> rows, CancellationToken ct)
    {
        var custIds = rows.Where(r => r.CustomerId is not null).Select(r => r.CustomerId!.Value).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var supIds = rows.Where(r => r.SupplierId is not null).Select(r => r.SupplierId!.Value).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var itemIds = rows.Where(r => r.ItemId is not null).Select(r => r.ItemId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new { i.Code, i.Name }, ct);
        var ncrIds = rows.Where(r => r.NonConformanceId is not null).Select(r => r.NonConformanceId!.Value).ToList();
        var ncrs = await db.NonConformances.AsNoTracking().Where(n => ncrIds.Contains(n.Id)).ToDictionaryAsync(n => n.Id, n => new { n.Number, n.Status }, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return rows.Select(r =>
        {
            var party = r.Party == ComplaintParty.Customer
                ? (r.CustomerId is { } c ? customers.GetValueOrDefault(c) : null)
                : (r.SupplierId is { } s ? suppliers.GetValueOrDefault(s) : null);
            var item = r.ItemId is { } i ? items.GetValueOrDefault(i) : null;
            var ncr = r.NonConformanceId is { } n ? ncrs.GetValueOrDefault(n) : null;
            var endDay = r.Status == ComplaintStatus.Resolved && r.ResolvedDate is { } rd ? rd : today;
            return new QualityComplaintView(r.Id, r.Number, r.BranchId, r.Party, r.CustomerId, r.SupplierId, party, r.ItemId, item?.Code, item?.Name, r.Reference,
                r.ReceivedDate, r.Title, r.Description, r.Severity, r.QuantityAffected, r.Status, r.RootCause, r.NonConformanceId, ncr?.Number, ncr?.Status,
                r.Resolution, r.ResolvedDate, r.CancelReason, Math.Max(0, endDay.DayNumber - r.ReceivedDate.DayNumber), r.CreatedAt);
        }).ToList();
    }
}
