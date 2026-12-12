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

public record LandedCostChargeInput(LandedCostChargeKind Kind, [MaxLength(200)] string? Description, decimal Amount);
public record LandedCostInput(Guid BranchId, DateOnly VoucherDate, LandedCostBasis Basis, Guid? ChargeAccountId, Guid? SupplierInvoiceId,
    [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(50)] List<LandedCostChargeInput> Charges,
    [Required, MinLength(1), MaxLength(100)] List<Guid> GoodsReceiptIds);

public record LandedCostChargeView(Guid Id, int LineNo, LandedCostChargeKind Kind, string Description, decimal Amount);
public record LandedCostReceiptView(Guid GoodsReceiptId, string? Number, DateOnly ReceiptDate, string SupplierName, decimal TotalAmount);
public record LandedCostAllocationView(Guid GoodsReceiptLineId, Guid GoodsReceiptId, string? GoodsReceiptNumber, Guid ItemId, string ItemCode, string ItemName, string Unit,
    Guid WarehouseId, string WarehouseCode, decimal ReceivedQuantity, decimal BasisAmount, decimal Amount, decimal OnHandQuantity, decimal CapitalisedAmount,
    decimal ExpensedAmount);
public record LandedCostView(Guid Id, string? Number, Guid BranchId, DateOnly VoucherDate, LandedCostStatus Status, LandedCostBasis Basis, Guid ChargeAccountId,
    string ChargeAccountName, Guid? SupplierInvoiceId, string? SupplierInvoiceNumber, string? Notes, decimal TotalAmount, decimal CapitalisedAmount, decimal ExpensedAmount,
    Guid? JournalId, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? PostedBy, DateTimeOffset? PostedAt, string? CancelReason,
    IReadOnlyList<LandedCostChargeView> Charges, IReadOnlyList<LandedCostReceiptView> Receipts, IReadOnlyList<LandedCostAllocationView> Allocations,
    bool AllocationsArePreview);

/// <summary>
/// Landed-cost vouchers. The charges (freight, duty, insurance, other) are apportioned over the stock lines of one or more posted
/// goods receipts of the voucher's branch, by line value or by quantity in stock units (largest-remainder rounding to the paisa).
/// Each line's share is split by the part of the received quantity still on hand at posting: FIFO — the quantity left in that
/// receipt's cost layer; weighted average — the item's quantity on hand in that warehouse, attributed to the voucher's receipt lines of
/// that item and warehouse most recent receipt first, each up to its received quantity. The on-hand share raises the stock value
/// (Dr inventory); the rest was already issued and goes to cost of goods sold (Dr COGS). Cr the charge account (default: the
/// landed-cost clearing ledger that the freight/duty bill was debited to). Cancelling reverses the stock values and the journal,
/// allowed only while the item has not moved in that warehouse since.
/// </summary>
public class LandedCostService(RajexDbContext db, PurchasingSupport support, StockEngine stock, JournalService journals, AuditWriter audit)
{
    public const string DocType = "LANDED_COST";
    public const string Prefix = "LC";
    public const string Source = "LandedCost";

    private static readonly AccountSubtype[] NotAsChargeAccount =
    [
        AccountSubtype.Inventory, AccountSubtype.GoodsInTransit, AccountSubtype.Receivable, AccountSubtype.Payable, AccountSubtype.GrniClearing,
        AccountSubtype.TaxInput, AccountSubtype.TaxOutput, AccountSubtype.InputCgst, AccountSubtype.InputSgst, AccountSubtype.InputIgst,
        AccountSubtype.OutputCgst, AccountSubtype.OutputSgst, AccountSubtype.OutputIgst, AccountSubtype.TdsPayable, AccountSubtype.TdsReceivable,
        AccountSubtype.RetainedEarnings, AccountSubtype.OpeningBalance, AccountSubtype.CostOfGoodsSold,
    ];

    public async Task<Paged<LandedCostView>> ListAsync(Actor actor, LandedCostStatus? status, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = Query(actor);
        if (status is { } s) q = q.Where(v => v.Status == s);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<LandedCostView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<LandedCostView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var v = await Query(actor).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Landed cost voucher not found.");
        return (await ViewsAsync([v], ct))[0];
    }

