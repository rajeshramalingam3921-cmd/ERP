using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Inventory;

public record StockTransferLineInput(Guid ItemId, decimal Quantity, [MaxLength(40)] string? BatchNo);
public record StockTransferInput(Guid FromWarehouseId, Guid ToWarehouseId, DateOnly TransferDate, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(500)] List<StockTransferLineInput> Lines);

public record StockTransferLineView(Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, string? BatchNo, decimal PostedValue);
public record StockTransferView(Guid Id, string? Number, Guid BranchId, Guid FromWarehouseId, string FromWarehouseCode, Guid ToWarehouseId, string ToWarehouseCode,
    DateOnly TransferDate, StockTransferStatus Status, string? Notes, decimal TotalValue, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? PostedBy,
    DateTimeOffset? PostedAt, IReadOnlyList<StockTransferLineView> Lines);

/// <summary>
/// Moves stock between warehouses at carrying cost, batch by batch. The value stays in the same inventory ledger, so no journal is
/// posted. Posting is immediate (one step); goods in transit are not modelled.
/// </summary>
public class StockTransferService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, StockEngine stock, AuditWriter audit)
{
    public const string DocType = "STOCK_TRANSFER";
    public const string Prefix = "ST";
    public const string Source = "StockTransfer";

    public async Task<Paged<StockTransferView>> ListAsync(Actor actor, StockTransferStatus? status, Guid? warehouseId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.StockTransfers.AsNoTracking().Include(t => t.Lines).Where(t => t.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(t => scope.Contains(t.BranchId));
        if (status is { } s) q = q.Where(t => t.Status == s);
        if (warehouseId is { } w) q = q.Where(t => t.FromWarehouseId == w || t.ToWarehouseId == w);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(t => t.TransferDate).ThenByDescending(t => t.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<StockTransferView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<StockTransferView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var t = await db.StockTransfers.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (t is null || !actor.CanAccessBranch(t.BranchId)) throw new NotFoundException("Stock transfer not found.");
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
        audit.Add(actor.CompanyId, "stock_transfer.created", nameof(StockTransfer), t.Id, new { t.Number });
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

    public async Task<StockTransferView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryTransfer);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Status == StockTransferStatus.Posted) return (await ViewsAsync([t], ct))[0];
        if (t.Status != StockTransferStatus.Draft) throw new BusinessRuleException("stock_transfer.state", $"Only drafts can be posted (current: {t.Status}).");
        var from = await inventory.WarehouseAsync(actor, t.FromWarehouseId, null, ct);
        var to = await inventory.WarehouseAsync(actor, t.ToWarehouseId, null, ct);
        var keys = t.Lines.SelectMany(l => new[] { (l.ItemId, from.Id), (l.ItemId, to.Id) });
        await stock.LockAsync(actor.CompanyId, actor.UserId, keys, ct);
        var outSource = new StockSource(Source, t.Id, t.Number, from.BranchId, t.TransferDate);
        var inSource = new StockSource(Source, t.Id, t.Number, to.BranchId, t.TransferDate);
        foreach (var l in t.Lines.OrderBy(x => x.LineNo))
        {
            var outs = await stock.IssueAsync(outSource, new StockOut(l.ItemId, from.Id, l.Quantity, l.BatchNo, l.Id), ct);
            foreach (var m in outs) await stock.ReceiveAsync(inSource, new StockIn(l.ItemId, to.Id, -m.Quantity, -m.Value, m.BatchNo, m.ExpiryDate, l.Id), ct);
            l.PostedValue = -outs.Sum(m => m.Value);
        }
        t.TotalValue = t.Lines.Sum(l => l.PostedValue);
        t.Status = StockTransferStatus.Posted; t.PostedBy = actor.UserId; t.PostedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "stock_transfer.posted", nameof(StockTransfer), t.Id, new { t.Number, t.TotalValue, from = from.Code, to = to.Code });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    /// <summary>A draft is cancelled; a posted transfer is reversed, which needs the goods to still be in the destination warehouse.</summary>
    public async Task<StockTransferView> CancelAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await LockAsync(actor, id, ct);
        if (t.Status == StockTransferStatus.Cancelled) return (await ViewsAsync([t], ct))[0];
        if (t.Status == StockTransferStatus.Draft)
        {
            actor.Require(Permissions.InventoryTransfer);
            audit.Add(actor.CompanyId, "stock_transfer.cancelled", nameof(StockTransfer), t.Id);
        }
        else
        {
            actor.Require(Permissions.InventoryApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("stock_transfer.reason_required", "A reason is required to cancel a posted transfer.");
            actor.RequireBranch((await db.Warehouses.AsNoTracking().FirstAsync(w => w.Id == t.ToWarehouseId, ct)).BranchId);
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, t.Id, ct);
            await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
            await stock.ReverseAsync(moved, t.TransferDate, ct);
            audit.Add(actor.CompanyId, "stock_transfer.cancelled", nameof(StockTransfer), t.Id, new { reason });
        }
        t.Status = StockTransferStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, StockTransfer t, StockTransferInput input, CancellationToken ct)
    {
        if (input.FromWarehouseId == input.ToWarehouseId) throw new BusinessRuleException("stock_transfer.warehouses", "Choose two different warehouses.");
        var from = await inventory.WarehouseAsync(actor, input.FromWarehouseId, null, ct);
        var to = await inventory.WarehouseAsync(actor, input.ToWarehouseId, null, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("stock_transfer.lines", "Add at least one line.");
        var items = await inventory.ItemsAsync(actor.CompanyId, input.Lines.Select(l => (Guid?)l.ItemId), requireActive: true, ct);
        t.FromWarehouseId = from.Id; t.ToWarehouseId = to.Id; t.BranchId = from.BranchId; t.TransferDate = input.TransferDate;
        t.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            var r = items[l.ItemId];
            if (!r.IsStock) throw new BusinessRuleException("stock_transfer.item", $"Line {n}: {r.Item.Code} is a service item.");
            InventoryRules.ValidateQuantity(l.Quantity, r.AllowsFraction, n);
            t.Lines.Add(new StockTransferLine
            {
                TransferId = t.Id, LineNo = n, ItemId = r.Item.Id, Quantity = l.Quantity, BatchNo = r.Item.TrackBatch ? InventorySupport.Batch(l.BatchNo) : null,
            });
        }
    }

    private async Task<StockTransfer> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM stock_transfers WHERE id = {id} FOR UPDATE", ct);
        var t = await db.StockTransfers.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (t is null || !actor.CanAccessBranch(t.BranchId)) throw new NotFoundException("Stock transfer not found.");
        return t;
    }

    private async Task<List<StockTransferView>> ViewsAsync(IReadOnlyList<StockTransfer> list, CancellationToken ct)
    {
        var whIds = list.SelectMany(t => new[] { t.FromWarehouseId, t.ToWarehouseId }).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var itemIds = list.SelectMany(t => t.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await (from i in db.Items.AsNoTracking() join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                           where itemIds.Contains(i.Id) select new { i.Id, i.Code, i.Name, Unit = u.Code }).ToDictionaryAsync(x => x.Id, ct);
        return list.Select(t => new StockTransferView(t.Id, t.Number, t.BranchId, t.FromWarehouseId, whs.GetValueOrDefault(t.FromWarehouseId, ""), t.ToWarehouseId,
            whs.GetValueOrDefault(t.ToWarehouseId, ""), t.TransferDate, t.Status, t.Notes, t.TotalValue, t.CreatedBy, t.CreatedAt, t.PostedBy, t.PostedAt,
            t.Lines.OrderBy(l => l.LineNo).Select(l => new StockTransferLineView(l.Id, l.LineNo, l.ItemId, items[l.ItemId].Code, items[l.ItemId].Name, items[l.ItemId].Unit,
                l.Quantity, l.BatchNo, l.PostedValue)).ToList())).ToList();
    }
}
