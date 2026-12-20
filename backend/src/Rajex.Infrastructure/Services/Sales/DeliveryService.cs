using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record DeliveryLineInput(Guid SalesOrderLineId, decimal Quantity, [MaxLength(40)] string? BatchNo = null, [MaxLength(10000)] List<string>? SerialNos = null);
/// <summary>WarehouseId is required when the challan has stock items: the goods are issued from it at dispatch.</summary>
public record DeliveryInput(Guid SalesOrderId, DateOnly DeliveryDate, [MaxLength(1000)] string? ShippingAddress, [MaxLength(100)] string? Transporter,
    [MaxLength(20)] string? VehicleNumber, [MaxLength(50)] string? TrackingNumber, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<DeliveryLineInput> Lines, Guid? WarehouseId = null);
public record ConfirmDeliveryBody(DateOnly DeliveredOn, [MaxLength(100)] string? ReceivedBy);

public record DeliveryLineView(Guid Id, int LineNo, Guid SalesOrderLineId, string Description, string? HsnCode, string Uom, decimal Quantity,
    decimal InvoicedQuantity, decimal Rate, decimal DiscountPercent, decimal GstRate, Guid? ItemId, string? BatchNo, decimal CostValue,
    decimal UnitFactor = 1, IReadOnlyList<string>? SerialNos = null);
public record DeliveryView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, Guid SalesOrderId, string? SalesOrderNumber,
    DateOnly DeliveryDate, DeliveryStatus Status, string? ShippingAddress, string? Transporter, string? VehicleNumber, string? TrackingNumber,
    DateTimeOffset? DispatchedAt, DateOnly? DeliveredOn, string? ReceivedBy, string? Notes, Guid? CreatedBy, DateTimeOffset CreatedAt,
    bool FullyInvoiced, Guid? WarehouseId, string? WarehouseCode, Guid? JournalId, IReadOnlyList<DeliveryLineView> Lines);

