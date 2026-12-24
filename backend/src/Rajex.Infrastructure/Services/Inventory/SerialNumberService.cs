using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

public record SerialView(Guid Id, Guid ItemId, string ItemCode, string ItemName, string SerialNo, SerialStatus Status, Guid? WarehouseId, string? WarehouseCode,
    DateTimeOffset UpdatedAt);
public record SerialMovementRow(Guid MovementId, long Sequence, DateOnly Date, Guid WarehouseId, string WarehouseCode, string SourceType, Guid SourceId,
    string? SourceNumber, string Direction, bool IsReversal);
public record SerialHistory(SerialView Serial, IReadOnlyList<SerialMovementRow> Movements, [property: ServerText] string? Note);

/// <summary>Serial-number lookups: serials in stock (for picking on documents) and where a serial is and how it got there.</summary>
public class SerialNumberService(RajexDbContext db)
{
    private static void RequireLookup(Actor actor)
    {
        if (!actor.Has(Permissions.InventoryView) && !actor.Has(Permissions.SalesView) && !actor.Has(Permissions.PurchaseView))
            throw new ForbiddenException($"Missing permission '{Permissions.InventoryView}'.");
    }

    private async Task<Dictionary<Guid, string>> VisibleWarehousesAsync(Actor actor, CancellationToken ct)
    {
        var q = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(w => scope.Contains(w.BranchId));
        return await q.ToDictionaryAsync(w => w.Id, w => w.Code, ct);
    }

    /// <summary>Serials by item / warehouse / status / text. Branch-scoped users see serials of their warehouses only.</summary>
    public async Task<Paged<SerialView>> ListAsync(Actor actor, Guid? itemId, Guid? warehouseId, SerialStatus? status, string? search, PageRequest page, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var whs = await VisibleWarehousesAsync(actor, ct);
        var whIds = whs.Keys.ToList();
        var q = db.SerialNumbers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.WarehouseId != null && whIds.Contains(s.WarehouseId.Value));
        if (itemId is { } i) q = q.Where(s => s.ItemId == i);
        if (warehouseId is { } w) q = q.Where(s => s.WarehouseId == w);
        if (status is { } st) q = q.Where(s => s.Status == st);
        if (!string.IsNullOrWhiteSpace(search)) { var t = $"%{search.Trim()}%"; q = q.Where(s => EF.Functions.ILike(s.SerialNo, t)); }
        var total = await q.CountAsync(ct);
        var list = await q.OrderBy(s => s.SerialNo).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SerialView>(await ViewsAsync(list, whs, ct), page.SafePage, page.SafeSize, total);
    }

    /// <summary>Where serial X is and every movement it took part in (oldest first).</summary>
    public async Task<List<SerialHistory>> HistoryAsync(Actor actor, string serialNo, Guid? itemId, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var no = serialNo?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(no)) throw new BusinessRuleException("serial.required", "Enter a serial number.");
        var whs = await VisibleWarehousesAsync(actor, ct);
        var serials = await db.SerialNumbers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.SerialNo == no && (itemId == null || s.ItemId == itemId))
            .OrderBy(s => s.ItemId).ToListAsync(ct);
        var views = await ViewsAsync(serials, whs, ct);
        var result = new List<SerialHistory>();
        foreach (var (s, v) in serials.Zip(views))
        {
            var moves = await (from x in db.StockMovementSerials.AsNoTracking()
                               join m in db.StockMovements.AsNoTracking() on x.MovementId equals m.Id
                               where x.SerialId == s.Id
                               orderby m.Sequence
                               select m).ToListAsync(ct);
            // Branch-scoped users only see movements in their warehouses.
            var rows = moves.Where(m => whs.ContainsKey(m.WarehouseId)).Select(m => new SerialMovementRow(m.Id, m.Sequence, m.MovementDate, m.WarehouseId, whs[m.WarehouseId],
                m.SourceType, m.SourceId, m.SourceNumber, m.Quantity > 0 ? "In" : "Out", m.ReversalOfId is not null)).ToList();
            if (rows.Count == 0 && moves.Count > 0) continue;
            string? note = null;
            if (s.Status == SerialStatus.Out && moves.LastOrDefault() is { SourceType: StockTransferService.Source, Quantity: < 0 } last)
                note = $"Written off as lost in transit on transfer {last.SourceNumber}.";
            result.Add(new SerialHistory(v, rows, note));
        }
        return result;
    }

    private async Task<List<SerialView>> ViewsAsync(List<SerialNumber> list, Dictionary<Guid, string> whs, CancellationToken ct)
    {
        var itemIds = list.Select(s => s.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        return list.Select(s => new SerialView(s.Id, s.ItemId, items[s.ItemId].Code, items[s.ItemId].Name, s.SerialNo, s.Status, s.WarehouseId,
            s.WarehouseId is { } w ? whs.GetValueOrDefault(w) : null, s.UpdatedAt)).ToList();
    }
}
