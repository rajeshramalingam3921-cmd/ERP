using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record PickConfirmLine(Guid LineId, decimal PickedQuantity, Guid? BinId = null);
public record PickConfirmBody([Required, MinLength(1), MaxLength(200)] List<PickConfirmLine> Lines);
public record PackageLineInput(Guid DeliveryLineId, decimal Quantity);
public record PackageInput([MaxLength(40)] string PackageType, decimal GrossWeightKg, decimal? NetWeightKg, [MaxLength(60)] string? Dimensions,
    [MaxLength(200)] string? Marks, [Required, MinLength(1), MaxLength(200)] List<PackageLineInput> Lines);

public record PickListLineView(Guid Id, int LineNo, Guid DeliveryLineId, Guid ItemId, string ItemCode, string Description, string Uom, Guid? BinId,
    string? BinCode, string? BatchNo, decimal RequiredQuantity, decimal PickedQuantity);
public record PickListView(Guid Id, string Number, Guid DeliveryId, Guid WarehouseId, string WarehouseCode, PickListStatus Status, DateTimeOffset CreatedAt,
    Guid? CreatedBy, DateTimeOffset? PickedAt, Guid? PickedBy, DateTimeOffset? CancelledAt, string? CancelReason, IReadOnlyList<PickListLineView> Lines);
public record PackageLineView(Guid DeliveryLineId, int LineNo, string Description, string Uom, decimal Quantity);
public record PackageView(Guid Id, int PackageNo, string PackageType, decimal GrossWeightKg, decimal? NetWeightKg, string? Dimensions, string? Marks,
    IReadOnlyList<PackageLineView> Lines);
public record PackingLineView(Guid DeliveryLineId, int LineNo, string Description, string Uom, decimal Quantity, bool IsStock, decimal? PickedQuantity,
    decimal PackedQuantity);
public record PackingView(Guid DeliveryId, string? DeliveryNumber, DeliveryStatus DeliveryStatus, string CustomerName, PickListView? PickList,
    IReadOnlyList<PickListView> CancelledPickLists, IReadOnlyList<PackageView> Packages, IReadOnlyList<PackingLineView> Lines, decimal TotalGrossWeightKg,
    bool ReadyToDispatch, [property: ServerText] string? Blocker);

/// <summary>
/// Picking and packing for draft delivery challans. A pick list tells the store what to take from which bin; once one is live the challan is
/// frozen and cannot be dispatched until every line is picked in full. Packages record cartons and their contents; once any package exists the
/// whole challan must be packed before dispatch. Every step runs under a lock on the delivery row, so a dispatch cannot race a pick or a pack.
/// </summary>
public class PickingService(RajexDbContext db, SalesSupport support, AuditWriter audit)
{
    public const string DocType = "PICK_LIST";
    public const string Prefix = "PK";

