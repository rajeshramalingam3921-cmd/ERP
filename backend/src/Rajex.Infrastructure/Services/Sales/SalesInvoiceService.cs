using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

/// <summary>
/// DeliveryLineId: bill dispatched goods; SalesOrderLineId: bill an order line directly (e.g. services); neither: a direct line priced here.
/// Linked lines take price, discount, GST and account from the order; only the quantity is entered.
/// </summary>
public record SalesInvoiceLineInput(Guid? DeliveryLineId, Guid? SalesOrderLineId, Guid? AccountId, [MaxLength(500)] string? Description,
    [MaxLength(10)] string? HsnCode, decimal Quantity, [MaxLength(20)] string? Uom, decimal Rate, decimal DiscountPercent, decimal GstRate, Guid? ItemId = null,
    bool PriceIncludesTax = false);
public record SalesInvoiceInput(Guid BranchId, Guid CustomerId, Guid? SalespersonId, [MaxLength(2)] string? PlaceOfSupply, DateOnly InvoiceDate,
    DateOnly? DueDate, [MaxLength(50)] string? CustomerPoNumber, [MaxLength(1000)] string? BillingAddress, [MaxLength(1000)] string? ShippingAddress,
    [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(200)] List<SalesInvoiceLineInput> Lines,
    [MaxLength(40)] string? TcsSection = null, decimal TcsRate = 0m, [MaxLength(10)] string? CurrencyCode = null, decimal ExchangeRate = 1m);

public record SalesInvoiceView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, Guid? SalespersonId, DateOnly InvoiceDate,
    DateOnly DueDate, string? CustomerPoNumber, string? BillingAddress, string? ShippingAddress, SalesInvoiceStatus Status, string? PlaceOfSupply,
    bool IsInterState, decimal DiscountAmount, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount, string AmountInWords,
    decimal ReceivedAmount, decimal CreditedAmount, decimal DebitedAmount, decimal Outstanding, [property: ServerText] string? CreditHoldNote, Guid? JournalId, string? Notes,
    string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IReadOnlyList<SalesLineView> Lines,
    string? TcsSection = null, decimal TcsRate = 0m, decimal TcsAmount = 0m, string? CurrencyCode = null, decimal ExchangeRate = 1m)
{
    /// <summary>The place of supply as it is printed, with the name of the state.</summary>
    public string? PlaceOfSupplyState => TaxRules.State(PlaceOfSupply);
}

public record SalesInvoiceFilter(SalesInvoiceStatus? Status, Guid? CustomerId, bool? OpenOnly, string? Search);

/// <summary>Amounts settled against an invoice by posted receipts and notes.</summary>
public record Settlement(decimal Received, decimal Credited, decimal Debited);

public class SalesInvoiceService(RajexDbContext db, SalesSupport support, JournalService journals, AuditWriter audit)
{
    public const string DocType = "SALES_INVOICE";
    public const string Prefix = "SI";
    public const string Source = "SalesInvoice";

