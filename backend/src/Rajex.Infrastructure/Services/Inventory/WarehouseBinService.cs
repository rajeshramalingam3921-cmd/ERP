using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

public record WarehouseBinInput(Guid WarehouseId, [Required, MaxLength(40)] string Code, [MaxLength(40)] string? Zone,
    [MaxLength(40)] string? Aisle, [MaxLength(40)] string? Rack, [MaxLength(40)] string? Bin, decimal? MaxCapacity,
    bool IsActive = true, [MaxLength(300)] string? Notes = null);
public record WarehouseBinView(Guid Id, Guid WarehouseId, string WarehouseCode, string Code, string? Zone, string? Aisle,
    string? Rack, string? Bin, decimal? MaxCapacity, bool IsActive, string? Notes, int AssignedItemCount,
    decimal StoredQuantity = 0m, decimal? UtilisationPercent = null);

public record BinStockRow(Guid BinId, string BinCode, Guid WarehouseId, string WarehouseCode, Guid ItemId, string ItemCode, string ItemName,
    decimal Quantity, decimal? BinMaxCapacity, decimal? BinUtilisationPercent);

public record UnbinnedStockRow(Guid WarehouseId, string WarehouseCode, Guid ItemId, string ItemCode, string ItemName,
    decimal WarehouseQuantity, decimal BinnedQuantity, decimal UnbinnedQuantity, Guid? DefaultBinId, string? DefaultBinCode);

public record BinMovementView(Guid Id, DateOnly MovementDate, string Kind, Guid WarehouseId, string WarehouseCode,
    Guid ItemId, string ItemCode, string ItemName, Guid? FromBinId, string? FromBinCode, Guid? ToBinId, string? ToBinCode,
    decimal Quantity, string? Reference, string? Notes, DateTimeOffset CreatedAt);

public record BinPutawayInput(Guid WarehouseId, Guid ItemId, Guid ToBinId, [Range(0.001, 999999999)] decimal Quantity,
    DateOnly? MovementDate = null, [MaxLength(60)] string? Reference = null, [MaxLength(300)] string? Notes = null);

public record BinTransferInput(Guid WarehouseId, Guid ItemId, Guid FromBinId, Guid ToBinId, [Range(0.001, 999999999)] decimal Quantity,
    DateOnly? MovementDate = null, [MaxLength(60)] string? Reference = null, [MaxLength(300)] string? Notes = null);

public record BinAdjustInput(Guid WarehouseId, Guid ItemId, Guid BinId, decimal QuantityDelta,
    DateOnly? MovementDate = null, [MaxLength(60)] string? Reference = null, [MaxLength(300)] string? Notes = null);

