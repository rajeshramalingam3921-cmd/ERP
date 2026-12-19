using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record SupplierDebitNoteLineInput(Guid SupplierInvoiceLineId, decimal Quantity, decimal Rate, [MaxLength(500)] string? Description,
    [MaxLength(10000)] List<string>? SerialNos = null);
public record SupplierDebitNoteInput(Guid SupplierInvoiceId, DateOnly NoteDate, DebitNoteReason Reason, [MaxLength(500)] string? ReasonText,
    [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<SupplierDebitNoteLineInput> Lines, Guid? WarehouseId = null);

public record SupplierDebitNoteLineView(Guid Id, int LineNo, Guid SupplierInvoiceLineId, Guid? GoodsReceiptLineId, Guid? ItemId, Guid AccountId, string Description,
    decimal Quantity, decimal Rate, decimal TaxableAmount, decimal GstRate, decimal Cgst, decimal Sgst, decimal Igst, decimal CostValue, List<string> SerialNos);
public record SupplierDebitNoteView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, Guid SupplierInvoiceId, string? InvoiceNumber,
    string SupplierInvoiceNumber, DateOnly NoteDate, DebitNoteReason Reason, string? ReasonText, DebitNoteStatus Status, bool IsInterState, decimal TaxableAmount,
    decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount, decimal TdsAmount, decimal PayableAmount, Guid? WarehouseId, string? WarehouseCode,
    Guid? JournalId, string? Notes, string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    IReadOnlyList<SupplierDebitNoteLineView> Lines);

