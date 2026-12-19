using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Inventory;

public record CycleCountPlanInput([Range(1, 3650)] int DaysA, [Range(1, 3650)] int DaysB, [Range(1, 3650)] int DaysC, bool IsActive = true);
public record CycleCountPlanView(Guid? Id, Guid WarehouseId, string WarehouseCode, string WarehouseName, int DaysA, int DaysB, int DaysC, bool IsActive, bool IsDefault);

public record CycleCountDueItem(Guid ItemId, string ItemCode, string ItemName, string Unit, AbcClass AbcClass, decimal IssueValue12M, decimal OnHand,
    DateOnly? LastCounted, DateOnly NextDue, bool IsDue, bool OnOpenSheet);
public record CycleCountDueList(Guid WarehouseId, string WarehouseCode, DateOnly AsOf, CycleCountPlanView Plan, IReadOnlyList<CycleCountDueItem> Items,
    int SkippedTrackedItems, string Method);

public record CycleCountCreateInput(Guid WarehouseId, DateOnly CountDate, [MaxLength(500)] List<Guid>? ItemIds, bool Blind, [MaxLength(1000)] string? Notes);
public record CycleCountEntry(Guid LineId, decimal? CountedQuantity, decimal? UnitCost, [MaxLength(200)] string? Note);
public record CycleCountEntriesInput([Required, MaxLength(500)] List<CycleCountEntry> Lines);

public record CycleCountLineView(Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit, AbcClass AbcClass,
    decimal? BookQuantity, decimal? CountedQuantity, decimal? Difference, decimal? UnitCost, string? Note);
public record CycleCountView(Guid Id, string? Number, Guid BranchId, Guid WarehouseId, string WarehouseCode, DateOnly CountDate, CycleCountStatus Status,
    bool Blind, string? Notes, int LineCount, int CountedLines, int VarianceLines, Guid? AdjustmentId, string? AdjustmentNumber, string? AdjustmentStatus,
    decimal? AdjustmentValue, DateTimeOffset CreatedAt, IReadOnlyList<CycleCountLineView> Lines);

/// <summary>
/// Cycle counting: ranks a warehouse's items A/B/C by what was issued from it in the last 12 months, works out which items are due for
/// counting, produces count sheets with a snapshot of the book quantity, and posts the result as a Count stock adjustment, so the
/// stock and ledger effects follow the normal adjustment rules (including approval when the company requires it).
/// Batch- and serial-tracked items are not counted here: count them with a stock adjustment, which records batches and serials.
/// </summary>
public class CycleCountService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, StockAdjustmentService adjustments, AuditWriter audit)
{
    public const string DocType = "CYCLE_COUNT";
    public const string Prefix = "CC";
    public const string Method =
        "Items are ranked by the value issued from this warehouse in the 12 months up to the date shown (sales, production issues, transfers out and the like; reversed issues and stock adjustments are left out, so count corrections do not move an item up the ranking). " +
        "Class A is the first 80% of that value, class B the next 15%, class C the rest (including items with no issues). " +
        "An item is due when its last posted count in this warehouse is older than the plan's interval for its class, or it has never been counted.";
    private static readonly CycleCountPlanInput Default = new(30, 90, 180);

    // ---------------------------------------------------------------- plans