/// <summary>SAP WM-style warehouse bin / rack storage locations with bin-level stock balances, putaway, transfers and utilisation.</summary>
public class WarehouseBinService(RajexDbContext db, AuditWriter audit)
{
    public async Task<List<WarehouseBinView>> ListAsync(Actor actor, Guid? warehouseId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whQuery = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) whQuery = whQuery.Where(w => scope.Contains(w.BranchId));
        if (warehouseId is { } wid) whQuery = whQuery.Where(w => w.Id == wid);
        var whs = await whQuery.ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        if (whs.Count == 0) return [];
        var whIds = whs.Keys.ToList();
        var bins = await db.WarehouseBins.AsNoTracking()
            .Where(b => b.CompanyId == actor.CompanyId && whIds.Contains(b.WarehouseId))
            .OrderBy(b => b.Code).ToListAsync(ct);
        var binIds = bins.Select(b => b.Id).ToList();
        var counts = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.DefaultBinId != null && binIds.Contains(i.DefaultBinId.Value))
            .GroupBy(i => i.DefaultBinId!.Value).Select(g => new { g.Key, Cnt = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Cnt, ct);
        var stored = await db.BinStockBalances.AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId && binIds.Contains(s.BinId) && s.Quantity > 0)
            .GroupBy(s => s.BinId).Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return bins.Select(b =>
        {
            var qty = stored.GetValueOrDefault(b.Id);
            decimal? util = b.MaxCapacity is > 0 ? Math.Round(qty / b.MaxCapacity.Value * 100m, 1) : null;
            return new WarehouseBinView(b.Id, b.WarehouseId, whs.GetValueOrDefault(b.WarehouseId, ""), b.Code,
                b.Zone, b.Aisle, b.Rack, b.Bin, b.MaxCapacity, b.IsActive, b.Notes, counts.GetValueOrDefault(b.Id), qty, util);
        }).ToList();
    }

    public async Task<WarehouseBinView> SaveAsync(Actor actor, Guid? id, WarehouseBinInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var wh = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("bin.warehouse", "Warehouse not found.");
        actor.RequireBranch(wh.BranchId);
        var code = input.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code)) throw new BusinessRuleException("bin.code", "Bin code is required.");
        if (input.MaxCapacity is <= 0) throw new BusinessRuleException("bin.capacity", "Max capacity must be positive.");
        if (await db.WarehouseBins.AnyAsync(b => b.WarehouseId == wh.Id && b.Code == code && b.Id != id, ct))
            throw new BusinessRuleException("bin.duplicate", $"Bin '{code}' already exists in warehouse {wh.Code}.");

        WarehouseBin b;
        if (id is null)
        {
            b = new WarehouseBin { CompanyId = actor.CompanyId, WarehouseId = wh.Id };
            db.WarehouseBins.Add(b);
        }
        else
        {
            b = await db.WarehouseBins.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Warehouse bin not found.");
            b.WarehouseId = wh.Id;
        }
        b.Code = code;
        b.Zone = Clean(input.Zone);
        b.Aisle = Clean(input.Aisle);
        b.Rack = Clean(input.Rack);
        b.Bin = Clean(input.Bin);
        b.MaxCapacity = input.MaxCapacity;
        b.IsActive = input.IsActive;
        b.Notes = Clean(input.Notes);
        audit.Add(actor.CompanyId, id is null ? "warehouse_bin.created" : "warehouse_bin.updated", nameof(WarehouseBin), b.Id, new { wh.Code, bin = b.Code });
        await db.SaveChangesAsync(ct);
        var cnt = await db.Items.CountAsync(i => i.CompanyId == actor.CompanyId && i.DefaultBinId == b.Id, ct);
        var qty = await db.BinStockBalances.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.BinId == b.Id).SumAsync(s => s.Quantity, ct);
        decimal? util = b.MaxCapacity is > 0 ? Math.Round(qty / b.MaxCapacity.Value * 100m, 1) : null;
        return new(b.Id, b.WarehouseId, wh.Code, b.Code, b.Zone, b.Aisle, b.Rack, b.Bin, b.MaxCapacity, b.IsActive, b.Notes, cnt, qty, util);
    }

    public async Task AssignItemBinAsync(Actor actor, Guid itemId, Guid? binId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var item = await db.Items.FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Item not found.");
        if (binId is { } bid && !await db.WarehouseBins.AnyAsync(b => b.Id == bid && b.CompanyId == actor.CompanyId && b.IsActive, ct))
            throw new BusinessRuleException("bin.not_found", "Active warehouse bin not found.");
        item.DefaultBinId = binId;
        audit.Add(actor.CompanyId, "item.bin_assigned", nameof(Item), item.Id, new { binId });
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<BinStockRow>> ListBinStockAsync(Actor actor, Guid? warehouseId, Guid? binId, Guid? itemId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whQuery = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) whQuery = whQuery.Where(w => scope.Contains(w.BranchId));
        if (warehouseId is { } wid) whQuery = whQuery.Where(w => w.Id == wid);
        var whs = await whQuery.ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        if (whs.Count == 0) return [];
        var whIds = whs.Keys.ToList();

        var q = db.BinStockBalances.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && whIds.Contains(s.WarehouseId) && s.Quantity > 0);
        if (binId is { } bid) q = q.Where(s => s.BinId == bid);
        if (itemId is { } iid) q = q.Where(s => s.ItemId == iid);
        var rows = await q.OrderBy(s => s.WarehouseId).ThenBy(s => s.BinId).ToListAsync(ct);
        if (rows.Count == 0) return [];

        var binIds = rows.Select(r => r.BinId).Distinct().ToList();
        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var bins = await db.WarehouseBins.AsNoTracking().Where(b => binIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var binTotals = await db.BinStockBalances.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && binIds.Contains(s.BinId))
            .GroupBy(s => s.BinId).Select(g => new { g.Key, Qty = g.Sum(x => x.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

        return rows.Select(r =>
        {
            var b = bins[r.BinId];
            var it = items[r.ItemId];
            decimal? util = b.MaxCapacity is > 0 ? Math.Round(binTotals.GetValueOrDefault(r.BinId) / b.MaxCapacity.Value * 100m, 1) : null;
            return new BinStockRow(r.BinId, b.Code, r.WarehouseId, whs.GetValueOrDefault(r.WarehouseId, ""), r.ItemId, it.Code, it.Name,
                r.Quantity, b.MaxCapacity, util);
        }).OrderBy(r => r.WarehouseCode).ThenBy(r => r.BinCode).ThenBy(r => r.ItemCode).ToList();
    }

    public async Task<List<UnbinnedStockRow>> ListUnbinnedAsync(Actor actor, Guid? warehouseId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whQuery = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) whQuery = whQuery.Where(w => scope.Contains(w.BranchId));
        if (warehouseId is { } wid) whQuery = whQuery.Where(w => w.Id == wid);
        var whs = await whQuery.ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        if (whs.Count == 0) return [];
        var whIds = whs.Keys.ToList();

        var balances = await db.StockBalances.AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId && whIds.Contains(s.WarehouseId) && s.Quantity > 0)
            .ToListAsync(ct);
        if (balances.Count == 0) return [];

        var binned = await db.BinStockBalances.AsNoTracking()
            .Where(b => b.CompanyId == actor.CompanyId && whIds.Contains(b.WarehouseId) && b.Quantity > 0)
            .GroupBy(b => new { b.WarehouseId, b.ItemId })
            .Select(g => new { g.Key.WarehouseId, g.Key.ItemId, Qty = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => (x.WarehouseId, x.ItemId), x => x.Qty, ct);

        var itemIds = balances.Select(b => b.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var defaultBinIds = items.Values.Where(i => i.DefaultBinId != null).Select(i => i.DefaultBinId!.Value).Distinct().ToList();
        var defaultBins = defaultBinIds.Count == 0 ? [] : await db.WarehouseBins.AsNoTracking()
            .Where(b => defaultBinIds.Contains(b.Id) && b.IsActive)
            .ToDictionaryAsync(b => b.Id, ct);

        var list = new List<UnbinnedStockRow>();
        foreach (var bal in balances)
        {
            var binQty = binned.GetValueOrDefault((bal.WarehouseId, bal.ItemId));
            var unbinned = bal.Quantity - binQty;
            if (unbinned <= 0) continue;
            var it = items[bal.ItemId];
            var defBin = it.DefaultBinId is { } dbid && defaultBins.TryGetValue(dbid, out var dbRow) && dbRow.WarehouseId == bal.WarehouseId ? dbRow : null;
            list.Add(new UnbinnedStockRow(bal.WarehouseId, whs.GetValueOrDefault(bal.WarehouseId, ""), bal.ItemId, it.Code, it.Name,
                bal.Quantity, binQty, unbinned, defBin?.Id, defBin?.Code));
        }
        return list.OrderBy(x => x.WarehouseCode).ThenBy(x => x.ItemCode).ToList();
    }

    public async Task<List<BinMovementView>> ListMovementsAsync(Actor actor, Guid? warehouseId, Guid? binId, Guid? itemId, int limit = 100, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var whQuery = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) whQuery = whQuery.Where(w => scope.Contains(w.BranchId));
        if (warehouseId is { } wid) whQuery = whQuery.Where(w => w.Id == wid);
        var whs = await whQuery.ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        if (whs.Count == 0) return [];
        var whIds = whs.Keys.ToList();

        var q = db.BinStockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && whIds.Contains(m.WarehouseId));
        if (binId is { } bid) q = q.Where(m => m.FromBinId == bid || m.ToBinId == bid);
        if (itemId is { } iid) q = q.Where(m => m.ItemId == iid);
        var rows = await q.OrderByDescending(m => m.MovementDate).ThenByDescending(m => m.CreatedAt).Take(Math.Clamp(limit, 1, 500)).ToListAsync(ct);
        if (rows.Count == 0) return [];

        var itemIds = rows.Select(r => r.ItemId).Distinct().ToList();
        var binIds = rows.SelectMany(r => new[] { r.FromBinId, r.ToBinId }).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var bins = binIds.Count == 0 ? [] : await db.WarehouseBins.AsNoTracking().Where(b => binIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Code, ct);

        return rows.Select(r =>
        {
            var it = items[r.ItemId];
            return new BinMovementView(r.Id, r.MovementDate, r.Kind.ToString(), r.WarehouseId, whs.GetValueOrDefault(r.WarehouseId, ""),
                r.ItemId, it.Code, it.Name, r.FromBinId, r.FromBinId is { } fb ? bins.GetValueOrDefault(fb) : null,
                r.ToBinId, r.ToBinId is { } tb ? bins.GetValueOrDefault(tb) : null, r.Quantity, r.Reference, r.Notes, r.CreatedAt);
        }).ToList();
    }

    public async Task<BinMovementView> PutawayAsync(Actor actor, BinPutawayInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        if (input.Quantity <= 0) throw new BusinessRuleException("bin.quantity", "Quantity must be positive.");
        var wh = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("bin.warehouse", "Warehouse not found.");
        actor.RequireBranch(wh.BranchId);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.ItemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Item not found.");
        var bin = await db.WarehouseBins.AsNoTracking().FirstOrDefaultAsync(b => b.Id == input.ToBinId && b.CompanyId == actor.CompanyId && b.WarehouseId == wh.Id && b.IsActive, ct)
            ?? throw new BusinessRuleException("bin.not_found", "Active warehouse bin not found.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var whQty = await db.StockBalances.Where(s => s.CompanyId == actor.CompanyId && s.WarehouseId == wh.Id && s.ItemId == item.Id)
            .Select(s => s.Quantity).FirstOrDefaultAsync(ct);
        var alreadyBinned = await db.BinStockBalances.Where(s => s.CompanyId == actor.CompanyId && s.WarehouseId == wh.Id && s.ItemId == item.Id)
            .SumAsync(s => s.Quantity, ct);
        var unbinned = whQty - alreadyBinned;
        if (input.Quantity > unbinned)
            throw new BusinessRuleException("bin.unbinned_short", $"Only {unbinned:0.###} unbinned quantity is available in warehouse {wh.Code}.");

        await CheckCapacityAsync(actor.CompanyId, bin, input.Quantity, ct);
        await AddBinBalanceAsync(actor.CompanyId, wh.Id, bin.Id, item.Id, input.Quantity, ct);

        var moveDate = input.MovementDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var mv = new BinStockMovement
        {
            CompanyId = actor.CompanyId, WarehouseId = wh.Id, ItemId = item.Id, ToBinId = bin.Id,
            Kind = BinMovementKind.Putaway, Quantity = input.Quantity, MovementDate = moveDate,
            Reference = Clean(input.Reference), Notes = Clean(input.Notes),
        };
        db.BinStockMovements.Add(mv);
        audit.Add(actor.CompanyId, "warehouse_bin.putaway", nameof(WarehouseBin), bin.Id, new { wh = wh.Code, bin = bin.Code, item = item.Code, input.Quantity });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(mv.Id, mv.MovementDate, mv.Kind.ToString(), wh.Id, wh.Code, item.Id, item.Code, item.Name, null, null, bin.Id, bin.Code, mv.Quantity, mv.Reference, mv.Notes, mv.CreatedAt);
    }

    public async Task<BinMovementView> TransferAsync(Actor actor, BinTransferInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        if (input.Quantity <= 0) throw new BusinessRuleException("bin.quantity", "Quantity must be positive.");
        if (input.FromBinId == input.ToBinId) throw new BusinessRuleException("bin.same_bin", "Source and destination bins must be different.");
        var wh = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("bin.warehouse", "Warehouse not found.");
        actor.RequireBranch(wh.BranchId);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.ItemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Item not found.");
        var fromBin = await db.WarehouseBins.AsNoTracking().FirstOrDefaultAsync(b => b.Id == input.FromBinId && b.CompanyId == actor.CompanyId && b.WarehouseId == wh.Id, ct)
            ?? throw new BusinessRuleException("bin.not_found", "Active warehouse bin not found.");
        var toBin = await db.WarehouseBins.AsNoTracking().FirstOrDefaultAsync(b => b.Id == input.ToBinId && b.CompanyId == actor.CompanyId && b.WarehouseId == wh.Id && b.IsActive, ct)
            ?? throw new BusinessRuleException("bin.not_found", "Active warehouse bin not found.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var src = await db.BinStockBalances.FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId && s.BinId == fromBin.Id && s.ItemId == item.Id, ct);
        var available = src?.Quantity ?? 0m;
        if (available < input.Quantity)
            throw new BusinessRuleException("bin.short", $"Bin {fromBin.Code} has only {available:0.###} on hand.");

        await CheckCapacityAsync(actor.CompanyId, toBin, input.Quantity, ct);
        src!.Quantity -= input.Quantity;
        await AddBinBalanceAsync(actor.CompanyId, wh.Id, toBin.Id, item.Id, input.Quantity, ct);

        var moveDate = input.MovementDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var mv = new BinStockMovement
        {
            CompanyId = actor.CompanyId, WarehouseId = wh.Id, ItemId = item.Id, FromBinId = fromBin.Id, ToBinId = toBin.Id,
            Kind = BinMovementKind.Transfer, Quantity = input.Quantity, MovementDate = moveDate,
            Reference = Clean(input.Reference), Notes = Clean(input.Notes),
        };
        db.BinStockMovements.Add(mv);
        audit.Add(actor.CompanyId, "warehouse_bin.transfer", nameof(WarehouseBin), toBin.Id, new { wh = wh.Code, from = fromBin.Code, to = toBin.Code, item = item.Code, input.Quantity });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(mv.Id, mv.MovementDate, mv.Kind.ToString(), wh.Id, wh.Code, item.Id, item.Code, item.Name, fromBin.Id, fromBin.Code, toBin.Id, toBin.Code, mv.Quantity, mv.Reference, mv.Notes, mv.CreatedAt);
    }

    public async Task<BinMovementView> AdjustAsync(Actor actor, BinAdjustInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        if (input.QuantityDelta == 0) throw new BusinessRuleException("bin.quantity", "Quantity must be non-zero.");
        var wh = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.WarehouseId && w.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("bin.warehouse", "Warehouse not found.");
        actor.RequireBranch(wh.BranchId);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.ItemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Item not found.");
        var bin = await db.WarehouseBins.AsNoTracking().FirstOrDefaultAsync(b => b.Id == input.BinId && b.CompanyId == actor.CompanyId && b.WarehouseId == wh.Id, ct)
            ?? throw new BusinessRuleException("bin.not_found", "Active warehouse bin not found.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var absQty = Math.Abs(input.QuantityDelta);
        if (input.QuantityDelta > 0)
        {
            if (!bin.IsActive) throw new BusinessRuleException("bin.not_found", "Active warehouse bin not found.");
            var whQty = await db.StockBalances.Where(s => s.CompanyId == actor.CompanyId && s.WarehouseId == wh.Id && s.ItemId == item.Id)
                .Select(s => s.Quantity).FirstOrDefaultAsync(ct);
            var alreadyBinned = await db.BinStockBalances.Where(s => s.CompanyId == actor.CompanyId && s.WarehouseId == wh.Id && s.ItemId == item.Id)
                .SumAsync(s => s.Quantity, ct);
            var unbinned = whQty - alreadyBinned;
            if (absQty > unbinned)
                throw new BusinessRuleException("bin.unbinned_short", $"Only {unbinned:0.###} unbinned quantity is available in warehouse {wh.Code}.");
            await CheckCapacityAsync(actor.CompanyId, bin, absQty, ct);
            await AddBinBalanceAsync(actor.CompanyId, wh.Id, bin.Id, item.Id, absQty, ct);
        }
        else
        {
            var bal = await db.BinStockBalances.FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId && s.BinId == bin.Id && s.ItemId == item.Id, ct);
            var available = bal?.Quantity ?? 0m;
            if (available < absQty)
                throw new BusinessRuleException("bin.short", $"Bin {bin.Code} has only {available:0.###} on hand.");
            bal!.Quantity -= absQty;
        }

        var moveDate = input.MovementDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var mv = new BinStockMovement
        {
            CompanyId = actor.CompanyId, WarehouseId = wh.Id, ItemId = item.Id,
            FromBinId = input.QuantityDelta < 0 ? bin.Id : null,
            ToBinId = input.QuantityDelta > 0 ? bin.Id : null,
            Kind = input.QuantityDelta > 0 ? BinMovementKind.Adjustment : BinMovementKind.Pick,
            Quantity = absQty, MovementDate = moveDate, Reference = Clean(input.Reference), Notes = Clean(input.Notes),
        };
        db.BinStockMovements.Add(mv);
        audit.Add(actor.CompanyId, "warehouse_bin.adjusted", nameof(WarehouseBin), bin.Id, new { wh = wh.Code, bin = bin.Code, item = item.Code, input.QuantityDelta });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(mv.Id, mv.MovementDate, mv.Kind.ToString(), wh.Id, wh.Code, item.Id, item.Code, item.Name,
            mv.FromBinId, mv.FromBinId is not null ? bin.Code : null, mv.ToBinId, mv.ToBinId is not null ? bin.Code : null,
            mv.Quantity, mv.Reference, mv.Notes, mv.CreatedAt);
    }

    private async Task CheckCapacityAsync(Guid companyId, WarehouseBin bin, decimal addQty, CancellationToken ct)
    {
        if (bin.MaxCapacity is not { } cap) return;
        var current = await db.BinStockBalances.Where(s => s.CompanyId == companyId && s.BinId == bin.Id).SumAsync(s => s.Quantity, ct);
        if (current + addQty > cap)
            throw new BusinessRuleException("bin.capacity_exceeded", $"Bin {bin.Code} capacity ({cap:0.###}) would be exceeded.");
    }

    private async Task AddBinBalanceAsync(Guid companyId, Guid warehouseId, Guid binId, Guid itemId, decimal qty, CancellationToken ct)
    {
        var bal = await db.BinStockBalances.FirstOrDefaultAsync(s => s.CompanyId == companyId && s.BinId == binId && s.ItemId == itemId, ct);
        if (bal is null) db.BinStockBalances.Add(new BinStockBalance { CompanyId = companyId, WarehouseId = warehouseId, BinId = binId, ItemId = itemId, Quantity = qty });
        else bal.Quantity += qty;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
