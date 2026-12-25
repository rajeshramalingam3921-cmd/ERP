using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

/// <summary>Either GoodsReceiptLineId (three-way matched) or AccountId (direct expense) is given.</summary>
public record SupplierInvoiceLineInput(Guid? GoodsReceiptLineId, Guid? AccountId, [MaxLength(500)] string? Description, decimal Quantity, decimal Rate, decimal GstRate);
public record SupplierInvoiceInput(Guid BranchId, Guid SupplierId, [Required, MaxLength(50)] string SupplierInvoiceNumber, DateOnly InvoiceDate,
    DateOnly PostingDate, DateOnly? DueDate, [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<SupplierInvoiceLineInput> Lines,
    Guid? TdsSectionId = null, bool? DeductTds = null, [MaxLength(500)] string? TdsWaiverReason = null,
    bool IsReverseCharge = false, [MaxLength(10)] string? CurrencyCode = null, decimal ExchangeRate = 1m);

public record SupplierInvoiceLineView(Guid Id, int LineNo, Guid? GoodsReceiptLineId, Guid? PurchaseOrderLineId, Guid AccountId, string Description,
    decimal Quantity, decimal Rate, decimal? PoRate, decimal TaxableAmount, decimal GstRate, decimal Cgst, decimal Sgst, decimal Igst, decimal ClearedAmount);
public record SupplierInvoiceView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, string SupplierInvoiceNumber,
    DateOnly InvoiceDate, DateOnly PostingDate, DateOnly DueDate, SupplierInvoiceStatus Status, MatchStatus MatchStatus, [property: ServerText] string? MatchNotes,
    bool IsInterState, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount, decimal PaidAmount, decimal Outstanding,
    Guid? JournalId, string? Notes, string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    IReadOnlyList<SupplierInvoiceLineView> Lines, Guid? TdsSectionId = null, string? TdsSectionCode = null, decimal TdsRate = 0, decimal TdsBase = 0,
    decimal TdsAmount = 0, [property: ServerText] string? TdsNote = null, string? TdsWaiverReason = null, decimal PayableAmount = 0, decimal DebitNoteAmount = 0,
    bool IsReverseCharge = false, string? CurrencyCode = null, decimal ExchangeRate = 1m);

public record InvoiceFilter(SupplierInvoiceStatus? Status, Guid? SupplierId, MatchStatus? Match, bool? OpenOnly, string? Search);

