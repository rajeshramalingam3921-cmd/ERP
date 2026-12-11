using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Inventory;

public record StockTransferLineInput(Guid ItemId, decimal Quantity, [MaxLength(40)] string? BatchNo, [MaxLength(10000)] List<string>? SerialNos = null);
public record StockTransferInput(Guid FromWarehouseId, Guid ToWarehouseId, DateOnly TransferDate, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(500)] List<StockTransferLineInput> Lines, StockTransferMode Mode = StockTransferMode.OneStep);

public record StockTransferReceiveLineInput(Guid TransferLineId, decimal Quantity, [MaxLength(10000)] List<string>? SerialNos = null);
public record StockTransferReceiveInput(DateOnly ReceiptDate, [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(500)] List<StockTransferReceiveLineInput> Lines);
public record StockTransferShortageInput(DateOnly Date, Guid? AccountId, [Required, MaxLength(500)] string Reason);

public record StockTransferLineView(Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, string? BatchNo, decimal PostedValue,
    IReadOnlyList<string>? SerialNos = null, decimal ReceivedQuantity = 0, decimal ReceivedValue = 0, decimal ShortageQuantity = 0, decimal ShortageValue = 0,
    decimal OutstandingQuantity = 0, decimal OutstandingValue = 0, bool TrackSerial = false);
public record StockTransferReceiptLineView(Guid TransferLineId, decimal Quantity, decimal Value, IReadOnlyList<string> SerialNos);
public record StockTransferReceiptView(Guid Id, DateOnly ReceiptDate, decimal TotalValue, Guid? JournalId, string? Notes, Guid? CreatedBy, DateTimeOffset CreatedAt,
    IReadOnlyList<StockTransferReceiptLineView> Lines);
public record StockTransferView(Guid Id, string? Number, Guid BranchId, Guid FromWarehouseId, string FromWarehouseCode, Guid ToWarehouseId, string ToWarehouseCode,
    DateOnly TransferDate, StockTransferStatus Status, string? Notes, decimal TotalValue, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? PostedBy,
    DateTimeOffset? PostedAt, IReadOnlyList<StockTransferLineView> Lines, StockTransferMode Mode = StockTransferMode.OneStep, Guid? ToBranchId = null,
    Guid? DispatchJournalId = null, Guid? ShortageJournalId = null, Guid? ShortageAccountId = null, decimal ShortageValue = 0, string? ShortageReason = null,
    Guid? ShortageApprovedBy = null, DateTimeOffset? ShortageApprovedAt = null, IReadOnlyList<StockTransferReceiptView>? Receipts = null);

public record InTransitRow(Guid TransferId, string? Number, DateOnly TransferDate, Guid FromWarehouseId, string FromWarehouseCode, Guid ToWarehouseId, string ToWarehouseCode,
    Guid ItemId, string ItemCode, string ItemName, string Unit, decimal Dispatched, decimal Received, decimal Shortage, decimal Outstanding, decimal OutstandingValue,
    int DaysInTransit);
public record InTransitReport(DateOnly AsOf, IReadOnlyList<InTransitRow> Rows, decimal TotalValue, decimal? LedgerBalance, bool? Reconciled);

/// <summary>
/// Moves stock between warehouses at carrying cost, batch by batch (and serial by serial).
/// One-step (default): stock leaves and arrives at once; the value stays in the same inventory ledger, so no journal is posted, even
/// between branches. Two-step: dispatch takes the stock out of the source warehouse into goods in transit (Dr goods in transit /
/// Cr inventory, in the source branch); receipts at the destination, full or partial, bring it in at the dispatched cost (Dr inventory /
/// Cr goods in transit, in the destination branch); what never arrives is written off by an approver (Dr adjustment ledger / Cr goods
/// in transit). The goods-in-transit ledger therefore always equals the value still in transit.
/// </summary>
public class StockTransferService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, StockEngine stock, JournalService journals, AuditWriter audit)
{
    public const string DocType = "STOCK_TRANSFER";
    public const string Prefix = "ST";
    public const string Source = "StockTransfer";

