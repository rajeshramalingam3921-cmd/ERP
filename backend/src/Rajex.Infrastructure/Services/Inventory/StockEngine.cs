using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Inventory;

/// <summary>The document a movement belongs to. Every stock movement names its source.</summary>
public record StockSource(string Type, Guid Id, string? Number, Guid BranchId, DateOnly Date);

/// <summary>Stock coming in at a known value (receipt cost, opening cost, original dispatch cost for returns).</summary>
/// <summary>Serials: one per unit for serial-tracked items; they must be new or out of stock, or in transit when <paramref name="SerialsInTransit"/>.</summary>
public record StockIn(Guid ItemId, Guid WarehouseId, decimal Quantity, decimal Value, string? BatchNo, DateOnly? ExpiryDate, Guid? SourceLineId,
    Guid? RelatedLineId = null, IReadOnlyList<string>? Serials = null, bool SerialsInTransit = false, StockUse Use = StockUse.Unrestricted);

/// <summary>Stock going out; its value is decided by the valuation method. BatchNo empty = first-expiry-first-out.</summary>
/// <summary>Serials: one per unit for serial-tracked items, each in stock in the warehouse; <paramref name="ToTransit"/> marks them in transit instead of out.</summary>
public record StockOut(Guid ItemId, Guid WarehouseId, decimal Quantity, string? BatchNo, Guid? SourceLineId, bool AllowExpired = true,
    IReadOnlyList<string>? Serials = null, bool ToTransit = false, StockUse From = StockUse.Unrestricted);

/// <summary>
/// The only code that changes stock. One instance serves one database transaction: <see cref="LockAsync"/> takes row locks on every
/// item/warehouse balance the operation touches (in a fixed order, so concurrent operations cannot deadlock), then receive, issue
/// and reverse update balances, batches and FIFO layers and append to the movement ledger. Stock never goes negative.
/// </summary>
public class StockEngine(RajexDbContext db)
{
    private readonly Dictionary<(Guid Item, Guid Warehouse), StockBalance> balances = [];
    private readonly Dictionary<Guid, Item> items = [];
    private readonly Dictionary<Guid, Warehouse> warehouses = [];
    private ValuationMethod method;
    private Guid companyId;
    private Guid? userId;

    public ValuationMethod Method => method;

