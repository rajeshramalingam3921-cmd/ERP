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
    string? Rack, string? Bin, decimal? MaxCapacity, bool IsActive, string? Notes, int AssignedItemCount);

/// <summary>SAP WM-style warehouse bin / rack storage locations.</summary>
public class WarehouseBinService(RajexDbContext db, AuditWriter audit)
{
    public async Task<List<WarehouseBinView>> ListAsync(Actor actor, Guid? warehouseId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.WarehouseBins.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId);
        if (warehouseId is { } wid) q = q.Where(b => b.WarehouseId == wid);
        var bins = await q.OrderBy(b => b.Code).ToListAsync(ct);
        var whIds = bins.Select(b => b.WarehouseId).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var binIds = bins.Select(b => b.Id).ToList();
        var counts = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.DefaultBinId != null && binIds.Contains(i.DefaultBinId.Value))
            .GroupBy(i => i.DefaultBinId!.Value).Select(g => new { g.Key, Cnt = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Cnt, ct);
        return bins.Select(b => new WarehouseBinView(b.Id, b.WarehouseId, whs.GetValueOrDefault(b.WarehouseId, ""), b.Code,
            b.Zone, b.Aisle, b.Rack, b.Bin, b.MaxCapacity, b.IsActive, b.Notes, counts.GetValueOrDefault(b.Id))).ToList();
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
        return new(b.Id, b.WarehouseId, wh.Code, b.Code, b.Zone, b.Aisle, b.Rack, b.Bin, b.MaxCapacity, b.IsActive, b.Notes, cnt);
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

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