/// <summary>
/// Delivery challans record what left the premises. At dispatch, stock items are issued from the challan's warehouse at their
/// carrying cost (weighted average or FIFO) and a cost-of-goods-sold journal is posted: Dr COGS / Cr Inventory.
/// </summary>
public class DeliveryService(RajexDbContext db, SalesSupport support, InventorySupport inventory, StockEngine stock, JournalService journals, AuditWriter audit,
    StockReservationService reservations, PickingService picking)
{
    public const string DocType = "DELIVERY_CHALLAN";
    public const string Prefix = "DC";
    public const string Source = "Delivery";

    public async Task<Paged<DeliveryView>> ListAsync(Actor actor, DeliveryStatus? status, Guid? customerId, Guid? salesOrderId, bool? uninvoiced, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.Deliveries.AsNoTracking().Include(x => x.Lines).Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (status is { } s) q = q.Where(x => x.Status == s);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        if (salesOrderId is { } so) q = q.Where(x => x.SalesOrderId == so);
        if (uninvoiced == true)
            q = q.Where(x => (x.Status == DeliveryStatus.Dispatched || x.Status == DeliveryStatus.Delivered) && x.Lines.Any(l => l.InvoicedQuantity < l.Quantity));
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.DeliveryDate).ThenByDescending(x => x.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<DeliveryView>(await ViewsAsync(actor, items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<DeliveryView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var x = await db.Deliveries.AsNoTracking().Include(q => q.Lines).FirstOrDefaultAsync(q => q.Id == id && q.CompanyId == actor.CompanyId, ct);
        if (x is null || !actor.CanAccessBranch(x.BranchId)) throw new NotFoundException("Delivery not found.");
        return (await ViewsAsync(actor, [x], ct))[0];
    }

    public async Task<(DeliveryView View, bool Replayed)> CreateAsync(Actor actor, DeliveryInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        if (key is not null && await db.Deliveries.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync(actor, [existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = new Delivery { CompanyId = actor.CompanyId, Status = DeliveryStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, d, input, ct);
        d.Number = await support.NumberAsync(actor.CompanyId, d.BranchId, d.DeliveryDate, DocType, Prefix, ct);
        db.Deliveries.Add(d);
        audit.Add(actor.CompanyId, "delivery.created", nameof(Delivery), d.Id, new { d.Number, d.SalesOrderId });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.Deliveries.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync(actor, [winner], ct))[0], true);
        }
        return ((await ViewsAsync(actor, [d], ct))[0], false);
    }

    public async Task<DeliveryView> UpdateAsync(Actor actor, Guid id, DeliveryInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, id, ct);
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("delivery.not_editable", $"A {d.Status} delivery cannot be edited.");
        if (input.SalesOrderId != d.SalesOrderId) throw new BusinessRuleException("delivery.order", "The sales order of a delivery cannot change.");
        await picking.EnsureEditableAsync(d.Id, ct);
        db.DeliveryLines.RemoveRange(d.Lines);
        await db.SaveChangesAsync(ct);
        d.Lines.Clear();
        await ApplyAsync(actor, d, input, ct);
        // New lines carry preset keys: add them explicitly, or EF treats them as existing rows to update (and reports a concurrency conflict).
        foreach (var l in d.Lines) db.Entry(l).State = EntityState.Added;
        audit.Add(actor.CompanyId, "delivery.updated", nameof(Delivery), d.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [d], ct))[0];
    }

    /// <summary>Dispatch: quantities are checked against the open order quantity under a lock on the order, then counted as delivered.</summary>
    public async Task<DeliveryView> DispatchAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, id, ct);
        if (d.Status is DeliveryStatus.Dispatched or DeliveryStatus.Delivered) return (await ViewsAsync(actor, [d], ct))[0];
        if (d.Status != DeliveryStatus.Draft) throw new BusinessRuleException("delivery.state", $"Only drafts can be dispatched (current: {d.Status}).");
        await picking.EnsureDispatchableAsync(d, ct);
        await support.LockAsync("sales_orders", d.SalesOrderId, ct);
        var so = await db.SalesOrders.Include(o => o.Lines).FirstAsync(o => o.Id == d.SalesOrderId, ct);
        if (so.Status != SalesOrderStatus.Approved) throw new BusinessRuleException("delivery.order_status", $"Sales order {so.Number} is {so.Status}; only approved orders can be delivered.");
        var soLines = so.Lines.ToDictionary(l => l.Id);
        foreach (var g in d.Lines.GroupBy(l => l.SalesOrderLineId))
        {
            var sl = soLines[g.Key];
            var qty = g.Sum(l => l.Quantity);
            if (sl.DeliveredQuantity + qty > sl.Quantity)
                throw new BusinessRuleException("delivery.over_delivery", $"Order {so.Number} line {sl.LineNo}: only {sl.Quantity - sl.DeliveredQuantity:0.###} remains to be delivered.");
            sl.DeliveredQuantity += qty;
        }
        await IssueStockAsync(actor, d, so, soLines, ct);
        d.Status = DeliveryStatus.Dispatched; d.DispatchedAt = DateTimeOffset.UtcNow; d.SubmittedBy = actor.UserId; d.SubmittedAt = d.DispatchedAt;
        audit.Add(actor.CompanyId, "delivery.dispatched", nameof(Delivery), d.Id, new { d.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [d], ct))[0];
    }

    /// <summary>Proof of delivery: date received and by whom.</summary>
    public async Task<DeliveryView> ConfirmAsync(Actor actor, Guid id, ConfirmDeliveryBody body, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, id, ct);
        if (d.Status != DeliveryStatus.Dispatched) throw new BusinessRuleException("delivery.state", $"Only dispatched deliveries can be confirmed (current: {d.Status}).");
        if (body.DeliveredOn < d.DeliveryDate) throw new BusinessRuleException("delivery.dates", "Delivered-on cannot be before the dispatch date.");
        d.Status = DeliveryStatus.Delivered; d.DeliveredOn = body.DeliveredOn; d.ReceivedBy = SalesSupport.Clean(body.ReceivedBy, 100);
        audit.Add(actor.CompanyId, "delivery.delivered", nameof(Delivery), d.Id, new { d.DeliveredOn, d.ReceivedBy });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [d], ct))[0];
    }

    /// <summary>Drafts are cancelled; a dispatched delivery that has not been invoiced is cancelled (goods returned) and the order re-opened.</summary>
    public async Task<DeliveryView> CancelAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var d = await LockAsync(actor, id, ct);
        if (d.Status == DeliveryStatus.Cancelled) return (await ViewsAsync(actor, [d], ct))[0];
        if (await db.ShipmentDeliveries.AnyAsync(x => x.DeliveryId == d.Id && x.Active, ct))
            throw new BusinessRuleException("delivery.on_shipment", "This delivery is on a shipment; take it off the shipment or cancel the shipment first.");
        if (d.Status == DeliveryStatus.Draft)
        {
            actor.Require(Permissions.SalesDeliver);
            await picking.CancelForDeliveryAsync(actor, d.Id, ct);
            d.Status = DeliveryStatus.Cancelled;
            audit.Add(actor.CompanyId, "delivery.cancelled", nameof(Delivery), d.Id);
        }
        else
        {
            actor.Require(Permissions.SalesApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("delivery.reason_required", "A reason is required to cancel a dispatched delivery.");
            var lineIds = d.Lines.Select(l => l.Id).ToList();
            if (d.Lines.Any(l => l.InvoicedQuantity > 0) || await db.SalesInvoiceLines.AnyAsync(l => l.DeliveryLineId != null && lineIds.Contains(l.DeliveryLineId.Value) &&
                    db.SalesInvoices.Any(i => i.Id == l.SalesInvoiceId && i.Status != SalesInvoiceStatus.Cancelled), ct))
                throw new BusinessRuleException("delivery.invoiced", "This delivery has been invoiced; cancel the invoice first (or issue a credit note for a return).");
            await support.LockAsync("sales_orders", d.SalesOrderId, ct);
            var soLines = await db.SalesOrderLines.Where(l => l.SalesOrderId == d.SalesOrderId).ToDictionaryAsync(l => l.Id, ct);
            foreach (var l in d.Lines) soLines[l.SalesOrderLineId].DeliveredQuantity -= l.Quantity;

            // Goods come back into stock at the cost they left with; the cost journal is reversed.
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, d.Id, ct);
            if (moved.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
                await stock.ReverseAsync(moved, d.DeliveryDate, ct);
                if (await reservations.EnabledAsync(actor.CompanyId, ct)
                    && await db.SalesOrders.AnyAsync(o => o.Id == d.SalesOrderId && o.Status == SalesOrderStatus.Approved, ct))
                    foreach (var l in d.Lines.Where(x => moved.Any(m => m.SourceLineId == x.Id)))
                        StockReservationService.Restore(soLines[l.SalesOrderLineId], -moved.Where(m => m.SourceLineId == l.Id).Sum(m => m.Quantity));
            }
            if (d.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, d.DeliveryDate, $"Delivery {d.Number} cancelled: {reason.Trim()}", ct);
            d.Status = DeliveryStatus.Cancelled;
            audit.Add(actor.CompanyId, "delivery.cancelled", nameof(Delivery), d.Id, new { reason });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [d], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, Delivery d, DeliveryInput input, CancellationToken ct)
    {
        var so = await db.SalesOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == input.SalesOrderId && o.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("delivery.order", "Sales order not found.");
        await support.BranchAsync(actor, so.BranchId, ct);
        if (so.Status != SalesOrderStatus.Approved) throw new BusinessRuleException("delivery.order_status", $"Sales order {so.Number} is {so.Status}; only approved orders can be delivered.");
        if (input.DeliveryDate < so.OrderDate) throw new BusinessRuleException("delivery.dates", "The delivery date cannot be before the order date.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("delivery.lines", "Add at least one line.");
        var customer = await support.CustomerAsync(actor.CompanyId, so.CustomerId, requireActive: false, ct);
        var soLines = so.Lines.ToDictionary(l => l.Id);
        var items = await inventory.ItemsAsync(actor.CompanyId, so.Lines.Select(l => l.ItemId), requireActive: false, ct);
        bool IsStock(Guid soLineId) => soLines.TryGetValue(soLineId, out var x) && x.ItemId is { } i && items[i].IsStock;
        if (input.Lines.Any(l => IsStock(l.SalesOrderLineId)))
        {
            if (input.WarehouseId is not { } wid) throw new BusinessRuleException("delivery.warehouse", "Choose the warehouse the goods are dispatched from.");
            d.WarehouseId = (await inventory.WarehouseAsync(actor, wid, so.BranchId, ct)).Id;
        }
        else d.WarehouseId = null;
        d.BranchId = so.BranchId; d.CustomerId = so.CustomerId; d.SalesOrderId = so.Id; d.DeliveryDate = input.DeliveryDate;
        d.ShippingAddress = SalesSupport.Clean(input.ShippingAddress, 1000) ?? customer.ShippingAddress ?? customer.BillingAddress;
        d.Transporter = SalesSupport.Clean(input.Transporter, 100); d.VehicleNumber = SalesSupport.Clean(input.VehicleNumber, 20)?.ToUpperInvariant();
        d.TrackingNumber = SalesSupport.Clean(input.TrackingNumber, 50); d.Notes = SalesSupport.Clean(input.Notes, 1000);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!soLines.TryGetValue(l.SalesOrderLineId, out var sl)) throw new BusinessRuleException("delivery.order_line", $"Line {n}: not a line of order {so.Number}.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            if (l.Quantity > sl.Quantity - sl.DeliveredQuantity)
                throw new BusinessRuleException("delivery.over_delivery", $"Line {n}: only {sl.Quantity - sl.DeliveredQuantity:0.###} remains to be delivered.");
            var item = sl.ItemId is { } iid ? items[iid] : null;
            var serials = InventorySupport.Serials(item, l.SerialNos, n);
            if (item is { IsStock: true })
            {
                var stockQty = item.StockQuantity(l.Quantity, sl.Uom, sl.UnitFactor, n);
                if (item.Item.TrackSerial) Rajex.Domain.Inventory.InventoryRules.RequireSerialCount(serials, stockQty, item.Item.Code, n);
            }
            d.Lines.Add(new DeliveryLine
            {
                DeliveryId = d.Id, SalesOrderLineId = sl.Id, LineNo = n, Quantity = l.Quantity,
                BatchNo = item is { IsStock: true, Item.TrackBatch: true } ? InventorySupport.Batch(l.BatchNo) : null, SerialNos = serials,
            });
        }
    }

    /// <summary>Issues stock items at cost and posts Dr COGS / Cr Inventory, one line per ledger.</summary>
    private async Task IssueStockAsync(Actor actor, Delivery d, SalesOrder so, Dictionary<Guid, SalesOrderLine> soLines, CancellationToken ct)
    {
        var items = await inventory.ItemsAsync(actor.CompanyId, soLines.Values.Select(l => l.ItemId), requireActive: false, ct);
        var stockLines = d.Lines.Where(l => soLines[l.SalesOrderLineId].ItemId is { } i && items[i].IsStock).OrderBy(l => l.LineNo).ToList();
        if (stockLines.Count == 0) return;
        if (d.WarehouseId is not { } wh) throw new BusinessRuleException("delivery.warehouse", "Choose the warehouse the goods are dispatched from.");
        var w = await db.Warehouses.AsNoTracking().FirstAsync(x => x.Id == wh, ct);
        if (!w.IsActive) throw new BusinessRuleException("warehouse.inactive", $"Warehouse {w.Code} is inactive.");
        var hard = await reservations.EnabledAsync(actor.CompanyId, ct);
        var stockItemIds = stockLines.Select(l => soLines[l.SalesOrderLineId].ItemId!.Value).Distinct().ToList();
        var keys = stockLines.Select(l => (soLines[l.SalesOrderLineId].ItemId!.Value, wh)).ToList();
        // Hard reservations are branch-wide: lock the items in every warehouse of the branch so concurrent dispatches see one picture.
        if (hard) keys.AddRange(await reservations.BranchKeysAsync(actor.CompanyId, d.BranchId, stockItemIds, ct));
        await stock.LockAsync(actor.CompanyId, actor.UserId, keys, ct);
        decimal StockQty(DeliveryLine l) => Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, soLines[l.SalesOrderLineId].UnitFactor);
        if (hard)
            await reservations.CheckDispatchAsync(so,
                stockLines.GroupBy(l => soLines[l.SalesOrderLineId].ItemId!.Value).ToDictionary(g => g.Key, g => g.Sum(StockQty)),
                stockLines.GroupBy(l => l.SalesOrderLineId).ToDictionary(g => g.Key, g => g.Sum(StockQty)),
                stock, stockItemIds.ToDictionary(i => i, i => items[i].Item.Code), ct);
        var source = new StockSource(Source, d.Id, d.Number, d.BranchId, d.DeliveryDate);
        var cogs = new Dictionary<Guid, decimal>();
        var inv = new Dictionary<Guid, decimal>();
        foreach (var l in stockLines)
        {
            var item = items[soLines[l.SalesOrderLineId].ItemId!.Value].Item;
            var moves = await stock.IssueAsync(source, new StockOut(item.Id, wh, StockQty(l), l.BatchNo, l.Id, AllowExpired: false, Serials: l.SerialNos), ct);
            l.CostValue = -moves.Sum(m => m.Value);
            cogs[item.CogsAccountId!.Value] = cogs.GetValueOrDefault(item.CogsAccountId!.Value) + l.CostValue;
            inv[item.InventoryAccountId!.Value] = inv.GetValueOrDefault(item.InventoryAccountId!.Value) + l.CostValue;
        }
        var total = cogs.Values.Sum();
        if (total == 0) return;
        var lines = cogs.Where(x => x.Value != 0).Select(x => new JournalLineInput(x.Key, x.Value, 0, $"Cost of goods dispatched {d.Number}"))
            .Concat(inv.Where(x => x.Value != 0).Select(x => new JournalLineInput(x.Key, 0, x.Value, $"Stock issued from {w.Code}"))).ToList();
        var j = await journals.PostSystemJournalAsync(actor, d.BranchId, d.DeliveryDate, $"Cost of goods dispatched on {d.Number} against {so.Number}", so.Number,
            Source, d.Id, lines, ct);
        d.JournalId = j.Id;
    }

    private async Task<Delivery> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("deliveries", id, ct);
        var d = await db.Deliveries.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (d is null || !actor.CanAccessBranch(d.BranchId)) throw new NotFoundException("Delivery not found.");
        return d;
    }

    private async Task<List<DeliveryView>> ViewsAsync(Actor actor, IReadOnlyList<Delivery> list, CancellationToken ct)
    {
        var showCost = actor.Has(Permissions.InventoryView);
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var soIds = list.Select(d => d.SalesOrderId).Distinct().ToList();
        var orders = await db.SalesOrders.AsNoTracking().Where(o => soIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number, ct);
        var lineIds = list.SelectMany(d => d.Lines).Select(l => l.SalesOrderLineId).Distinct().ToList();
        var soLines = await db.SalesOrderLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var whIds = list.Where(x => x.WarehouseId is not null).Select(x => x.WarehouseId!.Value).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(d => new DeliveryView(d.Id, d.Number, d.BranchId, d.CustomerId, names.GetValueOrDefault(d.CustomerId, ""), d.SalesOrderId,
            orders.GetValueOrDefault(d.SalesOrderId), d.DeliveryDate, d.Status, d.ShippingAddress, d.Transporter, d.VehicleNumber, d.TrackingNumber, d.DispatchedAt,
            d.DeliveredOn, d.ReceivedBy, d.Notes, d.CreatedBy, d.CreatedAt, d.Lines.All(l => l.InvoicedQuantity >= l.Quantity),
            d.WarehouseId, d.WarehouseId is { } w ? whs.GetValueOrDefault(w) : null, d.JournalId,
            d.Lines.OrderBy(l => l.LineNo).Select(l =>
            {
                var sl = soLines[l.SalesOrderLineId];
                return new DeliveryLineView(l.Id, l.LineNo, l.SalesOrderLineId, sl.Description, sl.HsnCode, sl.Uom, l.Quantity, l.InvoicedQuantity, sl.Rate,
                    sl.DiscountPercent, sl.GstRate, sl.ItemId, l.BatchNo, showCost ? l.CostValue : 0m, sl.UnitFactor, l.SerialNos);
            }).ToList())).ToList();
    }
}