    private IQueryable<StockTransfer> Visible(Actor actor)
    {
        var q = db.StockTransfers.AsNoTracking().Include(t => t.Lines).Where(t => t.CompanyId == actor.CompanyId);
        // Source-branch users see their transfers; destination-branch users see two-step transfers coming to them.
        if (actor.BranchScope is { } scope)
            q = q.Where(t => scope.Contains(t.BranchId) || db.Warehouses.Any(w => w.Id == t.ToWarehouseId && scope.Contains(w.BranchId)));
        return q;
    }

    public async Task<Paged<StockTransferView>> ListAsync(Actor actor, StockTransferStatus? status, Guid? warehouseId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = Visible(actor);
        if (status is { } s) q = q.Where(t => t.Status == s);
        if (warehouseId is { } w) q = q.Where(t => t.FromWarehouseId == w || t.ToWarehouseId == w);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(t => t.TransferDate).ThenByDescending(t => t.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<StockTransferView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<StockTransferView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var t = await Visible(actor).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Stock transfer not found.");
        return (await ViewsAsync([t], ct))[0];
    }

    public async Task<(StockTransferView View, bool Replayed)> CreateAsync(Actor actor, StockTransferInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        if (key is not null && await db.StockTransfers.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = new StockTransfer { CompanyId = actor.CompanyId, Status = StockTransferStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, t, input, ct);
        t.Number = await support.NumberAsync(actor.CompanyId, t.BranchId, t.TransferDate, DocType, Prefix, ct);
        db.StockTransfers.Add(t);
        audit.Add(actor.CompanyId, "stock_transfer.created", nameof(StockTransfer), t.Id, new { t.Number, t.Mode });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.StockTransfers.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([t], ct))[0], false);
    }

