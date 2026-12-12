using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record SupplierQuotationLineInput(Guid RequisitionLineId, Guid? ItemId, Guid? AccountId, [MaxLength(500)] string? Description, decimal Quantity,
    [MaxLength(20)] string? Uom, decimal Rate, decimal GstRate, int DeliveryDays);
public record SupplierQuotationInput(Guid RequisitionId, Guid SupplierId, DateOnly QuotationDate, DateOnly ValidUntil, [MaxLength(100)] string? SupplierReference,
    [MaxLength(2000)] string? Terms, [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<SupplierQuotationLineInput> Lines);
public record SelectQuotationInput(DateOnly? OrderDate);

public record SupplierQuotationLineView(Guid Id, int LineNo, Guid RequisitionLineId, Guid? ItemId, Guid? AccountId, string Description, decimal Quantity, string Uom,
    decimal Rate, decimal GstRate, decimal TaxableAmount, decimal TaxAmount, int DeliveryDays);
public record SupplierQuotationView(Guid Id, string? Number, Guid BranchId, Guid RequisitionId, string? RequisitionNumber, Guid SupplierId, string SupplierName,
    DateOnly QuotationDate, DateOnly ValidUntil, bool IsExpired, string? SupplierReference, SupplierQuotationStatus Status, bool IsInterState, decimal TaxableAmount,
    decimal TaxAmount, decimal TotalAmount, string? Terms, string? Notes, Guid? PurchaseOrderId, string? PurchaseOrderNumber, Guid? CreatedBy, DateTimeOffset CreatedAt,
    IReadOnlyList<SupplierQuotationLineView> Lines);

public record QuotationComparisonColumn(Guid QuotationId, string? Number, Guid SupplierId, string SupplierName, DateOnly QuotationDate, DateOnly ValidUntil,
    bool IsExpired, SupplierQuotationStatus Status, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount, int LinesQuoted, bool CoversAllLines,
    int MaxDeliveryDays, bool IsLowestTotal);
public record QuotationComparisonCell(Guid QuotationId, Guid LineId, decimal Quantity, decimal Rate, decimal GstRate, decimal TaxableAmount, decimal TaxAmount,
    int DeliveryDays, bool IsLowest);
public record QuotationComparisonRow(Guid RequisitionLineId, int LineNo, string Description, decimal Quantity, string Uom, decimal EstimatedRate,
    decimal? LowestRate, IReadOnlyList<QuotationComparisonCell> Cells);
public record QuotationComparison(Guid RequisitionId, string? RequisitionNumber, DateOnly AsOf, IReadOnlyList<QuotationComparisonColumn> Quotations,
    IReadOnlyList<QuotationComparisonRow> Rows);

/// <summary>
/// Supplier quotations against an approved purchase requisition, their side-by-side comparison (lowest rate per line, totals) and
/// selection of the winner, which raises a draft purchase order (normal order approval then applies). Nothing is posted to the ledger.
/// </summary>
public class SupplierQuotationService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, PurchaseOrderService orders, AuditWriter audit,
    Tax.TaxPolicy tax)
{
    public const string DocType = "SUPPLIER_QUOTATION";
    public const string Prefix = "SQ";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<Paged<SupplierQuotationView>> ListAsync(Actor actor, SupplierQuotationStatus? status, Guid? requisitionId, Guid? supplierId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierQuotations.AsNoTracking().Include(x => x.Lines).Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (status is { } s) q = q.Where(x => x.Status == s);
        if (requisitionId is { } r) q = q.Where(x => x.RequisitionId == r);
        if (supplierId is { } sid) q = q.Where(x => x.SupplierId == sid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.QuotationDate).ThenByDescending(x => x.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SupplierQuotationView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SupplierQuotationView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var x = await db.SupplierQuotations.AsNoTracking().Include(q => q.Lines).FirstOrDefaultAsync(q => q.Id == id && q.CompanyId == actor.CompanyId, ct);
        if (x is null || !actor.CanAccessBranch(x.BranchId)) throw new NotFoundException("Supplier quotation not found.");
        return (await ViewsAsync([x], ct))[0];
    }

    public async Task<(SupplierQuotationView View, bool Replayed)> CreateAsync(Actor actor, SupplierQuotationInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (key is not null && await db.SupplierQuotations.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = new SupplierQuotation { CompanyId = actor.CompanyId, Status = SupplierQuotationStatus.Received, IdempotencyKey = key };
        await ApplyAsync(actor, q, input, ct);
        q.Number = await support.NumberAsync(actor.CompanyId, q.BranchId, q.QuotationDate, DocType, Prefix, ct);
        db.SupplierQuotations.Add(q);
        audit.Add(actor.CompanyId, "supplier_quotation.created", nameof(SupplierQuotation), q.Id, new { q.Number, q.RequisitionId, q.SupplierId, q.TotalAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SupplierQuotations.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([q], ct))[0], false);
    }

    public async Task<SupplierQuotationView> UpdateAsync(Actor actor, Guid id, SupplierQuotationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = await LockAsync(actor, id, ct);
        if (q.Status != SupplierQuotationStatus.Received) throw new BusinessRuleException("quotation.not_editable", $"A {q.Status} quotation cannot be edited.");
        if (input.RequisitionId != q.RequisitionId || input.SupplierId != q.SupplierId)
            throw new BusinessRuleException("quotation.fixed", "The requisition and supplier of a quotation cannot change.");
        db.SupplierQuotationLines.RemoveRange(q.Lines);
        await db.SaveChangesAsync(ct);
        q.Lines.Clear();
        await ApplyAsync(actor, q, input, ct);
        audit.Add(actor.CompanyId, "supplier_quotation.updated", nameof(SupplierQuotation), q.Id, new { q.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([q], ct))[0];
    }

    public async Task<SupplierQuotationView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var q = await LockAsync(actor, id, ct);
        if (q.Status == SupplierQuotationStatus.Cancelled) return (await ViewsAsync([q], ct))[0];
        if (q.Status == SupplierQuotationStatus.Selected) throw new BusinessRuleException("quotation.selected", "A selected quotation has a purchase order; cancel the order instead.");
        q.Status = SupplierQuotationStatus.Cancelled;
        audit.Add(actor.CompanyId, "supplier_quotation.cancelled", nameof(SupplierQuotation), q.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([q], ct))[0];
    }

    /// <summary>
    /// Chooses this quotation for its requisition and raises a draft purchase order from its lines (supplier, rates, GST, items,
    /// expected date from the longest delivery time). The other open quotations of the requisition become "not selected". Under row
    /// locks (requisition, then quotation) and a unique index, so a requisition has at most one winner. Repeating the call returns the
    /// same order.
    /// </summary>
    public async Task<SupplierQuotationView> SelectAsync(Actor actor, Guid id, SelectQuotationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        var requisitionId = await db.SupplierQuotations.Where(x => x.Id == id && x.CompanyId == actor.CompanyId).Select(x => (Guid?)x.RequisitionId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Supplier quotation not found.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await support.LockAsync("purchase_requisitions", requisitionId, ct);
        var q = await LockAsync(actor, id, ct);
        if (q.Status == SupplierQuotationStatus.Selected) return (await ViewsAsync([q], ct))[0];
        if (q.Status != SupplierQuotationStatus.Received) throw new BusinessRuleException("quotation.state", $"Only received quotations can be selected (current: {q.Status}).");
        var req = await db.PurchaseRequisitions.AsNoTracking().FirstAsync(r => r.Id == q.RequisitionId, ct);
        if (req.Status != RequisitionStatus.Approved) throw new BusinessRuleException("quotation.requisition", $"Requisition {req.Number} is {req.Status}; only approved requisitions can be ordered.");
        var orderDate = input.OrderDate ?? Today;
        if (orderDate < q.QuotationDate) throw new BusinessRuleException("quotation.dates", "The order date cannot be before the quotation date.");
        if (q.ValidUntil < orderDate) throw new BusinessRuleException("quotation.expired", $"Quotation {q.Number} expired on {q.ValidUntil:dd-MM-yyyy}; ask the supplier to renew it.");

        var siblings = await db.SupplierQuotations.Where(x => x.RequisitionId == q.RequisitionId && x.Id != q.Id
            && (x.Status == SupplierQuotationStatus.Received || x.Status == SupplierQuotationStatus.Selected)).ToListAsync(ct);
        foreach (var s in siblings.Where(x => x.Status == SupplierQuotationStatus.Selected))
        {
            // A winner whose order was cancelled no longer blocks a new choice.
            var poStatus = await db.PurchaseOrders.Where(p => p.Id == s.PurchaseOrderId).Select(p => (PurchaseOrderStatus?)p.Status).FirstOrDefaultAsync(ct);
            if (poStatus != PurchaseOrderStatus.Cancelled)
                throw new BusinessRuleException("quotation.already_selected", $"Quotation {s.Number} was already selected for requisition {req.Number}.");
            s.Status = SupplierQuotationStatus.NotSelected;
        }
        await db.SaveChangesAsync(ct);

        var maxDays = q.Lines.Count == 0 ? 0 : q.Lines.Max(l => l.DeliveryDays);
        var po = await orders.CreateDraftInTransactionAsync(actor, new PurchaseOrderInput(q.BranchId, q.SupplierId, orderDate, maxDays > 0 ? orderDate.AddDays(maxDays) : null,
            q.Terms, $"From supplier quotation {q.Number}{(q.SupplierReference is null ? "" : $" (supplier ref. {q.SupplierReference})")}",
            q.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseOrderLineInput(l.RequisitionLineId, l.Description, l.AccountId ?? Guid.Empty, l.Quantity, l.Uom, l.Rate,
                l.GstRate, l.ItemId)).ToList()), $"quotation {q.Number}", ct);
        q.Status = SupplierQuotationStatus.Selected; q.PurchaseOrderId = po.Id;
        q.ApprovedBy = actor.UserId; q.ApprovedAt = DateTimeOffset.UtcNow;
        foreach (var s in siblings.Where(x => x.Status == SupplierQuotationStatus.Received)) s.Status = SupplierQuotationStatus.NotSelected;
        audit.Add(actor.CompanyId, "supplier_quotation.selected", nameof(SupplierQuotation), q.Id, new { q.Number, purchaseOrder = po.Number, others = siblings.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([q], ct))[0];
    }

    /// <summary>All live quotations of a requisition side by side: per requisition line each supplier's rate with the lowest marked, and totals.</summary>
    public async Task<QuotationComparison> CompareAsync(Actor actor, Guid requisitionId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var req = await db.PurchaseRequisitions.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == requisitionId && r.CompanyId == actor.CompanyId, ct);
        if (req is null || !actor.CanAccessBranch(req.BranchId)) throw new NotFoundException("Requisition not found.");
        var quotes = await db.SupplierQuotations.AsNoTracking().Include(x => x.Lines)
            .Where(x => x.RequisitionId == requisitionId && x.Status != SupplierQuotationStatus.Cancelled).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var sids = quotes.Select(x => x.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var today = Today;
        var reqLines = req.Lines.OrderBy(l => l.LineNo).ToList();
        var rows = reqLines.Select(rl =>
        {
            var cells = quotes.SelectMany(qt => qt.Lines.Where(l => l.RequisitionLineId == rl.Id).Select(l => (qt, l))).ToList();
            decimal? lowest = cells.Count == 0 ? null : cells.Min(c => c.l.Rate);
            return new QuotationComparisonRow(rl.Id, rl.LineNo, rl.Description, rl.Quantity, rl.Uom, rl.EstimatedRate, lowest,
                cells.Select(c => new QuotationComparisonCell(c.qt.Id, c.l.Id, c.l.Quantity, c.l.Rate, c.l.GstRate, c.l.TaxableAmount, c.l.TaxAmount, c.l.DeliveryDays,
                    c.l.Rate == lowest)).ToList());
        }).ToList();
        var covering = quotes.Where(qt => reqLines.All(rl => qt.Lines.Any(l => l.RequisitionLineId == rl.Id))).ToList();
        var pool = covering.Count > 0 ? covering : quotes;
        decimal? lowestTotal = pool.Count == 0 ? null : pool.Min(qt => qt.TotalAmount);
        var cols = quotes.Select(qt => new QuotationComparisonColumn(qt.Id, qt.Number, qt.SupplierId, names.GetValueOrDefault(qt.SupplierId, ""), qt.QuotationDate, qt.ValidUntil,
            qt.ValidUntil < today, qt.Status, qt.TaxableAmount, qt.TaxAmount, qt.TotalAmount, qt.Lines.Count, covering.Contains(qt),
            qt.Lines.Count == 0 ? 0 : qt.Lines.Max(l => l.DeliveryDays), pool.Contains(qt) && qt.TotalAmount == lowestTotal)).ToList();
        return new QuotationComparison(req.Id, req.Number, today, cols, rows);
    }

    private async Task ApplyAsync(Actor actor, SupplierQuotation q, SupplierQuotationInput input, CancellationToken ct)
    {
        var req = await db.PurchaseRequisitions.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == input.RequisitionId && r.CompanyId == actor.CompanyId, ct);
        if (req is null || !actor.CanAccessBranch(req.BranchId)) throw new BusinessRuleException("quotation.requisition", "Requisition not found.");
        if (req.Status != RequisitionStatus.Approved)
            throw new BusinessRuleException("quotation.requisition", $"Requisition {req.Number ?? "(draft)"} is {req.Status}; quotations are recorded against approved requisitions.");
        var branch = await support.BranchAsync(actor, req.BranchId, ct);
        var supplier = await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: true, ct);
        if (input.ValidUntil < input.QuotationDate) throw new BusinessRuleException("quotation.dates", "The validity date cannot be before the quotation date.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("quotation.lines", "Add at least one line.");
        if (input.Lines.GroupBy(l => l.RequisitionLineId).Any(g => g.Count() > 1)) throw new BusinessRuleException("quotation.lines", "A requisition line is quoted twice.");
        if (await db.SupplierQuotations.AnyAsync(x => x.RequisitionId == req.Id && x.SupplierId == supplier.Id && x.Id != q.Id && x.Status != SupplierQuotationStatus.Cancelled, ct))
            throw new BusinessRuleException("quotation.duplicate", $"{supplier.Name} already has a quotation for requisition {req.Number}; edit or cancel that one.");
        var reqLines = req.Lines.ToDictionary(l => l.Id);
        var items = await inventory.ItemsAsync(actor.CompanyId, input.Lines.Select(l => l.ItemId), requireActive: true, ct);

        q.BranchId = req.BranchId; q.RequisitionId = req.Id; q.SupplierId = supplier.Id; q.QuotationDate = input.QuotationDate; q.ValidUntil = input.ValidUntil;
        q.SupplierReference = PurchasingSupport.Clean(input.SupplierReference, 100); q.Terms = PurchasingSupport.Clean(input.Terms, 2000);
        q.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        q.IsInterState = await support.IsInterStateAsync(actor.CompanyId, branch, supplier, ct);
        var accounts = new List<Guid>();
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (!reqLines.TryGetValue(l.RequisitionLineId, out var rl)) throw new BusinessRuleException("quotation.requisition_line", $"Line {n}: not a line of requisition {req.Number}.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            PurchaseRules.ValidateRate(l.Rate, n);
            if (l.Quantity > rl.Quantity)
                throw new BusinessRuleException("quotation.quantity", $"Line {n}: {l.Quantity:0.###} is more than the {rl.Quantity:0.###} requisitioned.");
            if (l.DeliveryDays is < 0 or > 3650) throw new BusinessRuleException("quotation.delivery_days", $"Line {n}: delivery days must be between 0 and 3650.");
            var item = l.ItemId is { } iid ? items[iid] : null;
            if (item is not null) Rajex.Domain.Inventory.InventoryRules.ValidateQuantity(l.Quantity, item.AllowsFraction, n);
            Guid? account = item is { IsStock: true } ? null : l.AccountId ?? rl.AccountId
                ?? throw new BusinessRuleException("quotation.account", $"Line {n}: choose the expense or asset ledger (or a stock item).");
            if (account is { } a) accounts.Add(a);
            var taxable = PurchaseRules.LineAmount(l.Quantity, l.Rate);
            var gst = PurchaseRules.Gst(taxable, l.GstRate, q.IsInterState);
            q.Lines.Add(new SupplierQuotationLine
            {
                QuotationId = q.Id, LineNo = n, RequisitionLineId = rl.Id, ItemId = item?.Item.Id, AccountId = account,
                Description = PurchasingSupport.Clean(l.Description, 500) ?? item?.Item.Name ?? rl.Description,
                Quantity = l.Quantity, Uom = item?.UnitCode ?? PurchasingSupport.Clean(l.Uom, 20)?.ToUpperInvariant() ?? rl.Uom, Rate = l.Rate, GstRate = l.GstRate,
                TaxableAmount = taxable, TaxAmount = gst.Total, DeliveryDays = l.DeliveryDays,
            });
        }
        if (accounts.Count > 0) await support.PurchaseAccountsAsync(actor.CompanyId, accounts, ct);
        await tax.CheckPurchaseAsync(await support.CompanyAsync(actor.CompanyId, ct), supplier, input.QuotationDate,
            q.Lines.Select(x => new Tax.TaxLine(x.LineNo, x.GstRate, null)), ct);
        q.TaxableAmount = q.Lines.Sum(l => l.TaxableAmount); q.TaxAmount = q.Lines.Sum(l => l.TaxAmount); q.TotalAmount = q.TaxableAmount + q.TaxAmount;
    }

    private async Task<SupplierQuotation> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM supplier_quotations WHERE id = {id} FOR UPDATE", ct);
        var q = await db.SupplierQuotations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (q is null || !actor.CanAccessBranch(q.BranchId)) throw new NotFoundException("Supplier quotation not found.");
        return q;
    }

    private async Task<List<SupplierQuotationView>> ViewsAsync(IReadOnlyList<SupplierQuotation> list, CancellationToken ct)
    {
        var sids = list.Select(x => x.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var rids = list.Select(x => x.RequisitionId).Distinct().ToList();
        var reqs = await db.PurchaseRequisitions.AsNoTracking().Where(r => rids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        var pids = list.Where(x => x.PurchaseOrderId is not null).Select(x => x.PurchaseOrderId!.Value).ToList();
        var pos = await db.PurchaseOrders.AsNoTracking().Where(p => pids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Number, ct);
        var today = Today;
        return list.Select(q => new SupplierQuotationView(q.Id, q.Number, q.BranchId, q.RequisitionId, reqs.GetValueOrDefault(q.RequisitionId), q.SupplierId,
            names.GetValueOrDefault(q.SupplierId, ""), q.QuotationDate, q.ValidUntil, q.ValidUntil < today, q.SupplierReference, q.Status, q.IsInterState,
            q.TaxableAmount, q.TaxAmount, q.TotalAmount, q.Terms, q.Notes, q.PurchaseOrderId, q.PurchaseOrderId is { } p ? pos.GetValueOrDefault(p) : null,
            q.CreatedBy, q.CreatedAt,
            q.Lines.OrderBy(l => l.LineNo).Select(l => new SupplierQuotationLineView(l.Id, l.LineNo, l.RequisitionLineId, l.ItemId, l.AccountId, l.Description,
                l.Quantity, l.Uom, l.Rate, l.GstRate, l.TaxableAmount, l.TaxAmount, l.DeliveryDays)).ToList())).ToList();
    }
}
