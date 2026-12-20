using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record EcoLineInput(Guid ComponentItemId, decimal Quantity, decimal ScrapPercent, [MaxLength(300)] string? Notes);
public record EcoInput(Guid BranchId, Guid BomId, [Required, MaxLength(200)] string Title, [Required, MaxLength(2000)] string Reason, EngineeringChangePriority Priority,
    DateOnly EffectiveDate, decimal ProposedOutputQuantity, [Required] IReadOnlyList<EcoLineInput> Lines);
public record EcoLineView(Guid Id, int LineNo, Guid ComponentItemId, string ComponentCode, string ComponentName, decimal Quantity, decimal ScrapPercent, string? Notes);
/// <summary>Change of one component between the BOM's current version and the proposal: Added, Removed, Changed or Same.</summary>
public record EcoDiffRow(Guid ComponentItemId, string ComponentCode, string ComponentName, string Change, decimal? CurrentQuantity, decimal? ProposedQuantity,
    decimal? CurrentScrap, decimal? ProposedScrap);
public record EcoView(Guid Id, string? Number, Guid BranchId, Guid BomId, string BomCode, string FinishedCode, int BaseRevision, int CurrentBomRevision, bool Stale,
    string Title, string Reason, EngineeringChangePriority Priority, DateOnly EffectiveDate, decimal CurrentOutputQuantity, decimal ProposedOutputQuantity,
    EngineeringChangeStatus Status, Guid? SubmittedBy, DateTimeOffset? SubmittedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote,
    DateTimeOffset? ImplementedAt, int? ResultingRevision, DateTimeOffset CreatedAt, IReadOnlyList<EcoLineView> Lines, IReadOnlyList<EcoDiffRow> Diff);
public record BomRevisionView(int Revision, bool Current, decimal OutputQuantity, string? SupersededBy, Guid? EngineeringChangeId, DateTimeOffset? SupersededAt,
    IReadOnlyList<BomRevisionLineView> Lines);
public record BomRevisionLineView(int LineNo, Guid ComponentItemId, string ComponentCode, string ComponentName, decimal Quantity, decimal ScrapPercent);
public record BomVersionsView(Guid BomId, string BomCode, int Revision, bool ChangeControlled, IReadOnlyList<BomRevisionView> Versions);
public record ChangeControlInput(bool Enabled);