public class SupplierInvoiceService(RajexDbContext db, PurchasingSupport support, JournalService journals, AuditWriter audit, Tax.TaxPolicy tax, Tax.TdsService tds,
    WorkflowService workflow)
{
    public const string DocType = "PURCHASE_INVOICE";
    public const string Prefix = "PI";
    public const string Source = "SupplierInvoice";
    public const string DuplicateIndex = "ix_supplier_invoices_company_id_supplier_id_normalized_number";

    public async Task<Paged<SupplierInvoiceView>> ListAsync(Actor actor, InvoiceFilter f, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).Where(i => i.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (f.Status is { } s) q = q.Where(i => i.Status == s);
        if (f.SupplierId is { } sid) q = q.Where(i => i.SupplierId == sid);
        if (f.Match is { } m) q = q.Where(i => i.MatchStatus == m);
        if (f.OpenOnly == true)
            q = q.Where(i => i.Status == SupplierInvoiceStatus.Posted && (i.IsReverseCharge ? i.TaxableAmount : i.TotalAmount) - i.TdsAmount >
                (db.PaymentAllocations.Where(a => a.SupplierInvoiceId == i.Id && db.SupplierPayments.Any(p => p.Id == a.PaymentId && p.Status == PaymentStatus.Posted))
                    .Sum(a => (decimal?)a.Amount) ?? 0m)
                + (db.SupplierDebitNotes.Where(n => n.SupplierInvoiceId == i.Id && n.Status == DebitNoteStatus.Posted).Sum(n => (decimal?)(n.TotalAmount - n.TdsAmount)) ?? 0m)
                + (db.SupplierAdvanceAdjustments.Where(a => a.SupplierInvoiceId == i.Id && a.Status == AdvanceAdjustmentStatus.Active).Sum(a => (decimal?)a.Amount) ?? 0m));
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var t = $"%{f.Search.Trim()}%";
            q = q.Where(i => EF.Functions.ILike(i.SupplierInvoiceNumber, t) || (i.Number != null && EF.Functions.ILike(i.Number, t)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(i => i.PostingDate).ThenByDescending(i => i.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SupplierInvoiceView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SupplierInvoiceView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var i = await db.SupplierInvoices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Supplier invoice not found.");
        return (await ViewsAsync([i], ct))[0];
    }

    public async Task<(SupplierInvoiceView View, bool Replayed)> CreateAsync(Actor actor, SupplierInvoiceInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        if (key is not null && await db.SupplierInvoices.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = new SupplierInvoice { CompanyId = actor.CompanyId, Status = SupplierInvoiceStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, inv, input, ct);
        inv.Number = await support.NumberAsync(actor.CompanyId, inv.BranchId, inv.PostingDate, DocType, Prefix, ct);
        db.SupplierInvoices.Add(inv);
        audit.Add(actor.CompanyId, "supplier_invoice.created", nameof(SupplierInvoice), inv.Id, new { inv.Number, inv.SupplierInvoiceNumber, inv.TotalAmount, inv.MatchStatus });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.SupplierInvoices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } winner)
                return ((await ViewsAsync([winner], ct))[0], true);
            if (PurchasingSupport.IsUniqueViolation(ex, DuplicateIndex)) throw Duplicate(inv.SupplierInvoiceNumber);
            throw;
        }
        return ((await ViewsAsync([inv], ct))[0], false);
    }

    public async Task<SupplierInvoiceView> UpdateAsync(Actor actor, Guid id, SupplierInvoiceInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status != SupplierInvoiceStatus.Draft) throw new BusinessRuleException("supplier_invoice.not_editable", $"A {inv.Status} invoice cannot be edited.");
        if (input.BranchId != inv.BranchId) throw new BusinessRuleException("supplier_invoice.branch", "The branch of a numbered invoice cannot change.");
        db.SupplierInvoiceLines.RemoveRange(inv.Lines);
        await db.SaveChangesAsync(ct);
        inv.Lines.Clear();
        await ApplyAsync(actor, inv, input, ct);
        audit.Add(actor.CompanyId, "supplier_invoice.updated", nameof(SupplierInvoice), inv.Id, new { inv.TotalAmount, inv.MatchStatus });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex, DuplicateIndex)) { throw Duplicate(inv.SupplierInvoiceNumber); }
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    /// <summary>
    /// Runs the three-way match again under lock. A match exception is routed to a different user holding purchase.approve, and every invoice an
    /// approval chain covers waits for that chain; any other (or non-PO) invoice posts immediately.
    /// </summary>
    public async Task<SupplierInvoiceView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status is SupplierInvoiceStatus.Posted or SupplierInvoiceStatus.PendingApproval) return (await ViewsAsync([inv], ct))[0];
        if (inv.Status != SupplierInvoiceStatus.Draft) throw new BusinessRuleException("supplier_invoice.state", $"Only drafts can be posted (current: {inv.Status}).");
        inv.SubmittedBy = actor.UserId; inv.SubmittedAt = DateTimeOffset.UtcNow; inv.RejectionReason = null;
        await EvaluateMatchAsync(actor, inv, lockRows: true, ct);
        if (inv.MatchStatus == MatchStatus.Exception)
        {
            inv.Status = SupplierInvoiceStatus.PendingApproval;
            audit.Add(actor.CompanyId, "supplier_invoice.match_exception", nameof(SupplierInvoice), inv.Id, new { inv.MatchNotes });
        }
        else if (await workflow.AppliesAsync(actor.CompanyId, nameof(SupplierInvoice), inv.TotalAmount, ct))
        {
            inv.Status = SupplierInvoiceStatus.PendingApproval;
            audit.Add(actor.CompanyId, "supplier_invoice.submitted", nameof(SupplierInvoice), inv.Id, new { inv.TotalAmount });
        }
        else await PostCoreAsync(actor, inv, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    /// <summary>Approves a waiting invoice and posts it (maker-checker and approval limit apply); under an approval chain it is posted with the last step.</summary>
    public async Task<SupplierInvoiceView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(SupplierInvoice), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status == SupplierInvoiceStatus.Posted && inv.ApprovedBy == actor.UserId) return (await ViewsAsync([inv], ct))[0];
        if (inv.Status != SupplierInvoiceStatus.PendingApproval)
            throw new BusinessRuleException("supplier_invoice.state", $"Only invoices awaiting approval can be approved (current: {inv.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, inv, "supplier invoice");
        if (await workflow.ApproveAsync(actor, nameof(SupplierInvoice), inv.Id, note, ct))
        {
            PurchasingSupport.EnsureWithinLimit(actor, inv.TotalAmount, "Invoice");
            await EvaluateMatchAsync(actor, inv, lockRows: true, ct); // quantities may have changed since submission
            inv.ApprovedBy = actor.UserId; inv.ApprovedAt = DateTimeOffset.UtcNow;
            await PostCoreAsync(actor, inv, ct);
            audit.Add(actor.CompanyId, "supplier_invoice.approved", nameof(SupplierInvoice), inv.Id, new { inv.MatchNotes });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    public async Task<SupplierInvoiceView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(SupplierInvoice), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("supplier_invoice.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status != SupplierInvoiceStatus.PendingApproval)
            throw new BusinessRuleException("supplier_invoice.state", $"Only invoices awaiting approval can be rejected (current: {inv.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, inv, "supplier invoice");
        await workflow.RejectAsync(actor, nameof(SupplierInvoice), inv.Id, reason, ct);
        inv.Status = SupplierInvoiceStatus.Draft; inv.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "supplier_invoice.rejected", nameof(SupplierInvoice), inv.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    /// <summary>Drafts are cancelled; a posted invoice with no payments is reversed and its matched quantities released.</summary>
    public async Task<SupplierInvoiceView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status == SupplierInvoiceStatus.Cancelled) return (await ViewsAsync([inv], ct))[0];
        if (inv.Status is SupplierInvoiceStatus.Draft or SupplierInvoiceStatus.PendingApproval)
        {
            actor.Require(Permissions.PurchaseInvoice);
            inv.Status = SupplierInvoiceStatus.Cancelled;
            audit.Add(actor.CompanyId, "supplier_invoice.cancelled", nameof(SupplierInvoice), inv.Id);
        }
        else
        {
            actor.Require(Permissions.PurchaseApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("supplier_invoice.reason_required", "A reason is required to cancel a posted invoice.");
            var paid = await db.PaymentAllocations.AnyAsync(a => a.SupplierInvoiceId == inv.Id &&
                db.SupplierPayments.Any(p => p.Id == a.PaymentId && p.Status != PaymentStatus.Cancelled), ct);
            if (paid) throw new BusinessRuleException("supplier_invoice.paid", "Payments are allocated to this invoice; cancel those payments first.");
            if (await db.SupplierAdvanceAdjustments.AnyAsync(a => a.SupplierInvoiceId == inv.Id && a.Status == AdvanceAdjustmentStatus.Active, ct))
                throw new BusinessRuleException("supplier_invoice.advance_adjusted", "An advance is adjusted against this invoice; reverse that adjustment first.");
            if (await db.SupplierDebitNotes.AnyAsync(n => n.SupplierInvoiceId == inv.Id && n.Status != DebitNoteStatus.Cancelled, ct))
                throw new BusinessRuleException("supplier_invoice.debit_notes", "Debit notes are recorded against this invoice; cancel those debit notes first.");

            var (grnLines, poLines) = await LoadMatchedAsync(inv, lockRows: true, ct);
            foreach (var l in inv.Lines.Where(x => x.GoodsReceiptLineId is not null))
            {
                var gl = grnLines[l.GoodsReceiptLineId!.Value];
                gl.InvoicedQuantity -= l.Quantity;
                gl.InvoicedAmount -= l.ClearedAmount;
                poLines[gl.PurchaseOrderLineId].InvoicedQuantity -= l.Quantity;
            }
            if (inv.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? inv.PostingDate, $"Supplier invoice {inv.Number} cancelled: {reason.Trim()}", ct);
            inv.Status = SupplierInvoiceStatus.Cancelled;
            audit.Add(actor.CompanyId, "supplier_invoice.cancelled", nameof(SupplierInvoice), inv.Id, new { reason, reversed = inv.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    // ------------------------------------------------------------------ matching and posting

    private async Task<(Dictionary<Guid, GoodsReceiptLine> Grn, Dictionary<Guid, PurchaseOrderLine> Po)> LoadMatchedAsync(SupplierInvoice inv, bool lockRows, CancellationToken ct)
    {
        var grnLineIds = inv.Lines.Where(l => l.GoodsReceiptLineId is not null).Select(l => l.GoodsReceiptLineId!.Value).Distinct().ToList();
        if (grnLineIds.Count == 0) return ([], []);
        var grnIds = await db.GoodsReceiptLines.Where(l => grnLineIds.Contains(l.Id)).Select(l => l.GoodsReceiptId).Distinct().OrderBy(x => x).ToListAsync(ct);
        var poIds = await db.GoodsReceipts.Where(g => grnIds.Contains(g.Id)).Select(g => g.PurchaseOrderId).Distinct().OrderBy(x => x).ToListAsync(ct);
        if (lockRows)
        {
            foreach (var gid in grnIds) await support.LockAsync("goods_receipts", gid, ct);
            foreach (var pid in poIds) await support.LockAsync("purchase_orders", pid, ct);
        }
        var grn = await db.GoodsReceiptLines.Where(l => grnLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var poLineIds = grn.Values.Select(l => l.PurchaseOrderLineId).Distinct().ToList();
        var po = await db.PurchaseOrderLines.Where(l => poLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        return (grn, po);
    }

    /// <summary>
    /// Hard rules (always enforced): the receipt is posted, belongs to this supplier and branch, and is not over-invoiced.
    /// Soft rules (exception → approval): rate outside the company tolerance, GST rate or supply type different from the PO.
    /// </summary>
    private async Task EvaluateMatchAsync(Actor actor, SupplierInvoice inv, bool lockRows, CancellationToken ct)
    {
        var (grnLines, poLines) = await LoadMatchedAsync(inv, lockRows, ct);
        if (grnLines.Count == 0) { inv.MatchStatus = MatchStatus.NotApplicable; inv.MatchNotes = null; return; }

        var grnIds = grnLines.Values.Select(l => l.GoodsReceiptId).Distinct().ToList();
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => grnIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        var poIds = grns.Values.Select(g => g.PurchaseOrderId).Distinct().ToList();
        var pos = await db.PurchaseOrders.AsNoTracking().Where(p => poIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        var notes = new List<string>();

        foreach (var grp in inv.Lines.Where(l => l.GoodsReceiptLineId is not null).GroupBy(l => l.GoodsReceiptLineId!.Value))
        {
            if (!grnLines.TryGetValue(grp.Key, out var gl)) throw new BusinessRuleException("match.grn", "A goods receipt line was not found.");
            var g = grns[gl.GoodsReceiptId];
            var first = grp.First().LineNo;
            if (g.CompanyId != actor.CompanyId) throw new BusinessRuleException("match.grn", $"Line {first}: goods receipt not found.");
            if (g.Status != ReceiptStatus.Posted) throw new BusinessRuleException("match.grn_status", $"Line {first}: goods receipt {g.Number} is {g.Status}.");
            if (g.SupplierId != inv.SupplierId) throw new BusinessRuleException("match.supplier", $"Line {first}: goods receipt {g.Number} is from a different supplier.");
            if (g.BranchId != inv.BranchId) throw new BusinessRuleException("match.branch", $"Line {first}: goods receipt {g.Number} belongs to another branch.");
            var open = gl.Quantity - gl.InvoicedQuantity;
            var qty = grp.Sum(l => l.Quantity);
            if (qty > open)
                throw new BusinessRuleException("match.over_invoiced", $"Line {first}: {qty:0.###} invoiced but only {open:0.###} received and not yet invoiced on {g.Number}.");

            var pl = poLines[gl.PurchaseOrderLineId];
            var po = pos[g.PurchaseOrderId];
            foreach (var l in grp)
            {
                l.PoRate = gl.Rate;
                l.PurchaseOrderLineId = pl.Id;
                l.AccountId = pl.AccountId;
                if (!PurchaseRules.WithinTolerance(l.Rate, gl.Rate, company.PurchasePriceTolerancePercent))
                    notes.Add($"Line {l.LineNo}: rate {l.Rate:0.####} differs from PO {po.Number} rate {gl.Rate:0.####} beyond {company.PurchasePriceTolerancePercent:0.##}% tolerance.");
                if (l.GstRate != pl.GstRate)
                    notes.Add($"Line {l.LineNo}: GST {l.GstRate:0.##}% differs from PO {po.Number} GST {pl.GstRate:0.##}%.");
            }
            if (po.IsInterState != inv.IsInterState)
                notes.Add($"Supply type ({(inv.IsInterState ? "inter" : "intra")}-state) differs from PO {po.Number}.");
        }
        notes = notes.Distinct().ToList();
        inv.MatchStatus = notes.Count == 0 ? MatchStatus.Matched : MatchStatus.Exception;
        inv.MatchNotes = notes.Count == 0 ? null : string.Join("\n", notes).Truncate(2000);
    }

    /// <summary>
    /// Dr GRNI (amount accrued at receipt) ± purchase price variance, Dr direct expense lines, Dr input GST; Cr supplier payable.
    /// </summary>
    private async Task PostCoreAsync(Actor actor, SupplierInvoice inv, CancellationToken ct)
    {
        var supplier = await support.SupplierAsync(actor.CompanyId, inv.SupplierId, requireActive: true, ct);
        var tdsPayable = await ApplyTdsAsync(actor, inv, supplier, lockSupplier: true, ct);
        var (grnLines, poLines) = await LoadMatchedAsync(inv, lockRows: false, ct); // rows already locked by EvaluateMatchAsync
        var lines = new List<JournalLineInput>();
        decimal variance = 0;
        foreach (var l in inv.Lines.OrderBy(x => x.LineNo))
        {
            if (l.GoodsReceiptLineId is { } gid)
            {
                var gl = grnLines[gid];
                var remainingQty = gl.Quantity - gl.InvoicedQuantity;
                // Clearing the last open quantity clears the exact remaining accrual, so GRNI never keeps rounding residue.
                var cleared = l.Quantity == remainingQty ? gl.Amount - gl.InvoicedAmount : Math.Min(PurchaseRules.LineAmount(l.Quantity, gl.Rate), gl.Amount - gl.InvoicedAmount);
                l.ClearedAmount = cleared;
                gl.InvoicedQuantity += l.Quantity;
                gl.InvoicedAmount += cleared;
                poLines[gl.PurchaseOrderLineId].InvoicedQuantity += l.Quantity;
                variance += l.TaxableAmount - cleared;
            }
            else l.ClearedAmount = 0;
        }

        var grniAmount = inv.Lines.Sum(l => l.ClearedAmount);
        if (grniAmount > 0)
            lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.GrniClearing, ct), grniAmount, 0,
                "GRNI cleared", null, PartyType.Supplier, inv.SupplierId));
        if (variance != 0)
        {
            var ppv = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.PurchasePriceVariance, ct);
            lines.Add(variance > 0 ? new JournalLineInput(ppv, variance, 0, "Price variance") : new JournalLineInput(ppv, 0, -variance, "Price variance"));
        }
        foreach (var grp in inv.Lines.Where(l => l.GoodsReceiptLineId is null && l.TaxableAmount > 0).GroupBy(l => l.AccountId))
            lines.Add(new JournalLineInput(grp.Key, grp.Sum(l => l.TaxableAmount), 0, grp.Count() == 1 ? grp.First().Description : "Direct purchase"));
        if (inv.Cgst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.InputCgst, ct), inv.Cgst, 0, inv.IsReverseCharge ? "Input CGST (RCM)" : "Input CGST"));
        if (inv.Sgst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.InputSgst, ct), inv.Sgst, 0, inv.IsReverseCharge ? "Input SGST (RCM)" : "Input SGST"));
        if (inv.Igst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.InputIgst, ct), inv.Igst, 0, inv.IsReverseCharge ? "Input IGST (RCM)" : "Input IGST"));
        if (inv.IsReverseCharge)
        {
            if (inv.Cgst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputCgst, ct), 0, inv.Cgst, "Output CGST payable (RCM)"));
            if (inv.Sgst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputSgst, ct), 0, inv.Sgst, "Output SGST payable (RCM)"));
            if (inv.Igst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputIgst, ct), 0, inv.Igst, "Output IGST payable (RCM)"));
        }
        lines.Add(new JournalLineInput(supplier.PayableAccountId, 0, inv.PayableAmount, $"Bill {inv.SupplierInvoiceNumber}", null, PartyType.Supplier, supplier.Id));
        if (inv.TdsAmount > 0)
            lines.Add(new JournalLineInput(tdsPayable!.Value, 0, inv.TdsAmount, $"TDS on bill {inv.SupplierInvoiceNumber} ({inv.TdsNote})", null, PartyType.Supplier, supplier.Id));

        var j = await journals.PostSystemJournalAsync(actor, inv.BranchId, inv.PostingDate,
            $"Supplier invoice {inv.SupplierInvoiceNumber} from {supplier.Name}", inv.Number, Source, inv.Id, lines, ct);
        inv.JournalId = j.Id;
        inv.Status = SupplierInvoiceStatus.Posted;
        audit.Add(actor.CompanyId, "supplier_invoice.posted", nameof(SupplierInvoice), inv.Id, new { inv.Number, inv.TotalAmount, inv.TdsAmount, inv.IsReverseCharge, journal = j.Number, inv.MatchStatus });
    }

    private async Task ApplyAsync(Actor actor, SupplierInvoice inv, SupplierInvoiceInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var supplier = await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: true, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("supplier_invoice.lines", "Add at least one line.");
        var number = input.SupplierInvoiceNumber?.Trim() ?? "";
        var normalized = PurchaseRules.NormalizeInvoiceNumber(number);
        if (normalized.Length == 0) throw new BusinessRuleException("supplier_invoice.number", "The supplier's invoice number is required.");
        if (input.PostingDate < input.InvoiceDate) throw new BusinessRuleException("supplier_invoice.dates", "The posting date cannot be before the invoice date.");
        if (input.DueDate is { } dd && dd < input.InvoiceDate) throw new BusinessRuleException("supplier_invoice.dates", "The due date cannot be before the invoice date.");
        if (input.ExchangeRate <= 0) throw new BusinessRuleException("supplier_invoice.exchange_rate", "Exchange rate must be positive.");

        // Duplicate supplier bill: same supplier and same normalised number on any non-cancelled invoice.
        var dup = await db.SupplierInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.SupplierId == supplier.Id && i.NormalizedNumber == normalized && i.Status != SupplierInvoiceStatus.Cancelled && i.Id != inv.Id)
            .Select(i => i.Number).FirstOrDefaultAsync(ct);
        if (dup is not null) throw Duplicate(number, dup);

        var grnLineIds = input.Lines.Where(l => l.GoodsReceiptLineId is not null).Select(l => l.GoodsReceiptLineId!.Value).Distinct().ToList();
        var grnLines = await db.GoodsReceiptLines.AsNoTracking().Where(l => grnLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var poLineIds = grnLines.Values.Select(l => l.PurchaseOrderLineId).Distinct().ToList();
        var poLines = await db.PurchaseOrderLines.AsNoTracking().Where(l => poLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var directAccounts = input.Lines.Where(l => l.GoodsReceiptLineId is null).Select(l => l.AccountId ?? Guid.Empty).ToList();
        if (directAccounts.Contains(Guid.Empty)) throw new BusinessRuleException("supplier_invoice.account", "Lines without a goods receipt need an expense or asset account.");
        if (directAccounts.Count > 0) await support.PurchaseAccountsAsync(actor.CompanyId, directAccounts, ct);

        inv.BranchId = branch.Id; inv.SupplierId = supplier.Id; inv.SupplierInvoiceNumber = number; inv.NormalizedNumber = normalized;
        inv.SupplierGstin = supplier.Gstin;
        inv.InvoiceDate = input.InvoiceDate; inv.PostingDate = input.PostingDate; inv.DueDate = input.DueDate ?? input.InvoiceDate.AddDays(supplier.PaymentTermsDays);
        inv.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        inv.IsReverseCharge = input.IsReverseCharge;
        inv.CurrencyCode = string.IsNullOrWhiteSpace(input.CurrencyCode) ? null : input.CurrencyCode.Trim().ToUpperInvariant();
        inv.ExchangeRate = inv.CurrencyCode is null ? 1m : input.ExchangeRate;
        inv.IsInterState = await support.IsInterStateAsync(actor.CompanyId, branch, supplier, ct);
        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            PurchaseRules.ValidateRate(l.Rate, n);
            Guid account; string description; Guid? poLineId = null;
            if (l.GoodsReceiptLineId is { } gid)
            {
                if (!grnLines.TryGetValue(gid, out var gl)) throw new BusinessRuleException("match.grn", $"Line {n}: goods receipt line not found.");
                var pl = poLines[gl.PurchaseOrderLineId];
                account = pl.AccountId; poLineId = pl.Id;
                description = PurchasingSupport.Clean(l.Description, 500) ?? pl.Description;
            }
            else
            {
                account = l.AccountId!.Value;
                description = PurchasingSupport.Clean(l.Description, 500) ?? throw new BusinessRuleException("supplier_invoice.description", $"Line {n}: description is required.");
            }
            var taxable = PurchaseRules.LineAmount(l.Quantity, l.Rate);
            var gst = PurchaseRules.Gst(taxable, l.GstRate, inv.IsInterState);
            inv.Lines.Add(new SupplierInvoiceLine
            {
                SupplierInvoiceId = inv.Id, LineNo = n, GoodsReceiptLineId = l.GoodsReceiptLineId, PurchaseOrderLineId = poLineId, AccountId = account,
                Description = description, Quantity = l.Quantity, Rate = l.Rate, TaxableAmount = taxable, GstRate = l.GstRate, Cgst = gst.Cgst, Sgst = gst.Sgst, Igst = gst.Igst,
            });
        }
        await tax.CheckPurchaseAsync(await support.CompanyAsync(actor.CompanyId, ct), supplier, input.InvoiceDate,
            inv.Lines.Select(x => new Tax.TaxLine(x.LineNo, x.GstRate, null)), ct, inv.IsReverseCharge);
        inv.TaxableAmount = inv.Lines.Sum(l => l.TaxableAmount);
        inv.Cgst = inv.Lines.Sum(l => l.Cgst); inv.Sgst = inv.Lines.Sum(l => l.Sgst); inv.Igst = inv.Lines.Sum(l => l.Igst);
        inv.TotalAmount = inv.TaxableAmount + inv.Cgst + inv.Sgst + inv.Igst;
        if (inv.TotalAmount <= 0) throw new BusinessRuleException("supplier_invoice.zero", "The invoice total must be greater than zero.");

        // TDS: the supplier's section unless overridden; skipping it for a supplier with a section needs a reason and an approver's rights.
        inv.TdsWaiverReason = null;
        if (input.DeductTds == false)
        {
            inv.TdsSectionId = null;
            if (supplier.TdsSectionId is not null)
            {
                if (!actor.Has(Permissions.PurchaseApprove) && !actor.Has(Permissions.TaxManage))
                    throw new ForbiddenException("Only an approver or tax manager can record a bill without the supplier's TDS.");
                inv.TdsWaiverReason = PurchasingSupport.Clean(input.TdsWaiverReason, 500)
                    ?? throw new BusinessRuleException("tds.waiver_reason", "Give the reason TDS is not deducted (for example a lower-deduction certificate).");
            }
        }
        else inv.TdsSectionId = input.TdsSectionId ?? supplier.TdsSectionId;
        if (input.DeductTds == true && inv.TdsSectionId is null) throw new BusinessRuleException("tds.section", "Choose the TDS section to deduct under.");
        await ApplyTdsAsync(actor, inv, supplier, lockSupplier: false, ct); // preview; recomputed when posted
        await EvaluateMatchAsync(actor, inv, lockRows: false, ct); // early feedback; re-checked under lock at posting
    }

    /// <summary>
    /// Computes TDS on the taxable value (GST excluded). At posting the supplier row is locked so bills of the same supplier are
    /// counted towards the year's threshold one at a time. Returns the TDS payable ledger when TDS applies.
    /// </summary>
    private async Task<Guid?> ApplyTdsAsync(Actor actor, SupplierInvoice inv, Supplier supplier, bool lockSupplier, CancellationToken ct)
    {
        inv.TdsRate = 0; inv.TdsBase = 0; inv.TdsAmount = 0; inv.TdsNote = null;
        if (inv.TdsSectionId is not { } sid) return null;
        if (lockSupplier) await support.LockAsync("suppliers", supplier.Id, ct);
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        var r = await tds.ComputeAsync(actor.CompanyId, supplier, sid, inv.PostingDate, inv.TaxableAmount, inv.Id, company.TdsRoundToRupee, ct);
        inv.TdsRate = r.Computation.Rate; inv.TdsBase = r.Computation.Base; inv.TdsAmount = Math.Min(r.Computation.Amount, inv.TotalAmount);
        inv.TdsNote = $"{r.Section.Code}: {r.Computation.Reason}".Truncate(300);
        return inv.TdsAmount > 0 ? await tds.PayableAccountAsync(actor.CompanyId, r.Section, ct) : null;
    }

    private static ConflictException Duplicate(string number, string? existing = null) =>
        new("supplier_invoice.duplicate", $"Invoice '{number}' from this supplier is already recorded{(existing is null ? "" : $" as {existing}")}.");

    private async Task<SupplierInvoice> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("supplier_invoices", id, ct);
        var i = await db.SupplierInvoices.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Supplier invoice not found.");
        return i;
    }

    /// <summary>Settled by posted payments: their allocations plus active advance adjustments.</summary>
    internal async Task<Dictionary<Guid, decimal>> PaidAmountsAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct)
    {
        var paid = await (from a in db.PaymentAllocations
                          join p in db.SupplierPayments on a.PaymentId equals p.Id
                          where invoiceIds.Contains(a.SupplierInvoiceId) && p.Status == PaymentStatus.Posted
                          group a by a.SupplierInvoiceId into g
                          select new { Id = g.Key, Paid = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Id, x => x.Paid, ct);
        var adjusted = await db.SupplierAdvanceAdjustments.Where(a => invoiceIds.Contains(a.SupplierInvoiceId) && a.Status == AdvanceAdjustmentStatus.Active)
            .GroupBy(a => a.SupplierInvoiceId).Select(g => new { Id = g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        foreach (var x in adjusted) paid[x.Id] = paid.GetValueOrDefault(x.Id) + x.Amount;
        return paid;
    }

    /// <summary>Payable reduction (total less TDS reversed) of posted debit notes per invoice.</summary>
    internal async Task<Dictionary<Guid, decimal>> DebitedAmountsAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken ct) =>
        await db.SupplierDebitNotes.Where(n => invoiceIds.Contains(n.SupplierInvoiceId) && n.Status == DebitNoteStatus.Posted)
            .GroupBy(n => n.SupplierInvoiceId).Select(g => new { Id = g.Key, Amount = g.Sum(n => n.TotalAmount - n.TdsAmount) })
            .ToDictionaryAsync(x => x.Id, x => x.Amount, ct);

    private async Task<List<SupplierInvoiceView>> ViewsAsync(IReadOnlyList<SupplierInvoice> list, CancellationToken ct)
    {
        var sids = list.Select(x => x.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var paid = await PaidAmountsAsync(list.Select(i => i.Id).ToList(), ct);
        var debited = await DebitedAmountsAsync(list.Select(i => i.Id).ToList(), ct);
        var secIds = list.Where(i => i.TdsSectionId is not null).Select(i => i.TdsSectionId!.Value).Distinct().ToList();
        var codes = await db.TdsSections.AsNoTracking().Where(s => secIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Code, ct);
        return list.Select(i =>
        {
            var p = paid.GetValueOrDefault(i.Id);
            var dn = debited.GetValueOrDefault(i.Id);
            return new SupplierInvoiceView(i.Id, i.Number, i.BranchId, i.SupplierId, names.GetValueOrDefault(i.SupplierId, ""), i.SupplierInvoiceNumber, i.InvoiceDate,
                i.PostingDate, i.DueDate, i.Status, i.MatchStatus, i.MatchNotes, i.IsInterState, i.TaxableAmount, i.Cgst, i.Sgst, i.Igst, i.TotalAmount, p,
                i.Status == SupplierInvoiceStatus.Posted ? i.PayableAmount - p - dn : 0, i.JournalId, i.Notes, i.RejectionReason, i.CreatedBy, i.CreatedAt, i.ApprovedBy, i.ApprovedAt,
                i.Lines.OrderBy(l => l.LineNo).Select(l => new SupplierInvoiceLineView(l.Id, l.LineNo, l.GoodsReceiptLineId, l.PurchaseOrderLineId, l.AccountId, l.Description,
                    l.Quantity, l.Rate, l.PoRate, l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.ClearedAmount)).ToList(),
                i.TdsSectionId, i.TdsSectionId is { } ts ? codes.GetValueOrDefault(ts) : null, i.TdsRate, i.TdsBase, i.TdsAmount, i.TdsNote, i.TdsWaiverReason, i.PayableAmount, dn,
                i.IsReverseCharge, i.CurrencyCode, i.ExchangeRate);
        }).ToList();
    }
}
