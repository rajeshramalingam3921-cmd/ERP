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

public record StockAdjustmentLineInput(Guid ItemId, decimal Quantity, decimal? UnitCost, [MaxLength(40)] string? BatchNo, DateOnly? ExpiryDate,
    [MaxLength(10000)] List<string>? SerialNos = null, bool FromBlocked = false);
public record StockAdjustmentInput(Guid WarehouseId, StockAdjustmentKind Kind, DateOnly AdjustmentDate, Guid? OffsetAccountId, [Required, MaxLength(500)] string Reason,
    [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(500)] List<StockAdjustmentLineInput> Lines, Guid? MaintenanceWorkOrderId = null);

public record StockAdjustmentLineView(Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemName, string Unit, decimal Quantity, decimal? UnitCost,
    string? BatchNo, DateOnly? ExpiryDate, decimal? BookQuantity, decimal PostedQuantity, decimal PostedValue, IReadOnlyList<string>? SerialNos = null, bool FromBlocked = false);
public record StockAdjustmentView(Guid Id, string? Number, StockAdjustmentKind Kind, Guid BranchId, Guid WarehouseId, string WarehouseCode, DateOnly AdjustmentDate,
    StockAdjustmentStatus Status, Guid? OffsetAccountId, string Reason, string? Notes, decimal TotalValue, Guid? JournalId, string? RejectionReason,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? SubmittedBy, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IReadOnlyList<StockAdjustmentLineView> Lines,
    Guid? MaintenanceWorkOrderId = null, string? MaintenanceWorkOrderNumber = null);