    public async Task<Paged<SalesInvoiceView>> ListAsync(Actor actor, SalesInvoiceFilter f, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.SalesInvoices.AsNoTracking().Include(i => i.Lines).Where(i => i.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (f.Status is { } s) q = q.Where(i => i.Status == s);
        if (f.CustomerId is { } cid) q = q.Where(i => i.CustomerId == cid);
        if (f.OpenOnly == true)
            q = q.Where(i => i.Status == SalesInvoiceStatus.Posted &&
                i.TotalAmount
                + (db.CustomerNotes.Where(n => n.SalesInvoiceId == i.Id && n.Status == NoteStatus.Posted && n.Kind == NoteKind.DebitNote).Sum(n => (decimal?)n.TotalAmount) ?? 0m)
                - (db.CustomerNotes.Where(n => n.SalesInvoiceId == i.Id && n.Status == NoteStatus.Posted && n.Kind == NoteKind.CreditNote).Sum(n => (decimal?)n.TotalAmount) ?? 0m)
                - (db.ReceiptAllocations.Where(a => a.SalesInvoiceId == i.Id && db.CustomerReceipts.Any(r => r.Id == a.ReceiptId && r.Status == CustomerReceiptStatus.Posted))
                    .Sum(a => (decimal?)a.Amount) ?? 0m) > 0);
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var t = $"%{f.Search.Trim()}%";
            q = q.Where(i => (i.Number != null && EF.Functions.ILike(i.Number, t)) || (i.CustomerPoNumber != null && EF.Functions.ILike(i.CustomerPoNumber, t)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SalesInvoiceView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SalesInvoiceView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var i = await db.SalesInvoices.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Sales invoice not found.");
        return (await ViewsAsync([i], ct))[0];
    }

    public async Task<(SalesInvoiceView View, bool Replayed)> CreateAsync(Actor actor, SalesInvoiceInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        if (key is not null && await db.SalesInvoices.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        var inv = new SalesInvoice { CompanyId = actor.CompanyId, Status = SalesInvoiceStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, inv, input, ct);
        db.SalesInvoices.Add(inv);
        audit.Add(actor.CompanyId, "sales_invoice.created", nameof(SalesInvoice), inv.Id, new { inv.CustomerId, inv.TotalAmount });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var winner = await db.SalesInvoices.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([inv], ct))[0], false);
    }

    public async Task<SalesInvoiceView> UpdateAsync(Actor actor, Guid id, SalesInvoiceInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status != SalesInvoiceStatus.Draft) throw new BusinessRuleException("sales_invoice.not_editable", $"A {inv.Status} invoice cannot be edited.");
        db.SalesInvoiceLines.RemoveRange(inv.Lines);
        await db.SaveChangesAsync(ct);
        inv.Lines.Clear();
        await ApplyAsync(actor, inv, input, ct);
        audit.Add(actor.CompanyId, "sales_invoice.updated", nameof(SalesInvoice), inv.Id, new { inv.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    /// <summary>
    /// Posts the invoice, or holds it for approval when it would take the customer over the credit limit.
    /// The customer row is locked so concurrent invoices cannot both slip under the limit.
    /// </summary>
    public async Task<SalesInvoiceView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status is SalesInvoiceStatus.Posted or SalesInvoiceStatus.PendingApproval) return (await ViewsAsync([inv], ct))[0];
        if (inv.Status != SalesInvoiceStatus.Draft) throw new BusinessRuleException("sales_invoice.state", $"Only drafts can be posted (current: {inv.Status}).");
        await support.LockAsync("customers", inv.CustomerId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, inv.CustomerId, requireActive: true, ct);
        inv.SubmittedBy = actor.UserId; inv.SubmittedAt = DateTimeOffset.UtcNow; inv.RejectionReason = null;
        inv.CreditHoldNote = await support.CreditCheckAsync(customer, inv.TotalAmount, includeOpenOrders: false, null, ct);
        if (inv.CreditHoldNote is not null)
        {
            await CheckLinkedAsync(actor, inv, lockRows: false, apply: false, ct); // fail fast on quantity problems
            inv.Status = SalesInvoiceStatus.PendingApproval;
            audit.Add(actor.CompanyId, "sales_invoice.credit_hold", nameof(SalesInvoice), inv.Id, new { inv.CreditHoldNote });
        }
        else await PostCoreAsync(actor, inv, customer, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    /// <summary>Credit-limit override by a different user with sales.approve (approval limit applies); posts the invoice.</summary>
    public async Task<SalesInvoiceView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status == SalesInvoiceStatus.Posted && inv.ApprovedBy == actor.UserId) return (await ViewsAsync([inv], ct))[0];
        if (inv.Status != SalesInvoiceStatus.PendingApproval)
            throw new BusinessRuleException("sales_invoice.state", $"Only invoices awaiting approval can be approved (current: {inv.Status}).");
        SalesSupport.EnsureNotMaker(actor, inv, "sales invoice");
        SalesSupport.EnsureWithinLimit(actor, inv.TotalAmount, "Invoice");
        var customer = await support.CustomerAsync(actor.CompanyId, inv.CustomerId, requireActive: true, ct);
        inv.ApprovedBy = actor.UserId; inv.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, inv, customer, ct);
        audit.Add(actor.CompanyId, "sales_invoice.approved", nameof(SalesInvoice), inv.Id, new { creditOverride = inv.CreditHoldNote });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    public async Task<SalesInvoiceView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("sales_invoice.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status != SalesInvoiceStatus.PendingApproval)
            throw new BusinessRuleException("sales_invoice.state", $"Only invoices awaiting approval can be rejected (current: {inv.Status}).");
        SalesSupport.EnsureNotMaker(actor, inv, "sales invoice");
        inv.Status = SalesInvoiceStatus.Draft; inv.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "sales_invoice.rejected", nameof(SalesInvoice), inv.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    /// <summary>
    /// Drafts are cancelled. A posted invoice without receipts or notes is reversed (its number stays, marked cancelled) and the
    /// delivered/ordered quantities it billed become billable again.
    /// </summary>
    public async Task<SalesInvoiceView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var inv = await LockAsync(actor, id, ct);
        if (inv.Status == SalesInvoiceStatus.Cancelled) return (await ViewsAsync([inv], ct))[0];
        if (inv.Status is SalesInvoiceStatus.Draft or SalesInvoiceStatus.PendingApproval)
        {
            actor.Require(Permissions.SalesInvoice);
            inv.Status = SalesInvoiceStatus.Cancelled;
            audit.Add(actor.CompanyId, "sales_invoice.cancelled", nameof(SalesInvoice), inv.Id);
        }
        else
        {
            actor.Require(Permissions.SalesApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("sales_invoice.reason_required", "A reason is required to cancel a posted invoice.");
            if (inv.EInvoiceStatus == Rajex.Domain.Tax.EInvoiceStatus.Active)
                throw new BusinessRuleException("sales_invoice.irn_active", $"Invoice {inv.Number} has an active IRN; cancel the IRN (or issue a credit note) first.");
            if (inv.EwayBillStatus == Rajex.Domain.Tax.EwayBillStatus.Active)
                throw new BusinessRuleException("sales_invoice.ewb_active", $"Invoice {inv.Number} has an active e-way bill; cancel it first.");
            if (await db.ReceiptAllocations.AnyAsync(a => a.SalesInvoiceId == inv.Id && db.CustomerReceipts.Any(r => r.Id == a.ReceiptId && r.Status != CustomerReceiptStatus.Cancelled), ct))
                throw new BusinessRuleException("sales_invoice.received", "Receipts are allocated to this invoice; cancel those receipts first.");
            if (await db.CustomerNotes.AnyAsync(n => n.SalesInvoiceId == inv.Id && n.Status != NoteStatus.Cancelled, ct))
                throw new BusinessRuleException("sales_invoice.has_notes", "Credit or debit notes exist against this invoice; cancel them first.");
            var (deliveryLines, orderLines) = await LoadLinkedAsync(inv, lockRows: true, ct);
            foreach (var l in inv.Lines)
            {
                if (l.DeliveryLineId is { } dl) deliveryLines[dl].InvoicedQuantity -= l.Quantity;
                if (l.SalesOrderLineId is { } sl) orderLines[sl].InvoicedQuantity -= l.Quantity;
            }
            if (inv.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? inv.InvoiceDate, $"Sales invoice {inv.Number} cancelled: {reason.Trim()}", ct);
            inv.Status = SalesInvoiceStatus.Cancelled;
            audit.Add(actor.CompanyId, "sales_invoice.cancelled", nameof(SalesInvoice), inv.Id, new { reason, reversed = inv.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([inv], ct))[0];
    }

    // ------------------------------------------------------------------ posting

    private async Task<(Dictionary<Guid, DeliveryLine> Delivery, Dictionary<Guid, SalesOrderLine> Order)> LoadLinkedAsync(SalesInvoice inv, bool lockRows, CancellationToken ct)
    {
        var dlIds = inv.Lines.Where(l => l.DeliveryLineId is not null).Select(l => l.DeliveryLineId!.Value).Distinct().ToList();
        var slIds = inv.Lines.Where(l => l.SalesOrderLineId is not null).Select(l => l.SalesOrderLineId!.Value).Distinct().ToList();
        if (dlIds.Count == 0 && slIds.Count == 0) return ([], []);
        if (lockRows)
        {
            var deliveryIds = await db.DeliveryLines.Where(l => dlIds.Contains(l.Id)).Select(l => l.DeliveryId).Distinct().OrderBy(x => x).ToListAsync(ct);
            var orderIds = await db.SalesOrderLines.Where(l => slIds.Contains(l.Id)).Select(l => l.SalesOrderId).Distinct().OrderBy(x => x).ToListAsync(ct);
            foreach (var d in deliveryIds) await support.LockAsync("deliveries", d, ct);
            foreach (var o in orderIds) await support.LockAsync("sales_orders", o, ct);
        }
        var dls = await db.DeliveryLines.Where(l => dlIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var sls = await db.SalesOrderLines.Where(l => slIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        return (dls, sls);
    }

    /// <summary>
    /// Billed quantity may not exceed what was dispatched (delivery lines) nor what was ordered (order lines); the delivery/order must belong to
    /// this customer and branch and still be live. With apply, the counters are advanced.
    /// </summary>
    private async Task CheckLinkedAsync(Actor actor, SalesInvoice inv, bool lockRows, bool apply, CancellationToken ct)
    {
        var (dls, sls) = await LoadLinkedAsync(inv, lockRows, ct);
        if (sls.Count == 0) return;
        var deliveryIds = dls.Values.Select(l => l.DeliveryId).Distinct().ToList();
        var deliveries = await db.Deliveries.AsNoTracking().Where(d => deliveryIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        var orderIds = sls.Values.Select(l => l.SalesOrderId).Distinct().ToList();
        var orders = await db.SalesOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        foreach (var o in orders.Values)
        {
            if (o.CompanyId != actor.CompanyId || o.CustomerId != inv.CustomerId || o.BranchId != inv.BranchId)
                throw new BusinessRuleException("sales_invoice.order", $"Sales order {o.Number} belongs to another customer or branch.");
            if (o.Status is not (SalesOrderStatus.Approved or SalesOrderStatus.Closed))
                throw new BusinessRuleException("sales_invoice.order", $"Sales order {o.Number} is {o.Status}.");
            if (o.IsInterState != inv.IsInterState)
                throw new BusinessRuleException("sales_invoice.supply_mismatch", $"Place of supply differs from sales order {o.Number} ({(o.IsInterState ? "inter" : "intra")}-state).");
        }
        foreach (var d in deliveries.Values)
            if (d.Status is not (DeliveryStatus.Dispatched or DeliveryStatus.Delivered))
                throw new BusinessRuleException("sales_invoice.delivery", $"Delivery {d.Number} is {d.Status}; only dispatched goods can be invoiced.");

        foreach (var g in inv.Lines.Where(l => l.DeliveryLineId is not null).GroupBy(l => l.DeliveryLineId!.Value))
        {
            var dl = dls[g.Key];
            var qty = g.Sum(l => l.Quantity);
            if (dl.InvoicedQuantity + qty > dl.Quantity)
                throw new BusinessRuleException("sales_invoice.over_invoiced",
                    $"Line {g.First().LineNo}: only {dl.Quantity - dl.InvoicedQuantity:0.###} of delivery {deliveries[dl.DeliveryId].Number} line {dl.LineNo} remains to be invoiced.");
            if (apply) dl.InvoicedQuantity += qty;
        }
        foreach (var g in inv.Lines.Where(l => l.SalesOrderLineId is not null).GroupBy(l => l.SalesOrderLineId!.Value))
        {
            var sl = sls[g.Key];
            var qty = g.Sum(l => l.Quantity);
            if (sl.InvoicedQuantity + qty > sl.Quantity)
                throw new BusinessRuleException("sales_invoice.over_invoiced",
                    $"Line {g.First().LineNo}: only {sl.Quantity - sl.InvoicedQuantity:0.###} of order {orders[sl.SalesOrderId].Number} line {sl.LineNo} remains to be invoiced.");
            if (apply) sl.InvoicedQuantity += qty;
        }
    }

    /// <summary>Dr customer receivable (party) / Cr income ledgers (net of discount) / Cr output CGST, SGST, IGST. The number is assigned here.</summary>
    private async Task PostCoreAsync(Actor actor, SalesInvoice inv, Customer customer, CancellationToken ct)
    {
        await CheckLinkedAsync(actor, inv, lockRows: true, apply: true, ct);
        inv.Number = await support.NumberAsync(actor.CompanyId, inv.BranchId, inv.InvoiceDate, DocType, Prefix, ct);
        var lines = new List<JournalLineInput>
        {
            new(customer.ReceivableAccountId, inv.TotalAmount, 0, $"Invoice {inv.Number}", null, PartyType.Customer, customer.Id),
        };
        foreach (var g in inv.Lines.Where(l => l.TaxableAmount > 0).GroupBy(l => l.AccountId))
            lines.Add(new JournalLineInput(g.Key, 0, g.Sum(l => l.TaxableAmount), g.Count() == 1 ? g.First().Description : "Sales"));
        if (inv.Cgst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputCgst, ct), 0, inv.Cgst, "Output CGST"));
        if (inv.Sgst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputSgst, ct), 0, inv.Sgst, "Output SGST"));
        if (inv.Igst > 0) lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.OutputIgst, ct), 0, inv.Igst, "Output IGST"));
        if (inv.TcsAmount > 0)
            lines.Add(new JournalLineInput(await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.TcsPayable, ct), 0, inv.TcsAmount,
                $"TCS ({inv.TcsSection ?? "TCS"} @ {inv.TcsRate:0.###}%)", null, PartyType.Customer, customer.Id));
        var j = await journals.PostSystemJournalAsync(actor, inv.BranchId, inv.InvoiceDate, $"Sales invoice {inv.Number} to {customer.Name}", inv.Number, Source, inv.Id, lines, ct);
        inv.JournalId = j.Id;
        inv.Status = SalesInvoiceStatus.Posted;
        audit.Add(actor.CompanyId, "sales_invoice.posted", nameof(SalesInvoice), inv.Id, new { inv.Number, inv.TotalAmount, journal = j.Number });
    }

