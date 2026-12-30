using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record CustomerNoteLineInput(Guid SalesInvoiceLineId, decimal Quantity, decimal Rate, [MaxLength(500)] string? Description,
    [MaxLength(10000)] List<string>? SerialNos = null);
public record CustomerNoteInput(NoteKind Kind, Guid SalesInvoiceId, DateOnly NoteDate, NoteReason Reason, [MaxLength(500)] string? ReasonText,
    [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<CustomerNoteLineInput> Lines, Guid? WarehouseId = null);

public record CustomerNoteLineView(Guid Id, int LineNo, Guid SalesInvoiceLineId, Guid AccountId, string Description, decimal Quantity, decimal Rate,
    decimal TaxableAmount, decimal GstRate, decimal Cgst, decimal Sgst, decimal Igst, Guid? ItemId, decimal CostValue, bool PriceIncludesTax = false,
    IReadOnlyList<string>? SerialNos = null);
public record CustomerNoteView(Guid Id, string? Number, NoteKind Kind, Guid BranchId, Guid CustomerId, string CustomerName, Guid SalesInvoiceId,
    string? InvoiceNumber, DateOnly NoteDate, NoteReason Reason, string? ReasonText, NoteStatus Status, bool IsInterState, decimal TaxableAmount,
    decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount, string AmountInWords, Guid? JournalId, string? Notes, string? RejectionReason,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, Guid? WarehouseId, string? WarehouseCode, IReadOnlyList<CustomerNoteLineView> Lines);

/// <summary>
/// Credit notes reduce a posted invoice (returns, price reductions, discounts) and always need a second person's approval;
/// debit notes add to it (under-billing, extra charges) and post directly. Both carry the invoice's GST treatment.
/// </summary>
public class CustomerNoteService(RajexDbContext db, SalesSupport support, JournalService journals, SalesInvoiceService invoices, InventorySupport inventory,
    StockEngine stock, AuditWriter audit)
{
    public const string CreditDocType = "CREDIT_NOTE";
    public const string DebitDocType = "DEBIT_NOTE";
    public const string Source = "CustomerNote";

    public async Task<Paged<CustomerNoteView>> ListAsync(Actor actor, NoteKind? kind, NoteStatus? status, Guid? customerId, Guid? invoiceId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.CustomerNotes.AsNoTracking().Include(n => n.Lines).Where(n => n.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(n => scope.Contains(n.BranchId));
        if (kind is { } k) q = q.Where(n => n.Kind == k);
        if (status is { } s) q = q.Where(n => n.Status == s);
        if (customerId is { } c) q = q.Where(n => n.CustomerId == c);
        if (invoiceId is { } i) q = q.Where(n => n.SalesInvoiceId == i);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(n => n.NoteDate).ThenByDescending(n => n.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<CustomerNoteView>(await ViewsAsync(actor, items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<CustomerNoteView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var n = await db.CustomerNotes.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Note not found.");
        return (await ViewsAsync(actor, [n], ct))[0];
    }

    public async Task<(CustomerNoteView View, bool Replayed)> CreateAsync(Actor actor, CustomerNoteInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        if (key is not null && await db.CustomerNotes.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync(actor, [existing], ct))[0], true);
        var n = new CustomerNote { CompanyId = actor.CompanyId, Status = NoteStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, n, input, ct);
        db.CustomerNotes.Add(n);
        audit.Add(actor.CompanyId, "customer_note.created", nameof(CustomerNote), n.Id, new { n.Kind, n.SalesInvoiceId, n.TotalAmount });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var winner = await db.CustomerNotes.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync(actor, [winner], ct))[0], true);
        }
        return ((await ViewsAsync(actor, [n], ct))[0], false);
    }

    public async Task<CustomerNoteView> UpdateAsync(Actor actor, Guid id, CustomerNoteInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status != NoteStatus.Draft) throw new BusinessRuleException("note.not_editable", $"A {n.Status} note cannot be edited.");
        if (input.Kind != n.Kind || input.SalesInvoiceId != n.SalesInvoiceId) throw new BusinessRuleException("note.invoice", "The kind and invoice of a note cannot change.");
        db.CustomerNoteLines.RemoveRange(n.Lines);
        await db.SaveChangesAsync(ct);
        n.Lines.Clear();
        await ApplyAsync(actor, n, input, ct);
        audit.Add(actor.CompanyId, "customer_note.updated", nameof(CustomerNote), n.Id, new { n.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [n], ct))[0];
    }

    /// <summary>Debit notes post immediately; credit notes go to a different user with sales.approve.</summary>
    public async Task<CustomerNoteView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status is NoteStatus.Posted or NoteStatus.PendingApproval) return (await ViewsAsync(actor, [n], ct))[0];
        if (n.Status != NoteStatus.Draft) throw new BusinessRuleException("note.state", $"Only drafts can be submitted (current: {n.Status}).");
        n.SubmittedBy = actor.UserId; n.SubmittedAt = DateTimeOffset.UtcNow; n.RejectionReason = null;
        if (n.Kind == NoteKind.CreditNote)
        {
            await CheckAsync(n, lockInvoice: true, ct);
            n.Status = NoteStatus.PendingApproval;
            audit.Add(actor.CompanyId, "customer_note.submitted", nameof(CustomerNote), n.Id);
        }
        else await PostCoreAsync(actor, n, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [n], ct))[0];
    }

    public async Task<CustomerNoteView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status == NoteStatus.Posted && n.ApprovedBy == actor.UserId) return (await ViewsAsync(actor, [n], ct))[0];
        if (n.Status != NoteStatus.PendingApproval) throw new BusinessRuleException("note.state", $"Only notes awaiting approval can be approved (current: {n.Status}).");
        SalesSupport.EnsureNotMaker(actor, n, "credit note");
        SalesSupport.EnsureWithinLimit(actor, n.TotalAmount, "Credit note");
        n.ApprovedBy = actor.UserId; n.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, n, ct);
        audit.Add(actor.CompanyId, "customer_note.approved", nameof(CustomerNote), n.Id, new { n.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [n], ct))[0];
    }

    public async Task<CustomerNoteView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("note.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status != NoteStatus.PendingApproval) throw new BusinessRuleException("note.state", $"Only notes awaiting approval can be rejected (current: {n.Status}).");
        SalesSupport.EnsureNotMaker(actor, n, "credit note");
        n.Status = NoteStatus.Draft; n.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "customer_note.rejected", nameof(CustomerNote), n.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [n], ct))[0];
    }

    public async Task<CustomerNoteView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = await LockAsync(actor, id, ct);
        if (n.Status == NoteStatus.Cancelled) return (await ViewsAsync(actor, [n], ct))[0];
        if (n.Status is NoteStatus.Draft or NoteStatus.PendingApproval)
        {
            actor.Require(Permissions.SalesInvoice);
            n.Status = NoteStatus.Cancelled;
            audit.Add(actor.CompanyId, "customer_note.cancelled", nameof(CustomerNote), n.Id);
        }
        else
        {
            actor.Require(Permissions.SalesApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("note.reason_required", "A reason is required to cancel a posted note.");
            if (await db.CustomerRefunds.AnyAsync(x => x.CustomerNoteId == n.Id && x.Status != RefundStatus.Cancelled && x.Status != RefundStatus.Draft, ct))
                throw new BusinessRuleException("note.refunded", "Refunds are recorded against this credit note; cancel those refunds first.");
            await support.LockAsync("sales_invoices", n.SalesInvoiceId, ct);
            if (n.Kind == NoteKind.DebitNote)
            {
                var inv = await db.SalesInvoices.AsNoTracking().FirstAsync(i => i.Id == n.SalesInvoiceId, ct);
                var s = (await invoices.SettlementsAsync([inv.Id], ct))[inv.Id];
                if (SalesInvoiceService.Outstanding(inv, s) - n.TotalAmount < 0)
                    throw new BusinessRuleException("note.settled", "Receipts already settle this debit note; cancel those receipts first.");
            }
            var moved = await stock.OpenMovementsAsync(actor.CompanyId, Source, n.Id, ct);
            if (moved.Count > 0)
            {
                await stock.LockAsync(actor.CompanyId, actor.UserId, moved.Select(m => (m.ItemId, m.WarehouseId)), ct);
                await stock.ReverseAsync(moved, reversalDate ?? n.NoteDate, ct);
            }
            if (n.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? n.NoteDate, $"{Label(n)} {n.Number} cancelled: {reason.Trim()}", ct);
            n.Status = NoteStatus.Cancelled;
            audit.Add(actor.CompanyId, "customer_note.cancelled", nameof(CustomerNote), n.Id, new { reason, reversed = n.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [n], ct))[0];
    }

    private static string Label(CustomerNote n) => n.Kind == NoteKind.CreditNote ? "Credit note" : "Debit note";

    /// <summary>
    /// Credit notes may not credit more of an invoice line than was billed (and, for returns, more quantity than was billed), nor more than
    /// the invoice still has outstanding. Other posted and pending notes count.
    /// </summary>
    private async Task CheckAsync(CustomerNote n, bool lockInvoice, CancellationToken ct)
    {
        if (lockInvoice) await support.LockAsync("sales_invoices", n.SalesInvoiceId, ct);
        var inv = await db.SalesInvoices.AsNoTracking().Include(i => i.Lines).FirstAsync(i => i.Id == n.SalesInvoiceId, ct);
        if (inv.Status != SalesInvoiceStatus.Posted) throw new BusinessRuleException("note.invoice", $"Invoice {inv.Number} is {inv.Status}; notes need a posted invoice.");
        if (n.Kind != NoteKind.CreditNote) return;
        var lineIds = n.Lines.Select(l => l.SalesInvoiceLineId).ToList();
        var others = await (from l in db.CustomerNoteLines
                            join o in db.CustomerNotes on l.NoteId equals o.Id
                            where lineIds.Contains(l.SalesInvoiceLineId) && o.Id != n.Id && o.Kind == NoteKind.CreditNote
                                  && (o.Status == NoteStatus.Posted || o.Status == NoteStatus.PendingApproval)
                            select new { l.SalesInvoiceLineId, l.Quantity, l.TaxableAmount, o.Reason }).ToListAsync(ct);
        var invLines = inv.Lines.ToDictionary(l => l.Id);
        foreach (var g in n.Lines.GroupBy(l => l.SalesInvoiceLineId))
        {
            var il = invLines[g.Key];
            var prior = others.Where(o => o.SalesInvoiceLineId == g.Key).ToList();
            var credited = prior.Sum(o => o.TaxableAmount) + g.Sum(l => l.TaxableAmount);
            if (credited > il.TaxableAmount)
                throw new BusinessRuleException("note.over_credit", $"Invoice line {il.LineNo}: credits ({credited:0.00}) would exceed the billed value ({il.TaxableAmount:0.00}).");
            if (n.Reason == NoteReason.SalesReturn)
            {
                var returned = prior.Where(o => o.Reason == NoteReason.SalesReturn).Sum(o => o.Quantity) + g.Sum(l => l.Quantity);
                if (returned > il.Quantity)
                    throw new BusinessRuleException("note.over_return", $"Invoice line {il.LineNo}: returns ({returned:0.###}) would exceed the billed quantity ({il.Quantity:0.###}).");
            }
        }
        var settled = (await invoices.SettlementsAsync([inv.Id], ct))[inv.Id];
        var pendingCredits = await db.CustomerNotes.Where(o => o.SalesInvoiceId == inv.Id && o.Id != n.Id && o.Kind == NoteKind.CreditNote && o.Status == NoteStatus.PendingApproval)
            .SumAsync(o => (decimal?)o.TotalAmount, ct) ?? 0m;
        var outstanding = SalesInvoiceService.Outstanding(inv, settled) - pendingCredits;
        if (n.TotalAmount > outstanding)
            throw new BusinessRuleException("note.exceeds_outstanding",
                $"The credit note ({n.TotalAmount:0.00}) exceeds what invoice {inv.Number} still has outstanding ({outstanding:0.00}). Cancel or reduce receipts allocated to it first.");
    }

    /// <summary>Credit note: Dr income + Dr output GST / Cr customer receivable. Debit note: the opposite. The number is assigned here.</summary>
    private async Task PostCoreAsync(Actor actor, CustomerNote n, CancellationToken ct)
    {
        await CheckAsync(n, lockInvoice: true, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, n.CustomerId, requireActive: false, ct);
        var credit = n.Kind == NoteKind.CreditNote;
        n.Number = await support.NumberAsync(actor.CompanyId, n.BranchId, n.NoteDate, credit ? CreditDocType : DebitDocType, credit ? "CN" : "DN", ct);
        JournalLineInput Line(Guid account, decimal amount, string text, PartyType? pt = null, Guid? party = null) =>
            credit ? new(account, amount, 0, text, null, pt, party) : new(account, 0, amount, text, null, pt, party);
        JournalLineInput Opposite(Guid account, decimal amount, string text, PartyType? pt = null, Guid? party = null) =>
            credit ? new(account, 0, amount, text, null, pt, party) : new(account, amount, 0, text, null, pt, party);

        var lines = new List<JournalLineInput>();
        foreach (var g in n.Lines.Where(l => l.TaxableAmount > 0).GroupBy(l => l.AccountId))
            lines.Add(Line(g.Key, g.Sum(l => l.TaxableAmount), Wording.Words(n.Reason)));
        if (n.Cgst > 0) lines.Add(Line(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputCgst, ct), n.Cgst, "Output CGST"));
        if (n.Sgst > 0) lines.Add(Line(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputSgst, ct), n.Sgst, "Output SGST"));
        if (n.Igst > 0) lines.Add(Line(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputIgst, ct), n.Igst, "Output IGST"));
        lines.Add(Opposite(customer.ReceivableAccountId, n.TotalAmount, $"{Label(n)} {n.Number}", PartyType.Customer, customer.Id));
        lines.AddRange(await ReturnStockAsync(actor, n, ct));
        var invNumber = await db.SalesInvoices.Where(i => i.Id == n.SalesInvoiceId).Select(i => i.Number).FirstAsync(ct);
        var j = await journals.PostSystemJournalAsync(actor, n.BranchId, n.NoteDate, $"{Label(n)} {n.Number} on invoice {invNumber} to {customer.Name}",
            n.Number, Source, n.Id, lines, ct);
        n.JournalId = j.Id;
        n.Status = NoteStatus.Posted;
        audit.Add(actor.CompanyId, "customer_note.posted", nameof(CustomerNote), n.Id, new { n.Number, n.Kind, n.TotalAmount, journal = j.Number });
    }

    private async Task ApplyAsync(Actor actor, CustomerNote n, CustomerNoteInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Reason)) throw new BusinessRuleException("note.kind", "Unknown note kind or reason.");
        var inv = await db.SalesInvoices.AsNoTracking().Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == input.SalesInvoiceId && i.CompanyId == actor.CompanyId, ct);
        if (inv is null || !actor.CanAccessBranch(inv.BranchId)) throw new BusinessRuleException("note.invoice", "Invoice not found.");
        if (inv.Status != SalesInvoiceStatus.Posted) throw new BusinessRuleException("note.invoice", $"Invoice {inv.Number ?? "(draft)"} is {inv.Status}; notes need a posted invoice.");
        if (input.NoteDate < inv.InvoiceDate) throw new BusinessRuleException("note.dates", "The note date cannot be before the invoice date.");
        if (input.Kind == NoteKind.DebitNote && input.Reason == NoteReason.SalesReturn) throw new BusinessRuleException("note.reason", "A sales return is recorded with a credit note.");
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("note.lines", "Add at least one line.");
        n.Kind = input.Kind; n.SalesInvoiceId = inv.Id; n.BranchId = inv.BranchId; n.CustomerId = inv.CustomerId; n.NoteDate = input.NoteDate;
        n.Reason = input.Reason; n.ReasonText = SalesSupport.Clean(input.ReasonText, 500); n.Notes = SalesSupport.Clean(input.Notes, 1000);
        n.IsInterState = inv.IsInterState;
        var invLines = inv.Lines.ToDictionary(l => l.Id);
        var items = await support.ItemsAsync(actor.CompanyId, inv.Lines.Select(l => l.ItemId), requireActive: false, ct);
        var returnsStock = input.Reason == NoteReason.SalesReturn
            && input.Lines.Any(l => invLines.TryGetValue(l.SalesInvoiceLineId, out var x) && x.ItemId is { } i && items[i].IsStock && x.DeliveryLineId is not null);
        if (returnsStock)
        {
            if (input.WarehouseId is not { } wid) throw new BusinessRuleException("note.warehouse", "Choose the warehouse the returned goods come back into.");
            n.WarehouseId = (await inventory.WarehouseAsync(actor, wid, inv.BranchId, ct)).Id;
        }
        else n.WarehouseId = null;
        var no = 0;
        foreach (var l in input.Lines)
        {
            no++;
            if (!invLines.TryGetValue(l.SalesInvoiceLineId, out var il)) throw new BusinessRuleException("note.invoice_line", $"Line {no}: not a line of invoice {inv.Number}.");
            PurchaseRules.ValidateQuantity(l.Quantity, no);
            PurchaseRules.ValidateRate(l.Rate, no);
            // Same pricing basis as the invoice line, so crediting the full line at its rate reverses exactly what was billed.
            var a = SalesRules.Price(l.Quantity, l.Rate, 0, il.GstRate, inv.IsInterState, il.PriceIncludesTax);
            var taxable = a.Taxable;
            var gst = a.Gst;
            var itemRef = il.ItemId is { } iid ? items[iid] : null;
            var serials = InventorySupport.Serials(itemRef, l.SerialNos, no);
            if (itemRef is { IsStock: true, Item.TrackSerial: true } && input.Reason == NoteReason.SalesReturn && il.DeliveryLineId is not null)
                Rajex.Domain.Inventory.InventoryRules.RequireSerialCount(serials, Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, il.UnitFactor), itemRef.Item.Code, no);
            else if (serials.Count > 0) throw new BusinessRuleException("serial.not_tracked", $"Line {no}: serials are entered only on sales returns of serial-tracked goods.");
            n.Lines.Add(new CustomerNoteLine
            {
                NoteId = n.Id, LineNo = no, SalesInvoiceLineId = il.Id, ItemId = il.ItemId, AccountId = il.AccountId, Description = SalesSupport.Clean(l.Description, 500) ?? il.Description,
                Quantity = l.Quantity, Rate = l.Rate, PriceIncludesTax = il.PriceIncludesTax, TaxableAmount = taxable, GstRate = il.GstRate, Cgst = gst.Cgst, Sgst = gst.Sgst, Igst = gst.Igst,
                SerialNos = serials,
            });
        }
        n.TaxableAmount = n.Lines.Sum(l => l.TaxableAmount);
        n.Cgst = n.Lines.Sum(l => l.Cgst); n.Sgst = n.Lines.Sum(l => l.Sgst); n.Igst = n.Lines.Sum(l => l.Igst);
        n.TotalAmount = n.TaxableAmount + n.Cgst + n.Sgst + n.Igst;
        if (n.TotalAmount <= 0) throw new BusinessRuleException("note.zero", "The note total must be greater than zero.");
        await CheckAsync(n, lockInvoice: false, ct);
    }

    /// <summary>
    /// Sales returns of stock items: the goods come back at the cost they left with on the delivery challan (batch by batch), and the
    /// cost of goods sold is reversed: Dr Inventory / Cr COGS. Returns the extra journal lines.
    /// </summary>
    private async Task<List<JournalLineInput>> ReturnStockAsync(Actor actor, CustomerNote n, CancellationToken ct)
    {
        if (n.Kind != NoteKind.CreditNote || n.Reason != NoteReason.SalesReturn) return [];
        var invLineIds = n.Lines.Select(l => l.SalesInvoiceLineId).ToList();
        var invLines = await db.SalesInvoiceLines.AsNoTracking().Where(l => invLineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var items = await support.ItemsAsync(actor.CompanyId, invLines.Values.Select(l => l.ItemId), requireActive: false, ct);
        var stockLines = n.Lines.Where(l => invLines[l.SalesInvoiceLineId] is { ItemId: { } i, DeliveryLineId: not null } && items[i].IsStock).OrderBy(l => l.LineNo).ToList();
        if (stockLines.Count == 0) return [];
        if (n.WarehouseId is not { } wh) throw new BusinessRuleException("note.warehouse", "Choose the warehouse the returned goods come back into.");
        var dlIds = stockLines.Select(l => invLines[l.SalesInvoiceLineId].DeliveryLineId!.Value).Distinct().ToList();

        // What left on each delivery line, per batch (not reversed), and what has already come back on earlier returns.
        var issued = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.SourceType == DeliveryService.Source && m.SourceLineId != null && dlIds.Contains(m.SourceLineId.Value)
                        && m.ReversalOfId == null && m.Quantity < 0 && !db.StockMovements.Any(r => r.ReversalOfId == m.Id))
            .OrderBy(m => m.Sequence).ToListAsync(ct);
        var returnedRows = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.SourceType == Source && m.RelatedLineId != null && dlIds.Contains(m.RelatedLineId.Value))
            .Select(m => new { m.RelatedLineId, m.BatchNo, m.Quantity, m.Value }).ToListAsync(ct);
        var returned = returnedRows.GroupBy(r => (r.RelatedLineId!.Value, r.BatchNo)).ToDictionary(g => g.Key, g => (Qty: g.Sum(r => r.Quantity), Value: g.Sum(r => r.Value)));

        await stock.LockAsync(actor.CompanyId, actor.UserId, stockLines.Select(l => (invLines[l.SalesInvoiceLineId].ItemId!.Value, wh)), ct);
        var source = new StockSource(Source, n.Id, n.Number, n.BranchId, n.NoteDate);
        var inv = new Dictionary<Guid, decimal>();
        var cogs = new Dictionary<Guid, decimal>();
        foreach (var l in stockLines)
        {
            var il = invLines[l.SalesInvoiceLineId];
            var dl = il.DeliveryLineId!.Value;
            var item = items[il.ItemId!.Value].Item;
            var left = Rajex.Domain.Inventory.InventoryRules.StockQuantity(l.Quantity, il.UnitFactor);
            var totalQty = left;
            if (item.TrackSerial)
            {
                var issuedIds = issued.Where(m => m.SourceLineId == dl).Select(m => m.Id).ToList();
                var shipped = await (from x in db.StockMovementSerials join sn in db.SerialNumbers on x.SerialId equals sn.Id
                                     where issuedIds.Contains(x.MovementId) select sn.SerialNo).ToListAsync(ct);
                foreach (var sn in l.SerialNos.Where(x => !shipped.Contains(x)))
                    throw new BusinessRuleException("serial.not_shipped", $"Line {l.LineNo}: serial {sn} of {item.Code} did not leave on the invoiced delivery challan.");
            }
            foreach (var batch in issued.Where(m => m.SourceLineId == dl).GroupBy(m => m.BatchNo))
            {
                if (left == 0) break;
                var outQty = -batch.Sum(m => m.Quantity);
                var outValue = -batch.Sum(m => m.Value);
                var back = returned.GetValueOrDefault((dl, batch.Key));
                var open = outQty - back.Qty;
                if (open <= 0) continue;
                var q = Math.Min(left, open);
                var value = q == open ? outValue - back.Value : PurchaseRules.Money(outValue * q / outQty);
                var expiry = batch.First().ExpiryDate;
                await stock.ReceiveAsync(source, new StockIn(item.Id, wh, q, value, batch.Key, expiry, l.Id, dl, item.TrackSerial ? l.SerialNos : null), ct);
                returned[(dl, batch.Key)] = (back.Qty + q, back.Value + value);
                l.CostValue += value;
                left -= q;
            }
            if (left > 0)
                throw new BusinessRuleException("note.over_return", $"Line {l.LineNo}: only {totalQty - left:0.###} of {item.Code} left on the delivery challan can be returned.");
            inv[item.InventoryAccountId!.Value] = inv.GetValueOrDefault(item.InventoryAccountId!.Value) + l.CostValue;
            cogs[item.CogsAccountId!.Value] = cogs.GetValueOrDefault(item.CogsAccountId!.Value) + l.CostValue;
        }
        return inv.Where(x => x.Value != 0).Select(x => new JournalLineInput(x.Key, x.Value, 0, "Returned goods back into stock"))
            .Concat(cogs.Where(x => x.Value != 0).Select(x => new JournalLineInput(x.Key, 0, x.Value, "Cost of goods returned"))).ToList();
    }

    private async Task<CustomerNote> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("customer_notes", id, ct);
        var n = await db.CustomerNotes.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Note not found.");
        return n;
    }

    private async Task<List<CustomerNoteView>> ViewsAsync(Actor actor, IReadOnlyList<CustomerNote> list, CancellationToken ct)
    {
        var showCost = actor.Has(Permissions.InventoryView);
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var invIds = list.Select(n => n.SalesInvoiceId).Distinct().ToList();
        var invs = await db.SalesInvoices.AsNoTracking().Where(i => invIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Number, ct);
        var whIds = list.Where(x => x.WarehouseId is not null).Select(x => x.WarehouseId!.Value).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(n => new CustomerNoteView(n.Id, n.Number, n.Kind, n.BranchId, n.CustomerId, names.GetValueOrDefault(n.CustomerId, ""), n.SalesInvoiceId,
            invs.GetValueOrDefault(n.SalesInvoiceId), n.NoteDate, n.Reason, n.ReasonText, n.Status, n.IsInterState, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst,
            n.TotalAmount, SalesRules.AmountInWords(n.TotalAmount), n.JournalId, n.Notes, n.RejectionReason, n.CreatedBy, n.CreatedAt, n.ApprovedBy, n.ApprovedAt,
            n.WarehouseId, n.WarehouseId is { } w ? whs.GetValueOrDefault(w) : null,
            n.Lines.OrderBy(l => l.LineNo).Select(l => new CustomerNoteLineView(l.Id, l.LineNo, l.SalesInvoiceLineId, l.AccountId, l.Description, l.Quantity, l.Rate,
                l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.ItemId, showCost ? l.CostValue : 0m, l.PriceIncludesTax, l.SerialNos)).ToList())).ToList();
    }
}