    private IQueryable<LandedCostVoucher> Query(Actor actor)
    {
        var q = db.LandedCostVouchers.AsNoTracking().Include(v => v.Charges).Include(v => v.Receipts).Include(v => v.Allocations).Where(v => v.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(v => scope.Contains(v.BranchId));
        return q;
    }

    public async Task<(LandedCostView View, bool Replayed)> CreateAsync(Actor actor, LandedCostInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        if (key is not null && await Query(actor).FirstOrDefaultAsync(r => r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = new LandedCostVoucher { CompanyId = actor.CompanyId, Status = LandedCostStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, v, input, ct);
        v.Number = await support.NumberAsync(actor.CompanyId, v.BranchId, v.VoucherDate, DocType, Prefix, ct);
        db.LandedCostVouchers.Add(v);
        audit.Add(actor.CompanyId, "landed_cost.created", nameof(LandedCostVoucher), v.Id, new { v.Number, v.TotalAmount, v.Basis });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await Query(actor).FirstAsync(x => x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([v], ct))[0], false);
    }

    public async Task<LandedCostView> UpdateAsync(Actor actor, Guid id, LandedCostInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status != LandedCostStatus.Draft) throw new BusinessRuleException("landed_cost.not_editable", $"A {v.Status} voucher cannot be edited.");
        if (input.BranchId != v.BranchId) throw new BusinessRuleException("landed_cost.branch", "The branch of a numbered voucher cannot change.");
        db.LandedCostCharges.RemoveRange(v.Charges);
        db.LandedCostReceipts.RemoveRange(v.Receipts);
        await db.SaveChangesAsync(ct);
        v.Charges.Clear(); v.Receipts.Clear();
        await ApplyAsync(actor, v, input, ct);
        audit.Add(actor.CompanyId, "landed_cost.updated", nameof(LandedCostVoucher), v.Id, new { v.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    /// <summary>Posts the voucher: apportions, revalues the stock still on hand, expenses the rest, posts the journal.</summary>
    public async Task<LandedCostView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status == LandedCostStatus.Posted) return (await ViewsAsync([v], ct))[0];
        if (v.Status != LandedCostStatus.Draft) throw new BusinessRuleException("landed_cost.state", $"Only drafts can be posted (current: {v.Status}).");
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequireStockAdjustmentApproval && v.CreatedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: a landed cost voucher must be posted by someone other than the person who created it.");
        PurchasingSupport.EnsureWithinLimit(actor, v.TotalAmount, "Landed cost voucher");
        await CheckReceiptsAsync(actor, v, v.Receipts.Select(r => r.GoodsReceiptId).ToList(), ct);
        await CheckChargeSourceAsync(actor.CompanyId, v, ct);

        var targets = await TargetsAsync(v, ct);
        await stock.LockAsync(actor.CompanyId, actor.UserId, targets.Select(t => (t.ItemId, t.WarehouseId)), ct);
        var allocations = await AllocateAsync(v, targets, ct);
        var source = new StockSource(Source, v.Id, v.Number, v.BranchId, v.VoucherDate);
        var inventoryDr = new Dictionary<Guid, decimal>();
        var cogsDr = new Dictionary<Guid, decimal>();
        foreach (var (a, t) in allocations)
        {
            if (a.CapitalisedAmount > 0)
            {
                var m = await stock.RevalueAsync(source, t.ItemId, t.WarehouseId, a.CapitalisedAmount, t.GoodsReceiptLineId, t.ReceiptMovementId, ct);
                a.MovementId = m.Id;
            }
            var item = stock.ItemOf(t.ItemId);
            inventoryDr[item.InventoryAccountId!.Value] = inventoryDr.GetValueOrDefault(item.InventoryAccountId!.Value) + a.CapitalisedAmount;
            cogsDr[item.CogsAccountId!.Value] = cogsDr.GetValueOrDefault(item.CogsAccountId!.Value) + a.ExpensedAmount;
            db.LandedCostAllocations.Add(a); // relationship fix-up adds it to v.Allocations
            if (!v.Allocations.Contains(a)) v.Allocations.Add(a);
        }
        v.CapitalisedAmount = allocations.Sum(x => x.A.CapitalisedAmount);
        v.ExpensedAmount = allocations.Sum(x => x.A.ExpensedAmount);
        var lines = inventoryDr.Where(x => x.Value > 0).Select(x => new JournalLineInput(x.Key, x.Value, 0, $"Landed cost {v.Number} on stock on hand"))
            .Concat(cogsDr.Where(x => x.Value > 0).Select(x => new JournalLineInput(x.Key, x.Value, 0, $"Landed cost {v.Number} on goods already issued")))
            .Append(new JournalLineInput(v.ChargeAccountId, 0, v.TotalAmount, $"Landed cost {v.Number} apportioned")).ToList();
        var j = await journals.PostSystemJournalAsync(actor, v.BranchId, v.VoucherDate, $"Landed cost {v.Number} ({v.Basis} basis) on {v.Receipts.Count} goods receipt(s)",
            v.Number, Source, v.Id, lines, ct);
        v.JournalId = j.Id;
        v.Status = LandedCostStatus.Posted; v.PostedBy = actor.UserId; v.PostedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "landed_cost.posted", nameof(LandedCostVoucher), v.Id, new { v.Number, v.TotalAmount, v.CapitalisedAmount, v.ExpensedAmount, v.JournalId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    /// <summary>A draft is cancelled; a posted voucher is reversed (stock values and journal), never deleted.</summary>
    public async Task<LandedCostView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status == LandedCostStatus.Cancelled) return (await ViewsAsync([v], ct))[0];
        if (v.Status == LandedCostStatus.Draft)
        {
            actor.Require(Permissions.InventoryAdjust);
            audit.Add(actor.CompanyId, "landed_cost.cancelled", nameof(LandedCostVoucher), v.Id);
        }
        else
        {
            actor.Require(Permissions.InventoryApprove);
            var text = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("landed_cost.reason_required", "A reason is required to cancel a posted voucher.");
            var date = reversalDate ?? v.VoucherDate;
            if (date < v.VoucherDate) throw new BusinessRuleException("landed_cost.date", "The reversal date is before the voucher date.");
            var movementIds = v.Allocations.Where(a => a.MovementId is not null).Select(a => a.MovementId!.Value).ToList();
            var moves = await db.StockMovements.AsNoTracking().Where(m => movementIds.Contains(m.Id)).OrderByDescending(m => m.Sequence).ToListAsync(ct);
            if (moves.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moves.Select(m => (m.ItemId, m.WarehouseId)), ct);
                foreach (var m in moves) await stock.ReverseRevaluationAsync(m, date, ct);
            }
            if (v.JournalId is { } jid) await journals.ReverseSystemJournalAsync(actor, jid, date, $"Landed cost {v.Number} cancelled: {text}", ct);
            v.CancelReason = text;
            audit.Add(actor.CompanyId, "landed_cost.cancelled", nameof(LandedCostVoucher), v.Id, new { reason = text, reversed = v.JournalId });
        }
        v.Status = LandedCostStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    // ------------------------------------------------------------------ apportionment

    private record Target(Guid GoodsReceiptLineId, Guid GoodsReceiptId, DateOnly ReceiptDate, long ReceiptSequence, Guid ItemId, Guid WarehouseId, decimal StockQuantity,
        decimal Amount, Guid ReceiptMovementId);

    /// <summary>The stock lines of the voucher's receipts, with the movement that put each into stock.</summary>
    private async Task<List<Target>> TargetsAsync(LandedCostVoucher v, CancellationToken ct)
    {
        var grnIds = v.Receipts.Select(r => r.GoodsReceiptId).ToList();
        var moves = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == v.CompanyId && m.SourceType == GoodsReceiptService.Source && grnIds.Contains(m.SourceId) && m.Quantity > 0 && m.ReversalOfId == null
                        && !db.StockMovements.Any(r => r.ReversalOfId == m.Id))
            .ToListAsync(ct);
        var lines = await db.GoodsReceiptLines.AsNoTracking().Where(l => grnIds.Contains(l.GoodsReceiptId)).ToDictionaryAsync(l => l.Id, ct);
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => grnIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        var result = moves.Where(m => m.SourceLineId is { } sl && lines.ContainsKey(sl))
            .Select(m => new Target(m.SourceLineId!.Value, m.SourceId, grns[m.SourceId].ReceiptDate, m.Sequence, m.ItemId, m.WarehouseId, m.Quantity,
                lines[m.SourceLineId!.Value].Amount, m.Id))
            .OrderBy(t => t.ReceiptDate).ThenBy(t => t.ReceiptSequence).ToList();
        if (result.Count == 0) throw new BusinessRuleException("landed_cost.no_stock_lines", "The selected goods receipts have no stock items to carry the charges.");
        return result;
    }

    private async Task<List<(LandedCostAllocation A, Target T)>> AllocateAsync(LandedCostVoucher v, List<Target> targets, CancellationToken ct)
    {
        var shares = InventoryRules.Apportion(v.TotalAmount, targets.Select(t => v.Basis == LandedCostBasis.Value ? t.Amount : t.StockQuantity).ToList());
        var onHand = await OnHandAsync(targets, ct);
        return targets.Select((t, i) =>
        {
            var (cap, exp) = InventoryRules.LandedCostSplit(shares[i], onHand[t.GoodsReceiptLineId], t.StockQuantity);
            return (new LandedCostAllocation
            {
                VoucherId = v.Id, GoodsReceiptLineId = t.GoodsReceiptLineId, ItemId = t.ItemId, WarehouseId = t.WarehouseId, ReceivedQuantity = t.StockQuantity,
                BasisAmount = v.Basis == LandedCostBasis.Value ? t.Amount : t.StockQuantity, Amount = shares[i], OnHandQuantity = Math.Min(onHand[t.GoodsReceiptLineId], t.StockQuantity),
                CapitalisedAmount = cap, ExpensedAmount = exp,
            }, t);
        }).ToList();
    }

    /// <summary>Part of each receipt line still on hand (see the class summary for the rule per valuation method).</summary>
    private async Task<Dictionary<Guid, decimal>> OnHandAsync(List<Target> targets, CancellationToken ct)
    {
        var method = await db.Companies.Where(c => c.Id == db.Items.Where(i => i.Id == targets[0].ItemId).Select(i => i.CompanyId).First())
            .Select(c => c.InventoryValuationMethod).FirstAsync(ct);
        var result = new Dictionary<Guid, decimal>();
        if (method == ValuationMethod.Fifo)
        {
            var moveIds = targets.Select(t => t.ReceiptMovementId).ToList();
            var layers = await db.StockLayers.AsNoTracking().Where(l => moveIds.Contains(l.MovementId)).ToDictionaryAsync(l => l.MovementId, l => l.RemainingQuantity, ct);
            foreach (var t in targets) result[t.GoodsReceiptLineId] = layers.GetValueOrDefault(t.ReceiptMovementId);
            return result;
        }
        foreach (var g in targets.GroupBy(t => (t.ItemId, t.WarehouseId)))
        {
            var left = await db.StockBalances.AsNoTracking().Where(b => b.ItemId == g.Key.ItemId && b.WarehouseId == g.Key.WarehouseId).Select(b => b.Quantity).FirstOrDefaultAsync(ct);
            foreach (var t in g.OrderByDescending(t => t.ReceiptDate).ThenByDescending(t => t.ReceiptSequence))
            {
                var q = Math.Min(left, t.StockQuantity);
                result[t.GoodsReceiptLineId] = q; left -= q;
            }
        }
        return result;
    }

    // ------------------------------------------------------------------ validation

    private async Task ApplyAsync(Actor actor, LandedCostVoucher v, LandedCostInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        if (!Enum.IsDefined(input.Basis)) throw new BusinessRuleException("landed_cost.basis", "Unknown apportionment basis.");
        if (input.Charges is not { Count: > 0 }) throw new BusinessRuleException("landed_cost.charges", "Add at least one charge.");
        if (input.GoodsReceiptIds is not { Count: > 0 }) throw new BusinessRuleException("landed_cost.receipts", "Choose at least one goods receipt.");
        if (!await db.AccountingPeriods.AnyAsync(p => p.CompanyId == actor.CompanyId && p.StartDate <= input.VoucherDate && p.EndDate >= input.VoucherDate, ct))
            throw new BusinessRuleException("period.missing", $"No accounting period exists for {input.VoucherDate:yyyy-MM-dd}.");
        var account = input.ChargeAccountId ?? await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.LandedCostClearing, ct);
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == account && a.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("landed_cost.account", "Charge account not found.");
        if (acc.IsGroup || !acc.IsActive || NotAsChargeAccount.Contains(acc.Subtype))
            throw new BusinessRuleException("landed_cost.account", $"{acc.Code} {acc.Name} cannot be the charge account; use the landed-cost clearing ledger the bill was booked to.");
        v.BranchId = branch.Id; v.VoucherDate = input.VoucherDate; v.Basis = input.Basis; v.ChargeAccountId = acc.Id; v.SupplierInvoiceId = input.SupplierInvoiceId;
        v.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var n = 0;
        foreach (var c in input.Charges)
        {
            n++;
            if (!Enum.IsDefined(c.Kind)) throw new BusinessRuleException("landed_cost.charge", $"Charge {n}: unknown kind.");
            if (c.Amount <= 0 || decimal.Round(c.Amount, 2) != c.Amount) throw new BusinessRuleException("landed_cost.charge", $"Charge {n}: the amount must be positive, in rupees and paise.");
            var charge = new LandedCostCharge { VoucherId = v.Id, LineNo = n, Kind = c.Kind, Description = PurchasingSupport.Clean(c.Description, 200) ?? c.Kind.ToString(), Amount = c.Amount };
            db.LandedCostCharges.Add(charge);
            if (!v.Charges.Contains(charge)) v.Charges.Add(charge);
        }
        v.TotalAmount = v.Charges.Sum(c => c.Amount);
        var ids = input.GoodsReceiptIds.Distinct().ToList();
        if (ids.Count != input.GoodsReceiptIds.Count) throw new BusinessRuleException("landed_cost.receipts", "A goods receipt is listed twice.");
        await CheckReceiptsAsync(actor, v, ids, ct);
        foreach (var g in ids)
        {
            var r = new LandedCostReceipt { VoucherId = v.Id, GoodsReceiptId = g };
            db.LandedCostReceipts.Add(r);
            if (!v.Receipts.Contains(r)) v.Receipts.Add(r);
        }
        await CheckChargeSourceAsync(actor.CompanyId, v, ct);
    }

