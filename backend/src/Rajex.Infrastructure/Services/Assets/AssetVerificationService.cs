using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Assets;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Assets;

public record AssetVerificationInput(Guid BranchId, DateOnly VerificationDate, [MaxLength(200)] string? Location, [MaxLength(1000)] string? Notes);
public record AssetVerificationResultInput(Guid LineId, AssetVerificationResult Result, AssetCondition? Condition, [MaxLength(200)] string? FoundLocation,
    [MaxLength(500)] string? Remarks);
public record AssetVerificationResultsBody([Required, MinLength(1), MaxLength(1000)] List<AssetVerificationResultInput> Lines);
public record AssetVerificationCancelBody([Required, MaxLength(500)] string Reason);

public record AssetVerificationLineView(Guid Id, int LineNo, Guid AssetId, string AssetCode, string AssetName, string? SerialNumber, string? ExpectedLocation,
    string? ExpectedCustodianName, decimal NetBookValue, AssetVerificationResult Result, AssetCondition? Condition, string? FoundLocation, string? Remarks,
    DateTimeOffset? CheckedAt, bool LocationMismatch);
public record AssetVerificationSummary(int Total, int Pending, int Found, int NotFound, int NotGood, int LocationMismatch, decimal NotFoundNetBookValue);
public record AssetVerificationView(Guid Id, string Number, Guid BranchId, string BranchName, DateOnly VerificationDate, string? Location, string? Notes,
    AssetVerificationStatus Status, DateTimeOffset CreatedAt, Guid? CreatedBy, DateTimeOffset? CompletedAt, Guid? CompletedBy, DateTimeOffset? CancelledAt,
    string? CancelReason, AssetVerificationSummary Summary, IReadOnlyList<AssetVerificationLineView> Lines);
public record AssetVerificationListRow(Guid Id, string Number, Guid BranchId, string BranchName, DateOnly VerificationDate, string? Location,
    AssetVerificationStatus Status, int Total, int Pending, int NotFound);