    public async Task<List<CycleCountPlanView>> PlansAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var warehouses = await db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId && w.IsActive).OrderBy(w => w.Code).ToListAsync(ct);
        warehouses = warehouses.Where(w => actor.CanAccessBranch(w.BranchId)).ToList();
        var plans = await db.CycleCountPlans.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId).ToDictionaryAsync(p => p.WarehouseId, ct);
        return warehouses.Select(w => PlanView(plans.GetValueOrDefault(w.Id), w)).ToList();
    }

    public async Task<CycleCountPlanView> SavePlanAsync(Actor actor, Guid warehouseId, CycleCountPlanInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        var w = await inventory.WarehouseAsync(actor, warehouseId, null, ct);
        if (input.DaysA is < 1 or > 3650 || input.DaysB is < 1 or > 3650 || input.DaysC is < 1 or > 3650)
            throw new BusinessRuleException("cycle_count.plan_days", "Intervals must be between 1 and 3650 days.");
        if (input.DaysA > input.DaysB || input.DaysB > input.DaysC)
            throw new BusinessRuleException("cycle_count.plan_order", "Class A items are counted at least as often as class B, and B at least as often as C.");
        var p = await db.CycleCountPlans.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.WarehouseId == w.Id, ct);
        if (p is null) { p = new CycleCountPlan { CompanyId = actor.CompanyId, WarehouseId = w.Id }; db.CycleCountPlans.Add(p); }
        p.DaysA = input.DaysA; p.DaysB = input.DaysB; p.DaysC = input.DaysC; p.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, "cycle_count.plan_saved", nameof(CycleCountPlan), p.Id, new { w.Code, input.DaysA, input.DaysB, input.DaysC, input.IsActive });
        await db.SaveChangesAsync(ct);
        return PlanView(p, w);
    }

    private static CycleCountPlanView PlanView(CycleCountPlan? p, Warehouse w) => p is null
        ? new CycleCountPlanView(null, w.Id, w.Code, w.Name, Default.DaysA, Default.DaysB, Default.DaysC, true, true)
        : new CycleCountPlanView(p.Id, w.Id, w.Code, w.Name, p.DaysA, p.DaysB, p.DaysC, p.IsActive, false);

    // ---------------------------------------------------------------- due list

    public async Task<CycleCountDueList> DueAsync(Actor actor, Guid warehouseId, DateOnly? asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var w = await inventory.WarehouseAsync(actor, warehouseId, null, ct);
        var date = asOf ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var plan = PlanView(await db.CycleCountPlans.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == actor.CompanyId && p.WarehouseId == w.Id, ct), w);

        var stocked = await (from b in db.StockBalances.AsNoTracking()
                             join i in db.Items.AsNoTracking() on b.ItemId equals i.Id
                             join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                             where b.CompanyId == actor.CompanyId && b.WarehouseId == w.Id && i.IsActive && i.Type == ItemType.Stock
                             select new { i.Id, i.Code, i.Name, Unit = u.Code, i.TrackBatch, i.TrackSerial, b.Quantity }).ToListAsync(ct);
        var skipped = stocked.Count(s => s.TrackBatch || s.TrackSerial);
        var items = stocked.Where(s => !s.TrackBatch && !s.TrackSerial).ToList();

        var since = date.AddDays(-365);
        var issued = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.WarehouseId == w.Id && m.Quantity < 0 && m.ReversalOfId == null
                        && m.MovementDate > since && m.MovementDate <= date && m.SourceType != StockAdjustmentService.Source
                        && !db.StockMovements.Any(r => r.ReversalOfId == m.Id))
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Value = -g.Sum(m => m.Value) }).ToDictionaryAsync(x => x.Key, x => x.Value, ct);
        var classes = Classify(items.Select(i => (i.Id, issued.GetValueOrDefault(i.Id))).ToList());

        var lastCounted = await LastCountedAsync(actor.CompanyId, w.Id, date, ct);
        var onSheet = (await db.CycleCounts.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.WarehouseId == w.Id && c.Status == CycleCountStatus.Open)
            .SelectMany(c => c.Lines.Select(l => l.ItemId)).ToListAsync(ct)).ToHashSet();

        var rows = items.Select(i =>
        {
            var cls = classes[i.Id];
            var interval = cls switch { AbcClass.A => plan.DaysA, AbcClass.B => plan.DaysB, _ => plan.DaysC };
            var last = lastCounted.TryGetValue(i.Id, out var d) ? d : (DateOnly?)null;
            var next = last?.AddDays(interval) ?? date;
            return new CycleCountDueItem(i.Id, i.Code, i.Name, i.Unit, cls, issued.GetValueOrDefault(i.Id), i.Quantity, last, next, next <= date, onSheet.Contains(i.Id));
        }).OrderBy(r => r.IsDue ? 0 : 1).ThenBy(r => r.AbcClass).ThenBy(r => r.NextDue).ThenBy(r => r.ItemCode).ToList();
        return new CycleCountDueList(w.Id, w.Code, date, plan, rows, skipped, Method);
    }

    /// <summary>Pareto ranking by issue value: A up to 80% of cumulative value, B up to 95%, then C. Items with no issues are C.</summary>
    public static Dictionary<Guid, AbcClass> Classify(IReadOnlyList<(Guid Item, decimal Value)> values)
    {
        var total = values.Where(v => v.Value > 0).Sum(v => v.Value);
        var result = new Dictionary<Guid, AbcClass>();
        decimal running = 0;
        foreach (var (item, value) in values.OrderByDescending(v => v.Value).ThenBy(v => v.Item))
        {
            if (value <= 0 || total == 0) { result[item] = AbcClass.C; continue; }
            var before = running / total;
            running += value;
            // the item that crosses a threshold still belongs to the class it started in
            result[item] = before < 0.80m ? AbcClass.A : before < 0.95m ? AbcClass.B : AbcClass.C;
        }
        return result;
    }

    private async Task<Dictionary<Guid, DateOnly>> LastCountedAsync(Guid companyId, Guid warehouseId, DateOnly upTo, CancellationToken ct) =>
        await (from a in db.StockAdjustments.AsNoTracking()
               from l in a.Lines
               where a.CompanyId == companyId && a.WarehouseId == warehouseId && a.Kind == StockAdjustmentKind.Count
                     && a.Status == StockAdjustmentStatus.Posted && a.AdjustmentDate <= upTo
               group a.AdjustmentDate by l.ItemId into g
               select new { g.Key, Last = g.Max() }).ToDictionaryAsync(x => x.Key, x => x.Last, ct);

    // ---------------------------------------------------------------- count sheets

    public async Task<Paged<CycleCountView>> ListAsync(Actor actor, CycleCountStatus? status, Guid? warehouseId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.CycleCounts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (warehouseId is { } w) q = q.Where(c => c.WarehouseId == w);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(c => c.CountDate).ThenByDescending(c => c.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<CycleCountView>(await ViewsAsync(items, withLines: false, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<CycleCountView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var c = await db.CycleCounts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Cycle count not found.");
        return (await ViewsAsync([c], withLines: true, ct))[0];
    }

    /// <summary>Creates a count sheet for the given items, or for every item due on the count date when none are given.</summary>
    public async Task<(CycleCountView View, bool Replayed)> CreateAsync(Actor actor, CycleCountCreateInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        if (key is not null && await db.CycleCounts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], true, ct))[0], true);
        var due = await DueAsync(actor, input.WarehouseId, input.CountDate, ct);
        var byItem = due.Items.ToDictionary(i => i.ItemId);
        List<CycleCountDueItem> pick;
        if (input.ItemIds is { Count: > 0 } ids)
        {
            if (ids.Distinct().Count() != ids.Count) throw new BusinessRuleException("cycle_count.duplicate", "An item appears twice.");
            pick = ids.Select(id => byItem.TryGetValue(id, out var r) ? r : throw new BusinessRuleException("cycle_count.item",
                "Only active, stocked items held in this warehouse without batch or serial tracking can be cycle counted.")).ToList();
        }
        else pick = due.Items.Where(i => i.IsDue && !i.OnOpenSheet).ToList();
        if (pick.Count == 0) throw new BusinessRuleException("cycle_count.nothing_due", "No items are due for counting in this warehouse on that date.");
        if (pick.Count > 500) pick = pick.Take(500).ToList();
        if (pick.FirstOrDefault(p => p.OnOpenSheet) is { } busy)
            throw new BusinessRuleException("cycle_count.open_sheet", $"{busy.ItemCode} is already on an open count sheet for this warehouse.");
        if (!await db.AccountingPeriods.AnyAsync(p => p.CompanyId == actor.CompanyId && p.StartDate <= input.CountDate && p.EndDate >= input.CountDate, ct))
            throw new BusinessRuleException("period.missing", $"No accounting period exists for {input.CountDate:yyyy-MM-dd}.");

        var w = await db.Warehouses.AsNoTracking().FirstAsync(x => x.Id == input.WarehouseId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = new CycleCount
        {
            CompanyId = actor.CompanyId, BranchId = w.BranchId, WarehouseId = w.Id, CountDate = input.CountDate, Status = CycleCountStatus.Open,
            Blind = input.Blind, Notes = PurchasingSupport.Clean(input.Notes, 1000), IdempotencyKey = key,
        };
        var n = 0;
        foreach (var p in pick.OrderBy(p => p.AbcClass).ThenBy(p => p.ItemCode))
            c.Lines.Add(new CycleCountLine { CountId = c.Id, LineNo = ++n, ItemId = p.ItemId, AbcClass = p.AbcClass, BookQuantity = p.OnHand });
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, c.CountDate, DocType, Prefix, ct);
        db.CycleCounts.Add(c);
        audit.Add(actor.CompanyId, "cycle_count.created", nameof(CycleCount), c.Id, new { c.Number, w.Code, Lines = n });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.CycleCounts.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], true, ct))[0], true);
        }
        return ((await ViewsAsync([c], true, ct))[0], false);
    }

    public async Task<CycleCountView> RecordAsync(Actor actor, Guid id, CycleCountEntriesInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != CycleCountStatus.Open) throw new BusinessRuleException("cycle_count.state", $"A {c.Status} count cannot be changed.");
        var items = await inventory.ItemsAsync(actor.CompanyId, c.Lines.Select(l => (Guid?)l.ItemId), requireActive: false, ct);
        foreach (var e in input.Lines ?? [])
        {
            var l = c.Lines.FirstOrDefault(x => x.Id == e.LineId) ?? throw new BusinessRuleException("cycle_count.line", "A line does not belong to this count.");
            var r = items[l.ItemId];
            if (e.CountedQuantity is { } q && (q < 0 || decimal.Round(q, 3) != q || (!r.AllowsFraction && decimal.Truncate(q) != q)))
                throw new BusinessRuleException("stock.quantity", $"Line {l.LineNo}: enter the counted quantity (zero or more{(r.AllowsFraction ? "" : ", whole numbers")}).");
            if (e.UnitCost is { } uc && (uc < 0 || decimal.Round(uc, 4) != uc))
                throw new BusinessRuleException("stock_adjustment.unit_cost", $"Line {l.LineNo}: unit cost must be zero or more with at most 4 decimals.");
            l.CountedQuantity = e.CountedQuantity; l.UnitCost = e.UnitCost; l.Note = PurchasingSupport.Clean(e.Note, 200);
        }
        c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "cycle_count.recorded", nameof(CycleCount), c.Id, new { Counted = c.Lines.Count(l => l.CountedQuantity != null) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    /// <summary>
    /// Turns the counted sheet into a Count stock adjustment and submits it (it posts, or waits for approval). Safe to retry: the
    /// adjustment is keyed to the sheet, so a repeated request finds the same adjustment instead of making another.
    /// </summary>
    public async Task<CycleCountView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        var c = await db.CycleCounts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Cycle count not found.");
        if (c.Status == CycleCountStatus.Submitted) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != CycleCountStatus.Open) throw new BusinessRuleException("cycle_count.state", $"A {c.Status} count cannot be submitted.");
        if (c.Lines.FirstOrDefault(l => l.CountedQuantity is null) is { } missing)
            throw new BusinessRuleException("cycle_count.uncounted", $"Line {missing.LineNo} has not been counted. Enter zero for items that were not found.");

        var input = new StockAdjustmentInput(c.WarehouseId, StockAdjustmentKind.Count, c.CountDate, null, $"Cycle count {c.Number}", c.Notes,
            c.Lines.OrderBy(l => l.LineNo).Select(l => new StockAdjustmentLineInput(l.ItemId, l.CountedQuantity!.Value, l.UnitCost, null, null)).ToList());
        var key = $"cycle-count:{c.Id}";
        var (adj, replayed) = await adjustments.CreateAsync(actor, input, key, ct);
        if (replayed && adj.Status == StockAdjustmentStatus.Draft) adj = await adjustments.UpdateAsync(actor, adj.Id, input, ct);
        if (adj.Status == StockAdjustmentStatus.Draft) adj = await adjustments.SubmitAsync(actor, adj.Id, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(actor, id, ct);
        if (locked.Status == CycleCountStatus.Open)
        {
            locked.Status = CycleCountStatus.Submitted; locked.AdjustmentId = adj.Id;
            locked.UpdatedAt = DateTimeOffset.UtcNow; locked.UpdatedBy = actor.UserId;
            audit.Add(actor.CompanyId, "cycle_count.submitted", nameof(CycleCount), locked.Id, new { locked.Number, Adjustment = adj.Number, adj.Status });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await ViewsAsync([locked], true, ct))[0];
    }

    public async Task<CycleCountView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == CycleCountStatus.Cancelled) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != CycleCountStatus.Open) throw new BusinessRuleException("cycle_count.state", "A submitted count cannot be cancelled; cancel its stock adjustment instead.");
        var key = $"cycle-count:{c.Id}";
        if (await db.StockAdjustments.AnyAsync(a => a.CompanyId == actor.CompanyId && a.IdempotencyKey == key && a.Status != StockAdjustmentStatus.Cancelled, ct))
            throw new BusinessRuleException("cycle_count.in_progress", "This count is being submitted; try submitting it again or cancel its stock adjustment.");
        c.Status = CycleCountStatus.Cancelled;
        c.UpdatedAt = DateTimeOffset.UtcNow; c.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "cycle_count.cancelled", nameof(CycleCount), c.Id, new { c.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    private async Task<CycleCount> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM cycle_counts WHERE id = {id} FOR UPDATE", ct);
        var c = await db.CycleCounts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Cycle count not found.");
        return c;
    }

    private async Task<List<CycleCountView>> ViewsAsync(IReadOnlyList<CycleCount> list, bool withLines, CancellationToken ct)
    {
        var whIds = list.Select(c => c.WarehouseId).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var adjIds = list.Where(c => c.AdjustmentId != null).Select(c => c.AdjustmentId!.Value).ToList();
        var adjs = await db.StockAdjustments.AsNoTracking().Where(a => adjIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Number, a.Status, a.TotalValue }).ToDictionaryAsync(a => a.Id, ct);
        var itemIds = withLines ? list.SelectMany(c => c.Lines.Select(l => l.ItemId)).Distinct().ToList() : [];
        var items = await (from i in db.Items.AsNoTracking()
                           join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                           where itemIds.Contains(i.Id)
                           select new { i.Id, i.Code, i.Name, Unit = u.Code }).ToDictionaryAsync(i => i.Id, ct);
        return list.Select(c =>
        {
            var hideBook = c.Blind && c.Status == CycleCountStatus.Open;
            var adj = c.AdjustmentId is { } a && adjs.TryGetValue(a, out var x) ? x : null;
            var lines = withLines
                ? c.Lines.OrderBy(l => l.LineNo).Select(l =>
                {
                    var it = items[l.ItemId];
                    return new CycleCountLineView(l.Id, l.LineNo, l.ItemId, it.Code, it.Name, it.Unit, l.AbcClass, hideBook ? null : l.BookQuantity,
                        l.CountedQuantity, hideBook || l.CountedQuantity is null ? null : l.CountedQuantity - l.BookQuantity, l.UnitCost, l.Note);
                }).ToList()
                : [];
            return new CycleCountView(c.Id, c.Number, c.BranchId, c.WarehouseId, whs.GetValueOrDefault(c.WarehouseId, ""), c.CountDate, c.Status, c.Blind, c.Notes,
                c.Lines.Count, c.Lines.Count(l => l.CountedQuantity != null),
                hideBook ? 0 : c.Lines.Count(l => l.CountedQuantity is { } q && q != l.BookQuantity),
                c.AdjustmentId, adj?.Number, adj?.Status.ToString(), adj?.TotalValue, c.CreatedAt, lines);
        }).ToList();
    }
}