    private async Task ApplyAsync(Actor actor, SalesInvoice inv, SalesInvoiceInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, input.CustomerId, requireActive: true, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("sales_invoice.lines", "Add at least one line.");
        if (input.DueDate is { } dd && dd < input.InvoiceDate) throw new BusinessRuleException("sales_invoice.dates", "The due date cannot be before the invoice date.");

        // Resolve linked lines: a delivery line implies its order line.
        var dlIds = input.Lines.Where(l => l.DeliveryLineId is not null).Select(l => l.DeliveryLineId!.Value).Distinct().ToList();
        var dls = await db.DeliveryLines.AsNoTracking().Where(l => dlIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var slIds = dls.Values.Select(l => l.SalesOrderLineId).Concat(input.Lines.Where(l => l.SalesOrderLineId is not null).Select(l => l.SalesOrderLineId!.Value)).Distinct().ToList();
        var sls = await db.SalesOrderLines.AsNoTracking().Where(l => slIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, ct);
        var orderIds = sls.Values.Select(l => l.SalesOrderId).Distinct().ToList();
        var orders = await db.SalesOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id) && o.CompanyId == actor.CompanyId).ToDictionaryAsync(o => o.Id, ct);
        // Stock items leave stock only through a delivery challan, so they are billed from challan lines; direct lines take service items only.
        var items = await support.ItemsAsync(actor.CompanyId, sls.Values.Select(l => l.ItemId).Concat(input.Lines.Where(l => l.DeliveryLineId is null && l.SalesOrderLineId is null).Select(l => l.ItemId)),
            requireActive: false, ct);
        Guid? DirectAccount(SalesInvoiceLineInput l) => l.AccountId ?? (l.ItemId is { } i ? items[i].Item.IncomeAccountId : null);
        var directAccounts = input.Lines.Where(l => l.DeliveryLineId is null && l.SalesOrderLineId is null).Select(l => DirectAccount(l) ?? Guid.Empty).ToList();
        if (directAccounts.Contains(Guid.Empty)) throw new BusinessRuleException("sales.account", "Lines without an order need an income account.");
        if (directAccounts.Count > 0) await support.RevenueAccountsAsync(actor.CompanyId, directAccounts, ct);

