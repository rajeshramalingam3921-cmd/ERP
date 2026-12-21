using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record GoodsReceiptLineInput(Guid PurchaseOrderLineId, decimal Quantity, [MaxLength(40)] string? BatchNo = null, DateOnly? ExpiryDate = null,
    [MaxLength(10000)] List<string>? SerialNos = null);
/// <summary>WarehouseId is required when the order has stock items: that is where the goods are put away.</summary>
public record GoodsReceiptInput(Guid PurchaseOrderId, DateOnly ReceiptDate, [MaxLength(100)] string? SupplierDeliveryNote, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<GoodsReceiptLineInput> Lines, Guid? WarehouseId = null);

public record GoodsReceiptLineView(Guid Id, int LineNo, Guid PurchaseOrderLineId, string Description, string Uom, decimal Quantity, decimal Rate, decimal Amount,
    decimal InvoicedQuantity, decimal InvoicedAmount, decimal GstRate, Guid? ItemId, string? BatchNo, DateOnly? ExpiryDate,
    decimal UnitFactor = 1, decimal StockQuantity = 0, IReadOnlyList<string>? SerialNos = null);
public record GoodsReceiptView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, Guid PurchaseOrderId, string? PurchaseOrderNumber,
    DateOnly ReceiptDate, string? SupplierDeliveryNote, ReceiptStatus Status, decimal TotalAmount, Guid? JournalId, string? Notes, Guid? CreatedBy,
    DateTimeOffset CreatedAt, Guid? WarehouseId, string? WarehouseCode, IReadOnlyList<GoodsReceiptLineView> Lines);

