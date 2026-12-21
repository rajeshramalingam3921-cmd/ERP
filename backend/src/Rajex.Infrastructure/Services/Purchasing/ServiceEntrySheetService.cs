using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record ServiceEntryLineInput(Guid PurchaseOrderLineId, decimal Quantity, [MaxLength(500)] string? Remarks);
public record ServiceEntryInput(Guid PurchaseOrderId, DateOnly EntryDate, DateOnly PeriodFrom, DateOnly PeriodTo, [Required, MaxLength(2000)] string WorkDone,
    [MaxLength(100)] string? SupplierReference, [Required, MinLength(1), MaxLength(200)] List<ServiceEntryLineInput> Lines);
public record ServiceEntryReasonInput([Required, MaxLength(500)] string Reason);
public record ServiceEntryLineView(Guid Id, int LineNo, Guid PurchaseOrderLineId, string Description, string Uom, decimal Quantity, decimal Rate, decimal Amount, string? Remarks);
public record ServiceEntryView(Guid Id, string? Number, Guid BranchId, Guid PurchaseOrderId, string? PurchaseOrderNumber, Guid SupplierId, string SupplierName,
    DateOnly EntryDate, DateOnly PeriodFrom, DateOnly PeriodTo, string WorkDone, string? SupplierReference, ServiceEntryStatus Status, decimal TotalAmount,
    Guid? CreatedBy, string? CreatedByName, DateTimeOffset? SubmittedAt, string? ApprovedByName, DateTimeOffset? ApprovedAt, string? RejectionReason,
    string? CancelReason, Guid? GoodsReceiptId, string? GoodsReceiptNumber, DateTimeOffset CreatedAt, IReadOnlyList<ServiceEntryLineView> Lines);
/// <summary>A service line of an approved order: ordered, already received (posted receipts and approved sheets), waiting on submitted sheets, and open.</summary>
public record ServiceOrderLine(Guid Id, int LineNo, string Description, string Uom, decimal Rate, decimal Ordered, decimal Received, decimal Pending, decimal Open);
public record ServiceOrder(Guid Id, string? Number, Guid SupplierId, string SupplierName, DateOnly OrderDate, IReadOnlyList<ServiceOrderLine> Lines);

/// <summary>
/// Service entry sheets (3.8). Whoever receives purchased services (purchase.receive) records what was done against the service lines of
/// an approved purchase order and submits the sheet; someone else with purchase.approve approves it. Approval creates and posts an
/// ordinary goods receipt for those lines (Dr the order line's ledger / Cr GRNI at the order rate), so supplier bills match it like any
/// receipt. Quantities waiting on submitted sheets count against the open quantity, so two sheets cannot both use the same balance.
/// </summary>
public class ServiceEntrySheetService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, GoodsReceiptService receipts, AuditWriter audit)
{
    public const string DocType = "SERVICE_ENTRY";
    public const string Prefix = "SES";
    private const int MaxRows = 500;

    public async Task<IReadOnlyList<ServiceEntryView>> ListAsync(Actor actor, ServiceEntryStatus? status, Guid? purchaseOrderId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.ServiceEntrySheets.AsNoTracking().Include(s => s.Lines).Where(s => s.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(s => scope.Contains(s.BranchId));
        if (status is { } st) q = q.Where(s => s.Status == st);
        if (purchaseOrderId is { } po) q = q.Where(s => s.PurchaseOrderId == po);
        var rows = await q.OrderByDescending(s => s.EntryDate).ThenByDescending(s => s.CreatedAt).Take(MaxRows).ToListAsync(ct);
        return await ViewsAsync(rows, ct);
    }

    public async Task<ServiceEntryView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var s = await db.ServiceEntrySheets.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (s is null || !actor.CanAccessBranch(s.BranchId)) throw new NotFoundException("Service entry sheet not found.");
        return (await ViewsAsync([s], ct))[0];
    }