/// <summary>
/// Stock adjustments: opening stock, receipts and issues that are not purchases or sales (samples, scrap, own use), and physical counts.
/// Posting moves stock and posts the matching journal: opening stock against the opening-balance account, counts against inventory
/// adjustments, receipts/issues against the chosen ledger. When the company requires it, a second person approves before posting.
/// </summary>
public class StockAdjustmentService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, StockEngine stock, JournalService journals, AuditWriter audit,
    StockReservationService hardReservations, MaterialReservationService materials, WorkflowService workflow)
{
    public const string DocType = "STOCK_ADJUSTMENT";
    public const string Prefix = "SA";
    public const string Source = "StockAdjustment";

    private static readonly AccountSubtype[] NotAsOffset =
    [
        AccountSubtype.Inventory, AccountSubtype.Receivable, AccountSubtype.Payable, AccountSubtype.GrniClearing, AccountSubtype.TaxInput,
        AccountSubtype.TaxOutput, AccountSubtype.InputCgst, AccountSubtype.InputSgst, AccountSubtype.InputIgst, AccountSubtype.OutputCgst,
        AccountSubtype.OutputSgst, AccountSubtype.OutputIgst, AccountSubtype.RetainedEarnings,
    ];

    public async Task<Paged<StockAdjustmentView>> ListAsync(Actor actor, StockAdjustmentStatus? status, StockAdjustmentKind? kind, Guid? warehouseId, PageRequest page, CancellationToken ct = default,
        Guid? workOrderId = null)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.StockAdjustments.AsNoTracking().Include(a => a.Lines).Where(a => a.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(a => scope.Contains(a.BranchId));
        if (status is { } s) q = q.Where(a => a.Status == s);
        if (kind is { } k) q = q.Where(a => a.Kind == k);
        if (warehouseId is { } w) q = q.Where(a => a.WarehouseId == w);
        if (workOrderId is { } wo) q = q.Where(a => a.MaintenanceWorkOrderId == wo);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(a => a.AdjustmentDate).ThenByDescending(a => a.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<StockAdjustmentView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<StockAdjustmentView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var a = await db.StockAdjustments.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || !actor.CanAccessBranch(a.BranchId)) throw new NotFoundException("Stock adjustment not found.");
        return (await ViewsAsync([a], ct))[0];
    }

    public async Task<(StockAdjustmentView View, bool Replayed)> CreateAsync(Actor actor, StockAdjustmentInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        if (key is not null && await db.StockAdjustments.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = new StockAdjustment { CompanyId = actor.CompanyId, Status = StockAdjustmentStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, a, input, ct);
        a.Number = await support.NumberAsync(actor.CompanyId, a.BranchId, a.AdjustmentDate, DocType, Prefix, ct);
        db.StockAdjustments.Add(a);
        audit.Add(actor.CompanyId, "stock_adjustment.created", nameof(StockAdjustment), a.Id, new { a.Number, a.Kind });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.StockAdjustments.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([a], ct))[0], false);
    }

    public async Task<StockAdjustmentView> UpdateAsync(Actor actor, Guid id, StockAdjustmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status != StockAdjustmentStatus.Draft) throw new BusinessRuleException("stock_adjustment.not_editable", $"A {a.Status} adjustment cannot be edited.");
        db.StockAdjustmentLines.RemoveRange(a.Lines);
        await db.SaveChangesAsync(ct);
        a.Lines.Clear();
        var number = a.Number;
        await ApplyAsync(actor, a, input, ct);
        a.Number = number;
        audit.Add(actor.CompanyId, "stock_adjustment.updated", nameof(StockAdjustment), a.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    /// <summary>Submits for approval, or posts straight away when the company does not require approval.</summary>
    public async Task<StockAdjustmentView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status is StockAdjustmentStatus.PendingApproval or StockAdjustmentStatus.Posted) return (await ViewsAsync([a], ct))[0];
        if (a.Status != StockAdjustmentStatus.Draft) throw new BusinessRuleException("stock_adjustment.state", $"Only drafts can be submitted (current: {a.Status}).");
        a.SubmittedBy = actor.UserId; a.SubmittedAt = DateTimeOffset.UtcNow; a.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequireStockAdjustmentApproval || await workflow.AppliesAsync(actor.CompanyId, nameof(StockAdjustment),
                await StockAdjustmentWorth.Lines(db, actor.CompanyId).Where(l => l.AdjustmentId == a.Id).SumAsync(l => l.Value, ct), ct))
        {
            a.Status = StockAdjustmentStatus.PendingApproval;
            audit.Add(actor.CompanyId, "stock_adjustment.submitted", nameof(StockAdjustment), a.Id);
        }
        else await PostCoreAsync(actor, a, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    public async Task<StockAdjustmentView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(StockAdjustment), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status == StockAdjustmentStatus.Posted && a.ApprovedBy == actor.UserId) return (await ViewsAsync([a], ct))[0];
        if (a.Status != StockAdjustmentStatus.PendingApproval) throw new BusinessRuleException("stock_adjustment.state", $"Only adjustments awaiting approval can be approved (current: {a.Status}).");
        EnsureNotMaker(actor, a);
        if (await workflow.ApproveAsync(actor, nameof(StockAdjustment), a.Id, note, ct))
        {
            a.ApprovedBy = actor.UserId; a.ApprovedAt = DateTimeOffset.UtcNow;
            await PostCoreAsync(actor, a, ct);
            PurchasingSupport.EnsureWithinLimit(actor, a.Lines.Sum(l => Math.Abs(l.PostedValue)), "Stock adjustment");
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    public async Task<StockAdjustmentView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(StockAdjustment), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("stock_adjustment.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status != StockAdjustmentStatus.PendingApproval) throw new BusinessRuleException("stock_adjustment.state", $"Only adjustments awaiting approval can be rejected (current: {a.Status}).");
        EnsureNotMaker(actor, a);
        await workflow.RejectAsync(actor, nameof(StockAdjustment), a.Id, reason, ct);
        a.Status = StockAdjustmentStatus.Draft; a.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "stock_adjustment.rejected", nameof(StockAdjustment), a.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    /// <summary>Unposted adjustments are cancelled; a posted one is reversed (stock and journal), never deleted.</summary>
    public async Task<StockAdjustmentView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAsync(actor, id, ct);
        if (a.Status == StockAdjustmentStatus.Cancelled) return (await ViewsAsync([a], ct))[0];
        if (a.Status is StockAdjustmentStatus.Draft or StockAdjustmentStatus.PendingApproval)
        {
            actor.Require(Permissions.InventoryAdjust);
            a.Status = StockAdjustmentStatus.Cancelled;
            audit.Add(actor.CompanyId, "stock_adjustment.cancelled", nameof(StockAdjustment), a.Id);
        }
        else
        {
            actor.Require(Permissions.InventoryApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("stock_adjustment.reason_required", "A reason is required to cancel a posted adjustment.");
            var date = reversalDate ?? a.AdjustmentDate;
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, a.Id, ct);
            if (moved.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
                await stock.ReverseAsync(moved, date, ct);
            }
            if (a.JournalId is { } jid) await journals.ReverseSystemJournalAsync(actor, jid, date, $"Stock adjustment {a.Number} cancelled: {reason.Trim()}", ct);
            a.Status = StockAdjustmentStatus.Cancelled;
            audit.Add(actor.CompanyId, "stock_adjustment.cancelled", nameof(StockAdjustment), a.Id, new { reason, reversed = a.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([a], ct))[0];
    }

    private async Task PostCoreAsync(Actor actor, StockAdjustment a, CancellationToken ct)
    {
        if (a.MaintenanceWorkOrderId is { } woId) await WorkOrderAsync(actor, woId, ct);
        var w = await db.Warehouses.AsNoTracking().FirstAsync(x => x.Id == a.WarehouseId, ct);
        if (!w.IsActive) throw new BusinessRuleException("warehouse.inactive", $"Warehouse {w.Code} is inactive.");
        var items = await inventory.ItemsAsync(actor.CompanyId, a.Lines.Select(l => (Guid?)l.ItemId), requireActive: false, ct);
        // A spare-part issue to a maintenance work order honours hard reservations: it may not take stock held for sales or other orders, and it
        // consumes the work order's own reservation. That needs every warehouse of the branch locked.
        var spareIssue = a.Kind == StockAdjustmentKind.Issue && a.MaintenanceWorkOrderId is not null && await hardReservations.EnabledAsync(actor.CompanyId, ct);
        var keys = a.Lines.Select(l => (l.ItemId, a.WarehouseId)).ToList();
        if (spareIssue) keys.AddRange(await hardReservations.BranchKeysAsync(actor.CompanyId, a.BranchId, a.Lines.Select(l => l.ItemId), ct));
        await stock.LockAsync(actor.CompanyId, actor.UserId, keys.Distinct(), ct);
        if (spareIssue)
            await materials.CheckIssueAsync(actor.CompanyId, a.BranchId, a.MaintenanceWorkOrderId!.Value,
                a.Lines.Where(l => !l.FromBlocked).GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity)),
                await hardReservations.BranchWarehousesAsync(actor.CompanyId, a.BranchId, ct), "stock_adjustment.reserved", ct);
        var source = new StockSource(Source, a.Id, a.Number, a.BranchId, a.AdjustmentDate);
        var byAccount = new Dictionary<Guid, decimal>();
        foreach (var l in a.Lines.OrderBy(x => x.LineNo))
        {
            var item = items[l.ItemId].Item;
            decimal moved = 0, value = 0;
            switch (a.Kind)
            {
                case StockAdjustmentKind.Opening or StockAdjustmentKind.Receipt:
                    (moved, value) = (l.Quantity, PurchaseRules.Money(l.Quantity * (l.UnitCost ?? 0)));
                    await stock.ReceiveAsync(source, new StockIn(item.Id, a.WarehouseId, moved, value, l.BatchNo, l.ExpiryDate, l.Id, Serials: l.SerialNos), ct);
                    break;
                case StockAdjustmentKind.Issue:
                    var outs = await stock.IssueAsync(source, new StockOut(item.Id, a.WarehouseId, l.Quantity, l.BatchNo, l.Id, Serials: l.SerialNos,
                        From: l.FromBlocked ? StockUse.Blocked : StockUse.Unrestricted), ct);
                    (moved, value) = (-l.Quantity, outs.Sum(m => m.Value));
                    break;
                case StockAdjustmentKind.Count:
                    var book = item.TrackBatch
                        ? await db.StockBatches.Where(b => b.ItemId == item.Id && b.WarehouseId == a.WarehouseId && b.BatchNo == l.BatchNo).Select(b => (decimal?)b.Quantity).FirstOrDefaultAsync(ct) ?? 0
                        : await db.StockBalances.Where(b => b.ItemId == item.Id && b.WarehouseId == a.WarehouseId).Select(b => b.Quantity).FirstAsync(ct);
                    l.BookQuantity = book;
                    var diff = InventoryRules.CountDifference(l.Quantity, book);
                    if (diff > 0)
                    {
                        var bal = await db.StockBalances.AsNoTracking().Where(b => b.ItemId == item.Id && b.WarehouseId == a.WarehouseId).Select(b => new { b.Quantity, b.Value }).FirstAsync(ct);
                        var unitCost = l.UnitCost ?? (bal.Quantity > 0 ? bal.Value / bal.Quantity : throw new BusinessRuleException("stock_adjustment.unit_cost",
                            $"Line {l.LineNo}: {item.Code} has no stock to take a cost from; enter the unit cost of the surplus."));
                        (moved, value) = (diff, PurchaseRules.Money(diff * unitCost));
                        await stock.ReceiveAsync(source, new StockIn(item.Id, a.WarehouseId, diff, value, l.BatchNo, l.ExpiryDate, l.Id), ct);
                    }
                    else if (diff < 0)
                    {
                        var outsC = await stock.IssueAsync(source, new StockOut(item.Id, a.WarehouseId, -diff, l.BatchNo, l.Id), ct);
                        (moved, value) = (diff, outsC.Sum(m => m.Value));
                    }
                    break;
            }
            l.PostedQuantity = moved; l.PostedValue = value;
            byAccount[item.InventoryAccountId!.Value] = byAccount.GetValueOrDefault(item.InventoryAccountId!.Value) + value;
        }
        a.TotalValue = byAccount.Values.Sum();

        var lines = new List<JournalLineInput>();
        foreach (var (acc, v) in byAccount.Where(x => x.Value != 0))
            lines.Add(v > 0 ? new JournalLineInput(acc, v, 0, $"Stock {a.Kind.ToString().ToLowerInvariant()} {w.Code}") : new JournalLineInput(acc, 0, -v, $"Stock {a.Kind.ToString().ToLowerInvariant()} {w.Code}"));
        if (lines.Count > 0)
        {
            if (a.TotalValue != 0)
            {
                var offset = a.Kind switch
                {
                    StockAdjustmentKind.Opening => await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OpeningBalance, ct),
                    StockAdjustmentKind.Count => await AdjustmentLedgerAsync(actor.CompanyId, ct),
                    _ => a.OffsetAccountId ?? await AdjustmentLedgerAsync(actor.CompanyId, ct),
                };
                await CheckOffsetAsync(actor.CompanyId, offset, a.Kind, ct);
                lines.Add(a.TotalValue > 0 ? new JournalLineInput(offset, 0, a.TotalValue, a.Reason.Truncate(200)) : new JournalLineInput(offset, -a.TotalValue, 0, a.Reason.Truncate(200)));
            }
            var j = await journals.PostSystemJournalAsync(actor, a.BranchId, a.AdjustmentDate, $"Stock adjustment {a.Number} ({a.Kind}) at {w.Code}: {a.Reason}".Truncate(500),
                a.Number, Source, a.Id, lines, ct);
            a.JournalId = j.Id;
        }
        a.Status = StockAdjustmentStatus.Posted;
        audit.Add(actor.CompanyId, "stock_adjustment.posted", nameof(StockAdjustment), a.Id, new { a.Number, a.Kind, a.TotalValue, a.JournalId });
    }

    private async Task<Guid> AdjustmentLedgerAsync(Guid companyId, CancellationToken ct) =>
        await db.Accounts.Where(x => x.CompanyId == companyId && x.Subtype == AccountSubtype.InventoryAdjustment && !x.IsGroup && x.IsActive)
            .OrderBy(x => x.Code).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
        ?? throw new BusinessRuleException("stock_adjustment.account", "No active ledger is classified as InventoryAdjustment. Set one up in the chart of accounts.");

    private async Task CheckOffsetAsync(Guid companyId, Guid id, StockAdjustmentKind kind, CancellationToken ct)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("stock_adjustment.account", "Offset account not found.");
        if (acc.IsGroup || !acc.IsActive) throw new BusinessRuleException("stock_adjustment.account", $"{acc.Code} {acc.Name} is a group or inactive account.");
        if (kind is StockAdjustmentKind.Receipt or StockAdjustmentKind.Issue && NotAsOffset.Contains(acc.Subtype))
            throw new BusinessRuleException("stock_adjustment.account", $"{acc.Code} {acc.Name} cannot be the other side of a stock adjustment; use a purchase or sales document instead.");
    }

    private async Task ApplyAsync(Actor actor, StockAdjustment a, StockAdjustmentInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("stock_adjustment.kind", "Unknown adjustment kind.");
        var w = await inventory.WarehouseAsync(actor, input.WarehouseId, null, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("stock_adjustment.lines", "Add at least one line.");
        var reason = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("stock_adjustment.reason_required", "A reason is required.");
        if (input.OffsetAccountId is { } off)
        {
            if (input.Kind is not (StockAdjustmentKind.Receipt or StockAdjustmentKind.Issue))
                throw new BusinessRuleException("stock_adjustment.account", "Opening stock and counts post to fixed accounts; leave the offset account empty.");
            await CheckOffsetAsync(actor.CompanyId, off, input.Kind, ct);
        }
        if (!await db.AccountingPeriods.AnyAsync(p => p.CompanyId == actor.CompanyId && p.StartDate <= input.AdjustmentDate && p.EndDate >= input.AdjustmentDate, ct))
            throw new BusinessRuleException("period.missing", $"No accounting period exists for {input.AdjustmentDate:yyyy-MM-dd}.");
        var items = await inventory.ItemsAsync(actor.CompanyId, input.Lines.Select(l => (Guid?)l.ItemId), requireActive: true, ct);
        a.WarehouseId = w.Id; a.BranchId = w.BranchId; a.Kind = input.Kind; a.AdjustmentDate = input.AdjustmentDate; a.OffsetAccountId = input.OffsetAccountId;
        a.Reason = reason; a.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        if (input.MaintenanceWorkOrderId is { } woId)
        {
            if (input.Kind is not (StockAdjustmentKind.Issue or StockAdjustmentKind.Receipt))
                throw new BusinessRuleException("stock_adjustment.work_order", "Only a stock issue (spares out) or receipt (spares returned) can be linked to a work order.");
            await WorkOrderAsync(actor, woId, ct);
        }
        a.MaintenanceWorkOrderId = input.MaintenanceWorkOrderId;
        var seen = new HashSet<(Guid, string?)>();
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            var r = items[l.ItemId];
            if (!r.IsStock) throw new BusinessRuleException("stock_adjustment.item", $"Line {n}: {r.Item.Code} is a service item.");
            var inward = input.Kind is StockAdjustmentKind.Opening or StockAdjustmentKind.Receipt;
            if (input.Kind == StockAdjustmentKind.Count)
            {
                if (l.Quantity < 0 || decimal.Round(l.Quantity, 3) != l.Quantity || (!r.AllowsFraction && decimal.Truncate(l.Quantity) != l.Quantity))
                    throw new BusinessRuleException("stock.quantity", $"Line {n}: enter the counted quantity (zero or more{(r.AllowsFraction ? "" : ", whole numbers")}).");
            }
            else InventoryRules.ValidateQuantity(l.Quantity, r.AllowsFraction, n);
            if (l.UnitCost is { } uc && (uc < 0 || decimal.Round(uc, 4) != uc)) throw new BusinessRuleException("stock_adjustment.unit_cost", $"Line {n}: unit cost must be zero or more with at most 4 decimals.");
            if (inward && l.UnitCost is null) throw new BusinessRuleException("stock_adjustment.unit_cost", $"Line {n}: enter the unit cost of the stock coming in.");
            if (input.Kind == StockAdjustmentKind.Issue && l.UnitCost is not null) throw new BusinessRuleException("stock_adjustment.unit_cost", $"Line {n}: issues are valued at stock cost; leave the unit cost empty.");
            var serials = InventorySupport.Serials(r, l.SerialNos, n);
            if (r.Item.TrackSerial)
            {
                if (input.Kind == StockAdjustmentKind.Count)
                    throw new BusinessRuleException("stock_adjustment.serial", $"Line {n}: {r.Item.Code} is serial-tracked; record what was found or missing as a receipt or issue with the serials.");
                InventoryRules.RequireSerialCount(serials, l.Quantity, r.Item.Code, n);
            }
            var batch = r.Item.TrackBatch ? InventorySupport.Batch(l.BatchNo) : null;
            if (r.Item.TrackBatch && batch is null && input.Kind != StockAdjustmentKind.Issue)
                throw new BusinessRuleException("stock_adjustment.batch", $"Line {n}: {r.Item.Code} is batch-tracked; enter the batch number.");
            if (l.FromBlocked && input.Kind != StockAdjustmentKind.Issue)
                throw new BusinessRuleException("stock_adjustment.from_blocked", $"Line {n}: only an issue (write-off) can take stock out of blocked stock.");
            if (!seen.Add((r.Item.Id, batch))) throw new BusinessRuleException("stock_adjustment.duplicate", $"Line {n}: {r.Item.Code}{(batch is null ? "" : $" batch {batch}")} appears twice.");
            a.Lines.Add(new StockAdjustmentLine
            {
                AdjustmentId = a.Id, LineNo = n, ItemId = r.Item.Id, Quantity = l.Quantity, UnitCost = l.UnitCost, BatchNo = batch,
                ExpiryDate = r.Item.TrackExpiry ? l.ExpiryDate : null, SerialNos = serials, FromBlocked = l.FromBlocked,
            });
        }
    }

    private static void EnsureNotMaker(Actor actor, StockAdjustment a)
    {
        if (a.CreatedBy == actor.UserId || a.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or reject a stock adjustment you created or submitted.");
    }

    private async Task<StockAdjustment> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM stock_adjustments WHERE id = {id} FOR UPDATE", ct);
        var a = await db.StockAdjustments.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || !actor.CanAccessBranch(a.BranchId)) throw new NotFoundException("Stock adjustment not found.");
        return a;
    }

    /// <summary>The linked work order must be visible to the user and not cancelled (checked when saved and again when posted).</summary>
    private async Task WorkOrderAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var wo = await db.MaintenanceWorkOrders.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == actor.CompanyId, ct);
        if (wo is null || !actor.CanAccessBranch(wo.BranchId)) throw new NotFoundException("Work order not found.");
        if (wo.Status == Rajex.Domain.Maintenance.MaintenanceStatus.Cancelled)
            throw new BusinessRuleException("stock_adjustment.work_order", $"Work order {wo.Number} is cancelled; spares cannot be booked to it.");
    }

    private async Task<List<StockAdjustmentView>> ViewsAsync(IReadOnlyList<StockAdjustment> list, CancellationToken ct)
    {
        var woIds = list.Where(a => a.MaintenanceWorkOrderId != null).Select(a => a.MaintenanceWorkOrderId!.Value).Distinct().ToList();
        var wos = await db.MaintenanceWorkOrders.AsNoTracking().Where(w => woIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Number, ct);
        var whIds = list.Select(a => a.WarehouseId).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var itemIds = list.SelectMany(a => a.Lines).Select(l => l.ItemId).Distinct().ToList();
        var items = await (from i in db.Items.AsNoTracking() join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                           where itemIds.Contains(i.Id) select new { i.Id, i.Code, i.Name, Unit = u.Code }).ToDictionaryAsync(x => x.Id, ct);
        return list.Select(a => new StockAdjustmentView(a.Id, a.Number, a.Kind, a.BranchId, a.WarehouseId, whs.GetValueOrDefault(a.WarehouseId, ""), a.AdjustmentDate,
            a.Status, a.OffsetAccountId, a.Reason, a.Notes, a.TotalValue, a.JournalId, a.RejectionReason, a.CreatedBy, a.CreatedAt, a.SubmittedBy, a.ApprovedBy, a.ApprovedAt,
            a.Lines.OrderBy(l => l.LineNo).Select(l => new StockAdjustmentLineView(l.Id, l.LineNo, l.ItemId, items[l.ItemId].Code, items[l.ItemId].Name, items[l.ItemId].Unit,
                l.Quantity, l.UnitCost, l.BatchNo, l.ExpiryDate, l.BookQuantity, l.PostedQuantity, l.PostedValue, l.SerialNos, l.FromBlocked)).ToList(),
            a.MaintenanceWorkOrderId, a.MaintenanceWorkOrderId is { } w ? wos.GetValueOrDefault(w) : null)).ToList();
    }
}