    public async Task<PackingView> GetAsync(Actor actor, Guid deliveryId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var d = await db.Deliveries.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == deliveryId && x.CompanyId == actor.CompanyId, ct);
        if (d is null || !actor.CanAccessBranch(d.BranchId)) throw new NotFoundException("Delivery not found.");
        return await ViewAsync(d, ct);
    }

    public async Task<PickListView> GetPickListAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var p = await db.PickLists.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (p is null || !actor.CanAccessBranch(p.BranchId)) throw new NotFoundException("Pick list not found.");
        return (await PickViewsAsync([p], ct))[0];
    }

    /// <summary>Lists live pick lists waiting to be picked (or every status when asked), oldest first: the store's work queue.</summary>
    public async Task<List<PickListView>> ListAsync(Actor actor, PickListStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.PickLists.AsNoTracking().Include(x => x.Lines).Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        q = status is { } s ? q.Where(x => x.Status == s) : q.Where(x => x.Status == PickListStatus.Open);
        return await PickViewsAsync(await q.OrderBy(x => x.CreatedAt).Take(500).ToListAsync(ct), ct);
    }

    public async Task<(PickListView View, bool Replayed)> CreatePickListAsync(Actor actor, Guid deliveryId, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        if (key is not null && await db.PickLists.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return ((await PickViewsAsync([prior], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, deliveryId, ct);
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("pick.delivery_state", $"Only a draft delivery can be picked (current: {d.Status}).");
        if (await LiveAsync(d.Id, ct) is { } live) throw new BusinessRuleException("pick.exists", $"Pick list {live.Number} is already {live.Status.ToString().ToLowerInvariant()} for this delivery.");
        if (await db.DeliveryPackages.AnyAsync(x => x.DeliveryId == d.Id, ct))
            throw new BusinessRuleException("pick.packed", "This delivery already has packages; remove them before making a pick list.");
        var stockLines = await StockLinesAsync(d, ct);
        if (stockLines.Count == 0 || d.WarehouseId is not { } wh) throw new BusinessRuleException("pick.no_stock", "This delivery has no stock items to pick.");
        var bins = await db.WarehouseBins.AsNoTracking().Where(b => b.WarehouseId == wh && b.IsActive).Select(b => b.Id).ToListAsync(ct);
        var p = new PickList
        {
            CompanyId = actor.CompanyId, BranchId = d.BranchId, DeliveryId = d.Id, WarehouseId = wh, Status = PickListStatus.Open, IdempotencyKey = key,
            Number = await support.NumberAsync(actor.CompanyId, d.BranchId, d.DeliveryDate, DocType, Prefix, ct),
        };
        var n = 0;
        foreach (var (line, item) in stockLines)
            p.Lines.Add(new PickListLine
            {
                PickListId = p.Id, DeliveryLineId = line.Id, LineNo = ++n, ItemId = item.Id, BatchNo = line.BatchNo, RequiredQuantity = line.Quantity,
                BinId = item.DefaultBinId is { } b && bins.Contains(b) ? b : null,
            });
        db.PickLists.Add(p);
        audit.Add(actor.CompanyId, "pick_list.created", nameof(PickList), p.Id, new { p.Number, Delivery = d.Number });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.PickLists.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            if (winner is null) throw;
            return ((await PickViewsAsync([winner], ct))[0], true);
        }
        return ((await PickViewsAsync([p], ct))[0], false);
    }

    /// <summary>Records what was picked. Every line must be picked in full: a short pick means the challan quantity is wrong, so the pick list is
    /// cancelled, the challan corrected and a new pick list made. A retry of a confirmed pick list returns it unchanged.</summary>
    public async Task<PickListView> ConfirmPickAsync(Actor actor, Guid id, PickConfirmBody body, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockPickAsync(actor, id, ct);
        if (p.Status == PickListStatus.Picked) return (await PickViewsAsync([p], ct))[0];
        if (p.Status != PickListStatus.Open) throw new BusinessRuleException("pick.state", $"A {p.Status} pick list cannot be confirmed.");
        var d = await db.Deliveries.AsNoTracking().FirstAsync(x => x.Id == p.DeliveryId, ct);
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("pick.delivery_state", $"The delivery is {d.Status}.");
        if (body.Lines is null || body.Lines.Select(l => l.LineId).Distinct().Count() != body.Lines.Count)
            throw new BusinessRuleException("pick.lines", "Each pick list line can appear once.");
        var given = body.Lines.ToDictionary(l => l.LineId);
        var binIds = body.Lines.Where(l => l.BinId is not null).Select(l => l.BinId!.Value).Distinct().ToList();
        var bins = await db.WarehouseBins.AsNoTracking().Where(b => binIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        foreach (var l in p.Lines.OrderBy(x => x.LineNo))
        {
            if (!given.Remove(l.Id, out var g)) throw new BusinessRuleException("pick.lines", $"Line {l.LineNo}: enter the quantity picked.");
            if (g.PickedQuantity != l.RequiredQuantity)
                throw new BusinessRuleException("pick.short",
                    $"Line {l.LineNo}: picked {g.PickedQuantity:0.###} but the challan needs {l.RequiredQuantity:0.###}. Pick the full quantity, or cancel this pick list and correct the challan.");
            if (g.BinId is { } bid)
            {
                if (!bins.TryGetValue(bid, out var bin) || bin.CompanyId != actor.CompanyId || bin.WarehouseId != p.WarehouseId || !bin.IsActive)
                    throw new BusinessRuleException("pick.bin", $"Line {l.LineNo}: the bin is not an active bin of the dispatch warehouse.");
                l.BinId = bid;
            }
            l.PickedQuantity = g.PickedQuantity;
        }
        if (given.Count > 0) throw new BusinessRuleException("pick.lines", "A line is not on this pick list.");
        // Lines first, then the header: the database refuses line changes once the pick list is no longer open.
        await db.SaveChangesAsync(ct);
        p.Status = PickListStatus.Picked; p.PickedAt = DateTimeOffset.UtcNow; p.PickedBy = actor.UserId;
        audit.Add(actor.CompanyId, "pick_list.picked", nameof(PickList), p.Id, new { p.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await PickViewsAsync([p], ct))[0];
    }

    public async Task<PickListView> CancelPickListAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await LockPickAsync(actor, id, ct);
        if (p.Status == PickListStatus.Cancelled) return (await PickViewsAsync([p], ct))[0];
        var d = await db.Deliveries.AsNoTracking().FirstAsync(x => x.Id == p.DeliveryId, ct);
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("pick.delivery_state", $"The delivery is {d.Status}; its pick list can no longer change.");
        if (await db.DeliveryPackages.AnyAsync(x => x.DeliveryId == d.Id, ct))
            throw new BusinessRuleException("pick.packed", "Goods from this pick list are packed; remove the packages first.");
        Cancel(actor, p, SalesSupport.Clean(reason, 500) ?? "Cancelled");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await PickViewsAsync([p], ct))[0];
    }

    public async Task<PackingView> AddPackageAsync(Actor actor, Guid deliveryId, PackageInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, deliveryId, ct);
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("pack.delivery_state", $"Only a draft delivery can be packed (current: {d.Status}).");
        if (await LiveAsync(d.Id, ct) is { Status: PickListStatus.Open } open)
            throw new BusinessRuleException("pack.not_picked", $"Confirm pick list {open.Number} before packing.");
        var type = SalesSupport.Clean(input.PackageType, 40) ?? throw new BusinessRuleException("pack.type", "Enter the package type (carton, pallet, bag...).");
        if (input.GrossWeightKg <= 0 || decimal.Round(input.GrossWeightKg, 3) != input.GrossWeightKg)
            throw new BusinessRuleException("pack.weight", "Gross weight must be more than zero (up to 3 decimals).");
        if (input.NetWeightKg is { } nw && (nw <= 0 || nw > input.GrossWeightKg || decimal.Round(nw, 3) != nw))
            throw new BusinessRuleException("pack.weight", "Net weight must be more than zero and not more than the gross weight.");
        if (input.Lines is not { Count: > 0 } || input.Lines.Select(l => l.DeliveryLineId).Distinct().Count() != input.Lines.Count)
            throw new BusinessRuleException("pack.lines", "Add each challan line at most once.");
        var lines = d.Lines.ToDictionary(l => l.Id);
        var packed = await PackedAsync(d.Id, ct);
        var pkg = new DeliveryPackage
        {
            CompanyId = actor.CompanyId, DeliveryId = d.Id, PackageType = type, GrossWeightKg = input.GrossWeightKg, NetWeightKg = input.NetWeightKg,
            Dimensions = SalesSupport.Clean(input.Dimensions, 60), Marks = SalesSupport.Clean(input.Marks, 200),
            PackageNo = (await db.DeliveryPackages.Where(x => x.DeliveryId == d.Id).MaxAsync(x => (int?)x.PackageNo, ct) ?? 0) + 1,
        };
        foreach (var l in input.Lines)
        {
            if (!lines.TryGetValue(l.DeliveryLineId, out var dl)) throw new BusinessRuleException("pack.lines", "A line is not on this delivery.");
            Rajex.Domain.Purchasing.PurchaseRules.ValidateQuantity(l.Quantity, dl.LineNo);
            var left = dl.Quantity - packed.GetValueOrDefault(dl.Id);
            if (l.Quantity > left) throw new BusinessRuleException("pack.over", $"Line {dl.LineNo}: only {left:0.###} is left to pack.");
            pkg.Lines.Add(new DeliveryPackageLine { PackageId = pkg.Id, DeliveryLineId = dl.Id, Quantity = l.Quantity });
        }
        db.DeliveryPackages.Add(pkg);
        audit.Add(actor.CompanyId, "delivery.package_added", nameof(Delivery), d.Id, new { pkg.PackageNo, pkg.PackageType, pkg.GrossWeightKg });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(d, ct);
    }

    public async Task<PackingView> RemovePackageAsync(Actor actor, Guid deliveryId, Guid packageId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, deliveryId, ct);
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("pack.delivery_state", $"Packages of a {d.Status} delivery cannot change.");
        var pkg = await db.DeliveryPackages.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == packageId && x.DeliveryId == d.Id, ct)
            ?? throw new NotFoundException("Package not found.");
        db.DeliveryPackages.Remove(pkg);
        audit.Add(actor.CompanyId, "delivery.package_removed", nameof(Delivery), d.Id, new { pkg.PackageNo });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await ViewAsync(d, ct);
    }

    // ---- hooks used by DeliveryService, inside its transaction and under its lock on the delivery ----

    /// <summary>A challan with a live pick list or packages is frozen.</summary>
    internal async Task EnsureEditableAsync(Guid deliveryId, CancellationToken ct)
    {
        if (await LiveAsync(deliveryId, ct) is { } p)
            throw new BusinessRuleException("delivery.picking", $"Pick list {p.Number} is {p.Status.ToString().ToLowerInvariant()}; cancel it before editing the delivery.");
        if (await db.DeliveryPackages.AnyAsync(x => x.DeliveryId == deliveryId, ct))
            throw new BusinessRuleException("delivery.packed", "This delivery has packages; remove them before editing the delivery.");
    }

    /// <summary>Dispatch needs a live pick list to be picked, and when anything is packed, every line packed in full.</summary>
    internal async Task EnsureDispatchableAsync(Delivery d, CancellationToken ct)
    {
        if (await BlockerAsync(d, ct) is { } b) throw new BusinessRuleException(b.Code, b.Message);
    }

    internal async Task CancelForDeliveryAsync(Actor actor, Guid deliveryId, CancellationToken ct)
    {
        var p = await db.PickLists.FirstOrDefaultAsync(x => x.DeliveryId == deliveryId && x.Status != PickListStatus.Cancelled, ct);
        if (p is not null) Cancel(actor, p, "Delivery cancelled");
    }

    private void Cancel(Actor actor, PickList p, string reason)
    {
        p.Status = PickListStatus.Cancelled; p.CancelledAt = DateTimeOffset.UtcNow; p.CancelledBy = actor.UserId; p.CancelReason = reason;
        audit.Add(actor.CompanyId, "pick_list.cancelled", nameof(PickList), p.Id, new { p.Number, reason });
    }

    private async Task<(string Code, string Message)?> BlockerAsync(Delivery d, CancellationToken ct)
    {
        if (await LiveAsync(d.Id, ct) is { Status: PickListStatus.Open } p)
            return ("delivery.pick_open", $"Pick list {p.Number} has not been confirmed; the goods must be picked before dispatch.");
        var packed = await PackedAsync(d.Id, ct);
        if (packed.Count > 0 && d.Lines.FirstOrDefault(l => packed.GetValueOrDefault(l.Id) != l.Quantity) is { } l)
            return ("delivery.pack_incomplete", $"Line {l.LineNo}: {packed.GetValueOrDefault(l.Id):0.###} of {l.Quantity:0.###} is packed; pack the rest or remove the packages.");
        return null;
    }

    private Task<PickList?> LiveAsync(Guid deliveryId, CancellationToken ct) =>
        db.PickLists.AsNoTracking().FirstOrDefaultAsync(x => x.DeliveryId == deliveryId && x.Status != PickListStatus.Cancelled, ct);

    private async Task<Dictionary<Guid, decimal>> PackedAsync(Guid deliveryId, CancellationToken ct) =>
        await db.DeliveryPackageLines.AsNoTracking()
            .Where(l => db.DeliveryPackages.Any(p => p.Id == l.PackageId && p.DeliveryId == deliveryId))
            .GroupBy(l => l.DeliveryLineId).Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

    private async Task<List<(DeliveryLine Line, Rajex.Domain.Inventory.Item Item)>> StockLinesAsync(Delivery d, CancellationToken ct)
    {
        var soLineIds = d.Lines.Select(l => l.SalesOrderLineId).ToList();
        var soItems = await db.SalesOrderLines.AsNoTracking().Where(l => soLineIds.Contains(l.Id) && l.ItemId != null)
            .ToDictionaryAsync(l => l.Id, l => l.ItemId!.Value, ct);
        var itemIds = soItems.Values.Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.Type == Rajex.Domain.Inventory.ItemType.Stock).ToDictionaryAsync(i => i.Id, ct);
        return d.Lines.OrderBy(l => l.LineNo)
            .Where(l => soItems.TryGetValue(l.SalesOrderLineId, out var i) && items.ContainsKey(i))
            .Select(l => (l, items[soItems[l.SalesOrderLineId]])).ToList();
    }

    private async Task<Delivery> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("deliveries", id, ct);
        var d = await db.Deliveries.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (d is null || !actor.CanAccessBranch(d.BranchId)) throw new NotFoundException("Delivery not found.");
        return d;
    }

    private async Task<PickList> LockPickAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var head = await db.PickLists.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (head is null || !actor.CanAccessBranch(head.BranchId)) throw new NotFoundException("Pick list not found.");
        await support.LockAsync("deliveries", head.DeliveryId, ct);
        return await db.PickLists.Include(x => x.Lines).FirstAsync(x => x.Id == id, ct);
    }

    private async Task<PackingView> ViewAsync(Delivery d, CancellationToken ct)
    {
        var picks = await db.PickLists.AsNoTracking().Include(x => x.Lines).Where(x => x.DeliveryId == d.Id).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var pickViews = await PickViewsAsync(picks, ct);
        var live = pickViews.FirstOrDefault(p => p.Status != PickListStatus.Cancelled);
        var packages = await db.DeliveryPackages.AsNoTracking().Include(x => x.Lines).Where(x => x.DeliveryId == d.Id).OrderBy(x => x.PackageNo).ToListAsync(ct);
        var soLineIds = d.Lines.Select(l => l.SalesOrderLineId).ToList();
        var soLines = await db.SalesOrderLines.AsNoTracking().Where(l => soLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var stockIds = (await StockLinesAsync(d, ct)).Select(x => x.Line.Id).ToHashSet();
        var lineById = d.Lines.ToDictionary(l => l.Id);
        var packed = packages.SelectMany(p => p.Lines).GroupBy(l => l.DeliveryLineId).ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));
        var picked = live?.Lines.ToDictionary(l => l.DeliveryLineId, l => l.PickedQuantity) ?? [];
        var names = await support.CustomerNamesAsync([d.CustomerId], ct);
        PackageLineView PL(DeliveryPackageLine l)
        {
            var dl = lineById.GetValueOrDefault(l.DeliveryLineId);
            var sl = dl is null ? null : soLines.GetValueOrDefault(dl.SalesOrderLineId);
            return new PackageLineView(l.DeliveryLineId, dl?.LineNo ?? 0, sl?.Description ?? "", sl?.Uom ?? "", l.Quantity);
        }
        var blocker = d.Status == DeliveryStatus.Draft ? await BlockerAsync(d, ct) : null;
        return new PackingView(d.Id, d.Number, d.Status, names.GetValueOrDefault(d.CustomerId, ""), live,
            pickViews.Where(p => p.Status == PickListStatus.Cancelled).ToList(),
            packages.Select(p => new PackageView(p.Id, p.PackageNo, p.PackageType, p.GrossWeightKg, p.NetWeightKg, p.Dimensions, p.Marks,
                p.Lines.Select(PL).OrderBy(x => x.LineNo).ToList())).ToList(),
            d.Lines.OrderBy(l => l.LineNo).Select(l => new PackingLineView(l.Id, l.LineNo, soLines[l.SalesOrderLineId].Description, soLines[l.SalesOrderLineId].Uom,
                l.Quantity, stockIds.Contains(l.Id), picked.TryGetValue(l.Id, out var pq) ? pq : null, packed.GetValueOrDefault(l.Id))).ToList(),
            packages.Sum(p => p.GrossWeightKg), d.Status == DeliveryStatus.Draft && blocker is null, blocker?.Message);
    }

    private async Task<List<PickListView>> PickViewsAsync(IReadOnlyList<PickList> list, CancellationToken ct)
    {
        if (list.Count == 0) return [];
        var itemIds = list.SelectMany(p => p.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var binIds = list.SelectMany(p => p.Lines).Where(l => l.BinId != null).Select(l => l.BinId!.Value).Distinct().ToList();
        var bins = await db.WarehouseBins.AsNoTracking().Where(b => binIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Code, ct);
        var whIds = list.Select(p => p.WarehouseId).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var dlIds = list.SelectMany(p => p.Lines).Select(l => l.DeliveryLineId).Distinct().ToList();
        var desc = await db.DeliveryLines.AsNoTracking().Where(l => dlIds.Contains(l.Id))
            .Join(db.SalesOrderLines.AsNoTracking(), dl => dl.SalesOrderLineId, sl => sl.Id, (dl, sl) => new { dl.Id, sl.Description, sl.Uom })
            .ToDictionaryAsync(x => x.Id, ct);
        return list.Select(p => new PickListView(p.Id, p.Number, p.DeliveryId, p.WarehouseId, whs.GetValueOrDefault(p.WarehouseId, ""), p.Status, p.CreatedAt,
            p.CreatedBy, p.PickedAt, p.PickedBy, p.CancelledAt, p.CancelReason,
            p.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var it = items.GetValueOrDefault(l.ItemId);
                var ds = desc.GetValueOrDefault(l.DeliveryLineId);
                return new PickListLineView(l.Id, l.LineNo, l.DeliveryLineId, l.ItemId, it?.Code ?? "", ds?.Description ?? it?.Name ?? "", ds?.Uom ?? "",
                    l.BinId, l.BinId is { } b ? bins.GetValueOrDefault(b) : null, l.BatchNo, l.RequiredQuantity, l.PickedQuantity);
            }).ToList())).ToList();
    }
}