/// <summary>
/// Debit notes to suppliers (purchase returns and value reductions) against one posted supplier invoice. They mirror customer credit
/// notes: per bill line, GST at the line's rate and the bill's supply type; returned stock items leave the warehouse at the cost they
/// came in on the goods receipt. Posting: Dr supplier (payable reduction) + Dr TDS payable (the bill's TDS in proportion) / Cr inventory
/// or the bill line's ledger / Cr input GST, with any difference between the billed value and the stock cost going to purchase price
/// variance. Approval follows the company's purchasing-approval switch.
/// </summary>
public class SupplierDebitNoteService(RajexDbContext db, PurchasingSupport support, JournalService journals, SupplierInvoiceService invoices,
    InventorySupport inventory, StockEngine stock, AuditWriter audit, Tax.TdsService tds)
{
    public const string DocType = "SUPPLIER_DEBIT_NOTE";
    public const string Prefix = "SDN";
    public const string Source = "SupplierDebitNote";

    public async Task<Paged<SupplierDebitNoteView>> ListAsync(Actor actor, DebitNoteStatus? status, Guid? supplierId, Guid? invoiceId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierDebitNotes.AsNoTracking().Include(n => n.Lines).Where(n => n.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(n => scope.Contains(n.BranchId));
        if (status is { } s) q = q.Where(n => n.Status == s);
        if (supplierId is { } sid) q = q.Where(n => n.SupplierId == sid);
        if (invoiceId is { } iid) q = q.Where(n => n.SupplierInvoiceId == iid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(n => n.NoteDate).ThenByDescending(n => n.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SupplierDebitNoteView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SupplierDebitNoteView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var n = await db.SupplierDebitNotes.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Debit note not found.");
        return (await ViewsAsync([n], ct))[0];
    }

    public async Task<(SupplierDebitNoteView View, bool Replayed)> CreateAsync(Actor actor, SupplierDebitNoteInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        if (key is not null && await db.SupplierDebitNotes.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        var n = new SupplierDebitNote { CompanyId = actor.CompanyId, Status = DebitNoteStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, n, input, ct);
        db.SupplierDebitNotes.Add(n);
        audit.Add(actor.CompanyId, "supplier_debit_note.created", nameof(SupplierDebitNote), n.Id, new { n.SupplierInvoiceId, n.Reason, n.TotalAmount });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var winner = await db.SupplierDebitNotes.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([n], ct))[0], false);
    }

    public async Task<SupplierDebitNoteView> UpdateAsync(Actor actor, Guid id, SupplierDebitNoteInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status != DebitNoteStatus.Draft) throw new BusinessRuleException("debit_note.not_editable", $"A {n.Status} debit note cannot be edited.");
        if (input.SupplierInvoiceId != n.SupplierInvoiceId) throw new BusinessRuleException("debit_note.invoice", "The invoice of a debit note cannot change.");
        db.SupplierDebitNoteLines.RemoveRange(n.Lines);
        await db.SaveChangesAsync(ct);
        n.Lines.Clear();
        await ApplyAsync(actor, n, input, ct);
        audit.Add(actor.CompanyId, "supplier_debit_note.updated", nameof(SupplierDebitNote), n.Id, new { n.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([n], ct))[0];
    }

    /// <summary>Goes to a different user with purchase.approve when purchasing approval is on; otherwise posts directly.</summary>
    public async Task<SupplierDebitNoteView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status is DebitNoteStatus.Posted or DebitNoteStatus.PendingApproval) return (await ViewsAsync([n], ct))[0];
        if (n.Status != DebitNoteStatus.Draft) throw new BusinessRuleException("debit_note.state", $"Only drafts can be submitted (current: {n.Status}).");
        n.SubmittedBy = actor.UserId; n.SubmittedAt = DateTimeOffset.UtcNow; n.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePurchaseApproval)
        {
            await CheckAsync(n, lockInvoice: true, ct);
            n.Status = DebitNoteStatus.PendingApproval;
            audit.Add(actor.CompanyId, "supplier_debit_note.submitted", nameof(SupplierDebitNote), n.Id);
        }
        else await PostCoreAsync(actor, n, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([n], ct))[0];
    }

    public async Task<SupplierDebitNoteView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status == DebitNoteStatus.Posted && n.ApprovedBy == actor.UserId) return (await ViewsAsync([n], ct))[0];
        if (n.Status != DebitNoteStatus.PendingApproval) throw new BusinessRuleException("debit_note.state", $"Only debit notes awaiting approval can be approved (current: {n.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, n, "debit note");
        PurchasingSupport.EnsureWithinLimit(actor, n.TotalAmount, "Debit note");
        n.ApprovedBy = actor.UserId; n.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, n, ct);
        audit.Add(actor.CompanyId, "supplier_debit_note.approved", nameof(SupplierDebitNote), n.Id, new { n.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([n], ct))[0];
    }

    public async Task<SupplierDebitNoteView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("debit_note.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status != DebitNoteStatus.PendingApproval) throw new BusinessRuleException("debit_note.state", $"Only debit notes awaiting approval can be rejected (current: {n.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, n, "debit note");
        n.Status = DebitNoteStatus.Draft; n.RejectionReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "supplier_debit_note.rejected", nameof(SupplierDebitNote), n.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([n], ct))[0];
    }

    /// <summary>Drafts are cancelled; a posted note is reversed (journal and stock), which re-opens the bill by the same amount.</summary>
    public async Task<SupplierDebitNoteView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status == DebitNoteStatus.Cancelled) return (await ViewsAsync([n], ct))[0];
        if (n.Status is DebitNoteStatus.Draft or DebitNoteStatus.PendingApproval)
        {
            actor.Require(Permissions.PurchaseInvoice);
            n.Status = DebitNoteStatus.Cancelled;
            audit.Add(actor.CompanyId, "supplier_debit_note.cancelled", nameof(SupplierDebitNote), n.Id);
        }
        else
        {
            actor.Require(Permissions.PurchaseApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("debit_note.reason_required", "A reason is required to cancel a posted debit note.");
            var date = reversalDate ?? n.NoteDate;
            if (date < n.NoteDate) throw new BusinessRuleException("debit_note.dates", "The reversal date cannot be before the note date.");
            await support.LockAsync("supplier_invoices", n.SupplierInvoiceId, ct);
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, n.Id, ct);
            if (moved.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
                await stock.ReverseAsync(moved, date, ct);
            }
            if (n.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, date, $"Debit note {n.Number} cancelled: {reason.Trim()}", ct);
            n.Status = DebitNoteStatus.Cancelled;
            audit.Add(actor.CompanyId, "supplier_debit_note.cancelled", nameof(SupplierDebitNote), n.Id, new { reason, reversed = n.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([n], ct))[0];
    }

    // ------------------------------------------------------------------ rules

    /// <summary>
    /// Per bill line: debited value (this and other posted or pending notes) ≤ billed taxable value; for returns, returned quantity ≤
    /// billed quantity. The note's payable reduction ≤ what the bill still has outstanding (pending notes count). Recomputes the TDS
    /// reversed and refuses it once TDS of the bill's month and section has been deposited.
    /// </summary>
    private async Task CheckAsync(SupplierDebitNote n, bool lockInvoice, CancellationToken ct)
    {
        if (lockInvoice) await support.LockAsync("supplier_invoices", n.SupplierInvoiceId, ct);
        var inv = await db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).FirstAsync(i => i.Id == n.SupplierInvoiceId, ct);
        if (inv.Status != SupplierInvoiceStatus.Posted) throw new BusinessRuleException("debit_note.invoice", $"Invoice {inv.Number} is {inv.Status}; debit notes need a posted invoice.");
        var lineIds = n.Lines.Select(l => l.SupplierInvoiceLineId).ToList();
        var others = await (from l in db.SupplierDebitNoteLines
                            join o in db.SupplierDebitNotes on l.NoteId equals o.Id
                            where lineIds.Contains(l.SupplierInvoiceLineId) && o.Id != n.Id
                                  && (o.Status == DebitNoteStatus.Posted || o.Status == DebitNoteStatus.PendingApproval)
                            select new { l.SupplierInvoiceLineId, l.Quantity, l.TaxableAmount, o.Reason }).ToListAsync(ct);
        var invLines = inv.Lines.ToDictionary(l => l.Id);
        foreach (var g in n.Lines.GroupBy(l => l.SupplierInvoiceLineId))
        {
            var il = invLines[g.Key];
            var prior = others.Where(o => o.SupplierInvoiceLineId == g.Key).ToList();
            var debited = prior.Sum(o => o.TaxableAmount) + g.Sum(l => l.TaxableAmount);
            if (debited > il.TaxableAmount)
                throw new BusinessRuleException("debit_note.over_debit", $"Invoice line {il.LineNo}: debit notes ({debited:0.00}) would exceed the billed value ({il.TaxableAmount:0.00}).");
            if (n.Reason == DebitNoteReason.PurchaseReturn)
            {
                var returned = prior.Where(o => o.Reason == DebitNoteReason.PurchaseReturn).Sum(o => o.Quantity) + g.Sum(l => l.Quantity);
                if (returned > il.Quantity)
                    throw new BusinessRuleException("debit_note.over_return", $"Invoice line {il.LineNo}: returns ({returned:0.###}) would exceed the billed quantity ({il.Quantity:0.###}).");
            }
        }
        await ApplyTdsAsync(n, inv, ct);
        var paid = (await invoices.PaidAmountsAsync([inv.Id], ct)).GetValueOrDefault(inv.Id);
        var debitedPosted = (await invoices.DebitedAmountsAsync([inv.Id], ct)).GetValueOrDefault(inv.Id);
        var pending = await db.SupplierDebitNotes.Where(o => o.SupplierInvoiceId == inv.Id && o.Id != n.Id && o.Status == DebitNoteStatus.PendingApproval)
            .SumAsync(o => (decimal?)(o.TotalAmount - o.TdsAmount), ct) ?? 0m;
        var outstanding = inv.PayableAmount - paid - debitedPosted - pending;
        if (n.PayableAmount > outstanding)
            throw new BusinessRuleException("debit_note.exceeds_outstanding",
                $"The debit note ({n.PayableAmount:0.00} after TDS) exceeds what invoice {inv.Number} still has outstanding ({outstanding:0.00}). Cancel or reduce payments allocated to it first.");
    }

    /// <summary>
    /// The bill's TDS is reversed in proportion to the taxable value debited; the note that brings the debited value to the whole bill
    /// takes the exact remainder. Once a TDS deposit (posted or awaiting approval) covers the bill's section for its month or a later one,
    /// the deducted TDS is treated as deposited and debit notes are refused (correct the deposit with the tax department first).
    /// </summary>
    private async Task ApplyTdsAsync(SupplierDebitNote n, SupplierInvoice inv, CancellationToken ct)
    {
        n.TdsAmount = 0; n.TdsBase = 0;
        if (inv.TdsAmount <= 0 || inv.TdsSectionId is not { } sid) return;
        var month = new DateOnly(inv.PostingDate.Year, inv.PostingDate.Month, 1);
        var deposited = await db.TdsChallans.AnyAsync(c => c.CompanyId == inv.CompanyId && c.PeriodMonth >= month
            && (c.Status == TdsChallanStatus.Posted || c.Status == TdsChallanStatus.PendingApproval) && c.Lines.Any(l => l.TdsSectionId == sid), ct);
        if (deposited)
            throw new BusinessRuleException("debit_note.tds_deposited",
                $"TDS deducted on invoice {inv.Number} has been deposited (a challan covers {month:MMM yyyy} or later for its section). A debit note cannot reduce deposited TDS.");
        var prior = await db.SupplierDebitNotes.Where(o => o.SupplierInvoiceId == inv.Id && o.Id != n.Id && o.Status == DebitNoteStatus.Posted)
            .GroupBy(_ => 1).Select(g => new { Taxable = g.Sum(o => o.TaxableAmount), Tds = g.Sum(o => o.TdsAmount), Base = g.Sum(o => o.TdsBase) }).FirstOrDefaultAsync(ct);
        if (inv.TaxableAmount <= 0) return;
        if ((prior?.Taxable ?? 0) + n.TaxableAmount >= inv.TaxableAmount)
        {
            n.TdsAmount = inv.TdsAmount - (prior?.Tds ?? 0);
            n.TdsBase = inv.TdsBase - (prior?.Base ?? 0);
        }
        else
        {
            n.TdsAmount = Math.Min(PurchaseRules.Money(inv.TdsAmount * n.TaxableAmount / inv.TaxableAmount), inv.TdsAmount - (prior?.Tds ?? 0));
            n.TdsBase = Math.Min(PurchaseRules.Money(inv.TdsBase * n.TaxableAmount / inv.TaxableAmount), inv.TdsBase - (prior?.Base ?? 0));
        }
        n.TdsAmount = Math.Clamp(n.TdsAmount, 0, n.TotalAmount);
        n.TdsBase = Math.Max(0, n.TdsBase);
    }

    private async Task PostCoreAsync(Actor actor, SupplierDebitNote n, CancellationToken ct)
    {
        await CheckAsync(n, lockInvoice: true, ct);
        var inv = await db.SupplierInvoices.AsNoTracking().FirstAsync(i => i.Id == n.SupplierInvoiceId, ct);
        var supplier = await support.SupplierAsync(actor.CompanyId, n.SupplierId, requireActive: false, ct);
        n.Number = await support.NumberAsync(actor.CompanyId, n.BranchId, n.NoteDate, DocType, Prefix, ct);

        var credits = new Dictionary<Guid, decimal>(); // account → net credit (negative = debit)
        void Credit(Guid account, decimal amount) => credits[account] = credits.GetValueOrDefault(account) + amount;
        var returned = await ReturnStockAsync(actor, n, ct);
        var accountIds = n.Lines.Select(l => l.AccountId).Distinct().ToList();
        var inventoryLedgers = await db.Accounts.Where(a => accountIds.Contains(a.Id) && a.Subtype == AccountSubtype.Inventory).Select(a => a.Id).ToListAsync(ct);
        Guid? ppv = null;
        async Task<Guid> Ppv() => ppv ??= await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.PurchasePriceVariance, ct);
        foreach (var l in n.Lines.OrderBy(x => x.LineNo))
        {
            if (returned.TryGetValue(l.Id, out var inventoryAccount))
            {
                // Stock leaves at its cost; any difference from the billed value is purchase price variance, as on the bill.
                Credit(inventoryAccount, l.CostValue);
                if (l.TaxableAmount != l.CostValue) Credit(await Ppv(), l.TaxableAmount - l.CostValue);
            }
            else if (inventoryLedgers.Contains(l.AccountId)) Credit(await Ppv(), l.TaxableAmount); // value reduction on stock: variance, never the stock ledger
            else Credit(l.AccountId, l.TaxableAmount);
        }
        if (n.Cgst > 0) Credit(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.InputCgst, ct), n.Cgst);
        if (n.Sgst > 0) Credit(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.InputSgst, ct), n.Sgst);
        if (n.Igst > 0) Credit(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.InputIgst, ct), n.Igst);

        var lines = new List<JournalLineInput>();
        if (n.PayableAmount > 0)
            lines.Add(new JournalLineInput(supplier.PayableAccountId, n.PayableAmount, 0, $"Debit note {n.Number} on bill {inv.SupplierInvoiceNumber}", null, PartyType.Supplier, supplier.Id));
        if (n.TdsAmount > 0)
        {
            var section = await db.TdsSections.AsNoTracking().FirstAsync(s => s.Id == inv.TdsSectionId, ct);
            lines.Add(new JournalLineInput(await tds.PayableAccountAsync(actor.CompanyId, section, ct), n.TdsAmount, 0,
                $"TDS reversed on bill {inv.SupplierInvoiceNumber}", null, PartyType.Supplier, supplier.Id));
        }
        foreach (var (account, amount) in credits.Where(x => x.Value != 0))
            lines.Add(amount > 0 ? new JournalLineInput(account, 0, amount, $"{Label(n.Reason)}") : new JournalLineInput(account, -amount, 0, $"{Label(n.Reason)}"));
        var j = await journals.PostSystemJournalAsync(actor, n.BranchId, n.NoteDate, $"Debit note {n.Number} on bill {inv.SupplierInvoiceNumber} of {supplier.Name}",
            n.Number, Source, n.Id, lines, ct);
        n.JournalId = j.Id;
        n.Status = DebitNoteStatus.Posted;
        audit.Add(actor.CompanyId, "supplier_debit_note.posted", nameof(SupplierDebitNote), n.Id, new { n.Number, n.TotalAmount, n.TdsAmount, journal = j.Number });
    }

    private static string Label(DebitNoteReason r) => r switch
    {
        DebitNoteReason.PurchaseReturn => "Purchase return",
        DebitNoteReason.PriceAdjustment => "Price adjustment",
        DebitNoteReason.Shortage => "Shortage",
        _ => "Debit note",
    };

    /// <summary>
    /// Purchase returns of stock items: the goods leave the chosen warehouse at the cost they came in on their goods receipt line
    /// (what earlier returns already took back is deducted). Returns the inventory ledger credited, per note line.
    /// </summary>
    private async Task<Dictionary<Guid, Guid>> ReturnStockAsync(Actor actor, SupplierDebitNote n, CancellationToken ct)
    {
        var result = new Dictionary<Guid, Guid>();
        if (n.Reason != DebitNoteReason.PurchaseReturn) return result;
        var itemRefs = await inventory.ItemsAsync(actor.CompanyId, n.Lines.Select(l => l.ItemId), requireActive: false, ct);
        var stockLines = n.Lines.Where(l => l.GoodsReceiptLineId is not null && l.ItemId is { } i && itemRefs[i].IsStock).OrderBy(l => l.LineNo).ToList();
        if (stockLines.Count == 0) return result;
        if (n.WarehouseId is not { } wh) throw new BusinessRuleException("debit_note.warehouse", "Choose the warehouse the returned goods leave from.");
        var grnLineIds = stockLines.Select(l => l.GoodsReceiptLineId!.Value).Distinct().ToList();
        var receipts = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.SourceType == GoodsReceiptService.Source && m.SourceLineId != null && grnLineIds.Contains(m.SourceLineId.Value)
                        && m.ReversalOfId == null && m.Quantity > 0 && !db.StockMovements.Any(r => r.ReversalOfId == m.Id))
            .ToListAsync(ct);
        var returnedRows = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.SourceType == Source && m.RelatedLineId != null && grnLineIds.Contains(m.RelatedLineId.Value))
            .Select(m => new { m.RelatedLineId, m.Quantity, m.Value }).ToListAsync(ct);
        var back = returnedRows.GroupBy(r => r.RelatedLineId!.Value).ToDictionary(g => g.Key, g => (Qty: -g.Sum(r => r.Quantity), Value: -g.Sum(r => r.Value)));
        // Note quantities are in the unit of the purchase order line (e.g. boxes); stock moves in the stock unit.
        var factors = await (from gl in db.GoodsReceiptLines.AsNoTracking() join pl in db.PurchaseOrderLines.AsNoTracking() on gl.PurchaseOrderLineId equals pl.Id
                             where grnLineIds.Contains(gl.Id) select new { gl.Id, pl.UnitFactor }).ToDictionaryAsync(x => x.Id, x => x.UnitFactor, ct);

        await stock.LockAsync(actor.CompanyId, actor.UserId, stockLines.Select(l => (l.ItemId!.Value, wh)), ct);
        var source = new StockSource(Source, n.Id, n.Number, n.BranchId, n.NoteDate);
        foreach (var l in stockLines)
        {
            var gl = l.GoodsReceiptLineId!.Value;
            var rec = receipts.FirstOrDefault(m => m.SourceLineId == gl)
                ?? throw new BusinessRuleException("debit_note.no_stock_receipt", $"Line {l.LineNo}: the goods receipt of this bill line put no stock away.");
            var done = back.GetValueOrDefault(gl);
            var open = rec.Quantity - done.Qty;
            var qty = Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, factors.GetValueOrDefault(gl, 1m));
            if (qty > open)
                throw new BusinessRuleException("debit_note.over_return", $"Line {l.LineNo}: only {open:0.###} (stock unit) of what was received on the goods receipt can still be returned.");
            var value = qty == open ? rec.Value - done.Value : PurchaseRules.Money(rec.Value * qty / rec.Quantity);
            var item = itemRefs[l.ItemId!.Value].Item;
            // Goods rejected by quality sit in blocked stock: a return to the supplier takes them from there first.
            var from = stock.LockedBalance(item.Id, wh).BlockedQuantity >= qty ? Rajex.Domain.Inventory.StockUse.Blocked : Rajex.Domain.Inventory.StockUse.Unrestricted;
            var m = await stock.ReturnOutAsync(source, new StockOut(item.Id, wh, qty, rec.BatchNo, l.Id, Serials: item.TrackSerial ? l.SerialNos : null, From: from), rec, value, gl, ct);
            l.CostValue = -m.Value;
            back[gl] = (done.Qty + qty, done.Value - m.Value);
            result[l.Id] = item.InventoryAccountId ?? throw new BusinessRuleException("debit_note.inventory_account", $"{item.Code} has no inventory ledger.");
        }
        return result;
    }

    private async Task ApplyAsync(Actor actor, SupplierDebitNote n, SupplierDebitNoteInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Reason)) throw new BusinessRuleException("debit_note.reason", "Unknown debit note reason.");
        var inv = await db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == input.SupplierInvoiceId && i.CompanyId == actor.CompanyId, ct);
        if (inv is null || !actor.CanAccessBranch(inv.BranchId)) throw new BusinessRuleException("debit_note.invoice", "Supplier invoice not found.");
        if (inv.Status != SupplierInvoiceStatus.Posted) throw new BusinessRuleException("debit_note.invoice", $"Invoice {inv.Number} is {inv.Status}; debit notes need a posted invoice.");
        if (input.NoteDate < inv.PostingDate) throw new BusinessRuleException("debit_note.dates", "The note date cannot be before the invoice's posting date.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("debit_note.lines", "Add at least one line.");
        if (input.Lines.GroupBy(l => l.SupplierInvoiceLineId).Any(g => g.Count() > 1)) throw new BusinessRuleException("debit_note.lines", "An invoice line appears twice.");
        n.SupplierInvoiceId = inv.Id; n.BranchId = inv.BranchId; n.SupplierId = inv.SupplierId; n.NoteDate = input.NoteDate; n.Reason = input.Reason;
        n.ReasonText = PurchasingSupport.Clean(input.ReasonText, 500); n.Notes = PurchasingSupport.Clean(input.Notes, 1000); n.IsInterState = inv.IsInterState;
        var invLines = inv.Lines.ToDictionary(l => l.Id);
        var poLineIds = inv.Lines.Where(l => l.PurchaseOrderLineId is not null).Select(l => l.PurchaseOrderLineId!.Value).ToList();
        var poItems = await db.PurchaseOrderLines.AsNoTracking().Where(l => poLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.ItemId, ct);
        var poFactors = await db.PurchaseOrderLines.AsNoTracking().Where(l => poLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.UnitFactor, ct);
        var itemRefs = await inventory.ItemsAsync(actor.CompanyId, poItems.Values, requireActive: false, ct);
        Guid? ItemOf(SupplierInvoiceLine il) => il.PurchaseOrderLineId is { } p ? poItems.GetValueOrDefault(p) : null;

        var returnsStock = input.Reason == DebitNoteReason.PurchaseReturn && input.Lines.Any(l =>
            invLines.TryGetValue(l.SupplierInvoiceLineId, out var il) && il.GoodsReceiptLineId is not null && ItemOf(il) is { } i && itemRefs[i].IsStock);
        if (returnsStock)
        {
            var wid = input.WarehouseId;
            if (wid is null)
            {
                // Default: the warehouse the goods were received into.
                var grnLineId = input.Lines.Select(l => invLines.GetValueOrDefault(l.SupplierInvoiceLineId)?.GoodsReceiptLineId).First(x => x is not null)!.Value;
                wid = await (from gl in db.GoodsReceiptLines join g in db.GoodsReceipts on gl.GoodsReceiptId equals g.Id where gl.Id == grnLineId select g.WarehouseId).FirstOrDefaultAsync(ct);
            }
            if (wid is not { } w) throw new BusinessRuleException("debit_note.warehouse", "Choose the warehouse the returned goods leave from.");
            n.WarehouseId = (await inventory.WarehouseAsync(actor, w, inv.BranchId, ct)).Id;
        }
        else n.WarehouseId = null;

        var no = 0;
        foreach (var l in input.Lines)
        {
            no++;
            if (!invLines.TryGetValue(l.SupplierInvoiceLineId, out var il)) throw new BusinessRuleException("debit_note.invoice_line", $"Line {no}: not a line of invoice {inv.Number}.");
            PurchaseRules.ValidateQuantity(l.Quantity, no);
            PurchaseRules.ValidateRate(l.Rate, no);
            var item = ItemOf(il);
            if (item is { } iid && input.Reason == DebitNoteReason.PurchaseReturn)
                Rajex.Domain.Inventory.InventoryRules.ValidateQuantity(l.Quantity, itemRefs[iid].AllowsFraction, no);
            if (item is { } sid && input.Reason == DebitNoteReason.PurchaseReturn && itemRefs[sid].Item.TrackSerial && il.GoodsReceiptLineId is not null)
            {
                var units = Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, il.PurchaseOrderLineId is { } pf ? poFactors.GetValueOrDefault(pf, 1m) : 1m);
                var given = Rajex.Domain.Inventory.InventoryRules.NormalizeSerials(l.SerialNos, itemRefs[sid].Item.Code, no).Count;
                if (given != units)
                    throw new BusinessRuleException("serial.count", $"Line {no}: {itemRefs[sid].Item.Code} is serial-tracked; name exactly one serial per unit returned ({units:0.###} needed, {given} given).");
            }
            var taxable = PurchaseRules.LineAmount(l.Quantity, l.Rate);
            var gst = PurchaseRules.Gst(taxable, il.GstRate, inv.IsInterState);
            n.Lines.Add(new SupplierDebitNoteLine
            {
                NoteId = n.Id, LineNo = no, SupplierInvoiceLineId = il.Id, GoodsReceiptLineId = il.GoodsReceiptLineId, ItemId = item, AccountId = il.AccountId,
                Description = PurchasingSupport.Clean(l.Description, 500) ?? il.Description, Quantity = l.Quantity, Rate = l.Rate, TaxableAmount = taxable,
                GstRate = il.GstRate, Cgst = gst.Cgst, Sgst = gst.Sgst, Igst = gst.Igst,
                SerialNos = input.Reason == DebitNoteReason.PurchaseReturn && item is { } si && itemRefs[si].Item.TrackSerial
                    ? Rajex.Domain.Inventory.InventoryRules.NormalizeSerials(l.SerialNos, itemRefs[si].Item.Code, no)
                    : (l.SerialNos is { Count: > 0 } ? throw new BusinessRuleException("serial.not_tracked", $"Line {no}: serials are only given when returning serial-tracked items.") : []),
            });
        }
        n.TaxableAmount = n.Lines.Sum(l => l.TaxableAmount);
        n.Cgst = n.Lines.Sum(l => l.Cgst); n.Sgst = n.Lines.Sum(l => l.Sgst); n.Igst = n.Lines.Sum(l => l.Igst);
        n.TotalAmount = n.TaxableAmount + n.Cgst + n.Sgst + n.Igst;
        if (n.TotalAmount <= 0) throw new BusinessRuleException("debit_note.zero", "The debit note total must be greater than zero.");
        await CheckAsync(n, lockInvoice: false, ct); // early feedback; re-checked under lock when submitted and posted
    }

    private async Task<SupplierDebitNote> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM supplier_debit_notes WHERE id = {id} FOR UPDATE", ct);
        var n = await db.SupplierDebitNotes.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Debit note not found.");
        return n;
    }

    private async Task<List<SupplierDebitNoteView>> ViewsAsync(IReadOnlyList<SupplierDebitNote> list, CancellationToken ct)
    {
        var sids = list.Select(x => x.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var invIds = list.Select(n => n.SupplierInvoiceId).Distinct().ToList();
        var invs = await db.SupplierInvoices.AsNoTracking().Where(i => invIds.Contains(i.Id)).Select(i => new { i.Id, i.Number, i.SupplierInvoiceNumber }).ToDictionaryAsync(i => i.Id, ct);
        var whIds = list.Where(x => x.WarehouseId is not null).Select(x => x.WarehouseId!.Value).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(n => new SupplierDebitNoteView(n.Id, n.Number, n.BranchId, n.SupplierId, names.GetValueOrDefault(n.SupplierId, ""), n.SupplierInvoiceId,
            invs.GetValueOrDefault(n.SupplierInvoiceId)?.Number, invs.GetValueOrDefault(n.SupplierInvoiceId)?.SupplierInvoiceNumber ?? "", n.NoteDate, n.Reason, n.ReasonText,
            n.Status, n.IsInterState, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst, n.TotalAmount, n.TdsAmount, n.PayableAmount, n.WarehouseId,
            n.WarehouseId is { } w ? whs.GetValueOrDefault(w) : null, n.JournalId, n.Notes, n.RejectionReason, n.CreatedBy, n.CreatedAt, n.ApprovedBy, n.ApprovedAt,
            n.Lines.OrderBy(l => l.LineNo).Select(l => new SupplierDebitNoteLineView(l.Id, l.LineNo, l.SupplierInvoiceLineId, l.GoodsReceiptLineId, l.ItemId, l.AccountId,
                l.Description, l.Quantity, l.Rate, l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.CostValue, l.SerialNos)).ToList())).ToList();
    }
}