/// <summary>
/// Physical verification of fixed assets (count sheets). Creating a sheet snapshots the branch's capitalised assets; results are recorded
/// per asset; completing freezes the sheet (database guard). No ledger posting happens here — a missing, damaged or moved asset is followed up
/// through a transfer, impairment or disposal request on the asset, which has its own approval.
/// </summary>
public class AssetVerificationService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "ASSET_VERIFICATION";
    public const string Prefix = "AV";
    public const int MaxAssets = 5000;

    public async Task<IReadOnlyList<AssetVerificationListRow>> ListAsync(Actor actor, AssetVerificationStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var q = db.AssetVerifications.AsNoTracking().Where(v => v.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(v => scope.Contains(v.BranchId));
        if (status is { } s) q = q.Where(v => v.Status == s);
        return await q.OrderByDescending(v => v.VerificationDate).ThenByDescending(v => v.CreatedAt).Take(500)
            .Select(v => new AssetVerificationListRow(v.Id, v.Number, v.BranchId, db.Branches.Where(b => b.Id == v.BranchId).Select(b => b.Name).First(),
                v.VerificationDate, v.Location, v.Status, v.Lines.Count, v.Lines.Count(l => l.Result == AssetVerificationResult.Pending),
                v.Lines.Count(l => l.Result == AssetVerificationResult.NotFound)))
            .ToListAsync(ct);
    }

    public async Task<AssetVerificationView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var v = await db.AssetVerifications.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (v is null || !actor.CanAccessBranch(v.BranchId)) throw new NotFoundException("Asset verification not found.");
        return await ViewAsync(v, ct);
    }

    public async Task<(AssetVerificationView View, bool Replayed)> CreateAsync(Actor actor, AssetVerificationInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        if (key is not null && await db.AssetVerifications.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        await support.BranchAsync(actor, input.BranchId, ct);
        var location = PurchasingSupport.Clean(input.Location, 200);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialise sheet creation per branch (the partial unique index is the backstop).
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM branches WHERE id = {input.BranchId} FOR UPDATE", ct);
        if (await db.AssetVerifications.AnyAsync(x => x.BranchId == input.BranchId && x.Status == AssetVerificationStatus.Open, ct))
            throw new BusinessRuleException("asset_verification.open", "This branch already has an open verification; complete or cancel it first.");

        var assets = db.FixedAssets.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.BranchId == input.BranchId && a.Status == AssetStatus.Capitalised);
        if (location is not null) assets = assets.Where(a => a.Location != null && a.Location.ToLower() == location.ToLower());
        var list = await assets.OrderBy(a => a.Code).Take(MaxAssets + 1).ToListAsync(ct);
        if (list.Count == 0) throw new BusinessRuleException("asset_verification.empty", "No capitalised assets match this branch and location.");
        if (list.Count > MaxAssets) throw new BusinessRuleException("asset_verification.too_many", $"More than {MaxAssets} assets match; verify one location at a time.");

        var v = new AssetVerification
        {
            CompanyId = actor.CompanyId, BranchId = input.BranchId, VerificationDate = input.VerificationDate, Location = location,
            Notes = PurchasingSupport.Clean(input.Notes, 1000), Status = AssetVerificationStatus.Open, IdempotencyKey = key,
            Number = await support.NumberAsync(actor.CompanyId, input.BranchId, input.VerificationDate, DocType, Prefix, ct),
        };
        var n = 0;
        foreach (var a in list)
            v.Lines.Add(new AssetVerificationLine
            {
                VerificationId = v.Id, LineNo = ++n, AssetId = a.Id, ExpectedLocation = a.Location, ExpectedCustodianId = a.CustodianId,
                NetBookValue = a.Cost - a.AccumulatedDepreciation, Result = AssetVerificationResult.Pending,
            });
        db.AssetVerifications.Add(v);
        audit.Add(actor.CompanyId, "asset_verification.created", nameof(AssetVerification), v.Id, new { v.Number, assets = list.Count, location });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.AssetVerifications.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } won)
                return (await GetAsync(actor, won.Id, ct), true);
            throw new BusinessRuleException("asset_verification.open", "This branch already has an open verification; complete or cancel it first.");
        }
        await tx.CommitAsync(ct);
        return (await GetAsync(actor, v.Id, ct), false);
    }

    /// <summary>Records (or corrects) results on an open sheet. Re-sending the same results is harmless.</summary>
    public async Task<AssetVerificationView> RecordAsync(Actor actor, Guid id, AssetVerificationResultsBody body, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status != AssetVerificationStatus.Open)
            throw new BusinessRuleException("asset_verification.state", $"This verification is {v.Status} and can no longer be changed.");
        if (body.Lines.Select(l => l.LineId).Distinct().Count() != body.Lines.Count)
            throw new BusinessRuleException("asset_verification.duplicate", "Each asset can appear only once.");
        var now = DateTimeOffset.UtcNow;
        foreach (var r in body.Lines)
        {
            var line = v.Lines.FirstOrDefault(l => l.Id == r.LineId)
                ?? throw new BusinessRuleException("asset_verification.line", "A line is not on this verification.");
            switch (r.Result)
            {
                case AssetVerificationResult.Found:
                    line.Condition = r.Condition ?? throw new BusinessRuleException("asset_verification.condition", $"Line {line.LineNo}: choose the asset's condition.");
                    line.FoundLocation = PurchasingSupport.Clean(r.FoundLocation, 200) ?? line.ExpectedLocation;
                    break;
                case AssetVerificationResult.NotFound:
                    line.Condition = null; line.FoundLocation = null;
                    break;
                default:
                    line.Condition = null; line.FoundLocation = null;
                    break;
            }
            line.Result = r.Result;
            line.Remarks = PurchasingSupport.Clean(r.Remarks, 500);
            line.CheckedBy = r.Result == AssetVerificationResult.Pending ? null : actor.UserId;
            line.CheckedAt = r.Result == AssetVerificationResult.Pending ? null : now;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<AssetVerificationView> CompleteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status == AssetVerificationStatus.Completed) return await GetAsync(actor, id, ct);
        if (v.Status != AssetVerificationStatus.Open)
            throw new BusinessRuleException("asset_verification.state", $"This verification is {v.Status}.");
        var pending = v.Lines.Count(l => l.Result == AssetVerificationResult.Pending);
        if (pending > 0) throw new BusinessRuleException("asset_verification.pending", $"{pending} asset(s) are not yet checked.");
        v.Status = AssetVerificationStatus.Completed; v.CompletedAt = DateTimeOffset.UtcNow; v.CompletedBy = actor.UserId;
        audit.Add(actor.CompanyId, "asset_verification.completed", nameof(AssetVerification), v.Id, new
        {
            v.Number, notFound = v.Lines.Count(l => l.Result == AssetVerificationResult.NotFound),
            notGood = v.Lines.Count(l => l.Condition is { } c && c != AssetCondition.Good),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<AssetVerificationView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        var why = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("asset_verification.reason", "A reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status == AssetVerificationStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (v.Status != AssetVerificationStatus.Open) throw new BusinessRuleException("asset_verification.state", $"This verification is {v.Status}.");
        v.Status = AssetVerificationStatus.Cancelled; v.CancelledAt = DateTimeOffset.UtcNow; v.CancelledBy = actor.UserId; v.CancelReason = why;
        audit.Add(actor.CompanyId, "asset_verification.cancelled", nameof(AssetVerification), v.Id, new { v.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private async Task<AssetVerification> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM asset_verifications WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var v = await db.AssetVerifications.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (v is null || !actor.CanAccessBranch(v.BranchId)) throw new NotFoundException("Asset verification not found.");
        return v;
    }

    private static bool Mismatch(AssetVerificationLine l) => l.Result == AssetVerificationResult.Found
        && !string.Equals((l.FoundLocation ?? "").Trim(), (l.ExpectedLocation ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    private async Task<AssetVerificationView> ViewAsync(AssetVerification v, CancellationToken ct)
    {
        var ids = v.Lines.Select(l => l.AssetId).ToList();
        var assets = await db.FixedAssets.AsNoTracking().Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.Code, a.Name, a.SerialNumber })
            .ToDictionaryAsync(a => a.Id, ct);
        var custIds = v.Lines.Where(l => l.ExpectedCustodianId != null).Select(l => l.ExpectedCustodianId!.Value).Distinct().ToList();
        var custodians = await db.Employees.AsNoTracking().Where(e => custIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var branch = await db.Branches.AsNoTracking().Where(b => b.Id == v.BranchId).Select(b => b.Name).FirstAsync(ct);
        var lines = v.Lines.OrderBy(l => l.LineNo).Select(l =>
        {
            var a = assets[l.AssetId];
            return new AssetVerificationLineView(l.Id, l.LineNo, l.AssetId, a.Code, a.Name, a.SerialNumber, l.ExpectedLocation,
                l.ExpectedCustodianId is { } c && custodians.TryGetValue(c, out var nm) ? nm : null, l.NetBookValue, l.Result, l.Condition, l.FoundLocation,
                l.Remarks, l.CheckedAt, Mismatch(l));
        }).ToList();
        var summary = new AssetVerificationSummary(lines.Count, lines.Count(l => l.Result == AssetVerificationResult.Pending),
            lines.Count(l => l.Result == AssetVerificationResult.Found), lines.Count(l => l.Result == AssetVerificationResult.NotFound),
            lines.Count(l => l.Condition is { } c && c != AssetCondition.Good), lines.Count(l => l.LocationMismatch),
            lines.Where(l => l.Result == AssetVerificationResult.NotFound).Sum(l => l.NetBookValue));
        return new AssetVerificationView(v.Id, v.Number, v.BranchId, branch, v.VerificationDate, v.Location, v.Notes, v.Status, v.CreatedAt, v.CreatedBy,
            v.CompletedAt, v.CompletedBy, v.CancelledAt, v.CancelReason, summary, lines);
    }
}