        var firstOrder = orders.Values.OrderBy(o => o.OrderDate).FirstOrDefault();
        var (pos, inter) = await support.SupplyAsync(actor.CompanyId, branch, customer, input.PlaceOfSupply ?? firstOrder?.PlaceOfSupply, ct);
        inv.BranchId = branch.Id; inv.CustomerId = customer.Id; inv.PlaceOfSupply = pos; inv.IsInterState = inter;
        inv.BuyerGstin = customer.Gstin; inv.BuyerGstTreatment = customer.GstTreatment;
        inv.SalespersonId = await support.SalespersonAsync(actor.CompanyId, input.SalespersonId ?? firstOrder?.SalespersonId ?? customer.SalespersonId, ct);
        inv.InvoiceDate = input.InvoiceDate; inv.DueDate = input.DueDate ?? input.InvoiceDate.AddDays(customer.PaymentTermsDays);
        inv.CustomerPoNumber = SalesSupport.Clean(input.CustomerPoNumber, 50) ?? firstOrder?.CustomerPoNumber;
        inv.BillingAddress = SalesSupport.Clean(input.BillingAddress, 1000) ?? customer.BillingAddress;
        inv.ShippingAddress = SalesSupport.Clean(input.ShippingAddress, 1000) ?? customer.ShippingAddress ?? customer.BillingAddress;
        inv.Notes = SalesSupport.Clean(input.Notes, 1000);

