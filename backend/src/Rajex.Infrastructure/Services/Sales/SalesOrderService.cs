using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

public record SalesOrderInput(Guid BranchId, Guid CustomerId, Guid? SalespersonId, Guid? QuotationId, [MaxLength(2)] string? PlaceOfSupply, DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate, [MaxLength(50)] string? CustomerPoNumber, [MaxLength(2000)] string? Terms, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<SalesLineInput> Lines);

public record SalesOrderView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, Guid? SalespersonId, Guid? QuotationId,
    string? QuotationNumber, DateOnly OrderDate, DateOnly? ExpectedDeliveryDate, string? CustomerPoNumber, SalesOrderStatus Status, string? PlaceOfSupply,
    bool IsInterState, decimal DiscountAmount, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount, string? Terms, string? Notes,
    [property: ServerText] string? CreditHoldNote, string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    bool FullyDelivered, bool FullyInvoiced, IReadOnlyList<SalesLineView> Lines);

public class SalesOrderService(RajexDbContext db, SalesSupport support, AuditWriter audit, Inventory.StockReservationService reservations,
    Inventory.StockEngine stock, WorkflowService workflow)
{
    public const string DocType = "SALES_ORDER";
    public const string Prefix = "SO";

    public async Task<Paged<SalesOrderView>> ListAsync(Actor actor, SalesOrderStatus? status, Guid? customerId, bool? openOnly, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.SalesOrders.AsNoTracking().Include(x => x.Lines).Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (status is { } s) q = q.Where(x => x.Status == s);
        if (customerId is { } c) q = q.Where(x => x.CustomerId == c);
        if (openOnly == true)
            q = q.Where(x => (x.Status == SalesOrderStatus.Approved || x.Status == SalesOrderStatus.Closed) && x.Lines.Any(l => l.InvoicedQuantity < l.Quantity));
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SalesOrderView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SalesOrderView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var x = await db.SalesOrders.AsNoTracking().Include(q => q.Lines).FirstOrDefaultAsync(q => q.Id == id && q.CompanyId == actor.CompanyId, ct);
        if (x is null || !actor.CanAccessBranch(x.BranchId)) throw new NotFoundException("Sales order not found.");
        return (await ViewsAsync([x], ct))[0];
    }

    public async Task<(SalesOrderView View, bool Replayed)> CreateAsync(Actor actor, SalesOrderInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        if (key is not null && await db.SalesOrders.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = new SalesOrder { CompanyId = actor.CompanyId, Status = SalesOrderStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, o, input, ct);
        o.Number = await support.NumberAsync(actor.CompanyId, o.BranchId, o.OrderDate, DocType, Prefix, ct);
        db.SalesOrders.Add(o);
        audit.Add(actor.CompanyId, "sales_order.created", nameof(SalesOrder), o.Id, new { o.Number, o.TotalAmount, o.QuotationId });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SalesOrders.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([o], ct))[0], false);
    }

    public async Task<SalesOrderView> UpdateAsync(Actor actor, Guid id, SalesOrderInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockAsync(actor, id, ct);
        if (o.Status != SalesOrderStatus.Draft) throw new BusinessRuleException("sales_order.not_editable", $"A {o.Status} sales order cannot be edited.");
        if (input.BranchId != o.BranchId) throw new BusinessRuleException("sales_order.branch", "The branch of a numbered order cannot change.");
        if (input.QuotationId != o.QuotationId) throw new BusinessRuleException("sales_order.quotation", "The quotation of an order cannot change.");
        db.SalesOrderLines.RemoveRange(o.Lines);
        await db.SaveChangesAsync(ct);
        o.Lines.Clear();
        await ApplyAsync(actor, o, input, ct);
        audit.Add(actor.CompanyId, "sales_order.updated", nameof(SalesOrder), o.Id, new { o.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([o], ct))[0];
    }

    /// <summary>
    /// Credit check under a lock on the customer (so two orders cannot both slip under the limit). Over the limit, or when the company
    /// requires order approval, the order waits for a different user with sales.approve; otherwise it is approved immediately.
    /// </summary>
    public async Task<SalesOrderView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockAsync(actor, id, ct);
        if (o.Status is SalesOrderStatus.PendingApproval or SalesOrderStatus.Approved) return (await ViewsAsync([o], ct))[0];
        if (o.Status != SalesOrderStatus.Draft) throw new BusinessRuleException("sales_order.state", $"Only drafts can be submitted (current: {o.Status}).");
        await support.LockAsync("customers", o.CustomerId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, o.CustomerId, requireActive: true, ct);
        o.SubmittedBy = actor.UserId; o.SubmittedAt = DateTimeOffset.UtcNow; o.RejectionReason = null;
        o.CreditHoldNote = await support.CreditCheckAsync(customer, o.TotalAmount, includeOpenOrders: true, o.Id, ct);
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (o.CreditHoldNote is not null || company.RequireSalesOrderApproval || await workflow.AppliesAsync(actor.CompanyId, nameof(SalesOrder), o.TotalAmount, ct))
            o.Status = SalesOrderStatus.PendingApproval;
        else { o.Status = SalesOrderStatus.Approved; o.ApprovedAt = DateTimeOffset.UtcNow; await ReserveContractsAsync(o, ct); }
        await reservations.ReserveAsync(actor, o, stock, ct);
        audit.Add(actor.CompanyId, "sales_order.submitted", nameof(SalesOrder), o.Id, new { o.Status, o.CreditHoldNote });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([o], ct))[0];
    }

    /// <summary>Approves the order. Under an approval chain it takes effect with the last step; before it the order keeps waiting.</summary>
    public async Task<SalesOrderView> ApproveAsync(Actor actor, Guid id, string? note = null, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(SalesOrder), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockAsync(actor, id, ct);
        if (o.Status == SalesOrderStatus.Approved && o.ApprovedBy == actor.UserId) return (await ViewsAsync([o], ct))[0];
        if (o.Status != SalesOrderStatus.PendingApproval)
            throw new BusinessRuleException("sales_order.state", $"Only sales orders awaiting approval can be approved (current: {o.Status}).");
        SalesSupport.EnsureNotMaker(actor, o, "sales order");
        if (await workflow.ApproveAsync(actor, nameof(SalesOrder), o.Id, note, ct))
        {
            SalesSupport.EnsureWithinLimit(actor, o.TotalAmount, "Sales order");
            o.Status = SalesOrderStatus.Approved; o.ApprovedBy = actor.UserId; o.ApprovedAt = DateTimeOffset.UtcNow;
            await ReserveContractsAsync(o, ct);
            await reservations.ReserveAsync(actor, o, stock, ct);
            audit.Add(actor.CompanyId, "sales_order.approved", nameof(SalesOrder), o.Id, new { o.TotalAmount, creditOverride = o.CreditHoldNote });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([o], ct))[0];
    }

    public async Task<SalesOrderView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        await workflow.RequireApproverAsync(actor, nameof(SalesOrder), ct);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("sales_order.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockAsync(actor, id, ct);
        if (o.Status != SalesOrderStatus.PendingApproval)
            throw new BusinessRuleException("sales_order.state", $"Only sales orders awaiting approval can be rejected (current: {o.Status}).");
        SalesSupport.EnsureNotMaker(actor, o, "sales order");
        await workflow.RejectAsync(actor, nameof(SalesOrder), o.Id, reason, ct);
        o.Status = SalesOrderStatus.Draft; o.RejectionReason = reason.Trim();
        audit.Add(actor.CompanyId, "sales_order.rejected", nameof(SalesOrder), o.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([o], ct))[0];
    }

    /// <summary>Drafts are cancelled; an approved order is cancelled if nothing was delivered or invoiced, otherwise short-closed.</summary>
    public async Task<SalesOrderView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockAsync(actor, id, ct);
        if (o.Status is SalesOrderStatus.Cancelled or SalesOrderStatus.Closed) return (await ViewsAsync([o], ct))[0];
        if (o.Status is SalesOrderStatus.Draft or SalesOrderStatus.PendingApproval)
        {
            actor.Require(Permissions.SalesCreate);
            o.Status = SalesOrderStatus.Cancelled;
            audit.Add(actor.CompanyId, "sales_order.cancelled", nameof(SalesOrder), o.Id);
        }
        else
        {
            actor.Require(Permissions.SalesApprove);
            if (await db.Deliveries.AnyAsync(d => d.SalesOrderId == o.Id && d.Status == DeliveryStatus.Draft, ct))
                throw new BusinessRuleException("sales_order.draft_deliveries", "Dispatch or cancel the draft deliveries of this order first.");
            var lineIds = o.Lines.Select(l => l.Id).ToList();
            var draftInvoices = await db.SalesInvoiceLines.AnyAsync(l => l.SalesOrderLineId != null && lineIds.Contains(l.SalesOrderLineId.Value) &&
                db.SalesInvoices.Any(i => i.Id == l.SalesInvoiceId && (i.Status == SalesInvoiceStatus.Draft || i.Status == SalesInvoiceStatus.PendingApproval)), ct);
            if (draftInvoices) throw new BusinessRuleException("sales_order.draft_invoices", "Post or cancel the draft invoices of this order first.");
            var started = o.Lines.Any(l => l.DeliveredQuantity > 0 || l.InvoicedQuantity > 0);
            o.Status = started ? SalesOrderStatus.Closed : SalesOrderStatus.Cancelled;
            // An order cancelled before anything moved gives its quantity back to the contract; a short-closed one keeps it.
            if (!started) await ReleaseContractsAsync(o, ct);
            Inventory.StockReservationService.Release(o);
            audit.Add(actor.CompanyId, started ? "sales_order.closed" : "sales_order.cancelled", nameof(SalesOrder), o.Id);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([o], ct))[0];
    }

    /// <summary>
    /// Hard reservations: reserves free branch stock for the open quantity of an approved order that is not fully reserved yet
    /// (e.g. stock arrived after approval, or the setting was switched on later).
    /// </summary>
    public async Task<SalesOrderView> ReserveStockAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockAsync(actor, id, ct);
        if (!await reservations.EnabledAsync(actor.CompanyId, ct))
            throw new BusinessRuleException("reservation.disabled", "Hard stock reservations are switched off for this company (Company setup).");
        if (o.Status != SalesOrderStatus.Approved) throw new BusinessRuleException("sales_order.state", $"Only approved orders reserve stock (current: {o.Status}).");
        var before = o.Lines.Sum(l => l.ReservedQuantity);
        await reservations.ReserveAsync(actor, o, stock, ct);
        audit.Add(actor.CompanyId, "sales_order.reserved", nameof(SalesOrder), o.Id, new { before, after = o.Lines.Sum(l => l.ReservedQuantity) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([o], ct))[0];
    }

    private async Task ApplyAsync(Actor actor, SalesOrder o, SalesOrderInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, input.CustomerId, requireActive: true, ct);
        if (input.ExpectedDeliveryDate is { } ed && ed < input.OrderDate) throw new BusinessRuleException("sales_order.dates", "Expected delivery cannot be before the order date.");

        Dictionary<Guid, SalesQuotationLine> quoteLines = [];
        if (input.QuotationId is { } qid)
        {
            await support.LockAsync("sales_quotations", qid, ct);
            var q = await db.SalesQuotations.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == qid && x.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("sales_order.quotation", "Quotation not found.");
            if (q.Status is not (QuotationStatus.Sent or QuotationStatus.Accepted))
                throw new BusinessRuleException("sales_order.quotation", $"Quotation {q.Number} is {q.Status}; only sent quotations can be converted.");
            if (q.CustomerId != customer.Id || q.BranchId != branch.Id)
                throw new BusinessRuleException("sales_order.quotation", $"Quotation {q.Number} is for another customer or branch.");
            if (q.ValidUntil is { } vu && vu < input.OrderDate)
                throw new BusinessRuleException("quotation.expired", $"Quotation {q.Number} expired on {vu:yyyy-MM-dd}.");
            if (await db.SalesOrders.AnyAsync(x => x.QuotationId == qid && x.Status != SalesOrderStatus.Cancelled && x.Id != o.Id, ct))
                throw new BusinessRuleException("quotation.converted", $"Quotation {q.Number} has already been converted to an order.");
            q.Status = QuotationStatus.Accepted;
            quoteLines = q.Lines.ToDictionary(l => l.Id);
            o.QuotationId = q.Id;
        }
        foreach (var l in input.Lines ?? [])
            if (l.SourceLineId is { } sl && !quoteLines.ContainsKey(sl))
                throw new BusinessRuleException("sales_order.quotation", "An order line refers to a line of another quotation.");

        var (pos, inter) = await support.SupplyAsync(actor.CompanyId, branch, customer, input.PlaceOfSupply, ct);
        o.BranchId = branch.Id; o.CustomerId = customer.Id; o.SalespersonId = await support.SalespersonAsync(actor.CompanyId, input.SalespersonId ?? customer.SalespersonId, ct);
        o.PlaceOfSupply = pos; o.IsInterState = inter; o.OrderDate = input.OrderDate; o.ExpectedDeliveryDate = input.ExpectedDeliveryDate;
        o.CustomerPoNumber = SalesSupport.Clean(input.CustomerPoNumber, 50); o.Terms = SalesSupport.Clean(input.Terms, 2000); o.Notes = SalesSupport.Clean(input.Notes, 1000);
        var lines = await support.BuildLinesAsync(actor.CompanyId, input.Lines, inter,
            i => new SalesOrderLine { SalesOrderId = o.Id, QuotationLineId = i.SourceLineId, ContractLineId = i.ContractLineId }, ct);
        await CheckContractLinesAsync(actor, o, customer.Id, input.OrderDate, lines, ct);
        o.Lines.AddRange(lines);
        await support.CheckTaxAsync(actor.CompanyId, customer, input.OrderDate, lines, taxInvoice: false, ct);
        SalesSupport.Totals(o, lines);
        if (o.TotalAmount <= 0) throw new BusinessRuleException("sales_order.zero", "The order total must be greater than zero.");
    }

    // ------------------------------------------------------------------ sales contracts

    /// <summary>Lines released against a sales contract must match its customer, validity, item, unit, price, discount and GST.</summary>
    private async Task CheckContractLinesAsync(Actor actor, SalesOrder o, Guid customerId, DateOnly orderDate, IReadOnlyList<SalesOrderLine> lines, CancellationToken ct)
    {
        var ids = lines.Where(l => l.ContractLineId is not null).Select(l => l.ContractLineId!.Value).ToList();
        if (ids.Count == 0) return;
        if (ids.Distinct().Count() != ids.Count) throw new BusinessRuleException("sales_order.contract", "A contract line can be released only once per order.");
        var rows = await (from cl in db.SalesContractLines
                          join c in db.SalesContracts on cl.ContractId equals c.Id
                          where ids.Contains(cl.Id) && c.CompanyId == actor.CompanyId
                          select new { Line = cl, c.Status, c.CustomerId, c.ValidFrom, c.ValidTo, c.Number, c.IsInterState }).ToListAsync(ct);
        foreach (var l in lines.Where(x => x.ContractLineId is not null))
        {
            var r = rows.FirstOrDefault(x => x.Line.Id == l.ContractLineId)
                ?? throw new BusinessRuleException("sales_order.contract", $"Line {l.LineNo}: the contract line was not found.");
            if (r.Status != SalesContractStatus.Active) throw new BusinessRuleException("sales_order.contract", $"Line {l.LineNo}: contract {r.Number} is {r.Status}, not active.");
            if (r.CustomerId != customerId) throw new BusinessRuleException("sales_order.contract_customer", $"Line {l.LineNo}: contract {r.Number} is for another customer.");
            if (orderDate < r.ValidFrom || orderDate > r.ValidTo)
                throw new BusinessRuleException("sales_order.contract_validity", $"Line {l.LineNo}: contract {r.Number} is valid {r.ValidFrom:yyyy-MM-dd} to {r.ValidTo:yyyy-MM-dd}.");
            var cl = r.Line;
            if (cl.ItemId != l.ItemId) throw new BusinessRuleException("sales_order.contract_item", $"Line {l.LineNo}: the item differs from contract {r.Number}.");
            if (cl.Uom != l.Uom) throw new BusinessRuleException("sales_order.contract_uom", $"Line {l.LineNo}: contract {r.Number} is in {cl.Uom}.");
            if (cl.Rate != l.Rate || cl.DiscountPercent != l.DiscountPercent || cl.PriceIncludesTax != l.PriceIncludesTax)
                throw new BusinessRuleException("sales_order.contract_rate", $"Line {l.LineNo}: price must be the contract price {cl.Rate:0.####} less {cl.DiscountPercent:0.##}%.");
            if (cl.GstRate != l.GstRate) throw new BusinessRuleException("sales_order.contract_gst", $"Line {l.LineNo}: GST must be {cl.GstRate:0.##}% as in contract {r.Number}.");
            if (l.Quantity > cl.Quantity - cl.ReleasedQuantity)
                throw new BusinessRuleException("sales_order.contract_qty", $"Line {l.LineNo}: only {cl.Quantity - cl.ReleasedQuantity:0.###} {cl.Uom} remain on contract {r.Number}.");
        }
    }

    /// <summary>On approval: re-checks under a lock and consumes contract quantity.</summary>
    private async Task ReserveContractsAsync(SalesOrder o, CancellationToken ct)
    {
        var ids = o.Lines.Where(l => l.ContractLineId is not null).Select(l => l.ContractLineId!.Value).ToList();
        if (ids.Count == 0) return;
        var contractLines = await db.SalesContractLines.Where(l => ids.Contains(l.Id)).ToListAsync(ct);
        foreach (var cid in contractLines.Select(l => l.ContractId).Distinct().OrderBy(x => x)) await support.LockAsync("sales_contracts", cid, ct);
        foreach (var cl in contractLines) await db.Entry(cl).ReloadAsync(ct);
        var contracts = await db.SalesContracts.Where(c => contractLines.Select(l => l.ContractId).Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        foreach (var l in o.Lines.Where(x => x.ContractLineId is not null))
        {
            var cl = contractLines.First(x => x.Id == l.ContractLineId);
            var c = contracts[cl.ContractId];
            if (c.Status != SalesContractStatus.Active || o.OrderDate < c.ValidFrom || o.OrderDate > c.ValidTo)
                throw new BusinessRuleException("sales_order.contract", $"Line {l.LineNo}: contract {c.Number} is no longer active for {o.OrderDate:yyyy-MM-dd}.");
            if (l.Quantity > cl.Quantity - cl.ReleasedQuantity)
                throw new BusinessRuleException("sales_order.contract_qty", $"Line {l.LineNo}: only {cl.Quantity - cl.ReleasedQuantity:0.###} {cl.Uom} remain on contract {c.Number}.");
            cl.ReleasedQuantity += l.Quantity;
        }
    }

    private async Task ReleaseContractsAsync(SalesOrder o, CancellationToken ct)
    {
        var ids = o.Lines.Where(l => l.ContractLineId is not null).Select(l => l.ContractLineId!.Value).ToList();
        if (ids.Count == 0) return;
        var contractLines = await db.SalesContractLines.Where(l => ids.Contains(l.Id)).ToListAsync(ct);
        foreach (var cid in contractLines.Select(l => l.ContractId).Distinct().OrderBy(x => x)) await support.LockAsync("sales_contracts", cid, ct);
        foreach (var cl in contractLines) await db.Entry(cl).ReloadAsync(ct);
        foreach (var l in o.Lines.Where(x => x.ContractLineId is not null))
        {
            var cl = contractLines.First(x => x.Id == l.ContractLineId);
            cl.ReleasedQuantity = Math.Max(0, cl.ReleasedQuantity - l.Quantity);
        }
    }

    private async Task<SalesOrder> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("sales_orders", id, ct);
        var o = await db.SalesOrders.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Sales order not found.");
        return o;
    }

    private async Task<List<SalesOrderView>> ViewsAsync(IReadOnlyList<SalesOrder> list, CancellationToken ct)
    {
        var names = await support.CustomerNamesAsync(list.Select(x => x.CustomerId), ct);
        var qids = list.Where(o => o.QuotationId is not null).Select(o => o.QuotationId!.Value).Distinct().ToList();
        var quotes = await db.SalesQuotations.AsNoTracking().Where(q => qids.Contains(q.Id)).ToDictionaryAsync(q => q.Id, q => q.Number, ct);
        return list.Select(o => new SalesOrderView(o.Id, o.Number, o.BranchId, o.CustomerId, names.GetValueOrDefault(o.CustomerId, ""), o.SalespersonId, o.QuotationId,
            o.QuotationId is { } q ? quotes.GetValueOrDefault(q) : null, o.OrderDate, o.ExpectedDeliveryDate, o.CustomerPoNumber, o.Status, o.PlaceOfSupply,
            o.IsInterState, o.DiscountAmount, o.TaxableAmount, o.Cgst, o.Sgst, o.Igst, o.TotalAmount, o.Terms, o.Notes, o.CreditHoldNote, o.RejectionReason,
            o.CreatedBy, o.CreatedAt, o.ApprovedBy, o.ApprovedAt, o.Lines.All(l => l.DeliveredQuantity >= l.Quantity), o.Lines.All(l => l.InvoicedQuantity >= l.Quantity),
            o.Lines.OrderBy(l => l.LineNo).Select(l => SalesSupport.View(l, l.QuotationLineId, null, l.DeliveredQuantity, l.InvoicedQuantity, l.ReservedQuantity) with { ContractLineId = l.ContractLineId }).ToList())).ToList();
    }
}
