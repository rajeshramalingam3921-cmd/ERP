using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

/// <summary>An alternate unit of an item: one <see cref="Code"/> = <see cref="Factor"/> stock units.</summary>
public record AltUnitRef(Guid UnitId, string Code, decimal Factor, bool AllowsFraction);

/// <summary>The unit a document line uses and its factor to the stock unit.</summary>
public record LineUnit(string Code, decimal Factor, bool AllowsFraction);

/// <summary>An item with its unit, as needed by document lines.</summary>
public record ItemRef(Item Item, string UnitCode, bool AllowsFraction, IReadOnlyList<AltUnitRef>? AltUnits = null)
{
    public bool IsStock => Item.Type == ItemType.Stock;

    /// <summary>
    /// The unit named on a line: empty or the stock unit = factor 1; otherwise one of the item's alternate units.
    /// An item without alternate units keeps the earlier behaviour: whatever text is sent, the line is in the stock unit.
    /// </summary>
    public LineUnit Unit(string? uom, int lineNo)
    {
        var code = uom?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code) || code == UnitCode || AltUnits is not { Count: > 0 }) return new LineUnit(UnitCode, 1, AllowsFraction);
        var alt = AltUnits?.FirstOrDefault(a => a.Code == code);
        if (alt is null)
            throw new BusinessRuleException("item.unit", $"Line {lineNo}: {code} is not a unit of {Item.Code}; use {UnitCode}" +
                (AltUnits is { Count: > 0 } ? $" or {string.Join(", ", AltUnits.Select(a => a.Code))}." : "."));
        return new LineUnit(alt.Code, alt.Factor, alt.AllowsFraction);
    }

    /// <summary>
    /// Checks a line quantity in its own unit and in the stock unit, and returns the stock quantity (quantity × factor, rounded to 3 decimals).
    /// </summary>
    public decimal StockQuantity(decimal quantity, string uom, decimal factor, int lineNo)
    {
        var allows = uom == UnitCode ? AllowsFraction : AltUnits?.FirstOrDefault(a => a.Code == uom)?.AllowsFraction ?? true;
        InventoryRules.ValidateQuantity(quantity, allows, lineNo);
        var stockQty = InventoryRules.StockQuantity(quantity, factor);
        if (factor != 1)
        {
            if (stockQty <= 0) throw new BusinessRuleException("stock.quantity", $"Line {lineNo}: {quantity:0.###} {uom} is less than 0.001 {UnitCode}.");
            if (!AllowsFraction && decimal.Truncate(stockQty) != stockQty)
                throw new BusinessRuleException("stock.quantity", $"Line {lineNo}: {quantity:0.###} {uom} = {stockQty:0.###} {UnitCode}; {UnitCode} takes whole numbers only.");
        }
        return stockQty;
    }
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
        var alts = (await (from a in db.ItemUnits.AsNoTracking()
                           join u in db.Units.AsNoTracking() on a.UnitId equals u.Id
                           where a.CompanyId == companyId && list.Contains(a.ItemId)
                           select new { a.ItemId, Ref = new AltUnitRef(u.Id, u.Code, a.Factor, u.AllowsFraction) }).ToListAsync(ct))
            .GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => (IReadOnlyList<AltUnitRef>)g.Select(x => x.Ref).OrderBy(x => x.Code).ToList());
        var map = rows.ToDictionary(r => r.i.Id, r => new ItemRef(r.i, r.Code, r.AllowsFraction, alts.GetValueOrDefault(r.i.Id) ?? []));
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

    /// <summary>Serials entered on a line of a serial-tracked item; must be empty for other items.</summary>
    public static List<string> Serials(ItemRef? item, IEnumerable<string>? serials, int lineNo)
    {
        var list = InventoryRules.NormalizeSerials(serials, item?.Item.Code ?? "", lineNo);
        if (list.Count > 0 && item is not { IsStock: true, Item.TrackSerial: true })
            throw new BusinessRuleException("serial.not_tracked", $"Line {lineNo}: {item?.Item.Code ?? "this line"} is not serial-tracked; leave the serials empty.");
        return list;
    }
}