    private async Task CheckReceiptsAsync(Actor actor, LandedCostVoucher v, List<Guid> ids, CancellationToken ct)
    {
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => ids.Contains(g.Id) && g.CompanyId == actor.CompanyId).ToListAsync(ct);
        if (grns.Count != ids.Count) throw new BusinessRuleException("landed_cost.receipts", "Goods receipt not found.");
        foreach (var g in grns)
        {
            if (g.Status != ReceiptStatus.Posted) throw new BusinessRuleException("landed_cost.receipts", $"Goods receipt {g.Number} is {g.Status}; only posted receipts take landed costs.");
            if (g.BranchId != v.BranchId) throw new BusinessRuleException("landed_cost.receipts", $"Goods receipt {g.Number} belongs to another branch.");
            if (g.ReceiptDate > v.VoucherDate) throw new BusinessRuleException("landed_cost.date", $"Goods receipt {g.Number} is dated after the voucher.");
        }
    }

    /// <summary>
    /// When the charges come from a posted supplier invoice, they cannot exceed what that invoice debited to the charge account, less
    /// what other live vouchers have already taken from it.
    /// </summary>
    private async Task CheckChargeSourceAsync(Guid companyId, LandedCostVoucher v, CancellationToken ct)
    {
        if (v.SupplierInvoiceId is not { } sid) return;
        var inv = await db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == sid && i.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("landed_cost.invoice", "Supplier invoice not found.");
        if (inv.Status != SupplierInvoiceStatus.Posted) throw new BusinessRuleException("landed_cost.invoice", $"Supplier invoice {inv.Number} is {inv.Status}; it must be posted.");
        var billed = inv.Lines.Where(l => l.AccountId == v.ChargeAccountId).Sum(l => l.TaxableAmount);
        if (billed <= 0) throw new BusinessRuleException("landed_cost.invoice", $"Supplier invoice {inv.Number} has no lines debited to the charge account.");
        var used = await db.LandedCostVouchers.Where(x => x.SupplierInvoiceId == sid && x.Id != v.Id && x.ChargeAccountId == v.ChargeAccountId && x.Status != LandedCostStatus.Cancelled)
            .SumAsync(x => x.TotalAmount, ct);
        if (v.TotalAmount > billed - used)
            throw new BusinessRuleException("landed_cost.over_invoice", $"Supplier invoice {inv.Number} has only {billed - used:0.00} of charges left to apportion; this voucher is {v.TotalAmount:0.00}.");
    }

    private async Task<LandedCostVoucher> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM landed_cost_vouchers WHERE id = {id} FOR UPDATE", ct);
        var v = await db.LandedCostVouchers.Include(x => x.Charges).Include(x => x.Receipts).Include(x => x.Allocations)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (v is null || !actor.CanAccessBranch(v.BranchId)) throw new NotFoundException("Landed cost voucher not found.");
        return v;
    }

    private async Task<List<LandedCostView>> ViewsAsync(IReadOnlyList<LandedCostVoucher> list, CancellationToken ct)
    {
        var grnIds = list.SelectMany(v => v.Receipts).Select(r => r.GoodsReceiptId).Distinct().ToList();
        var grns = await (from g in db.GoodsReceipts.AsNoTracking() join s in db.Suppliers.AsNoTracking() on g.SupplierId equals s.Id
                          where grnIds.Contains(g.Id) select new { g.Id, g.Number, g.ReceiptDate, s.Name, g.TotalAmount }).ToDictionaryAsync(x => x.Id, ct);
        var accIds = list.Select(v => v.ChargeAccountId).Distinct().ToList();
        var accs = await db.Accounts.AsNoTracking().Where(a => accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code + " " + a.Name, ct);
        var invIds = list.Where(v => v.SupplierInvoiceId is not null).Select(v => v.SupplierInvoiceId!.Value).ToList();
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => invIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number ?? i.SupplierInvoiceNumber, ct);
        // Drafts show what posting now would do (read-only preview).
        var previews = new Dictionary<Guid, List<LandedCostAllocation>>();
        foreach (var v in list.Where(v => v.Status == LandedCostStatus.Draft && v.Receipts.Count > 0))
        {
            try { previews[v.Id] = (await AllocateAsync(v, await TargetsAsync(v, ct), ct)).Select(x => x.A).ToList(); }
            catch (BusinessRuleException) { previews[v.Id] = []; }
        }
        var allAllocs = list.SelectMany(v => previews.GetValueOrDefault(v.Id) ?? v.Allocations).ToList();
        var lineIds = allAllocs.Select(a => a.GoodsReceiptLineId).Distinct().ToList();
        var grnLines = await db.GoodsReceiptLines.AsNoTracking().Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.GoodsReceiptId, ct);
        var itemIds = allAllocs.Select(a => a.ItemId).Distinct().ToList();
        var items = await (from i in db.Items.AsNoTracking() join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                           where itemIds.Contains(i.Id) select new { i.Id, i.Code, i.Name, Unit = u.Code }).ToDictionaryAsync(x => x.Id, ct);
        var whIds = allAllocs.Select(a => a.WarehouseId).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(v =>
        {
            var allocs = previews.GetValueOrDefault(v.Id) ?? v.Allocations;
            return new LandedCostView(v.Id, v.Number, v.BranchId, v.VoucherDate, v.Status, v.Basis, v.ChargeAccountId, accs.GetValueOrDefault(v.ChargeAccountId, ""),
                v.SupplierInvoiceId, v.SupplierInvoiceId is { } si ? invs.GetValueOrDefault(si) : null, v.Notes, v.TotalAmount,
                previews.ContainsKey(v.Id) ? allocs.Sum(a => a.CapitalisedAmount) : v.CapitalisedAmount,
                previews.ContainsKey(v.Id) ? allocs.Sum(a => a.ExpensedAmount) : v.ExpensedAmount,
                v.JournalId, v.CreatedBy, v.CreatedAt, v.PostedBy, v.PostedAt, v.CancelReason,
                v.Charges.OrderBy(c => c.LineNo).Select(c => new LandedCostChargeView(c.Id, c.LineNo, c.Kind, c.Description, c.Amount)).ToList(),
                v.Receipts.Where(r => grns.ContainsKey(r.GoodsReceiptId)).Select(r => grns[r.GoodsReceiptId])
                    .OrderBy(g => g.ReceiptDate).Select(g => new LandedCostReceiptView(g.Id, g.Number, g.ReceiptDate, g.Name, g.TotalAmount)).ToList(),
                allocs.Select(a =>
                {
                    var gid = grnLines.GetValueOrDefault(a.GoodsReceiptLineId);
                    return new LandedCostAllocationView(a.GoodsReceiptLineId, gid, grns.GetValueOrDefault(gid)?.Number, a.ItemId, items[a.ItemId].Code, items[a.ItemId].Name,
                        items[a.ItemId].Unit, a.WarehouseId, whs.GetValueOrDefault(a.WarehouseId, ""), a.ReceivedQuantity, a.BasisAmount, a.Amount, a.OnHandQuantity,
                        a.CapitalisedAmount, a.ExpensedAmount);
                }).ToList(), previews.ContainsKey(v.Id));
        }).ToList();
    }
}
