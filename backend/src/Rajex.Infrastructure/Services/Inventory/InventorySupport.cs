using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

/// <summary>An item with its unit, as needed by document lines.</summary>
public record ItemRef(Item Item, string UnitCode, bool AllowsFraction)
{
    public bool IsStock => Item.Type == ItemType.Stock;
}

/// <summary>Item and warehouse lookups shared by the purchasing, sales and inventory services.</summary>
public class InventorySupport(RajexDbContext db)
{
    /// <summary>Items referenced by document lines. New lines need active items; existing documents may keep an item that was since deactivated.</summary>
    public async Task<Dictionary<Guid, ItemRef>> ItemsAsync(Guid companyId, IEnumerable<Guid?> ids, bool requireActive, CancellationToken ct)
    {
        var list = ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
        if (list.Count == 0) return [];
        var rows = await (from i in db.Items.AsNoTracking()
                          join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                          where i.CompanyId == companyId && list.Contains(i.Id)
                          select new { i, u.Code, u.AllowsFraction }).ToListAsync(ct);
        var map = rows.ToDictionary(r => r.i.Id, r => new ItemRef(r.i, r.Code, r.AllowsFraction));
        foreach (var id in list)
        {
            if (!map.TryGetValue(id, out var r)) throw new BusinessRuleException("item.not_found", "Item not found.");
            if (requireActive && !r.Item.IsActive) throw new BusinessRuleException("item.inactive", $"Item {r.Item.Code} is inactive.");
        }
        return map;
    }

    /// <summary>An active warehouse the user may use; when <paramref name="branchId"/> is given it must belong to that branch.</summary>
    public async Task<Warehouse> WarehouseAsync(Actor actor, Guid warehouseId, Guid? branchId, CancellationToken ct)
    {
        var w = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == warehouseId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("warehouse.not_found", "Warehouse not found.");
        if (!actor.CanAccessBranch(w.BranchId)) throw new ForbiddenException("You do not have access to this warehouse's branch.");
        if (!w.IsActive) throw new BusinessRuleException("warehouse.inactive", $"Warehouse {w.Code} is inactive.");
        if (branchId is { } b && w.BranchId != b) throw new BusinessRuleException("warehouse.branch", $"Warehouse {w.Code} belongs to another branch.");
        return w;
    }

    public static string? Batch(string? s) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length <= 40 ? s.Trim().ToUpperInvariant() : throw new BusinessRuleException("stock.batch", "Batch numbers are at most 40 characters."));
}