    public async Task<StockTransferView> UpdateAsync(Actor actor, Guid id, StockTransferInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Status != StockTransferStatus.Draft) throw new BusinessRuleException("stock_transfer.not_editable", $"A {t.Status} transfer cannot be edited.");
        actor.RequireBranch(t.BranchId);
        db.StockTransferLines.RemoveRange(t.Lines);
        await db.SaveChangesAsync(ct);
        t.Lines.Clear();
        var (number, branch) = (t.Number, t.BranchId);
        await ApplyAsync(actor, t, input, ct);
        if (t.BranchId != branch) throw new BusinessRuleException("stock_transfer.branch", "The source warehouse must stay in the same branch; create a new transfer instead.");
        t.Number = number;
        audit.Add(actor.CompanyId, "stock_transfer.updated", nameof(StockTransfer), t.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    /// <summary>One-step: moves the stock. Two-step: dispatches it into goods in transit (the destination receives it later).</summary>
    public async Task<StockTransferView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Status is StockTransferStatus.Posted or StockTransferStatus.InTransit or StockTransferStatus.Received) return (await ViewsAsync([t], ct))[0];
        if (t.Status != StockTransferStatus.Draft) throw new BusinessRuleException("stock_transfer.state", $"Only drafts can be posted (current: {t.Status}).");
        var from = await inventory.WarehouseAsync(actor, t.FromWarehouseId, null, ct);
        if (t.Mode == StockTransferMode.TwoStep)
        {
            // The destination only has to exist and be active; its branch's users receive the goods.
            var toW = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Id == t.ToWarehouseId, ct);
            if (!toW.IsActive) throw new BusinessRuleException("warehouse.inactive", $"Warehouse {toW.Code} is inactive.");
            await DispatchAsync(actor, t, from, toW, ct);
        }
        else
        {
            var to = await inventory.WarehouseAsync(actor, t.ToWarehouseId, null, ct);
            var keys = t.Lines.SelectMany(l => new[] { (l.ItemId, from.Id), (l.ItemId, to.Id) });
            await stock.LockAsync(actor.CompanyId, actor.UserId, keys, ct);
            var outSource = new StockSource(Source, t.Id, t.Number, from.BranchId, t.TransferDate);
            var inSource = new StockSource(Source, t.Id, t.Number, to.BranchId, t.TransferDate);
            foreach (var l in t.Lines.OrderBy(x => x.LineNo))
            {
                var outs = await stock.IssueAsync(outSource, new StockOut(l.ItemId, from.Id, l.Quantity, l.BatchNo, l.Id, Serials: l.SerialNos), ct);
                foreach (var m in outs)
                    await stock.ReceiveAsync(inSource, new StockIn(l.ItemId, to.Id, -m.Quantity, -m.Value, m.BatchNo, m.ExpiryDate, l.Id, Serials: l.SerialNos.Count > 0 ? l.SerialNos : null), ct);
                l.PostedValue = -outs.Sum(m => m.Value);
            }
            t.TotalValue = t.Lines.Sum(l => l.PostedValue);
            t.Status = StockTransferStatus.Posted;
            audit.Add(actor.CompanyId, "stock_transfer.posted", nameof(StockTransfer), t.Id, new { t.Number, t.TotalValue, from = from.Code, to = to.Code });
        }
        t.PostedBy = actor.UserId; t.PostedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    private async Task DispatchAsync(Actor actor, StockTransfer t, Warehouse from, Warehouse to, CancellationToken ct)
    {
        var git = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.GoodsInTransit, ct);
        await stock.LockAsync(actor.CompanyId, actor.UserId, t.Lines.Select(l => (l.ItemId, from.Id)), ct);
        var source = new StockSource(Source, t.Id, t.Number, from.BranchId, t.TransferDate);
        var byAccount = new Dictionary<Guid, decimal>();
        foreach (var l in t.Lines.OrderBy(x => x.LineNo))
        {
            var outs = await stock.IssueAsync(source, new StockOut(l.ItemId, from.Id, l.Quantity, l.BatchNo, l.Id, Serials: l.SerialNos, ToTransit: true), ct);
            l.PostedValue = -outs.Sum(m => m.Value);
            var acc = stock.ItemOf(l.ItemId).InventoryAccountId!.Value;
            byAccount[acc] = byAccount.GetValueOrDefault(acc) + l.PostedValue;
        }
        t.TotalValue = t.Lines.Sum(l => l.PostedValue);
        if (t.TotalValue > 0)
        {
            var lines = new List<JournalLineInput> { new(git, t.TotalValue, 0, $"Goods in transit {from.Code} to {to.Code}") };
            lines.AddRange(byAccount.Where(x => x.Value != 0).Select(x => new JournalLineInput(x.Key, 0, x.Value, $"Stock dispatched from {from.Code}")));
            var j = await journals.PostSystemJournalAsync(actor, t.BranchId, t.TransferDate, $"Stock transfer {t.Number} dispatched {from.Code} to {to.Code}", t.Number,
                Source, t.Id, lines, ct);
            t.DispatchJournalId = j.Id;
        }
        t.Status = StockTransferStatus.InTransit;
        audit.Add(actor.CompanyId, "stock_transfer.dispatched", nameof(StockTransfer), t.Id, new { t.Number, t.TotalValue, from = from.Code, to = to.Code, t.DispatchJournalId });
    }

    /// <summary>
    /// Two-step: receives (part of) the goods at the destination. Each line's quantity is taken from what is still in transit, dispatch
    /// movement by dispatch movement (batch by batch), at the value it left with: proportional to the quantity, and the whole remaining
    /// value for the last of it.
    /// </summary>
    public async Task<StockTransferView> ReceiveAsync(Actor actor, Guid id, StockTransferReceiveInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        if (key is not null && await db.StockTransferReceipts.AsNoTracking().AnyAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct))
            return await GetAsync(actor, id, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Mode != StockTransferMode.TwoStep) throw new BusinessRuleException("stock_transfer.mode", "Only two-step transfers are received separately.");
        if (t.Status != StockTransferStatus.InTransit) throw new BusinessRuleException("stock_transfer.state", $"Only transfers in transit can be received (current: {t.Status}).");
        var to = await inventory.WarehouseAsync(actor, t.ToWarehouseId, null, ct);
        if (input.ReceiptDate < t.TransferDate) throw new BusinessRuleException("stock_transfer.date", "The receipt date is before the dispatch date.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("stock_transfer.lines", "Enter at least one quantity received.");
        var lines = t.Lines.ToDictionary(l => l.Id);
        var items = await inventory.ItemsAsync(actor.CompanyId, t.Lines.Select(l => (Guid?)l.ItemId), requireActive: false, ct);
        var wanted = new List<(StockTransferLine Line, decimal Qty, List<string> Serials)>();
        var n = 0;
        foreach (var r in input.Lines)
        {
            n++;
            if (!lines.TryGetValue(r.TransferLineId, out var l)) throw new BusinessRuleException("stock_transfer.line", $"Line {n}: not a line of transfer {t.Number}.");
            if (wanted.Any(w => w.Line.Id == l.Id)) throw new BusinessRuleException("stock_transfer.line", $"Line {n}: transfer line {l.LineNo} appears twice.");
            var item = items[l.ItemId];
            InventoryRules.ValidateQuantity(r.Quantity, item.AllowsFraction, n);
            var open = l.Quantity - l.ReceivedQuantity - l.ShortageQuantity;
            if (r.Quantity > open) throw new BusinessRuleException("stock_transfer.over_receipt", $"Line {n}: only {open:0.###} {item.UnitCode} of {item.Item.Code} is still in transit.");
            var serials = InventorySupport.Serials(item, r.SerialNos, n);
            if (item.Item.TrackSerial)
            {
                InventoryRules.RequireSerialCount(serials, r.Quantity, item.Item.Code, n);
                foreach (var sn in serials.Where(x => !l.SerialNos.Contains(x)))
                    throw new BusinessRuleException("serial.not_dispatched", $"Line {n}: serial {sn} was not dispatched on this transfer line.");
            }
            wanted.Add((l, r.Quantity, serials));
        }

        // What left the source (per dispatch movement) and what has arrived against each so far.
        var dispatched = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.SourceType == Source && m.SourceId == t.Id && m.WarehouseId == t.FromWarehouseId && m.Quantity < 0
                        && m.ReversalOfId == null && !db.StockMovements.Any(x => x.ReversalOfId == m.Id))
            .OrderBy(m => m.Sequence).ToListAsync(ct);
        var dispIds = dispatched.Select(m => m.Id).ToList();
        var arrived = (await db.StockMovements.AsNoTracking()
                .Where(m => m.SourceType == Source && m.SourceId == t.Id && m.RelatedLineId != null && dispIds.Contains(m.RelatedLineId.Value) && m.ReversalOfId == null)
                .Select(m => new { m.RelatedLineId, m.Quantity, m.Value }).ToListAsync(ct))
            .GroupBy(m => m.RelatedLineId!.Value).ToDictionary(g => g.Key, g => (Qty: g.Sum(x => x.Quantity), Value: g.Sum(x => x.Value)));

        await stock.LockAsync(actor.CompanyId, actor.UserId, wanted.Select(w => (w.Line.ItemId, to.Id)), ct);
        var receipt = new StockTransferReceipt
        {
            CompanyId = actor.CompanyId, TransferId = t.Id, BranchId = to.BranchId, ReceiptDate = input.ReceiptDate,
            Notes = PurchasingSupport.Clean(input.Notes, 1000), IdempotencyKey = key,
        };
        var source = new StockSource(Source, t.Id, t.Number, to.BranchId, input.ReceiptDate);
        var byAccount = new Dictionary<Guid, decimal>();
        foreach (var (l, qty, serials) in wanted.OrderBy(w => w.Line.LineNo))
        {
            var left = qty;
            decimal value = 0;
            foreach (var d in dispatched.Where(m => m.SourceLineId == l.Id))
            {
                if (left == 0) break;
                var got = arrived.GetValueOrDefault(d.Id);
                var openQ = -d.Quantity - got.Qty;
                var openV = -d.Value - got.Value;
                if (openQ <= 0) continue;
                var q = Math.Min(left, openQ);
                var v = InventoryRules.ProportionalValue(openQ, openV, q);
                await stock.ReceiveAsync(source, new StockIn(l.ItemId, to.Id, q, v, d.BatchNo, d.ExpiryDate, l.Id, d.Id,
                    serials.Count > 0 ? serials : null, SerialsInTransit: true), ct);
                arrived[d.Id] = (got.Qty + q, got.Value + v);
                left -= q; value += v;
            }
            if (left > 0) throw new BusinessRuleException("stock_transfer.over_receipt", $"Transfer line {l.LineNo}: only {qty - left:0.###} is still in transit.");
            l.ReceivedQuantity += qty; l.ReceivedValue += value;
            receipt.Lines.Add(new StockTransferReceiptLine { ReceiptId = receipt.Id, TransferLineId = l.Id, Quantity = qty, Value = value, SerialNos = serials });
            var acc = stock.ItemOf(l.ItemId).InventoryAccountId!.Value;
            byAccount[acc] = byAccount.GetValueOrDefault(acc) + value;
        }
        receipt.TotalValue = receipt.Lines.Sum(x => x.Value);
        if (receipt.TotalValue > 0)
        {
            var git = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.GoodsInTransit, ct);
            var from = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Id == t.FromWarehouseId, ct);
            var jl = byAccount.Where(x => x.Value != 0).Select(x => new JournalLineInput(x.Key, x.Value, 0, $"Stock received into {to.Code}")).ToList();
            jl.Add(new JournalLineInput(git, 0, receipt.TotalValue, $"Goods in transit {from.Code} to {to.Code} received"));
            var j = await journals.PostSystemJournalAsync(actor, to.BranchId, input.ReceiptDate, $"Stock transfer {t.Number} received at {to.Code}", t.Number, Source, t.Id, jl, ct);
            receipt.JournalId = j.Id;
        }
        db.StockTransferReceipts.Add(receipt);
        if (t.Lines.All(l => l.ReceivedQuantity + l.ShortageQuantity >= l.Quantity)) t.Status = StockTransferStatus.Received;
        audit.Add(actor.CompanyId, "stock_transfer.received", nameof(StockTransfer), t.Id, new { t.Number, receipt.TotalValue, receipt.JournalId, complete = t.Status == StockTransferStatus.Received });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
        }
        return await GetAsync(actor, id, ct);
    }

    /// <summary>
    /// Two-step: an approver (not the person who dispatched) writes off everything still in transit as lost: Dr the chosen expense
    /// ledger (default: Inventory Adjustments) / Cr goods in transit, at the value still in transit. Closes the transfer.
    /// </summary>
    public async Task<StockTransferView> WriteOffShortageAsync(Actor actor, Guid id, StockTransferShortageInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryApprove);
        var reason = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("stock_transfer.reason_required", "A reason is required to write off a shortage.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Mode != StockTransferMode.TwoStep || t.Status != StockTransferStatus.InTransit)
            throw new BusinessRuleException("stock_transfer.state", $"Only two-step transfers in transit can have a shortage written off (current: {t.Status}).");
        if (t.PostedBy == actor.UserId || t.CreatedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: a shortage must be approved by someone other than the person who created or dispatched the transfer.");
        var toW = await db.Warehouses.AsNoTracking().FirstAsync(w => w.Id == t.ToWarehouseId, ct);
        actor.RequireBranch(toW.BranchId);
        if (input.Date < t.TransferDate) throw new BusinessRuleException("stock_transfer.date", "The write-off date is before the dispatch date.");
        var account = input.AccountId ?? await db.Accounts.Where(x => x.CompanyId == actor.CompanyId && x.Subtype == AccountSubtype.InventoryAdjustment && !x.IsGroup && x.IsActive)
            .OrderBy(x => x.Code).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("stock_transfer.account", "No active ledger is classified as InventoryAdjustment; choose the account for the loss.");
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == account && a.CompanyId == actor.CompanyId, ct);
        if (acc is null || acc.IsGroup || !acc.IsActive || acc.Type != AccountType.Expense)
            throw new BusinessRuleException("stock_transfer.account", "The shortage is a loss: choose an active expense ledger.");

        var openLines = t.Lines.Where(l => l.Quantity - l.ReceivedQuantity - l.ShortageQuantity > 0).ToList();
        if (openLines.Count == 0) throw new BusinessRuleException("stock_transfer.nothing_open", "Nothing is left in transit.");
        foreach (var l in openLines)
        {
            l.ShortageQuantity = l.Quantity - l.ReceivedQuantity;
            l.ShortageValue = l.PostedValue - l.ReceivedValue;
        }
        // Serials that never arrived are out of stock for good (cancelling the transfer would bring them back to the source).
        var item = await db.Items.AsNoTracking().Where(i => openLines.Select(l => l.ItemId).Contains(i.Id) && i.TrackSerial).Select(i => i.Id).ToListAsync(ct);
        if (item.Count > 0)
        {
            var transitIds = await (from x in db.StockMovementSerials
                                    join m in db.StockMovements on x.MovementId equals m.Id
                                    where m.SourceType == Source && m.SourceId == t.Id && m.Quantity < 0
                                    select x.SerialId).ToListAsync(ct);
            foreach (var sn in await db.SerialNumbers.Where(s => transitIds.Contains(s.Id) && s.Status == SerialStatus.InTransit).ToListAsync(ct))
            {
                sn.Status = SerialStatus.Out; sn.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }
        t.ShortageValue = openLines.Sum(l => l.ShortageValue);
        t.ShortageAccountId = acc.Id; t.ShortageReason = reason; t.ShortageApprovedBy = actor.UserId; t.ShortageApprovedAt = DateTimeOffset.UtcNow;
        if (t.ShortageValue > 0)
        {
            var git = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.GoodsInTransit, ct);
            var j = await journals.PostSystemJournalAsync(actor, toW.BranchId, input.Date, $"Stock transfer {t.Number}: shortage in transit written off ({reason})".Truncate(500), t.Number,
                Source, t.Id, [new JournalLineInput(acc.Id, t.ShortageValue, 0, reason.Truncate(200)), new JournalLineInput(git, 0, t.ShortageValue, "Goods lost in transit")], ct);
            t.ShortageJournalId = j.Id;
        }
        PurchasingSupport.EnsureWithinLimit(actor, t.ShortageValue, "Transit shortage");
        t.Status = StockTransferStatus.Received;
        audit.Add(actor.CompanyId, "stock_transfer.shortage_written_off", nameof(StockTransfer), t.Id,
            new { t.Number, t.ShortageValue, account = acc.Code, reason, lines = openLines.Select(l => new { l.LineNo, l.ShortageQuantity, l.ShortageValue }) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    /// <summary>
    /// A draft is cancelled; a posted transfer is reversed, which needs the goods to still be in the destination warehouse. A two-step
    /// transfer is reversed as a whole: receipts, dispatch and any shortage write-off, stock and journals.
    /// </summary>
    public async Task<StockTransferView> CancelAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Status == StockTransferStatus.Cancelled) return (await ViewsAsync([t], ct))[0];
        if (t.Status == StockTransferStatus.Draft)
        {
            actor.Require(Permissions.InventoryTransfer);
            actor.RequireBranch(t.BranchId);
            audit.Add(actor.CompanyId, "stock_transfer.cancelled", nameof(StockTransfer), t.Id);
        }
        else
        {
            actor.Require(Permissions.InventoryApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("stock_transfer.reason_required", "A reason is required to cancel a posted transfer.");
            actor.RequireBranch(t.BranchId);
            actor.RequireBranch((await db.Warehouses.AsNoTracking().FirstAsync(w => w.Id == t.ToWarehouseId, ct)).BranchId);
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, t.Id, ct);
            if (moved.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
                await stock.ReverseAsync(moved, t.TransferDate, ct);
            }
            var text = $"Stock transfer {t.Number} cancelled: {reason.Trim()}";
            if (t.ShortageJournalId is { } sj)
                await journals.ReverseSystemJournalAsync(actor, sj, await db.Journals.Where(j => j.Id == sj).Select(j => j.JournalDate).FirstAsync(ct), text, ct);
            foreach (var r in await db.StockTransferReceipts.AsNoTracking().Where(r => r.TransferId == t.Id && r.JournalId != null).OrderByDescending(r => r.CreatedAt).ToListAsync(ct))
                await journals.ReverseSystemJournalAsync(actor, r.JournalId!.Value, r.ReceiptDate, text, ct);
            if (t.DispatchJournalId is { } dj) await journals.ReverseSystemJournalAsync(actor, dj, t.TransferDate, text, ct);
            audit.Add(actor.CompanyId, "stock_transfer.cancelled", nameof(StockTransfer), t.Id, new { reason });
        }
        t.Status = StockTransferStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    /// <summary>Goods dispatched on two-step transfers and not yet received or written off, with the goods-in-transit ledger beside them.</summary>
    public async Task<InTransitReport> InTransitAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var list = await Visible(actor).Where(t => t.Status == StockTransferStatus.InTransit).OrderBy(t => t.TransferDate).ThenBy(t => t.Number).ToListAsync(ct);
        var whIds = list.SelectMany(t => new[] { t.FromWarehouseId, t.ToWarehouseId }).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var itemIds = list.SelectMany(t => t.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await (from i in db.Items.AsNoTracking() join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                           where itemIds.Contains(i.Id) select new { i.Id, i.Code, i.Name, Unit = u.Code }).ToDictionaryAsync(x => x.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = list.SelectMany(t => t.Lines.OrderBy(l => l.LineNo).Where(l => l.Quantity - l.ReceivedQuantity - l.ShortageQuantity > 0).Select(l =>
            new InTransitRow(t.Id, t.Number, t.TransferDate, t.FromWarehouseId, whs[t.FromWarehouseId], t.ToWarehouseId, whs[t.ToWarehouseId], l.ItemId,
                items[l.ItemId].Code, items[l.ItemId].Name, items[l.ItemId].Unit, l.Quantity, l.ReceivedQuantity, l.ShortageQuantity,
                l.Quantity - l.ReceivedQuantity - l.ShortageQuantity, l.PostedValue - l.ReceivedValue - l.ShortageValue, today.DayNumber - t.TransferDate.DayNumber))).ToList();
        decimal? ledger = null;
        if (actor.BranchScope is null && actor.Has(Permissions.ReportsView))
            ledger = await (from l in db.JournalLines
                            join j in db.Journals on l.JournalId equals j.Id
                            join a in db.Accounts on l.AccountId equals a.Id
                            where l.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.GoodsInTransit && Journal.LedgerStatuses.Contains(j.Status)
                            select l.Debit - l.Credit).SumAsync(ct);
        var total = rows.Sum(r => r.OutstandingValue);
        return new InTransitReport(today, rows, total, ledger, ledger is null ? null : ledger == total);
    }

    private async Task ApplyAsync(Actor actor, StockTransfer t, StockTransferInput input, CancellationToken ct)
    {
        if (input.FromWarehouseId == input.ToWarehouseId) throw new BusinessRuleException("stock_transfer.warehouses", "Choose two different warehouses.");
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("stock_transfer.mode", "Unknown transfer mode.");
        var from = await inventory.WarehouseAsync(actor, input.FromWarehouseId, null, ct);
        // One-step transfers move stock into the destination at once, so the user needs that branch too; two-step only dispatches.
        var to = input.Mode == StockTransferMode.OneStep
            ? await inventory.WarehouseAsync(actor, input.ToWarehouseId, null, ct)
            : await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == input.ToWarehouseId && w.CompanyId == actor.CompanyId && w.IsActive, ct)
              ?? throw new BusinessRuleException("warehouse.not_found", "Destination warehouse not found or inactive.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("stock_transfer.lines", "Add at least one line.");
        var items = await inventory.ItemsAsync(actor.CompanyId, input.Lines.Select(l => (Guid?)l.ItemId), requireActive: true, ct);
        t.FromWarehouseId = from.Id; t.ToWarehouseId = to.Id; t.BranchId = from.BranchId; t.TransferDate = input.TransferDate; t.Mode = input.Mode;
        t.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            var r = items[l.ItemId];
            if (!r.IsStock) throw new BusinessRuleException("stock_transfer.item", $"Line {n}: {r.Item.Code} is a service item.");
            InventoryRules.ValidateQuantity(l.Quantity, r.AllowsFraction, n);
            var serials = InventorySupport.Serials(r, l.SerialNos, n);
            if (r.Item.TrackSerial) InventoryRules.RequireSerialCount(serials, l.Quantity, r.Item.Code, n);
            t.Lines.Add(new StockTransferLine
            {
                TransferId = t.Id, LineNo = n, ItemId = r.Item.Id, Quantity = l.Quantity, BatchNo = r.Item.TrackBatch ? InventorySupport.Batch(l.BatchNo) : null,
                SerialNos = serials,
            });
        }
        if (t.Lines.SelectMany(x => x.SerialNos.Select(s => (x.ItemId, s))).GroupBy(x => x).FirstOrDefault(g => g.Count() > 1) is { } dup)
            throw new BusinessRuleException("serial.duplicate", $"Serial {dup.Key.s} appears on two lines.");
    }

    private async Task<StockTransfer> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM stock_transfers WHERE id = {id} FOR UPDATE", ct);
        var t = await db.StockTransfers.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (t is null) throw new NotFoundException("Stock transfer not found.");
        if (!actor.CanAccessBranch(t.BranchId))
        {
            var toBranch = await db.Warehouses.AsNoTracking().Where(w => w.Id == t.ToWarehouseId).Select(w => w.BranchId).FirstAsync(ct);
            if (!actor.CanAccessBranch(toBranch)) throw new NotFoundException("Stock transfer not found.");
        }
        return t;
    }

    private async Task<List<StockTransferView>> ViewsAsync(IReadOnlyList<StockTransfer> list, CancellationToken ct)
    {
        var whIds = list.SelectMany(t => new[] { t.FromWarehouseId, t.ToWarehouseId }).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, ct);
        var itemIds = list.SelectMany(t => t.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await (from i in db.Items.AsNoTracking() join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                           where itemIds.Contains(i.Id) select new { i.Id, i.Code, i.Name, Unit = u.Code, i.TrackSerial }).ToDictionaryAsync(x => x.Id, ct);
        var ids = list.Where(t => t.Mode == StockTransferMode.TwoStep).Select(t => t.Id).ToList();
        var receipts = ids.Count == 0 ? [] : await db.StockTransferReceipts.AsNoTracking().Include(r => r.Lines).Where(r => ids.Contains(r.TransferId))
            .OrderBy(r => r.ReceiptDate).ThenBy(r => r.CreatedAt).ToListAsync(ct);
        return list.Select(t => new StockTransferView(t.Id, t.Number, t.BranchId, t.FromWarehouseId, whs.GetValueOrDefault(t.FromWarehouseId)?.Code ?? "", t.ToWarehouseId,
            whs.GetValueOrDefault(t.ToWarehouseId)?.Code ?? "", t.TransferDate, t.Status, t.Notes, t.TotalValue, t.CreatedBy, t.CreatedAt, t.PostedBy, t.PostedAt,
            t.Lines.OrderBy(l => l.LineNo).Select(l => new StockTransferLineView(l.Id, l.LineNo, l.ItemId, items[l.ItemId].Code, items[l.ItemId].Name, items[l.ItemId].Unit,
                l.Quantity, l.BatchNo, l.PostedValue, l.SerialNos, l.ReceivedQuantity, l.ReceivedValue, l.ShortageQuantity, l.ShortageValue,
                t.Status == StockTransferStatus.InTransit ? l.Quantity - l.ReceivedQuantity - l.ShortageQuantity : 0,
                t.Status == StockTransferStatus.InTransit ? l.PostedValue - l.ReceivedValue - l.ShortageValue : 0, items[l.ItemId].TrackSerial)).ToList(),
            t.Mode, whs.GetValueOrDefault(t.ToWarehouseId)?.BranchId, t.DispatchJournalId, t.ShortageJournalId, t.ShortageAccountId, t.ShortageValue, t.ShortageReason,
            t.ShortageApprovedBy, t.ShortageApprovedAt,
            receipts.Where(r => r.TransferId == t.Id).Select(r => new StockTransferReceiptView(r.Id, r.ReceiptDate, r.TotalValue, r.JournalId, r.Notes, r.CreatedBy, r.CreatedAt,
                r.Lines.Select(x => new StockTransferReceiptLineView(x.TransferLineId, x.Quantity, x.Value, x.SerialNos)).ToList())).ToList())).ToList();
    }
}