        var n = 0;
        foreach (var l in input.Lines)
        {
            n++;
            var line = new SalesInvoiceLine { SalesInvoiceId = inv.Id };
            Guid? soLineId = l.SalesOrderLineId;
            if (l.DeliveryLineId is { } did)
            {
                if (!dls.TryGetValue(did, out var dl)) throw new BusinessRuleException("sales_invoice.delivery", $"Line {n}: delivery line not found.");
                if (soLineId is not null && soLineId != dl.SalesOrderLineId) throw new BusinessRuleException("sales_invoice.delivery", $"Line {n}: delivery and order lines do not match.");
                soLineId = dl.SalesOrderLineId;
                line.DeliveryLineId = did;
            }
            if (soLineId is { } sid)
            {
                if (!sls.TryGetValue(sid, out var sl) || !orders.ContainsKey(sl.SalesOrderId)) throw new BusinessRuleException("sales_invoice.order", $"Line {n}: order line not found.");
                if (line.DeliveryLineId is null && sl.ItemId is { } si && items[si].IsStock)
                    throw new BusinessRuleException("sales_invoice.stock_item", $"Line {n}: {items[si].Item.Code} is a stock item; dispatch it on a delivery challan and bill the challan line.");
                line.SalesOrderLineId = sid; line.AccountId = sl.AccountId; line.Uom = sl.Uom; line.UnitFactor = sl.UnitFactor; line.HsnCode = sl.HsnCode; line.ItemId = sl.ItemId;
                line.Description = SalesSupport.Clean(l.Description, 500) ?? sl.Description;
                SalesSupport.Price(line, n, l.Quantity, sl.Rate, sl.DiscountPercent, sl.GstRate, inter, sl.PriceIncludesTax); // priced as ordered
            }
            else
            {
                var item = l.ItemId is { } di ? items[di] : null;
                if (item is { IsStock: true })
                    throw new BusinessRuleException("sales_invoice.stock_item", $"Line {n}: {item.Item.Code} is a stock item; it must be ordered and dispatched on a delivery challan before it is billed.");
                if (item is { Item.IsActive: false }) throw new BusinessRuleException("item.inactive", $"Line {n}: item {item.Item.Code} is inactive.");
                line.ItemId = item?.Item.Id;
                var unit = item?.Unit(l.Uom, n);
                if (item is not null) item.StockQuantity(l.Quantity, unit!.Code, unit.Factor, n);
                line.AccountId = DirectAccount(l)!.Value; line.Uom = unit?.Code ?? SalesSupport.Clean(l.Uom, 20)?.ToUpperInvariant() ?? "NOS"; line.UnitFactor = unit?.Factor ?? 1;
                line.HsnCode = SalesSupport.Clean(l.HsnCode, 10) ?? item?.Item.HsnCode;
                line.Description = SalesSupport.Clean(l.Description, 500) ?? item?.Item.Name ?? throw new BusinessRuleException("sales.description", $"Line {n}: description is required.");
                SalesSupport.Price(line, n, l.Quantity, l.Rate, l.DiscountPercent, l.GstRate, inter, l.PriceIncludesTax);
            }
            inv.Lines.Add(line);
        }
        await support.CheckTaxAsync(actor.CompanyId, customer, input.InvoiceDate, inv.Lines, taxInvoice: true, ct);
        SalesSupport.Totals(inv, inv.Lines);
        if (input.TcsRate < 0 || input.TcsRate > 50) throw new BusinessRuleException("sales_invoice.tcs_rate", "TCS rate must be between 0% and 50%.");
        if (input.ExchangeRate <= 0) throw new BusinessRuleException("sales_invoice.exchange_rate", "Exchange rate must be positive.");
        inv.TcsRate = input.TcsRate;
        inv.TcsSection = input.TcsRate > 0 ? SalesSupport.Clean(input.TcsSection, 40) ?? "206C(1H)" : null;
        inv.TcsAmount = input.TcsRate > 0 ? Math.Round(inv.TotalAmount * input.TcsRate / 100m, 2, MidpointRounding.AwayFromZero) : 0m;
        inv.TotalAmount += inv.TcsAmount;
        inv.CurrencyCode = string.IsNullOrWhiteSpace(input.CurrencyCode) ? null : input.CurrencyCode.Trim().ToUpperInvariant();
        inv.ExchangeRate = inv.CurrencyCode is null ? 1m : input.ExchangeRate;
        if (inv.TotalAmount <= 0) throw new BusinessRuleException("sales_invoice.zero", "The invoice total must be greater than zero.");
        await CheckLinkedAsync(actor, inv, lockRows: false, apply: false, ct); // early feedback; re-checked under lock at posting
    }

    private async Task<SalesInvoice> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("sales_invoices", id, ct);
        var i = await db.SalesInvoices.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (i is null || !actor.CanAccessBranch(i.BranchId)) throw new NotFoundException("Sales invoice not found.");
        return i;
    }

    /// <summary>Posted receipts and notes against each invoice.</summary>
    internal async Task<Dictionary<Guid, Settlement>> SettlementsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var received = await (from a in db.ReceiptAllocations
                              join r in db.CustomerReceipts on a.ReceiptId equals r.Id
                              where ids.Contains(a.SalesInvoiceId) && r.Status == CustomerReceiptStatus.Posted
                              group a by a.SalesInvoiceId into g
                              select new { Id = g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Id, x => x.Amount, ct);
        var notes = await db.CustomerNotes.Where(n => ids.Contains(n.SalesInvoiceId) && n.Status == NoteStatus.Posted)
            .GroupBy(n => new { n.SalesInvoiceId, n.Kind }).Select(g => new { g.Key.SalesInvoiceId, g.Key.Kind, Amount = g.Sum(n => n.TotalAmount) }).ToListAsync(ct);
        return ids.ToDictionary(id => id, id => new Settlement(received.GetValueOrDefault(id),
            notes.Where(n => n.SalesInvoiceId == id && n.Kind == NoteKind.CreditNote).Sum(n => n.Amount),
            notes.Where(n => n.SalesInvoiceId == id && n.Kind == NoteKind.DebitNote).Sum(n => n.Amount)));
    }

    internal static decimal Outstanding(SalesInvoice i, Settlement s) => i.TotalAmount + s.Debited - s.Credited - s.Received;

    private async Task<List<SalesInvoiceView>> ViewsAsync(IReadOnlyList<SalesInvoice> list, CancellationToken ct)
    {
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var settled = await SettlementsAsync(list.Select(i => i.Id).ToList(), ct);
        return list.Select(i =>
        {
            var s = settled[i.Id];
            return new SalesInvoiceView(i.Id, i.Number, i.BranchId, i.CustomerId, names.GetValueOrDefault(i.CustomerId, ""), i.SalespersonId, i.InvoiceDate, i.DueDate,
                i.CustomerPoNumber, i.BillingAddress, i.ShippingAddress, i.Status, i.PlaceOfSupply, i.IsInterState, i.DiscountAmount, i.TaxableAmount, i.Cgst, i.Sgst,
                i.Igst, i.TotalAmount, SalesRules.AmountInWords(i.TotalAmount), s.Received, s.Credited, s.Debited,
                i.Status == SalesInvoiceStatus.Posted ? Outstanding(i, s) : 0, i.CreditHoldNote, i.JournalId, i.Notes, i.RejectionReason, i.CreatedBy, i.CreatedAt,
                i.ApprovedBy, i.ApprovedAt,
                i.Lines.OrderBy(l => l.LineNo).Select(l => SalesSupport.View(l, l.SalesOrderLineId, l.DeliveryLineId)).ToList(),
                i.TcsSection, i.TcsRate, i.TcsAmount, i.CurrencyCode, i.ExchangeRate);
        }).ToList();
    }
}