    /// <summary>Approved, open purchase orders in the caller's branches that have service (non-stock) lines, with their open quantities.</summary>
    public async Task<IReadOnlyList<ServiceOrder>> OrdersAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        var q = db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).Where(p => p.CompanyId == actor.CompanyId && p.Status == PurchaseOrderStatus.Approved);
        if (actor.BranchScope is { } scope) q = q.Where(p => scope.Contains(p.BranchId));
        var orders = await q.OrderByDescending(p => p.OrderDate).Take(MaxRows).ToListAsync(ct);
        var items = await inventory.ItemsAsync(actor.CompanyId, orders.SelectMany(o => o.Lines).Select(l => l.ItemId), requireActive: false, ct);
        var pending = await PendingAsync(orders.Select(o => o.Id).ToList(), null, ct);
        var supplierIds = orders.Select(o => o.SupplierId).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var result = new List<ServiceOrder>();
        foreach (var o in orders)
        {
            var lines = o.Lines.Where(l => IsService(l, items)).OrderBy(l => l.LineNo).Select(l =>
            {
                var waiting = pending.GetValueOrDefault(l.Id);
                return new ServiceOrderLine(l.Id, l.LineNo, l.Description, l.Uom, l.Rate, l.Quantity, l.ReceivedQuantity, waiting,
                    Math.Max(0, l.Quantity - l.ReceivedQuantity - waiting));
            }).Where(l => l.Open > 0 || l.Pending > 0).ToList();
            if (lines.Count > 0) result.Add(new ServiceOrder(o.Id, o.Number, o.SupplierId, suppliers.GetValueOrDefault(o.SupplierId, ""), o.OrderDate, lines));
        }
        return result;
    }

    public async Task<(ServiceEntryView View, bool Replayed)> CreateAsync(Actor actor, ServiceEntryInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        if (key is not null && await db.ServiceEntrySheets.AsNoTracking().Include(s => s.Lines)
                .FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId && s.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync([prior], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = new ServiceEntrySheet { CompanyId = actor.CompanyId, Status = ServiceEntryStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, s, input, ct);
        s.Number = await support.NumberAsync(actor.CompanyId, s.BranchId, s.EntryDate, DocType, Prefix, ct);
        db.ServiceEntrySheets.Add(s);
        audit.Add(actor.CompanyId, "service_entry.created", nameof(ServiceEntrySheet), s.Id, new { s.Number, s.TotalAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.ServiceEntrySheets.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([s], ct))[0], false);
    }

    public async Task<ServiceEntryView> UpdateAsync(Actor actor, Guid id, ServiceEntryInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status != ServiceEntryStatus.Draft) throw new BusinessRuleException("service_entry.state", $"A {s.Status} sheet cannot be changed.");
        if (input.PurchaseOrderId != s.PurchaseOrderId) throw new BusinessRuleException("service_entry.order", "The purchase order of a numbered sheet cannot change.");
        db.ServiceEntryLines.RemoveRange(s.Lines);
        await db.SaveChangesAsync(ct);
        s.Lines.Clear();
        await ApplyAsync(actor, s, input, ct);
        s.UpdatedAt = DateTimeOffset.UtcNow; s.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "service_entry.updated", nameof(ServiceEntrySheet), s.Id, new { s.Number, s.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    public async Task<ServiceEntryView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == ServiceEntryStatus.Submitted) { await tx.CommitAsync(ct); return (await ViewsAsync([s], ct))[0]; }
        if (s.Status != ServiceEntryStatus.Draft) throw new BusinessRuleException("service_entry.state", $"A {s.Status} sheet cannot be submitted.");
        await support.LockAsync("purchase_orders", s.PurchaseOrderId, ct);   // serialises sheets drawing on the same order
        await CheckOpenAsync(s, ct);
        s.Status = ServiceEntryStatus.Submitted; s.SubmittedBy = actor.UserId; s.SubmittedAt = DateTimeOffset.UtcNow; s.RejectionReason = null;
        audit.Add(actor.CompanyId, "service_entry.submitted", nameof(ServiceEntrySheet), s.Id, new { s.Number, s.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    /// <summary>
    /// Approves a submitted sheet: posts a goods receipt for its lines and links it. Safe to repeat: the receipt is created under a key fixed
    /// to this submission, so a retry finds the same receipt (and posts it if an earlier attempt stopped before posting).
    /// </summary>
    public async Task<ServiceEntryView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        var s = await LoadAsync(actor, id, ct);
        if (s.Status == ServiceEntryStatus.Approved) return (await ViewsAsync([s], ct))[0];
        if (s.Status != ServiceEntryStatus.Submitted) throw new BusinessRuleException("service_entry.state", $"Only submitted sheets can be approved (this one is {s.Status}).");
        EnsureChecker(actor, s);

        var grnInput = new GoodsReceiptInput(s.PurchaseOrderId, s.EntryDate, s.SupplierReference,
            $"Service entry sheet {s.Number}: {s.PeriodFrom:dd MMM yyyy} to {s.PeriodTo:dd MMM yyyy}",
            s.Lines.OrderBy(l => l.LineNo).Select(l => new GoodsReceiptLineInput(l.PurchaseOrderLineId, l.Quantity)).ToList());
        var (grn, _) = await receipts.CreateCoreAsync(actor, grnInput, ReceiptKey(s), ct);
        if (grn.Status == ReceiptStatus.Draft) grn = await receipts.PostCoreAsync(actor, grn.Id, ct);
        if (grn.Status != ReceiptStatus.Posted) throw new BusinessRuleException("service_entry.receipt", $"Receipt {grn.Number} is {grn.Status}; the sheet was not approved.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(actor, id, ct);
        if (locked.Status == ServiceEntryStatus.Submitted)
        {
            locked.Status = ServiceEntryStatus.Approved; locked.ApprovedBy = actor.UserId; locked.ApprovedAt = DateTimeOffset.UtcNow; locked.GoodsReceiptId = grn.Id;
            audit.Add(actor.CompanyId, "service_entry.approved", nameof(ServiceEntrySheet), locked.Id, new { locked.Number, receipt = grn.Number, locked.TotalAmount });
            await db.SaveChangesAsync(ct);
        }
        else if (locked.GoodsReceiptId != grn.Id)
            throw new BusinessRuleException("service_entry.state", $"The sheet was {locked.Status} meanwhile; receipt {grn.Number} was posted and must be cancelled on the receipts page.");
        await tx.CommitAsync(ct);
        return (await ViewsAsync([locked], ct))[0];
    }

    /// <summary>Sends a submitted sheet back to draft with the reason; the person who entered it can correct and resubmit it.</summary>
    public async Task<ServiceEntryView> RejectAsync(Actor actor, Guid id, ServiceEntryReasonInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        var why = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("service_entry.reason", "Give the reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status != ServiceEntryStatus.Submitted) throw new BusinessRuleException("service_entry.state", $"Only submitted sheets can be rejected (this one is {s.Status}).");
        EnsureChecker(actor, s);
        await DropDraftReceiptAsync(actor, s, ct);
        s.Status = ServiceEntryStatus.Draft; s.RejectionReason = why; s.SubmittedAt = null; s.SubmittedBy = null;
        s.UpdatedAt = DateTimeOffset.UtcNow; s.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "service_entry.rejected", nameof(ServiceEntrySheet), s.Id, new { s.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    public async Task<ServiceEntryView> CancelAsync(Actor actor, Guid id, ServiceEntryReasonInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseReceive);
        var why = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("service_entry.reason", "Give the reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == ServiceEntryStatus.Cancelled) { await tx.CommitAsync(ct); return (await ViewsAsync([s], ct))[0]; }
        if (s.Status == ServiceEntryStatus.Approved)
            throw new BusinessRuleException("service_entry.state", "An approved sheet has a posted receipt; cancel that receipt on the receipts page instead.");
        await DropDraftReceiptAsync(actor, s, ct);
        s.Status = ServiceEntryStatus.Cancelled; s.CancelReason = why; s.UpdatedAt = DateTimeOffset.UtcNow; s.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "service_entry.cancelled", nameof(ServiceEntrySheet), s.Id, new { s.Number, reason = why });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([s], ct))[0];
    }

    // ---------------------------------------------------------------- helpers

    private static string? ReceiptKey(ServiceEntrySheet s) => s.SubmittedAt is { } at ? $"ses:{s.Id:N}:{at.UtcTicks}" : null;

    private static void EnsureChecker(Actor actor, ServiceEntrySheet s)
    {
        if (s.CreatedBy == actor.UserId || s.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or reject a service entry sheet you entered or submitted.");
    }

    /// <summary>An approval that failed after creating its receipt leaves a draft receipt; it is cancelled when the sheet is rejected or cancelled.</summary>
    private async Task DropDraftReceiptAsync(Actor actor, ServiceEntrySheet s, CancellationToken ct)
    {
        if (ReceiptKey(s) is not { } key) return;
        var draft = await db.GoodsReceipts.FirstOrDefaultAsync(g => g.CompanyId == s.CompanyId && g.IdempotencyKey == key && g.Status == ReceiptStatus.Draft, ct);
        if (draft is null) return;
        draft.Status = ReceiptStatus.Cancelled; draft.UpdatedAt = DateTimeOffset.UtcNow; draft.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "grn.cancelled", nameof(GoodsReceipt), draft.Id, new { draft.Number, serviceEntry = s.Number });
    }

    private static bool IsService(PurchaseOrderLine l, IReadOnlyDictionary<Guid, ItemRef> items) => l.ItemId is not { } i || !items[i].IsStock;

    /// <summary>Quantities on submitted sheets per order line, optionally leaving one sheet out.</summary>
    private async Task<Dictionary<Guid, decimal>> PendingAsync(IReadOnlyList<Guid> orderIds, Guid? exceptSheet, CancellationToken ct) =>
        await (from l in db.ServiceEntryLines
               join s in db.ServiceEntrySheets on l.SheetId equals s.Id
               where orderIds.Contains(s.PurchaseOrderId) && s.Status == ServiceEntryStatus.Submitted && s.Id != exceptSheet
               group l by l.PurchaseOrderLineId into g
               select new { g.Key, Qty = g.Sum(x => x.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);

    private async Task CheckOpenAsync(ServiceEntrySheet s, CancellationToken ct)
    {
        var po = await db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).FirstAsync(p => p.Id == s.PurchaseOrderId, ct);
        if (po.Status != PurchaseOrderStatus.Approved) throw new BusinessRuleException("service_entry.order", $"The purchase order is {po.Status}.");
        var pending = await PendingAsync([po.Id], s.Id, ct);
        var lines = po.Lines.ToDictionary(l => l.Id);
        foreach (var g in s.Lines.GroupBy(l => l.PurchaseOrderLineId))
        {
            var pl = lines[g.Key];
            var open = pl.Quantity - pl.ReceivedQuantity - pending.GetValueOrDefault(g.Key);
            if (g.Sum(x => x.Quantity) > open)
                throw new BusinessRuleException("service_entry.quantity", $"{pl.Description}: only {Math.Max(0, open):0.###} {pl.Uom} is still open on the order (received and submitted sheets count).");
        }
    }

    private async Task ApplyAsync(Actor actor, ServiceEntrySheet s, ServiceEntryInput input, CancellationToken ct)
    {
        var po = await db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == input.PurchaseOrderId && p.CompanyId == actor.CompanyId, ct);
        if (po is null || !actor.CanAccessBranch(po.BranchId)) throw new BusinessRuleException("service_entry.order", "Purchase order not found.");
        if (po.Status != PurchaseOrderStatus.Approved) throw new BusinessRuleException("service_entry.order", $"Services are entered only against an approved, open purchase order (this one is {po.Status}).");
        if (input.PeriodTo < input.PeriodFrom) throw new BusinessRuleException("service_entry.period", "The period ends before it starts.");
        if (input.EntryDate < po.OrderDate) throw new BusinessRuleException("service_entry.date", "The entry date is before the order date.");
        if (input.EntryDate < input.PeriodFrom) throw new BusinessRuleException("service_entry.date", "The entry date is before the service period starts.");
        if (input.EntryDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("service_entry.date", "The entry date is in the future.");
        s.PurchaseOrderId = po.Id; s.BranchId = po.BranchId; s.SupplierId = po.SupplierId;
        s.EntryDate = input.EntryDate; s.PeriodFrom = input.PeriodFrom; s.PeriodTo = input.PeriodTo;
        s.WorkDone = PurchasingSupport.Clean(input.WorkDone, 2000) ?? throw new BusinessRuleException("service_entry.work_done", "Describe the work done.");
        s.SupplierReference = PurchasingSupport.Clean(input.SupplierReference, 100);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("service_entry.lines", "Add at least one line.");
        var lines = po.Lines.ToDictionary(l => l.Id);
        var items = await inventory.ItemsAsync(actor.CompanyId, po.Lines.Select(l => l.ItemId), requireActive: false, ct);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!lines.TryGetValue(l.PurchaseOrderLineId, out var pl)) throw new BusinessRuleException("service_entry.line", $"Line {n}: not a line of this purchase order.");
            if (!IsService(pl, items)) throw new BusinessRuleException("service_entry.stock_line", $"Line {n}: {pl.Description} is a stock item; receive it with a goods receipt.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            if (l.Quantity > pl.Quantity - pl.ReceivedQuantity)
                throw new BusinessRuleException("service_entry.quantity", $"Line {n}: only {pl.Quantity - pl.ReceivedQuantity:0.###} {pl.Uom} of {pl.Description} is still open on the order.");
            s.Lines.Add(new ServiceEntryLine
            {
                SheetId = s.Id, PurchaseOrderLineId = pl.Id, LineNo = n, Quantity = l.Quantity, Rate = pl.Rate, Amount = PurchaseRules.LineAmount(l.Quantity, pl.Rate),
                Remarks = PurchasingSupport.Clean(l.Remarks, 500),
            });
        }
        s.TotalAmount = s.Lines.Sum(x => x.Amount);
    }

    private async Task<ServiceEntrySheet> LoadAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var s = await db.ServiceEntrySheets.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (s is null || !actor.CanAccessBranch(s.BranchId)) throw new NotFoundException("Service entry sheet not found.");
        return s;
    }

    private async Task<ServiceEntrySheet> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM service_entry_sheets WHERE id = {id} FOR UPDATE", ct);
        var s = await db.ServiceEntrySheets.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (s is null || !actor.CanAccessBranch(s.BranchId)) throw new NotFoundException("Service entry sheet not found.");
        return s;
    }

    private async Task<List<ServiceEntryView>> ViewsAsync(IReadOnlyList<ServiceEntrySheet> rows, CancellationToken ct)
    {
        var poIds = rows.Select(r => r.PurchaseOrderId).Distinct().ToList();
        var orders = await db.PurchaseOrders.AsNoTracking().Include(p => p.Lines).Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var supIds = rows.Select(r => r.SupplierId).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var userIds = rows.SelectMany(r => new[] { r.CreatedBy, r.ApprovedBy }).Where(u => u is not null).Select(u => u!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var grnIds = rows.Where(r => r.GoodsReceiptId is not null).Select(r => r.GoodsReceiptId!.Value).ToList();
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => grnIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Number, ct);
        return rows.Select(r =>
        {
            var po = orders.GetValueOrDefault(r.PurchaseOrderId);
            var poLines = po?.Lines.ToDictionary(l => l.Id) ?? [];
            return new ServiceEntryView(r.Id, r.Number, r.BranchId, r.PurchaseOrderId, po?.Number, r.SupplierId, suppliers.GetValueOrDefault(r.SupplierId, ""),
                r.EntryDate, r.PeriodFrom, r.PeriodTo, r.WorkDone, r.SupplierReference, r.Status, r.TotalAmount, r.CreatedBy,
                r.CreatedBy is { } cb ? names.GetValueOrDefault(cb) : null, r.SubmittedAt, r.ApprovedBy is { } ab ? names.GetValueOrDefault(ab) : null, r.ApprovedAt,
                r.RejectionReason, r.CancelReason, r.GoodsReceiptId, r.GoodsReceiptId is { } g ? grns.GetValueOrDefault(g) : null, r.CreatedAt,
                r.Lines.OrderBy(l => l.LineNo).Select(l =>
                {
                    var pl = poLines.GetValueOrDefault(l.PurchaseOrderLineId);
                    return new ServiceEntryLineView(l.Id, l.LineNo, l.PurchaseOrderLineId, pl?.Description ?? "", pl?.Uom ?? "", l.Quantity, l.Rate, l.Amount, l.Remarks);
                }).ToList());
        }).ToList();
    }
}
