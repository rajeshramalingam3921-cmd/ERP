using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/customers")]
public class CustomersController(CustomerService customers) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<CustomerView>> List(Guid companyId, [FromQuery] string? search, [FromQuery] bool? active, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        customers.ListAsync(Actor, search, active, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<CustomerView> Get(Guid companyId, Guid id, CancellationToken ct) => customers.GetAsync(Actor, id, ct);
    [HttpGet("{id:guid}/credit")] public Task<CustomerCredit> Credit(Guid companyId, Guid id, CancellationToken ct) => customers.CreditAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<CustomerView>> Create(Guid companyId, CustomerInput b, CancellationToken ct)
    {
        var v = await customers.SaveAsync(Actor, null, b, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = v.Id }, v);
    }

    [HttpPut("{id:guid}")] public Task<CustomerView> Update(Guid companyId, Guid id, CustomerInput b, CancellationToken ct) => customers.SaveAsync(Actor, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/salespersons")]
public class SalespersonsController(CustomerService customers) : PurchasingControllerBase
{
    [HttpGet] public Task<List<SalespersonView>> List(Guid companyId, CancellationToken ct) => customers.SalespersonsAsync(Actor, ct);

    [HttpPost]
    public async Task<ActionResult<SalespersonView>> Create(Guid companyId, SalespersonInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await customers.SaveSalespersonAsync(Actor, null, b, ct));

    [HttpPut("{id:guid}")] public Task<SalespersonView> Update(Guid companyId, Guid id, SalespersonInput b, CancellationToken ct) => customers.SaveSalespersonAsync(Actor, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/quotations")]
public class QuotationsController(QuotationService svc, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.QuotationAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<QuotationView>> List(Guid companyId, [FromQuery] QuotationStatus? status, [FromQuery] Guid? customerId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, customerId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<QuotationView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<QuotationView>> Create(Guid companyId, QuotationInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<QuotationView> Update(Guid companyId, Guid id, QuotationInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/send")] public Task<QuotationView> Send(Guid companyId, Guid id, CancellationToken ct) => svc.SendAsync(Actor, id, ct);
    [HttpPost("{id:guid}/lost")] public Task<QuotationView> Lost(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.LostAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<QuotationView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sales-orders")]
public class SalesOrdersController(SalesOrderService svc, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.SalesOrderAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<SalesOrderView>> List(Guid companyId, [FromQuery] SalesOrderStatus? status, [FromQuery] Guid? customerId, [FromQuery] bool? openOnly,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, customerId, openOnly, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<SalesOrderView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SalesOrderView>> Create(Guid companyId, SalesOrderInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SalesOrderView> Update(Guid companyId, Guid id, SalesOrderInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<SalesOrderView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<SalesOrderView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);
    [HttpPost("{id:guid}/reserve-stock")] public Task<SalesOrderView> ReserveStock(Guid companyId, Guid id, CancellationToken ct) => svc.ReserveStockAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<SalesOrderView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SalesOrderView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/deliveries")]
public class DeliveriesController(DeliveryService svc, PickingService picking, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.DeliveryChallanAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<DeliveryView>> List(Guid companyId, [FromQuery] DeliveryStatus? status, [FromQuery] Guid? customerId, [FromQuery] Guid? salesOrderId,
        [FromQuery] bool? uninvoiced, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, customerId, salesOrderId, uninvoiced, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<DeliveryView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<DeliveryView>> Create(Guid companyId, DeliveryInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<DeliveryView> Update(Guid companyId, Guid id, DeliveryInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/dispatch")] public Task<DeliveryView> Dispatch(Guid companyId, Guid id, CancellationToken ct) => svc.DispatchAsync(Actor, id, ct);
    [HttpPost("{id:guid}/confirm")] public Task<DeliveryView> Confirm(Guid companyId, Guid id, ConfirmDeliveryBody b, CancellationToken ct) => svc.ConfirmAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<DeliveryView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);

    /// <summary>Pick list, packages and what is left to pick and pack for one delivery.</summary>
    [HttpGet("{id:guid}/packing")] public Task<PackingView> Packing(Guid companyId, Guid id, CancellationToken ct) => picking.GetAsync(Actor, id, ct);

    [HttpPost("{id:guid}/pick-list")]
    public async Task<ActionResult<PickListView>> CreatePickList(Guid companyId, Guid id, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await picking.CreatePickListAsync(Actor, id, Key(key), ct);
        return replayed ? Ok(v) : StatusCode(StatusCodes.Status201Created, v);
    }

    [HttpPost("{id:guid}/packages")]
    public Task<PackingView> AddPackage(Guid companyId, Guid id, PackageInput b, CancellationToken ct) => picking.AddPackageAsync(Actor, id, b, ct);

    [HttpDelete("{id:guid}/packages/{packageId:guid}")]
    public Task<PackingView> RemovePackage(Guid companyId, Guid id, Guid packageId, CancellationToken ct) => picking.RemovePackageAsync(Actor, id, packageId, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/pick-lists")]
public class PickListsController(PickingService svc) : PurchasingControllerBase
{
    /// <summary>Open pick lists (the store's queue), or those of one status.</summary>
    [HttpGet] public Task<List<PickListView>> List(Guid companyId, [FromQuery] PickListStatus? status, CancellationToken ct) => svc.ListAsync(Actor, status, ct);
    [HttpGet("{id:guid}")] public Task<PickListView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetPickListAsync(Actor, id, ct);
    [HttpPost("{id:guid}/confirm")] public Task<PickListView> Confirm(Guid companyId, Guid id, PickConfirmBody b, CancellationToken ct) => svc.ConfirmPickAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<PickListView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelPickListAsync(Actor, id, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sales-invoices")]
public class SalesInvoicesController(SalesInvoiceService svc, Rajex.Infrastructure.Documents.DocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.SalesInvoiceAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<SalesInvoiceView>> List(Guid companyId, [FromQuery] SalesInvoiceStatus? status, [FromQuery] Guid? customerId, [FromQuery] bool? openOnly,
        [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, new SalesInvoiceFilter(status, customerId, openOnly, search), new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<SalesInvoiceView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SalesInvoiceView>> Create(Guid companyId, SalesInvoiceInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SalesInvoiceView> Update(Guid companyId, Guid id, SalesInvoiceInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/post")] public Task<SalesInvoiceView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<SalesInvoiceView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<SalesInvoiceView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SalesInvoiceView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/customer-receipts")]
public class CustomerReceiptsController(CustomerReceiptService svc, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.CustomerReceiptAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<CustomerReceiptView>> List(Guid companyId, [FromQuery] CustomerReceiptStatus? status, [FromQuery] Guid? customerId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, customerId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<CustomerReceiptView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<CustomerReceiptView>> Create(Guid companyId, CustomerReceiptInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<CustomerReceiptView> Update(Guid companyId, Guid id, CustomerReceiptInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/post")] public Task<CustomerReceiptView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<CustomerReceiptView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/customer-notes")]
public class CustomerNotesController(CustomerNoteService svc, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.CustomerNoteAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<CustomerNoteView>> List(Guid companyId, [FromQuery] NoteKind? kind, [FromQuery] NoteStatus? status, [FromQuery] Guid? customerId,
        [FromQuery] Guid? invoiceId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, kind, status, customerId, invoiceId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<CustomerNoteView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<CustomerNoteView>> Create(Guid companyId, CustomerNoteInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<CustomerNoteView> Update(Guid companyId, Guid id, CustomerNoteInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<CustomerNoteView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<CustomerNoteView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<CustomerNoteView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<CustomerNoteView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports/sales")]
public class SalesReportsController(SalesReportService reports) : PurchasingControllerBase
{
    [HttpGet("customer-aging")]
    public async Task<IActionResult> Aging(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.CustomerAgingAsync(Actor, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"receivables-aging_{r.AsOf:yyyyMMdd}", "Receivables aging", $"As of {r.AsOf:dd MMM yyyy}",
            ["Code", "Customer", "Credit limit", "Not due", "1-30 days", "31-60 days", "61-90 days", "Over 90 days", "Open invoices", "Unapplied", "Ledger balance"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.CreditLimit, x.NotDue, x.Days1To30, x.Days31To60, x.Days61To90, x.Over90, x.OpenInvoices, x.Unapplied, x.LedgerBalance })
             .Append(["", "TOTAL", null, r.TotalNotDue, r.TotalDays1To30, r.TotalDays31To60, r.TotalDays61To90, r.TotalOver90, r.TotalOpenInvoices, r.TotalUnapplied, r.TotalLedgerBalance])
             .Append(["", "Receivables control account", null, null, null, null, null, null, null, null, r.ControlAccountBalance]));
    }

    [HttpGet("customer-ledger/{customerId:guid}")]
    public async Task<IActionResult> Ledger(Guid companyId, Guid customerId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? format, CancellationToken ct)
    {
        var l = await reports.CustomerLedgerAsync(Actor, customerId, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(l);
        return await ReportExport.FileAsync(this, format, $"customer-ledger_{l.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}", $"Customer ledger {l.Code} {l.Name}",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy} · balance due from the customer (debit positive)",
            ["Date", "Number", "Narration", "Description", "Source", "Debit", "Credit", "Balance"],
            new[] { new object?[] { from, "", "Opening balance", "", "", null, null, l.OpeningBalance } }
                .Concat(l.Entries.Select(e => new object?[] { e.Date, e.Number ?? "", e.Narration, e.Description ?? "", e.SourceType, e.Debit, e.Credit, e.Balance }))
                .Append([to, "", "Closing balance", "", "", l.TotalDebit, l.TotalCredit, l.ClosingBalance]));
    }

    [HttpGet("register")]
    public async Task<IActionResult> Register(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? groupBy, [FromQuery] string? format,
        CancellationToken ct)
    {
        var r = await reports.SalesRegisterAsync(Actor, from, to, groupBy, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"sales-register_{from:yyyyMMdd}_{to:yyyyMMdd}", "Sales register", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}",
            ["Document", "Number", "Date", "Branch", "Customer", "GSTIN", "Salesperson", "Taxable", "CGST", "SGST", "IGST", "Total"],
            r.Rows.Select(x => new object?[] { x.DocumentType, x.Number, x.Date, x.BranchName, x.CustomerName, x.CustomerGstin, x.SalespersonName, x.TaxableAmount, x.Cgst, x.Sgst,
                x.Igst, x.TotalAmount })
             .Append(["TOTAL", "", null, "", "", "", "", r.TotalTaxable, r.TotalCgst, r.TotalSgst, r.TotalIgst, r.TotalAmount]));
    }

    [HttpGet("pending-orders")]
    public async Task<IActionResult> Pending(Guid companyId, [FromQuery] Guid? customerId, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.PendingOrdersAsync(Actor, customerId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        static string Q(decimal v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return await ReportExport.FileAsync(this, format, $"pending-sales-orders_{today:yyyyMMdd}", "Pending sales orders",
            $"As of {today:dd MMM yyyy}" + (customerId is null ? "" : " · one customer"),
            ["Order", "Order date", "Expected delivery", "Status", "Customer", "Line", "Description", "Unit", "Ordered", "Delivered", "Invoiced", "To deliver",
             "Delivered not invoiced", "Value to deliver", "Value to invoice"],
            r.Rows.Select(x => new object?[] { x.OrderNumber ?? "", x.OrderDate, x.ExpectedDeliveryDate, x.Status.ToString(), x.CustomerName, x.LineNo.ToString(), x.Description,
                x.Uom, Q(x.OrderedQuantity), Q(x.DeliveredQuantity), Q(x.InvoicedQuantity), Q(x.PendingDelivery), Q(x.DeliveredNotInvoiced), x.PendingDeliveryValue,
                x.PendingInvoiceValue })
             .Append(["", null, null, "", "TOTAL", "", "", "", "", "", "", "", "", r.TotalPendingDeliveryValue, r.TotalPendingInvoiceValue]));
    }
}

/// <summary>Dunning (payment reminders) and collection follow-up notes.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/dunning")]
public class DunningController(DunningService svc) : PurchasingControllerBase
{
    [HttpGet("candidates")]
    public Task<List<DunningCandidate>> Candidates(Guid companyId, [FromQuery] DateOnly asOf, [FromQuery] Guid? branchId, [FromQuery] int minDaysOverdue = 1,
        [FromQuery] int intervalDays = 7, CancellationToken ct = default) => svc.CandidatesAsync(Actor, asOf, branchId, minDaysOverdue, intervalDays, ct);

    [HttpPost("runs")]
    public Task<DunningRunResult> Run(Guid companyId, DunningRunInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        svc.RunAsync(Actor, b, Key(key), ct);

    [HttpGet("notices")]
    public Task<Paged<DunningNoticeView>> Notices(Guid companyId, [FromQuery] Guid? customerId, [FromQuery] DunningNoticeStatus? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, customerId, status, new PageRequest(page, pageSize), ct);

    [HttpGet("notices/{id:guid}")]
    public Task<DunningNoticeView> Notice(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost("notices/{id:guid}/cancel")]
    public Task<DunningNoticeView> Cancel(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);

    [HttpGet("customers/{customerId:guid}")]
    public Task<CustomerCollectionView> Customer(Guid companyId, Guid customerId, [FromQuery] DateOnly? asOf, CancellationToken ct) =>
        svc.CustomerAsync(Actor, customerId, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct);

    [HttpPost("customers/{customerId:guid}/notes")]
    public async Task<ActionResult<CollectionNoteView>> AddNote(Guid companyId, Guid customerId, CollectionNoteInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.AddNoteAsync(Actor, customerId, b, ct));
}