    /// <summary>Locks the balances of all (item, warehouse) pairs the operation will touch. Call once per transaction, inside it.</summary>
    public async Task LockAsync(Guid company, Guid? actingUser, IEnumerable<(Guid Item, Guid Warehouse)> keys, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Stock can only move inside a transaction.");
        if (balances.Count > 0) throw new InvalidOperationException("Stock balances are already locked for this operation.");
        companyId = company; userId = actingUser;
        method = await db.Companies.Where(c => c.Id == company).Select(c => c.InventoryValuationMethod).FirstAsync(ct);
        var list = keys.Distinct().OrderBy(k => k.Item).ThenBy(k => k.Warehouse).ToList();
        var itemIds = list.Select(k => k.Item).Distinct().ToList();
        var whIds = list.Select(k => k.Warehouse).Distinct().ToList();
        foreach (var i in await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.CompanyId == company).ToListAsync(ct)) items[i.Id] = i;
        foreach (var w in await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id) && w.CompanyId == company).ToListAsync(ct)) warehouses[w.Id] = w;
        foreach (var (item, wh) in list)
        {
            if (!items.TryGetValue(item, out var it)) throw new BusinessRuleException("stock.item", "Item not found.");
            if (it.Type != ItemType.Stock) throw new BusinessRuleException("stock.item", $"{it.Code} is a service item and holds no stock.");
            if (!warehouses.ContainsKey(wh)) throw new BusinessRuleException("stock.warehouse", "Warehouse not found.");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO stock_balances (id, company_id, item_id, warehouse_id, quantity, value, updated_at) VALUES ({Guid.NewGuid()}, {company}, {item}, {wh}, 0, 0, {DateTimeOffset.UtcNow}) ON CONFLICT (item_id, warehouse_id) DO NOTHING", ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM stock_balances WHERE item_id = {item} AND warehouse_id = {wh} FOR UPDATE", ct);
        }
        foreach (var b in await db.StockBalances.Where(b => itemIds.Contains(b.ItemId) && whIds.Contains(b.WarehouseId)).ToListAsync(ct))
        {
            if (list.Contains((b.ItemId, b.WarehouseId)))
            {
                await db.Entry(b).ReloadAsync(ct); // the row may have been read before the lock was taken
                balances[(b.ItemId, b.WarehouseId)] = b;
            }
        }
    }

    public Item ItemOf(Guid id) => items[id];

    /// <summary>Unrestricted (usable) quantity of a locked item across the given locked warehouses: quality and blocked stock excluded.</summary>
    public decimal LockedQuantity(Guid item, IEnumerable<Guid> whs) => whs.Sum(w => Balance(item, w).UnrestrictedQuantity);

    /// <summary>The locked balance row, for callers that need its quality or blocked quantity.</summary>
    public StockBalance LockedBalance(Guid item, Guid wh) => Balance(item, wh);

    private static decimal Part(StockBalance b, StockUse use) => use switch
    {
        StockUse.Quality => b.QualityQuantity,
        StockUse.Blocked => b.BlockedQuantity,
        _ => b.UnrestrictedQuantity,
    };

    private static void AddPart(StockBalance b, StockUse use, decimal q)
    {
        if (use == StockUse.Quality) b.QualityQuantity += q;
        else if (use == StockUse.Blocked) b.BlockedQuantity += q;
    }

    private static string PartLabel(StockUse use) => use switch { StockUse.Quality => "in quality inspection", StockUse.Blocked => "blocked", _ => "available" };

    private void RequirePart(StockBalance b, StockUse use, decimal q, Guid item, Guid wh)
    {
        if (!Enum.IsDefined(use)) throw new BusinessRuleException("stock.use", "Unknown stock type.");
        if (q > Part(b, use))
        {
            var extra = use == StockUse.Unrestricted && b.QualityQuantity + b.BlockedQuantity > 0
                ? $" ({b.QualityQuantity:0.###} more is in quality inspection and {b.BlockedQuantity:0.###} is blocked)" : "";
            throw new BusinessRuleException("stock.insufficient", $"Not enough stock of {Label(item, wh)}: {Part(b, use):0.###} {PartLabel(use)}{extra}, {q:0.###} needed.");
        }
    }

    /// <summary>
    /// Moves quantity between stock types inside one balance (quality release, rejection to blocked, release from blocked).
    /// No ledger movement: quantity and value on hand do not change. The caller records the reason (inspection lot, audit).
    /// </summary>
    public void ChangeUse(Guid item, Guid wh, decimal q, StockUse from, StockUse to)
    {
        if (q < 0) throw new BusinessRuleException("stock.quantity", "Quantity must not be negative.");
        if (q == 0 || from == to) return;
        var b = Balance(item, wh);
        RequirePart(b, from, q, item, wh);
        AddPart(b, from, -q);
        AddPart(b, to, q);
        b.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private StockBalance Balance(Guid item, Guid wh) =>
        balances.TryGetValue((item, wh), out var b) ? b : throw new InvalidOperationException("Stock balance was not locked for this operation.");

    private string Label(Guid item, Guid wh) => $"{items[item].Code} in {warehouses[wh].Code}";

    public async Task<StockMovement> ReceiveAsync(StockSource s, StockIn i, CancellationToken ct)
    {
        var item = items[i.ItemId];
        var b = Balance(i.ItemId, i.WarehouseId);
        if (i.Quantity <= 0) throw new BusinessRuleException("stock.quantity", "Quantity received must be positive.");
        if (i.Value < 0) throw new BusinessRuleException("stock.value", "Stock cannot be received at a negative value.");
        var (batch, expiry) = await BatchInAsync(item, i.WarehouseId, i.BatchNo, i.ExpiryDate, i.Quantity, ct);
        if (!Enum.IsDefined(i.Use)) throw new BusinessRuleException("stock.use", "Unknown stock type.");
        b.Quantity += i.Quantity; b.Value += i.Value; AddPart(b, i.Use, i.Quantity); b.UpdatedAt = DateTimeOffset.UtcNow;
        var m = Movement(s, i.ItemId, i.WarehouseId, i.Quantity, i.Value, batch, expiry, i.SourceLineId, b);
        m.RelatedLineId = i.RelatedLineId; m.Use = i.Use;
        db.StockMovements.Add(m);
        if (method == ValuationMethod.Fifo) await AddLayerAsync(m, ct);
        await SerialsInAsync(item, m, i.Serials, i.SerialsInTransit, ct);
        return m;
    }

    /// <summary>Issues stock; a batch-tracked line may be split across batches (one movement each).</summary>
    public async Task<List<StockMovement>> IssueAsync(StockSource s, StockOut o, CancellationToken ct)
    {
        var item = items[o.ItemId];
        var b = Balance(o.ItemId, o.WarehouseId);
        if (o.Quantity <= 0) throw new BusinessRuleException("stock.quantity", "Quantity issued must be positive.");
        RequirePart(b, o.From, o.Quantity, o.ItemId, o.WarehouseId);

        var serials = await SerialsOutAsync(item, o, ct);
        var parts = new List<(string? Batch, DateOnly? Expiry, decimal Qty)>();
        if (item.TrackBatch)
        {
            var batches = (await db.StockBatches.Where(x => x.ItemId == o.ItemId && x.WarehouseId == o.WarehouseId && x.Quantity > 0).ToListAsync(ct))
                .Union(db.StockBatches.Local.Where(x => x.ItemId == o.ItemId && x.WarehouseId == o.WarehouseId)).Distinct().ToList();
            IEnumerable<StockBatch> pick;
            var batchNo = Clean(o.BatchNo);
            if (batchNo is not null)
            {
                var one = batches.FirstOrDefault(x => x.BatchNo == batchNo)
                    ?? throw new BusinessRuleException("stock.batch", $"Batch {batchNo} of {Label(o.ItemId, o.WarehouseId)} has no stock.");
                if (!o.AllowExpired && one.ExpiryDate is { } e && e < s.Date)
                    throw new BusinessRuleException("stock.expired", $"Batch {batchNo} of {item.Code} expired on {e:dd-MM-yyyy}.");
                pick = [one];
            }
            else pick = InventoryRules.Fefo(batches.Where(x => o.AllowExpired || x.ExpiryDate is null || x.ExpiryDate >= s.Date));
            var left = o.Quantity;
            foreach (var x in pick)
            {
                if (left == 0) break;
                var q = Math.Min(left, x.Quantity);
                x.Quantity -= q; left -= q;
                parts.Add((x.BatchNo, x.ExpiryDate, q));
            }
            if (left > 0)
                throw new BusinessRuleException("stock.insufficient", batchNo is not null
                    ? $"Batch {batchNo} of {Label(o.ItemId, o.WarehouseId)} has only {o.Quantity - left:0.###} in stock."
                    : $"Not enough unexpired batch stock of {Label(o.ItemId, o.WarehouseId)}: {o.Quantity - left:0.###} available.");
        }
        else parts.Add((null, null, o.Quantity));

        var result = new List<StockMovement>();
        foreach (var (batch, expiry, q) in parts)
        {
            decimal value;
            var consumptions = new List<LayerTake>();
            if (method == ValuationMethod.Fifo)
            {
                var layers = (await db.StockLayers.Where(l => l.ItemId == o.ItemId && l.WarehouseId == o.WarehouseId && l.RemainingQuantity > 0).ToListAsync(ct))
                    .Union(db.StockLayers.Local.Where(l => l.ItemId == o.ItemId && l.WarehouseId == o.WarehouseId)).Distinct()
                    .OrderBy(l => l.LayerDate).ThenBy(l => l.Sequence).ToList();
                consumptions = InventoryRules.FifoTake(layers.Select(l => new LayerState(l.Id, l.RemainingQuantity, l.RemainingValue)), q);
                var byId = layers.ToDictionary(l => l.Id);
                foreach (var t in consumptions) { byId[t.LayerId].RemainingQuantity -= t.Quantity; byId[t.LayerId].RemainingValue -= t.Value; }
                value = consumptions.Sum(t => t.Value);
            }
            else value = InventoryRules.WeightedAverageIssueValue(b.Quantity, b.Value, q);
            b.Quantity -= q; b.Value -= value; AddPart(b, o.From, -q); b.UpdatedAt = DateTimeOffset.UtcNow;
            var m = Movement(s, o.ItemId, o.WarehouseId, -q, -value, batch, expiry, o.SourceLineId, b);
            m.Use = o.From;
            db.StockMovements.Add(m);
            foreach (var t in consumptions) db.StockLayerConsumptions.Add(new StockLayerConsumption { MovementId = m.Id, LayerId = t.LayerId, Quantity = t.Quantity, Value = t.Value });
            LinkSerials(m, serials, o.ToTransit ? SerialStatus.InTransit : SerialStatus.Out, o.WarehouseId);
            result.Add(m);
        }
        return result;
    }

    /// <summary>
    /// Sends stock back out at the cost it came in on <paramref name="receipt"/> (purchase returns). One batch at most: the receipt's.
    /// Weighted average: the receipt's cost (<paramref name="value"/>) leaves, except that the last units take exactly the remaining value.
    /// FIFO: the receipt's own layer is consumed first at its cost, then the oldest layers. Never below zero, like any issue.
    /// </summary>
    public async Task<StockMovement> ReturnOutAsync(StockSource s, StockOut o, StockMovement receipt, decimal value, Guid? relatedLineId, CancellationToken ct)
    {
        var item = items[o.ItemId];
        var b = Balance(o.ItemId, o.WarehouseId);
        if (o.Quantity <= 0) throw new BusinessRuleException("stock.quantity", "Quantity returned must be positive.");
        RequirePart(b, o.From, o.Quantity, o.ItemId, o.WarehouseId);
        var serials = await SerialsOutAsync(item, o, ct);
        string? batchNo = null; DateOnly? expiry = null;
        if (item.TrackBatch)
        {
            batchNo = Clean(o.BatchNo) ?? throw new BusinessRuleException("stock.batch_required", $"{item.Code} is batch-tracked; name the batch returned.");
            var batch = db.StockBatches.Local.FirstOrDefault(x => x.ItemId == o.ItemId && x.WarehouseId == o.WarehouseId && x.BatchNo == batchNo)
                ?? await db.StockBatches.FirstOrDefaultAsync(x => x.ItemId == o.ItemId && x.WarehouseId == o.WarehouseId && x.BatchNo == batchNo, ct);
            if (batch is null || batch.Quantity < o.Quantity)
                throw new BusinessRuleException("stock.insufficient", $"Batch {batchNo} of {Label(o.ItemId, o.WarehouseId)} has only {batch?.Quantity ?? 0:0.###} in stock.");
            batch.Quantity -= o.Quantity;
            expiry = batch.ExpiryDate;
        }
        var consumptions = new List<LayerTake>();
        decimal outValue;
        if (method == ValuationMethod.Fifo)
        {
            var layers = (await db.StockLayers.Where(l => l.ItemId == o.ItemId && l.WarehouseId == o.WarehouseId && l.RemainingQuantity > 0).ToListAsync(ct))
                .Union(db.StockLayers.Local.Where(l => l.ItemId == o.ItemId && l.WarehouseId == o.WarehouseId && l.RemainingQuantity > 0)).Distinct()
                .OrderBy(l => l.MovementId == receipt.Id ? 0 : 1).ThenBy(l => l.LayerDate).ThenBy(l => l.Sequence).ToList();
            consumptions = InventoryRules.FifoTake(layers.Select(l => new LayerState(l.Id, l.RemainingQuantity, l.RemainingValue)), o.Quantity);
            var byId = layers.ToDictionary(l => l.Id);
            foreach (var t in consumptions) { byId[t.LayerId].RemainingQuantity -= t.Quantity; byId[t.LayerId].RemainingValue -= t.Value; }
            outValue = consumptions.Sum(t => t.Value);
        }
        else outValue = o.Quantity == b.Quantity ? b.Value : Math.Min(PurchaseRules.Money(value), b.Value);
        if (!InventoryRules.IsCoherent(b.Quantity - o.Quantity, b.Value - outValue))
            throw new BusinessRuleException("stock.insufficient", $"Stock of {Label(o.ItemId, o.WarehouseId)} cannot give up {o.Quantity:0.###} worth {outValue:0.00}.");
        b.Quantity -= o.Quantity; b.Value -= outValue; AddPart(b, o.From, -o.Quantity); b.UpdatedAt = DateTimeOffset.UtcNow;
        var m = Movement(s, o.ItemId, o.WarehouseId, -o.Quantity, -outValue, batchNo, expiry, o.SourceLineId, b);
        m.RelatedLineId = relatedLineId; m.Use = o.From;
        db.StockMovements.Add(m);
        LinkSerials(m, serials, SerialStatus.Out, o.WarehouseId);
        foreach (var t in consumptions) db.StockLayerConsumptions.Add(new StockLayerConsumption { MovementId = m.Id, LayerId = t.LayerId, Quantity = t.Quantity, Value = t.Value });
        return m;
    }

    /// <summary>Appends an opposite movement for each original (cancellation). A receipt whose stock has since been used cannot be reversed.</summary>
    public async Task<List<StockMovement>> ReverseAsync(IReadOnlyList<StockMovement> originals, DateOnly date, CancellationToken ct)
    {
        var ids = originals.Select(m => m.Id).ToList();
        if (await db.StockMovements.AnyAsync(m => m.ReversalOfId != null && ids.Contains(m.ReversalOfId.Value), ct))
            throw new BusinessRuleException("stock.already_reversed", "These stock movements have already been reversed.");
        var result = new List<StockMovement>();
        var linked = await (from x in db.StockMovementSerials.AsNoTracking() where ids.Contains(x.MovementId) select x).ToListAsync(ct);
        var serialRows = await LockSerialsAsync(linked.Select(x => x.SerialId).Distinct().ToList(), ct);
        foreach (var o in originals.OrderByDescending(m => m.Quantity)) // take inward stock back out first
        {
            var item = items[o.ItemId];
            var mine = linked.Where(x => x.MovementId == o.Id).Select(x => serialRows[x.SerialId]).ToList();
            var b = Balance(o.ItemId, o.WarehouseId);
            var s = new StockSource(o.SourceType, o.SourceId, o.SourceNumber, o.BranchId, date);
            if (o.Quantity > 0)
            {
                var q = o.Quantity; var v = o.Value;
                if (method == ValuationMethod.Fifo)
                {
                    var layer = await db.StockLayers.FirstAsync(l => l.MovementId == o.Id, ct);
                    if (layer.RemainingQuantity != layer.Quantity)
                        throw new BusinessRuleException("stock.reversal_blocked", $"{q:0.###} of {Label(o.ItemId, o.WarehouseId)} from {o.SourceNumber} has already been used; record a stock adjustment instead.");
                    layer.RemainingQuantity = 0; layer.RemainingValue = 0;
                }
                if (!InventoryRules.IsCoherent(b.Quantity - q, b.Value - v))
                    throw new BusinessRuleException("stock.reversal_blocked", $"Stock of {Label(o.ItemId, o.WarehouseId)} has moved since {o.SourceNumber}; reversing it would leave {b.Quantity - q:0.###} units worth {b.Value - v:0.00}. Record a stock adjustment instead.");
                if (item.TrackBatch && o.BatchNo is not null)
                {
                    var batch = await db.StockBatches.FirstAsync(x => x.ItemId == o.ItemId && x.WarehouseId == o.WarehouseId && x.BatchNo == o.BatchNo, ct);
                    if (batch.Quantity < q) throw new BusinessRuleException("stock.reversal_blocked", $"Batch {o.BatchNo} of {item.Code} has only {batch.Quantity:0.###} left.");
                    batch.Quantity -= q;
                }
                foreach (var sn in mine.Where(x => x.Status != SerialStatus.InStock || x.WarehouseId != o.WarehouseId))
                    throw new BusinessRuleException("stock.reversal_blocked", $"Serial {sn.SerialNo} of {item.Code} is no longer in {warehouses[o.WarehouseId].Code}; it cannot be taken back out.");
                if (q > Part(b, o.Use))
                    throw new BusinessRuleException("stock.reversal_blocked", o.Use == StockUse.Quality
                        ? $"{q:0.###} of {Label(o.ItemId, o.WarehouseId)} from {o.SourceNumber} is no longer in quality inspection (a usage decision was taken); it cannot be reversed."
                        : $"Only {Part(b, o.Use):0.###} of {Label(o.ItemId, o.WarehouseId)} is {PartLabel(o.Use)}; reversing {o.SourceNumber} needs {q:0.###}. Record a stock adjustment instead.");
                b.Quantity -= q; b.Value -= v; AddPart(b, o.Use, -q);
                var m = Movement(s, o.ItemId, o.WarehouseId, -q, -v, o.BatchNo, o.ExpiryDate, o.SourceLineId, b);
                m.ReversalOfId = o.Id; m.RelatedLineId = o.RelatedLineId; m.Use = o.Use;
                db.StockMovements.Add(m); result.Add(m);
                LinkSerials(m, mine, SerialStatus.Out, o.WarehouseId);
            }
            else
            {
                var q = -o.Quantity; var v = -o.Value;
                if (method == ValuationMethod.Fifo)
                {
                    var taken = await db.StockLayerConsumptions.AsNoTracking().Where(c => c.MovementId == o.Id).ToListAsync(ct);
                    var layerIds = taken.Select(c => c.LayerId).ToList();
                    var layers = await db.StockLayers.Where(l => layerIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
                    foreach (var c in taken) { layers[c.LayerId].RemainingQuantity += c.Quantity; layers[c.LayerId].RemainingValue += c.Value; }
                }
                if (item.TrackBatch && o.BatchNo is not null) await BatchInAsync(item, o.WarehouseId, o.BatchNo, o.ExpiryDate, q, ct);
                foreach (var sn in mine.Where(x => x.Status == SerialStatus.InStock))
                    throw new BusinessRuleException("stock.reversal_blocked", $"Serial {sn.SerialNo} of {item.Code} is in stock again; this issue cannot be reversed.");
                b.Quantity += q; b.Value += v; AddPart(b, o.Use, q);
                var m = Movement(s, o.ItemId, o.WarehouseId, q, v, o.BatchNo, o.ExpiryDate, o.SourceLineId, b);
                m.ReversalOfId = o.Id; m.RelatedLineId = o.RelatedLineId; m.Use = o.Use;
                db.StockMovements.Add(m); result.Add(m);
                LinkSerials(m, mine, SerialStatus.InStock, o.WarehouseId);
            }
            b.UpdatedAt = DateTimeOffset.UtcNow;
        }
        return result;
    }

    /// <summary>Movements of a document that have not been reversed yet.</summary>
    public async Task<List<StockMovement>> OpenMovementsAsync(Guid company, string sourceType, Guid sourceId, CancellationToken ct) =>
        await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == company && m.SourceType == sourceType && m.SourceId == sourceId && m.ReversalOfId == null
                        && !db.StockMovements.Any(r => r.ReversalOfId == m.Id))
            .OrderBy(m => m.Sequence).ToListAsync(ct);

    // ------------------------------------------------------------------ landed cost revaluation

    /// <summary>
    /// Adds value to stock on hand without changing its quantity (landed cost). Weighted average: the balance value grows, so later
    /// issues carry it. FIFO: the value goes onto the layer created by <paramref name="receiptMovementId"/>, which must still hold stock.
    /// Appends a zero-quantity movement carrying the value.
    /// </summary>
    public async Task<StockMovement> RevalueAsync(StockSource s, Guid itemId, Guid wh, decimal value, Guid? sourceLineId, Guid receiptMovementId, CancellationToken ct)
    {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
        var b = Balance(itemId, wh);
        if (b.Quantity <= 0) throw new BusinessRuleException("landed_cost.no_stock", $"{Label(itemId, wh)} has no stock left to carry the landed cost.");
        if (method == ValuationMethod.Fifo)
        {
            var layer = await db.StockLayers.FirstOrDefaultAsync(l => l.MovementId == receiptMovementId, ct)
                ?? throw new BusinessRuleException("landed_cost.layer", $"The receipt layer of {Label(itemId, wh)} was not found.");
            if (layer.RemainingQuantity <= 0) throw new BusinessRuleException("landed_cost.no_stock", $"The received stock of {Label(itemId, wh)} has all been issued.");
            layer.RemainingValue += value;
        }
        b.Value += value; b.UpdatedAt = DateTimeOffset.UtcNow;
        var m = Movement(s, itemId, wh, 0, value, null, null, sourceLineId, b);
        m.RelatedLineId = receiptMovementId;
        db.StockMovements.Add(m);
        return m;
    }

    /// <summary>
    /// Takes a landed-cost revaluation back out. Allowed only while nothing else has moved for that item in that warehouse since,
    /// so the exact value is still there to remove.
    /// </summary>
    public async Task<StockMovement> ReverseRevaluationAsync(StockMovement o, DateOnly date, CancellationToken ct)
    {
        if (o.Quantity != 0 || o.Value <= 0) throw new InvalidOperationException("Not a revaluation movement.");
        if (await db.StockMovements.AnyAsync(m => m.ReversalOfId == o.Id, ct))
            throw new BusinessRuleException("stock.already_reversed", "This revaluation has already been reversed.");
        if (await db.StockMovements.AnyAsync(m => m.ItemId == o.ItemId && m.WarehouseId == o.WarehouseId && m.Sequence > o.Sequence
                                                  && !(m.SourceType == o.SourceType && m.SourceId == o.SourceId), ct))
            throw new BusinessRuleException("landed_cost.stock_moved", $"{Label(o.ItemId, o.WarehouseId)} has moved since the landed cost was posted; it can no longer be reversed exactly.");
        var b = Balance(o.ItemId, o.WarehouseId);
        if (!InventoryRules.IsCoherent(b.Quantity, b.Value - o.Value)) throw new BusinessRuleException("landed_cost.stock_moved", $"Stock of {Label(o.ItemId, o.WarehouseId)} no longer carries this landed cost.");
        if (method == ValuationMethod.Fifo && o.RelatedLineId is { } rm)
        {
            var layer = await db.StockLayers.FirstAsync(l => l.MovementId == rm, ct);
            if (layer.RemainingValue < o.Value) throw new BusinessRuleException("landed_cost.stock_moved", $"Stock of {Label(o.ItemId, o.WarehouseId)} no longer carries this landed cost.");
            layer.RemainingValue -= o.Value;
        }
        b.Value -= o.Value; b.UpdatedAt = DateTimeOffset.UtcNow;
        var m = Movement(new StockSource(o.SourceType, o.SourceId, o.SourceNumber, o.BranchId, date), o.ItemId, o.WarehouseId, 0, -o.Value, null, null, o.SourceLineId, b);
        m.ReversalOfId = o.Id; m.RelatedLineId = o.RelatedLineId;
        db.StockMovements.Add(m);
        return m;
    }

    // ------------------------------------------------------------------ serial numbers

    /// <summary>Locks serial rows (in id order) for update and returns them by id.</summary>
    private async Task<Dictionary<Guid, SerialNumber>> LockSerialsAsync(List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var arr = ids.OrderBy(x => x).ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM serial_numbers WHERE id = ANY({arr}) ORDER BY id FOR UPDATE", ct);
        var rows = await db.SerialNumbers.Where(x => ids.Contains(x.Id)).ToListAsync(ct);
        // Refresh rows read before the lock, but keep changes this transaction has already made (e.g. a serial issued earlier in the same document).
        foreach (var r in rows.Where(r => db.Entry(r).State == EntityState.Unchanged)) await db.Entry(r).ReloadAsync(ct);
        return rows.ToDictionary(r => r.Id);
    }

    private async Task<Dictionary<string, SerialNumber>> LockSerialsAsync(Guid itemId, IReadOnlyList<string> serials, CancellationToken ct)
    {
        var arr = serials.ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM serial_numbers WHERE company_id = {companyId} AND item_id = {itemId} AND serial_no = ANY({arr}) ORDER BY id FOR UPDATE", ct);
        var rows = await db.SerialNumbers.Where(x => x.CompanyId == companyId && x.ItemId == itemId && arr.Contains(x.SerialNo)).ToListAsync(ct);
        // Refresh rows read before the lock, but keep changes this transaction has already made (e.g. a serial issued earlier in the same document).
        foreach (var r in rows.Where(r => db.Entry(r).State == EntityState.Unchanged)) await db.Entry(r).ReloadAsync(ct);
        foreach (var r in db.SerialNumbers.Local.Where(x => x.ItemId == itemId && arr.Contains(x.SerialNo) && !rows.Contains(x))) rows.Add(r);
        return rows.ToDictionary(r => r.SerialNo);
    }

    private async Task SerialsInAsync(Item item, StockMovement m, IReadOnlyList<string>? serials, bool inTransit, CancellationToken ct)
    {
        if (!item.TrackSerial)
        {
            if (serials is { Count: > 0 }) throw new BusinessRuleException("serial.not_tracked", $"{item.Code} is not serial-tracked; leave the serials empty.");
            return;
        }
        var list = InventoryRules.NormalizeSerials(serials, item.Code, 1);
        if (decimal.Truncate(m.Quantity) != m.Quantity || list.Count != m.Quantity)
            throw new BusinessRuleException("serial.count", $"{item.Code} is serial-tracked; enter exactly one serial per unit ({m.Quantity:0.###} needed, {list.Count} given).");
        var existing = await LockSerialsAsync(item.Id, list, ct);
        var rows = new List<SerialNumber>();
        foreach (var no in list)
        {
            if (existing.TryGetValue(no, out var sn))
            {
                if (inTransit ? sn.Status != SerialStatus.InTransit : sn.Status != SerialStatus.Out)
                    throw new BusinessRuleException("serial.exists", sn.Status == SerialStatus.InStock
                        ? $"Serial {no} of {item.Code} is already in stock{(sn.WarehouseId is { } w && warehouses.TryGetValue(w, out var wh) ? $" in {wh.Code}" : "")}."
                        : $"Serial {no} of {item.Code} is {(sn.Status == SerialStatus.InTransit ? "in transit" : "not in transit")}.");
            }
            else
            {
                if (inTransit) throw new BusinessRuleException("serial.not_found", $"Serial {no} of {item.Code} is not in transit.");
                sn = new SerialNumber { CompanyId = companyId, ItemId = item.Id, SerialNo = no, CreatedAt = DateTimeOffset.UtcNow };
                db.SerialNumbers.Add(sn);
            }
            rows.Add(sn);
        }
        LinkSerials(m, rows, SerialStatus.InStock, m.WarehouseId);
    }

    private async Task<List<SerialNumber>> SerialsOutAsync(Item item, StockOut o, CancellationToken ct)
    {
        if (!item.TrackSerial)
        {
            if (o.Serials is { Count: > 0 }) throw new BusinessRuleException("serial.not_tracked", $"{item.Code} is not serial-tracked; leave the serials empty.");
            return [];
        }
        var list = InventoryRules.NormalizeSerials(o.Serials, item.Code, 1);
        if (decimal.Truncate(o.Quantity) != o.Quantity || list.Count != o.Quantity)
            throw new BusinessRuleException("serial.count", $"{item.Code} is serial-tracked; pick exactly one in-stock serial per unit ({o.Quantity:0.###} needed, {list.Count} given).");
        var existing = await LockSerialsAsync(item.Id, list, ct);
        var rows = new List<SerialNumber>();
        foreach (var no in list)
        {
            if (!existing.TryGetValue(no, out var sn) || sn.Status != SerialStatus.InStock || sn.WarehouseId != o.WarehouseId)
                throw new BusinessRuleException("serial.not_in_stock", $"Serial {no} of {item.Code} is not in stock in {warehouses[o.WarehouseId].Code}.");
            rows.Add(sn);
        }
        return rows;
    }

    private void LinkSerials(StockMovement m, IEnumerable<SerialNumber> serials, SerialStatus status, Guid warehouseId)
    {
        foreach (var sn in serials)
        {
            sn.Status = status; sn.WarehouseId = warehouseId; sn.LastMovementId = m.Id; sn.UpdatedAt = DateTimeOffset.UtcNow;
            db.StockMovementSerials.Add(new StockMovementSerial { MovementId = m.Id, SerialId = sn.Id });
        }
    }

    private async Task<(string? Batch, DateOnly? Expiry)> BatchInAsync(Item item, Guid wh, string? batchNo, DateOnly? expiry, decimal qty, CancellationToken ct)
    {
        if (!item.TrackBatch) return (null, null);
        var no = Clean(batchNo) ?? throw new BusinessRuleException("stock.batch_required", $"{item.Code} is batch-tracked; enter a batch number.");
        var batch = db.StockBatches.Local.FirstOrDefault(x => x.ItemId == item.Id && x.WarehouseId == wh && x.BatchNo == no)
            ?? await db.StockBatches.FirstOrDefaultAsync(x => x.ItemId == item.Id && x.WarehouseId == wh && x.BatchNo == no, ct);
        if (batch is null)
        {
            // The same batch keeps the same expiry wherever it is stored.
            expiry ??= await db.StockBatches.Where(x => x.ItemId == item.Id && x.BatchNo == no).Select(x => x.ExpiryDate).FirstOrDefaultAsync(ct);
            if (item.TrackExpiry && expiry is null) throw new BusinessRuleException("stock.expiry_required", $"{item.Code} tracks expiry; enter the expiry date of batch {no}.");
            batch = new StockBatch { CompanyId = companyId, ItemId = item.Id, WarehouseId = wh, BatchNo = no, ExpiryDate = item.TrackExpiry ? expiry : null };
            db.StockBatches.Add(batch);
        }
        else if (expiry is not null && batch.ExpiryDate is not null && expiry != batch.ExpiryDate)
            throw new BusinessRuleException("stock.expiry_mismatch", $"Batch {no} of {item.Code} already has expiry {batch.ExpiryDate:dd-MM-yyyy}.");
        batch.Quantity += qty;
        return (batch.BatchNo, batch.ExpiryDate);
    }

    private async Task AddLayerAsync(StockMovement m, CancellationToken ct)
    {
        var local = db.StockLayers.Local.Where(l => l.ItemId == m.ItemId && l.WarehouseId == m.WarehouseId).Select(l => l.Sequence).DefaultIfEmpty(0).Max();
        var stored = await db.StockLayers.Where(l => l.ItemId == m.ItemId && l.WarehouseId == m.WarehouseId).MaxAsync(l => (long?)l.Sequence, ct) ?? 0;
        db.StockLayers.Add(new StockLayer
        {
            CompanyId = companyId, ItemId = m.ItemId, WarehouseId = m.WarehouseId, MovementId = m.Id, LayerDate = m.MovementDate,
            Sequence = Math.Max(local, stored) + 1, Quantity = m.Quantity, Value = m.Value, RemainingQuantity = m.Quantity, RemainingValue = m.Value,
        });
    }

    private StockMovement Movement(StockSource s, Guid item, Guid wh, decimal qty, decimal value, string? batch, DateOnly? expiry, Guid? line, StockBalance b) => new()
    {
        CompanyId = companyId, BranchId = s.BranchId, ItemId = item, WarehouseId = wh, MovementDate = s.Date, Quantity = qty,
        UnitCost = InventoryRules.UnitCost(value, qty), Value = PurchaseRules.Money(value), BatchNo = batch, ExpiryDate = expiry,
        SourceType = s.Type, SourceId = s.Id, SourceLineId = line, SourceNumber = s.Number,
        BalanceQuantity = b.Quantity, BalanceValue = b.Value, CreatedAt = DateTimeOffset.UtcNow, CreatedBy = userId,
    };

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();
}
