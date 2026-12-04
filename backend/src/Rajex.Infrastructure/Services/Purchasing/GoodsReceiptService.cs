using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record GoodsReceiptLineInput(Guid PurchaseOrderLineId, decimal Quantity);
public record GoodsReceiptInput(Guid PurchaseOrderId, DateOnly ReceiptDate, [MaxLength(100)] string? SupplierDeliveryNote, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<GoodsReceiptLineInput> Lines);

public record GoodsReceiptLineView(Guid Id, int LineNo, Guid PurchaseOrderLineId, string Description, string Uom, decimal Quantity, decimal Rate, decimal Amount,
    decimal InvoicedQuantity, decimal InvoicedAmount, decimal GstRate);
public record GoodsReceiptView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, Guid PurchaseOrderId, string? PurchaseOrderNumber,
    DateOnly ReceiptDate, string? SupplierDeliveryNote, ReceiptStatus Status, decimal TotalAmount, Guid? JournalId, string? Notes, Guid? CreatedBy,
    DateTimeOffset CreatedAt, IReadOnlyList<GoodsReceiptLineView> Lines);

public class GoodsReceiptService(RajexDbContext db, PurchasingSupport support, JournalService journals, AuditWriter audit)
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

    public async Task<(GoodsReceiptView View, bool Replayed)> CreateAsync(Actor actor, GoodsReceiptInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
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
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!poLines.TryGetValue(l.PurchaseOrderLineId, out var pl)) throw new BusinessRuleException("grn.line", $"Line {n}: not a line of this purchase order.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            g.Lines.Add(new GoodsReceiptLine
            {
                GoodsReceiptId = g.Id, PurchaseOrderLineId = pl.Id, LineNo = n, Quantity = l.Quantity, Rate = pl.Rate, Amount = PurchaseRules.LineAmount(l.Quantity, pl.Rate),
            });
        }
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
    public async Task<GoodsReceiptView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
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
            await support.LockAsync("purchase_orders", g.PurchaseOrderId, ct);
            var poLines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == g.PurchaseOrderId).ToDictionaryAsync(l => l.Id, ct);
            foreach (var l in g.Lines) poLines[l.PurchaseOrderLineId].ReceivedQuantity -= l.Quantity;
            if (g.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? g.ReceiptDate, $"GRN {g.Number} cancelled: {reason.Trim()}", ct);
            g.Status = ReceiptStatus.Cancelled;
            audit.Add(actor.CompanyId, "grn.cancelled", nameof(GoodsReceipt), g.Id, new { reason, reversed = g.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([g], ct))[0];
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
        return list.Select(g => new GoodsReceiptView(g.Id, g.Number, g.BranchId, g.SupplierId, names.GetValueOrDefault(g.SupplierId, ""), g.PurchaseOrderId,
            pos.GetValueOrDefault(g.PurchaseOrderId), g.ReceiptDate, g.SupplierDeliveryNote, g.Status, g.TotalAmount, g.JournalId, g.Notes, g.CreatedBy, g.CreatedAt,
            g.Lines.OrderBy(l => l.LineNo).Select(l => new GoodsReceiptLineView(l.Id, l.LineNo, l.PurchaseOrderLineId, pls[l.PurchaseOrderLineId].Description,
                pls[l.PurchaseOrderLineId].Uom, l.Quantity, l.Rate, l.Amount, l.InvoicedQuantity, l.InvoicedAmount, pls[l.PurchaseOrderLineId].GstRate)).ToList())).ToList();
    }
}