/// <summary>
/// Engineering change control for BOMs (PLM): changes are proposed against a BOM version, approved by someone other than the submitter
/// and implemented as the next BOM version. Every earlier version is kept. Production orders already created keep the components they copied.
/// </summary>
public class EngineeringChangeService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "ENG_CHANGE";

    /// <summary>Saves the BOM's current components as a superseded revision. Call before changing the BOM, inside the same transaction.</summary>
    public static void Snapshot(RajexDbContext db, Bom bom, string supersededBy, Guid? changeId) =>
        db.BomRevisions.Add(new BomRevision
        {
            CompanyId = bom.CompanyId, BomId = bom.Id, Revision = bom.Revision, OutputQuantity = bom.OutputQuantity, SupersededBy = supersededBy, EngineeringChangeId = changeId,
            Lines = bom.Lines.OrderBy(l => l.LineNo).Select(l => new BomRevisionLine { LineNo = l.LineNo, ComponentItemId = l.ComponentItemId, Quantity = l.Quantity, ScrapPercent = l.ScrapPercent }).ToList(),
        });

    public async Task<List<EcoView>> ListAsync(Actor actor, EngineeringChangeStatus? status, Guid? bomId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.EngineeringChanges.AsNoTracking().Include(e => e.Lines).Where(e => e.CompanyId == actor.CompanyId);
        if (status is { } s) q = q.Where(e => e.Status == s);
        if (bomId is { } b) q = q.Where(e => e.BomId == b);
        return await ViewsAsync(await q.OrderByDescending(e => e.CreatedAt).Take(300).ToListAsync(ct), ct);
    }

    public async Task<EcoView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        return (await ViewsAsync([await LoadAsync(actor, id, false, ct)], ct))[0];
    }

    public async Task<EcoView> CreateAsync(Actor actor, EcoInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var bom = await db.Boms.AsNoTracking().FirstOrDefaultAsync(b => b.Id == input.BomId && b.CompanyId == actor.CompanyId, ct) ?? throw new BusinessRuleException("eco.bom", "BOM not found.");
        var e = new EngineeringChange { CompanyId = actor.CompanyId, BranchId = branch.Id, BomId = bom.Id, BaseRevision = bom.Revision, Status = EngineeringChangeStatus.Draft };
        await ApplyAsync(actor, e, bom, input, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        e.Number = await support.NumberAsync(actor.CompanyId, branch.Id, DateOnly.FromDateTime(DateTime.UtcNow), DocType, "ECO", ct);
        db.EngineeringChanges.Add(e);
        audit.Add(actor.CompanyId, "eco.created", nameof(EngineeringChange), e.Id, new { e.Number, bom.Code, e.BaseRevision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    public async Task<EcoView> UpdateAsync(Actor actor, Guid id, EcoInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        var e = await LoadAsync(actor, id, true, ct);
        if (e.Status != EngineeringChangeStatus.Draft) throw new BusinessRuleException("eco.state", $"A {e.Status} change cannot be edited.");
        if (input.BomId != e.BomId) throw new BusinessRuleException("eco.bom", "A change stays with its BOM.");
        var bom = await db.Boms.AsNoTracking().FirstAsync(b => b.Id == e.BomId, ct);
        db.EngineeringChangeLines.RemoveRange(e.Lines);
        e.Lines.Clear();
        e.BaseRevision = bom.Revision;
        await ApplyAsync(actor, e, bom, input, ct);
        audit.Add(actor.CompanyId, "eco.updated", nameof(EngineeringChange), e.Id, new { e.Number });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, EngineeringChange e, Bom bom, EcoInput input, CancellationToken ct)
    {
        var lines = input.Lines ?? [];
        if (lines.Count is 0 or > 200) throw new BusinessRuleException("eco.lines", "Propose 1 to 200 components.");
        if (input.ProposedOutputQuantity <= 0 || decimal.Round(input.ProposedOutputQuantity, 3) != input.ProposedOutputQuantity)
            throw new BusinessRuleException("eco.output_qty", "Output quantity must be positive with at most 3 decimals.");
        if (!Enum.IsDefined(input.Priority)) throw new BusinessRuleException("eco.priority", "Unknown priority.");
        if (lines.Select(l => l.ComponentItemId).Distinct().Count() != lines.Count) throw new BusinessRuleException("eco.duplicate_component", "Each component once.");
        var ids = lines.Select(l => l.ComponentItemId).ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id) && i.CompanyId == actor.CompanyId).ToDictionaryAsync(i => i.Id, ct);
        foreach (var l in lines)
        {
            if (l.ComponentItemId == bom.FinishedItemId) throw new BusinessRuleException("eco.circular", "An item cannot be a component of its own BOM.");
            if (!items.TryGetValue(l.ComponentItemId, out var it) || it.Type != ItemType.Stock) throw new BusinessRuleException("eco.component", "Every component must be a stock item.");
            if (l.Quantity <= 0 || decimal.Round(l.Quantity, 3) != l.Quantity) throw new BusinessRuleException("eco.qty", "Quantities are positive with at most 3 decimals.");
            if (l.ScrapPercent is < 0 or >= 100 || decimal.Round(l.ScrapPercent, 2) != l.ScrapPercent) throw new BusinessRuleException("eco.scrap", "Scrap % is 0 to 99.99.");
        }
        e.Title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("eco.title", "Title is required.");
        e.Reason = PurchasingSupport.Clean(input.Reason, 2000) ?? throw new BusinessRuleException("eco.reason", "Say why the change is needed.");
        e.Priority = input.Priority; e.EffectiveDate = input.EffectiveDate; e.ProposedOutputQuantity = input.ProposedOutputQuantity;
        var n = 0;
        foreach (var l in lines)
        {
            var line = new EngineeringChangeLine { EngineeringChangeId = e.Id, LineNo = ++n, ComponentItemId = l.ComponentItemId, Quantity = l.Quantity, ScrapPercent = l.ScrapPercent,
                Notes = PurchasingSupport.Clean(l.Notes, 300) };
            if (db.Entry(e).State != EntityState.Detached) db.EngineeringChangeLines.Add(line);
            if (!e.Lines.Contains(line)) e.Lines.Add(line);
        }
    }

    public async Task<EcoView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        var e = await LoadAsync(actor, id, true, ct);
        if (e.Status == EngineeringChangeStatus.Submitted) return (await ViewsAsync([e], ct))[0];
        if (e.Status != EngineeringChangeStatus.Draft) throw new BusinessRuleException("eco.state", $"A {e.Status} change cannot be submitted.");
        e.Status = EngineeringChangeStatus.Submitted; e.SubmittedBy = actor.UserId; e.SubmittedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "eco.submitted", nameof(EngineeringChange), e.Id, new { e.Number });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    public async Task<EcoView> DecideAsync(Actor actor, Guid id, bool approve, string? note, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmApprove);
        var e = await LoadAsync(actor, id, true, ct);
        if (e.Status != EngineeringChangeStatus.Submitted)
        {
            if ((approve && e.Status == EngineeringChangeStatus.Approved) || (!approve && e.Status == EngineeringChangeStatus.Rejected)) return (await ViewsAsync([e], ct))[0];
            throw new BusinessRuleException("eco.state", $"Only a submitted change can be decided; this one is {e.Status}.");
        }
        if (e.SubmittedBy == actor.UserId) throw new BusinessRuleException("eco.self_approval", "Someone other than the person who submitted it must decide.");
        var cleaned = PurchasingSupport.Clean(note, 500);
        if (!approve && cleaned is null) throw new BusinessRuleException("eco.reason_required", "Give a reason for rejecting.");
        e.Status = approve ? EngineeringChangeStatus.Approved : EngineeringChangeStatus.Rejected;
        e.DecidedBy = actor.UserId; e.DecidedAt = DateTimeOffset.UtcNow; e.DecisionNote = cleaned;
        audit.Add(actor.CompanyId, approve ? "eco.approved" : "eco.rejected", nameof(EngineeringChange), e.Id, new { e.Number, e.DecisionNote });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("eco.concurrent", "The change was updated meanwhile; reload it."); }
        return (await ViewsAsync([e], ct))[0];
    }

    /// <summary>Makes an approved proposal the BOM's next version. Refused if the BOM changed since the proposal was made.</summary>
    public async Task<EcoView> ImplementAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LoadAsync(actor, id, true, ct);
        if (e.Status == EngineeringChangeStatus.Implemented) return (await ViewsAsync([e], ct))[0];
        if (e.Status != EngineeringChangeStatus.Approved) throw new BusinessRuleException("eco.state", $"Only an approved change can be implemented; this one is {e.Status}.");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM boms WHERE id = {e.BomId} FOR UPDATE", ct);
        var bom = await db.Boms.Include(b => b.Lines).FirstAsync(b => b.Id == e.BomId, ct);
        if (bom.Revision != e.BaseRevision)
            throw new BusinessRuleException("eco.stale", $"The BOM is at revision {bom.Revision}, but this change was made against revision {e.BaseRevision}. Raise a new change.");
        // Checked when implemented, against the BOMs as they are now: no multi-level loop back to the finished item.
        var graph = (await db.Boms.AsNoTracking().Where(b => b.CompanyId == bom.CompanyId && b.IsActive && b.Id != bom.Id)
                .SelectMany(b => b.Lines.Select(l => new { b.FinishedItemId, l.ComponentItemId })).ToListAsync(ct))
            .GroupBy(x => x.FinishedItemId).ToDictionary(g => g.Key, g => g.Select(x => x.ComponentItemId).ToHashSet());
        if (bom.IsActive && ManufacturingService.LeadsTo(graph, e.Lines.Select(l => l.ComponentItemId), bom.FinishedItemId) is not null)
            throw new BusinessRuleException("eco.circular", "This change would make the finished item a component of itself through another BOM.");
        Snapshot(db, bom, e.Number ?? "Engineering change", e.Id);
        db.BomLines.RemoveRange(bom.Lines);
        await db.SaveChangesAsync(ct);
        bom.Lines.Clear();
        foreach (var l in e.Lines.OrderBy(l => l.LineNo))
        {
            var line = new BomLine { BomId = bom.Id, LineNo = l.LineNo, ComponentItemId = l.ComponentItemId, Quantity = l.Quantity, ScrapPercent = l.ScrapPercent, Notes = l.Notes };
            db.BomLines.Add(line);
        }
        bom.OutputQuantity = e.ProposedOutputQuantity;
        bom.Revision += 1;
        e.Status = EngineeringChangeStatus.Implemented; e.ImplementedBy = actor.UserId; e.ImplementedAt = DateTimeOffset.UtcNow; e.ResultingRevision = bom.Revision;
        audit.Add(actor.CompanyId, "eco.implemented", nameof(EngineeringChange), e.Id, new { e.Number, bom.Code, from = e.BaseRevision, to = bom.Revision });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    public async Task<EcoView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        var e = await LoadAsync(actor, id, true, ct);
        if (e.Status == EngineeringChangeStatus.Cancelled) return (await ViewsAsync([e], ct))[0];
        if (e.Status is EngineeringChangeStatus.Implemented or EngineeringChangeStatus.Rejected) throw new BusinessRuleException("eco.state", $"A {e.Status} change cannot be cancelled.");
        e.Status = EngineeringChangeStatus.Cancelled; e.DecisionNote = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("eco.reason_required", "Give a reason.");
        audit.Add(actor.CompanyId, "eco.cancelled", nameof(EngineeringChange), e.Id, new { e.Number, e.DecisionNote });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([e], ct))[0];
    }

    // ---------------------------------------------------------------- BOM versions

    public async Task<BomVersionsView> VersionsAsync(Actor actor, Guid bomId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var bom = await db.Boms.AsNoTracking().Include(b => b.Lines).FirstOrDefaultAsync(b => b.Id == bomId && b.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("BOM not found.");
        var revs = await db.BomRevisions.AsNoTracking().Include(r => r.Lines).Where(r => r.BomId == bomId).OrderByDescending(r => r.Revision).ToListAsync(ct);
        var ids = bom.Lines.Select(l => l.ComponentItemId).Concat(revs.SelectMany(r => r.Lines).Select(l => l.ComponentItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        var current = new BomRevisionView(bom.Revision, true, bom.OutputQuantity, null, null, null,
            bom.Lines.OrderBy(l => l.LineNo).Select(l => new BomRevisionLineView(l.LineNo, l.ComponentItemId, items[l.ComponentItemId].Code, items[l.ComponentItemId].Name, l.Quantity, l.ScrapPercent)).ToList());
        return new BomVersionsView(bom.Id, bom.Code, bom.Revision, bom.ChangeControlled, new[] { current }.Concat(revs.Select(r => new BomRevisionView(r.Revision, false, r.OutputQuantity,
            r.SupersededBy, r.EngineeringChangeId, r.CreatedAt,
            r.Lines.OrderBy(l => l.LineNo).Select(l => new BomRevisionLineView(l.LineNo, l.ComponentItemId, items[l.ComponentItemId].Code, items[l.ComponentItemId].Name, l.Quantity, l.ScrapPercent)).ToList()))).ToList());
    }

    public async Task<BomVersionsView> SetChangeControlAsync(Actor actor, Guid bomId, bool enabled, CancellationToken ct = default)
    {
        actor.Require(Permissions.PlmManage);
        var bom = await db.Boms.FirstOrDefaultAsync(b => b.Id == bomId && b.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("BOM not found.");
        if (!enabled) actor.Require(Permissions.PlmApprove);
        if (bom.ChangeControlled != enabled)
        {
            bom.ChangeControlled = enabled;
            audit.Add(actor.CompanyId, enabled ? "bom.change_control_on" : "bom.change_control_off", nameof(Bom), bom.Id, new { bom.Code });
            await db.SaveChangesAsync(ct);
        }
        return await VersionsAsync(actor, bomId, ct);
    }

    private async Task<EngineeringChange> LoadAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        var q = db.EngineeringChanges.Include(e => e.Lines).Where(e => e.Id == id && e.CompanyId == actor.CompanyId);
        return await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Engineering change not found.");
    }

    private async Task<List<EcoView>> ViewsAsync(IReadOnlyList<EngineeringChange> list, CancellationToken ct)
    {
        var bomIds = list.Select(e => e.BomId).Distinct().ToList();
        var boms = await db.Boms.AsNoTracking().Include(b => b.Lines).Where(b => bomIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var ids = list.SelectMany(e => e.Lines.Select(l => l.ComponentItemId)).Concat(boms.Values.SelectMany(b => b.Lines.Select(l => l.ComponentItemId)))
            .Concat(boms.Values.Select(b => b.FinishedItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        return list.Select(e =>
        {
            var bom = boms[e.BomId];
            var proposed = e.Lines.ToDictionary(l => l.ComponentItemId);
            var current = bom.Lines.ToDictionary(l => l.ComponentItemId);
            var diff = current.Keys.Union(proposed.Keys).Select(k =>
            {
                current.TryGetValue(k, out var c); proposed.TryGetValue(k, out var p);
                var change = c is null ? "Added" : p is null ? "Removed" : c.Quantity != p.Quantity || c.ScrapPercent != p.ScrapPercent ? "Changed" : "Same";
                return new EcoDiffRow(k, items[k].Code, items[k].Name, change, c?.Quantity, p?.Quantity, c?.ScrapPercent, p?.ScrapPercent);
            }).OrderBy(r => r.Change == "Same").ThenBy(r => r.ComponentCode).ToList();
            var active = e.Status is EngineeringChangeStatus.Draft or EngineeringChangeStatus.Submitted or EngineeringChangeStatus.Approved;
            return new EcoView(e.Id, e.Number, e.BranchId, e.BomId, bom.Code, items[bom.FinishedItemId].Code, e.BaseRevision, bom.Revision, active && bom.Revision != e.BaseRevision,
                e.Title, e.Reason, e.Priority, e.EffectiveDate, bom.OutputQuantity, e.ProposedOutputQuantity, e.Status, e.SubmittedBy, e.SubmittedAt, e.DecidedBy, e.DecidedAt,
                e.DecisionNote, e.ImplementedAt, e.ResultingRevision, e.CreatedAt,
                e.Lines.OrderBy(l => l.LineNo).Select(l => new EcoLineView(l.Id, l.LineNo, l.ComponentItemId, items[l.ComponentItemId].Code, items[l.ComponentItemId].Name, l.Quantity, l.ScrapPercent, l.Notes)).ToList(),
                diff);
        }).ToList();
    }
}