public class GoodsReceiptService(RajexDbContext db, PurchasingSupport support, JournalService journals, InventorySupport inventory, StockEngine stock, AuditWriter audit,
    Quality.QualityService quality)
{
    public const string DocType = "GOODS_RECEIPT";
    public const string Prefix = "GRN";
    public const string Source = "GoodsReceipt";

    public async Task<Paged<GoodsReceiptView>> ListAsync(Actor actor, ReceiptStatus? status, Guid? supplierId, Guid? purchaseOrderId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.GoodsReceipts.AsNoTracking().Include(g => g.Lines).Where(g => g.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(g => scope.Contains(g.BranchId));
        if (status is { } s) q = q.Where(g => g.Status == s);
        if (supplierId is { } sid) q = q.Where(g => g.SupplierId == sid);
        if (purchaseOrderId is { } pid) q = q.Where(g => g.PurchaseOrderId == pid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(g => g.ReceiptDate).ThenByDescending(g => g.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<GoodsReceiptView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<GoodsReceiptView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var g = await db.GoodsReceipts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (g is null || !actor.CanAccessBranch(g.BranchId)) throw new NotFoundException("Goods receipt not found.");
        return (await ViewsAsync([g], ct))[0];
    }

    public Task<(GoodsReceiptView View, bool Replayed)> CreateAsync(Actor actor, GoodsReceiptInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        return CreateCoreAsync(actor, input, key, ct);
    }

    /// <summary>
    /// Creates a receipt without the purchase.receive check. Only for callers that have already authorised the receipt another way:
    /// an approved service entry sheet, whose approver needs purchase.approve.
    /// </summary>
    internal async Task<(GoodsReceiptView View, bool Replayed)> CreateCoreAsync(Actor actor, GoodsReceiptInput input, string? key, CancellationToken ct)
    {
        if (key is not null && await db.GoodsReceipts.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("grn.lines", "Add at least one line.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == input.PurchaseOrderId && p.CompanyId == actor.CompanyId, ct);
        if (po is null || !actor.CanAccessBranch(po.BranchId)) throw new BusinessRuleException("grn.purchase_order", "Purchase order not found.");
        if (po.Status != PurchaseOrderStatus.Approved) throw new BusinessRuleException("grn.purchase_order", $"Goods can be received only against an approved, open purchase order (current: {po.Status}).");
        if (input.ReceiptDate < po.OrderDate) throw new BusinessRuleException("grn.date", "The receipt date is before the order date.");

        var g = new GoodsReceipt
        {
            CompanyId = actor.CompanyId, BranchId = po.BranchId, SupplierId = po.SupplierId, PurchaseOrderId = po.Id, ReceiptDate = input.ReceiptDate,
            SupplierDeliveryNote = PurchasingSupport.Clean(input.SupplierDeliveryNote, 100), Notes = PurchasingSupport.Clean(input.Notes, 1000),
            Status = ReceiptStatus.Draft, IdempotencyKey = key,
        };
        var poLines = po.Lines.ToDictionary(l => l.Id);
        var items = await inventory.ItemsAsync(actor.CompanyId, po.Lines.Select(l => l.ItemId), requireActive: false, ct);
        var hasStock = input.Lines.Any(l => poLines.TryGetValue(l.PurchaseOrderLineId, out var pl) && pl.ItemId is { } i && items[i].IsStock);
        if (hasStock)
        {
            if (input.WarehouseId is not { } wid) throw new BusinessRuleException("grn.warehouse", "Choose the warehouse the stock items are received into.");
            g.WarehouseId = (await inventory.WarehouseAsync(actor, wid, po.BranchId, ct)).Id;
        }
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!poLines.TryGetValue(l.PurchaseOrderLineId, out var pl)) throw new BusinessRuleException("grn.line", $"Line {n}: not a line of this purchase order.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            var item = pl.ItemId is { } iid ? items[iid] : null;
            string? batch = null; DateOnly? expiry = null;
            var serials = InventorySupport.Serials(item, l.SerialNos, n);
            if (item is { IsStock: true })
            {
                var stockQty = item.StockQuantity(l.Quantity, pl.Uom, pl.UnitFactor, n);
                if (item.Item.TrackSerial) Rajex.Domain.Inventory.InventoryRules.RequireSerialCount(serials, stockQty, item.Item.Code, n);
                if (item.Item.TrackBatch)
                {
                    batch = InventorySupport.Batch(l.BatchNo) ?? throw new BusinessRuleException("grn.batch", $"Line {n}: {item.Item.Code} is batch-tracked; enter the batch number.");
                    expiry = item.Item.TrackExpiry ? l.ExpiryDate : null;
                }
            }
            g.Lines.Add(new GoodsReceiptLine
            {
                GoodsReceiptId = g.Id, PurchaseOrderLineId = pl.Id, LineNo = n, Quantity = l.Quantity, Rate = pl.Rate, Amount = PurchaseRules.LineAmount(l.Quantity, pl.Rate),
                BatchNo = batch, ExpiryDate = expiry, SerialNos = serials,
            });
        }
        if (g.Lines.SelectMany(x => x.SerialNos.Select(sn => (poLines[x.PurchaseOrderLineId].ItemId, sn))).GroupBy(x => x).FirstOrDefault(x => x.Count() > 1) is { } dup)
            throw new BusinessRuleException("serial.duplicate", $"Serial {dup.Key.sn} is entered on two lines of the same item.");
        CheckOpenQuantities(g, poLines);
        g.TotalAmount = g.Lines.Sum(x => x.Amount);
        g.Number = await support.NumberAsync(actor.CompanyId, g.BranchId, g.ReceiptDate, DocType, Prefix, ct);
        db.GoodsReceipts.Add(g);
        audit.Add(actor.CompanyId, "grn.created", nameof(GoodsReceipt), g.Id, new { g.Number, po = po.Number, g.TotalAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.GoodsReceipts.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([g], ct))[0], false);
    }

    /// <summary>Posts the receipt: updates received quantities and accrues Dr purchase ledger / Cr GRNI at the PO rate.</summary>
    public Task<GoodsReceiptView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        return PostCoreAsync(actor, id, ct);
    }

    /// <summary>Posts a receipt without the purchase.receive check; see <see cref="CreateCoreAsync"/>.</summary>
    internal async Task<GoodsReceiptView> PostCoreAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var g = await LockAsync(actor, id, ct);
        if (g.Status == ReceiptStatus.Posted) return (await ViewsAsync([g], ct))[0];
        if (g.Status != ReceiptStatus.Draft) throw new BusinessRuleException("grn.state", $"Only draft receipts can be posted (current: {g.Status}).");

        await support.LockAsync("purchase_orders", g.PurchaseOrderId, ct);
        var po = await db.PurchaseOrders.Include(p => p.Lines).FirstAsync(p => p.Id == g.PurchaseOrderId, ct);
        if (po.Status != PurchaseOrderStatus.Approved) throw new BusinessRuleException("grn.purchase_order", $"The purchase order is {po.Status}; receipts can no longer be posted.");
        var poLines = po.Lines.ToDictionary(l => l.Id);
        CheckOpenQuantities(g, poLines);
        foreach (var l in g.Lines) poLines[l.PurchaseOrderLineId].ReceivedQuantity += l.Quantity;

        var grni = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.GrniClearing, ct);
        var lines = new List<JournalLineInput>();
        foreach (var l in g.Lines.Where(x => x.Amount > 0).OrderBy(x => x.LineNo))
        {
            var pl = poLines[l.PurchaseOrderLineId];
            lines.Add(new JournalLineInput(pl.AccountId, l.Amount, 0, $"{pl.Description} x {l.Quantity:0.###}"));
        }
        if (g.TotalAmount > 0)
        {
            lines.Add(new JournalLineInput(grni, 0, g.TotalAmount, $"GRNI {g.Number}", null, PartyType.Supplier, g.SupplierId));
            var j = await journals.PostSystemJournalAsync(actor, g.BranchId, g.ReceiptDate, $"Goods received {g.Number} against {po.Number}", g.SupplierDeliveryNote,
                Source, g.Id, lines, ct);
            g.JournalId = j.Id;
        }
        await ReceiveStockAsync(actor, g, poLines, ct);
        g.Status = ReceiptStatus.Posted;
        g.SubmittedBy = actor.UserId; g.SubmittedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "grn.posted", nameof(GoodsReceipt), g.Id, new { g.Number, g.TotalAmount, g.JournalId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([g], ct))[0];
    }

    /// <summary>A draft is cancelled outright; a posted receipt that has not been invoiced is reversed (never deleted).</summary>
    public async Task<GoodsReceiptView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var g = await LockAsync(actor, id, ct);
        if (g.Status == ReceiptStatus.Cancelled) return (await ViewsAsync([g], ct))[0];
        if (g.Status == ReceiptStatus.Draft)
        {
            actor.Require(Permissions.PurchaseReceive);
            g.Status = ReceiptStatus.Cancelled;
            audit.Add(actor.CompanyId, "grn.cancelled", nameof(GoodsReceipt), g.Id);
        }
        else
        {
            actor.Require(Permissions.PurchaseApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("grn.reason_required", "A reason is required to cancel a posted receipt.");
            if (g.Lines.Any(l => l.InvoicedQuantity > 0))
                throw new BusinessRuleException("grn.invoiced", "This receipt has been invoiced; cancel the supplier invoice first.");
            if (await db.LandedCostReceipts.AnyAsync(r => r.GoodsReceiptId == g.Id && db.LandedCostVouchers.Any(v => v.Id == r.VoucherId && v.Status != Rajex.Domain.Inventory.LandedCostStatus.Cancelled), ct))
                throw new BusinessRuleException("grn.landed_cost", "A landed cost voucher includes this receipt; cancel the voucher first.");
            await support.LockAsync("purchase_orders", g.PurchaseOrderId, ct);
            var poLines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == g.PurchaseOrderId).ToDictionaryAsync(l => l.Id, ct);
            foreach (var l in g.Lines) poLines[l.PurchaseOrderLineId].ReceivedQuantity -= l.Quantity;
            if (g.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? g.ReceiptDate, $"GRN {g.Number} cancelled: {reason.Trim()}", ct);
            await quality.CancelAutomaticLotsAsync(actor.CompanyId, g.Id, null, reason.Trim(), ct);
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, g.Id, ct);
            if (moved.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
                await stock.ReverseAsync(moved, reversalDate ?? g.ReceiptDate, ct);
            }
            g.Status = ReceiptStatus.Cancelled;
            audit.Add(actor.CompanyId, "grn.cancelled", nameof(GoodsReceipt), g.Id, new { reason, reversed = g.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([g], ct))[0];
    }

    /// <summary>Stock items enter the warehouse at the PO rate, the same value accrued to the inventory ledger by the receipt journal.</summary>
    private async Task ReceiveStockAsync(Actor actor, GoodsReceipt g, Dictionary<Guid, PurchaseOrderLine> poLines, CancellationToken ct)
    {
        var items = await inventory.ItemsAsync(actor.CompanyId, poLines.Values.Select(l => l.ItemId), requireActive: false, ct);
        var invAccounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.Inventory).Select(a => a.Id).ToListAsync(ct);
        var stockLines = new List<(GoodsReceiptLine Line, PurchaseOrderLine Po)>();
        foreach (var l in g.Lines.OrderBy(x => x.LineNo))
        {
            var pl = poLines[l.PurchaseOrderLineId];
            if (pl.ItemId is { } iid && items[iid].IsStock) stockLines.Add((l, pl));
            else if (invAccounts.Contains(pl.AccountId))
                throw new BusinessRuleException("grn.inventory_account", $"PO line {pl.LineNo} ({pl.Description}) posts to an inventory ledger but has no stock item; amend the purchase order.");
        }
        if (stockLines.Count == 0) return;
        if (g.WarehouseId is not { } wh) throw new BusinessRuleException("grn.warehouse", "Choose the warehouse the stock items are received into.");
        await stock.LockAsync(actor.CompanyId, actor.UserId, stockLines.Select(x => (x.Po.ItemId!.Value, wh)), ct);
        var source = new StockSource(Source, g.Id, g.Number, g.BranchId, g.ReceiptDate);
        var toInspect = new Dictionary<Guid, decimal>();
        foreach (var (l, pl) in stockLines)
        {
            var itemId = pl.ItemId!.Value;
            var qty = Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, pl.UnitFactor);
            var inspect = items[itemId].Item.InspectionRequired;
            await stock.ReceiveAsync(source, new StockIn(itemId, wh, qty, l.Amount, l.BatchNo, l.ExpiryDate, l.Id, Serials: l.SerialNos,
                Use: inspect ? Rajex.Domain.Inventory.StockUse.Quality : Rajex.Domain.Inventory.StockUse.Unrestricted), ct);
            if (inspect) toInspect[itemId] = toInspect.GetValueOrDefault(itemId) + qty;
        }
        foreach (var (itemId, qty) in toInspect)
            await quality.CreateAutomaticLotAsync(actor, g.BranchId, Rajex.Domain.Quality.InspectionOrigin.Incoming, g.Id, null, itemId, wh, qty, g.ReceiptDate,
                $"Opened automatically by goods receipt {g.Number}.", ct);
    }

    private static void CheckOpenQuantities(GoodsReceipt g, Dictionary<Guid, PurchaseOrderLine> poLines)
    {
        foreach (var grp in g.Lines.GroupBy(l => l.PurchaseOrderLineId))
        {
            var pl = poLines[grp.Key];
            var open = pl.Quantity - pl.ReceivedQuantity;
            if (grp.Sum(l => l.Quantity) > open)
                throw new BusinessRuleException("grn.over_receipt", $"PO line {pl.LineNo} ({pl.Description}): only {open:0.###} {pl.Uom} remains to be received.");
        }
    }

    private async Task<GoodsReceipt> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("goods_receipts", id, ct);
        var g = await db.GoodsReceipts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (g is null || !actor.CanAccessBranch(g.BranchId)) throw new NotFoundException("Goods receipt not found.");
        return g;
    }

    private async Task<List<GoodsReceiptView>> ViewsAsync(IReadOnlyList<GoodsReceipt> list, CancellationToken ct)
    {
        var sids = list.Select(x => x.SupplierId).Distinct().ToList();
        var pids = list.Select(x => x.PurchaseOrderId).Distinct().ToList();
        var lineIds = list.SelectMany(x => x.Lines).Select(l => l.PurchaseOrderLineId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var pos = await db.PurchaseOrders.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number, ct);
        var pls = await db.PurchaseOrderLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var whIds = list.Where(x => x.WarehouseId is not null).Select(x => x.WarehouseId!.Value).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(g => new GoodsReceiptView(g.Id, g.Number, g.BranchId, g.SupplierId, names.GetValueOrDefault(g.SupplierId, ""), g.PurchaseOrderId,
            pos.GetValueOrDefault(g.PurchaseOrderId), g.ReceiptDate, g.SupplierDeliveryNote, g.Status, g.TotalAmount, g.JournalId, g.Notes, g.CreatedBy, g.CreatedAt,
            g.WarehouseId, g.WarehouseId is { } w ? whs.GetValueOrDefault(w) : null,
            g.Lines.OrderBy(l => l.LineNo).Select(l => new GoodsReceiptLineView(l.Id, l.LineNo, l.PurchaseOrderLineId, pls[l.PurchaseOrderLineId].Description,
                pls[l.PurchaseOrderLineId].Uom, l.Quantity, l.Rate, l.Amount, l.InvoicedQuantity, l.InvoicedAmount, pls[l.PurchaseOrderLineId].GstRate,
                pls[l.PurchaseOrderLineId].ItemId, l.BatchNo, l.ExpiryDate, pls[l.PurchaseOrderLineId].UnitFactor,
                Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, pls[l.PurchaseOrderLineId].UnitFactor), l.SerialNos)).ToList())).ToList();
    }
}
