using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Api.Controllers;

public record CancelBody(DateOnly? ReversalDate, [System.ComponentModel.DataAnnotations.MaxLength(500)] string? Reason);

/// <summary>Shared helpers: idempotent create responses.</summary>
public abstract class PurchasingControllerBase : ControllerBase
{
    protected Actor Actor => HttpContext.GetActor();

    protected static string? Key(string? idempotencyKey)
    {
        if (idempotencyKey is { Length: > 100 }) throw new BusinessRuleException("idempotency.key_too_long", "Idempotency-Key must be at most 100 characters.");
        return string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey;
    }

    protected ActionResult<T> Created<T>(string action, Guid companyId, Guid id, T view, bool replayed)
    {
        if (replayed) { Response.Headers["Idempotent-Replayed"] = "true"; return Ok(view); }
        return CreatedAtAction(action, new { companyId, id }, view);
    }
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/suppliers")]
public class SuppliersController(SupplierService suppliers, SupplierBankService banks) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/bank-accounts")]
    public Task<List<SupplierBankView>> BankAccounts(Guid companyId, Guid id, CancellationToken ct) => banks.ListAsync(Actor, id, ct);

    [HttpPost("{id:guid}/bank-accounts")]
    public async Task<ActionResult<SupplierBankView>> RequestBankAccount(Guid companyId, Guid id, SupplierBankInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await banks.RequestAsync(Actor, id, b, ct));

    [HttpPost("{id:guid}/bank-accounts/{bankId:guid}/approve")]
    public Task<SupplierBankView> ApproveBankAccount(Guid companyId, Guid id, Guid bankId, CancellationToken ct) => banks.DecideAsync(Actor, id, bankId, true, null, ct);

    [HttpPost("{id:guid}/bank-accounts/{bankId:guid}/reject")]
    public Task<SupplierBankView> RejectBankAccount(Guid companyId, Guid id, Guid bankId, ReasonBody b, CancellationToken ct) => banks.DecideAsync(Actor, id, bankId, false, b.Reason, ct);

    [HttpGet]
    public Task<Paged<SupplierView>> List(Guid companyId, [FromQuery] string? search, [FromQuery] bool? active, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        suppliers.ListAsync(Actor, search, active, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<SupplierView> Get(Guid companyId, Guid id, CancellationToken ct) => suppliers.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SupplierView>> Create(Guid companyId, SupplierInput b, CancellationToken ct)
    {
        var v = await suppliers.SaveAsync(Actor, null, b, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = v.Id }, v);
    }

    [HttpPut("{id:guid}")]
    public Task<SupplierView> Update(Guid companyId, Guid id, SupplierInput b, CancellationToken ct) => suppliers.SaveAsync(Actor, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/purchase-requisitions")]
public class PurchaseRequisitionsController(RequisitionService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<RequisitionView>> List(Guid companyId, [FromQuery] RequisitionStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<RequisitionView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<RequisitionView>> Create(Guid companyId, RequisitionInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<RequisitionView> Update(Guid companyId, Guid id, RequisitionInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<RequisitionView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<RequisitionView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);
    [HttpPost("{id:guid}/reject")] public Task<RequisitionView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<RequisitionView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/purchase-orders")]
public class PurchaseOrdersController(PurchaseOrderService svc, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs,
    PurchaseOrderAmendmentService amendments) : PurchasingControllerBase
{
    [HttpGet("{id:guid}/amendments")]
    public Task<List<PurchaseOrderAmendmentView>> Amendments(Guid companyId, Guid id, CancellationToken ct) => amendments.ListAsync(Actor, id, ct);

    [HttpPost("{id:guid}/amendments")]
    public async Task<ActionResult<PurchaseOrderAmendmentView>> Amend(Guid companyId, Guid id, PurchaseOrderAmendmentInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await amendments.RequestAsync(Actor, id, b, Key(key), ct);
        return replayed ? Ok(v) : StatusCode(StatusCodes.Status201Created, v);
    }

    [HttpPost("{id:guid}/amendments/{amendmentId:guid}/approve")]
    public Task<PurchaseOrderAmendmentView> ApproveAmendment(Guid companyId, Guid id, Guid amendmentId, CancellationToken ct) =>
        amendments.ApproveAsync(Actor, id, amendmentId, ct: ct);

    [HttpPost("{id:guid}/amendments/{amendmentId:guid}/reject")]
    public Task<PurchaseOrderAmendmentView> RejectAmendment(Guid companyId, Guid id, Guid amendmentId, ReasonBody b, CancellationToken ct) =>
        amendments.RejectAsync(Actor, id, amendmentId, b.Reason, ct);

    [HttpPost("{id:guid}/amendments/{amendmentId:guid}/withdraw")]
    public Task<PurchaseOrderAmendmentView> WithdrawAmendment(Guid companyId, Guid id, Guid amendmentId, CancellationToken ct) =>
        amendments.WithdrawAsync(Actor, id, amendmentId, ct);

    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.PurchaseOrderAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<PurchaseOrderView>> List(Guid companyId, [FromQuery] PurchaseOrderStatus? status, [FromQuery] Guid? supplierId, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, supplierId, search, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<PurchaseOrderView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<PurchaseOrderView>> Create(Guid companyId, PurchaseOrderInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<PurchaseOrderView> Update(Guid companyId, Guid id, PurchaseOrderInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<PurchaseOrderView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<PurchaseOrderView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);
    [HttpPost("{id:guid}/reject")] public Task<PurchaseOrderView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    /// <summary>Cancels (no receipts) or short-closes (has receipts) the order.</summary>
    [HttpPost("{id:guid}/cancel")] public Task<PurchaseOrderView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/goods-receipts")]
public class GoodsReceiptsController(GoodsReceiptService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<GoodsReceiptView>> List(Guid companyId, [FromQuery] ReceiptStatus? status, [FromQuery] Guid? supplierId, [FromQuery] Guid? purchaseOrderId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, supplierId, purchaseOrderId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<GoodsReceiptView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<GoodsReceiptView>> Create(Guid companyId, GoodsReceiptInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPost("{id:guid}/post")] public Task<GoodsReceiptView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<GoodsReceiptView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/supplier-invoices")]
public class SupplierInvoicesController(SupplierInvoiceService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<SupplierInvoiceView>> List(Guid companyId, [FromQuery] SupplierInvoiceStatus? status, [FromQuery] Guid? supplierId, [FromQuery] MatchStatus? match,
        [FromQuery] bool? openOnly, [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, new InvoiceFilter(status, supplierId, match, openOnly, search), new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<SupplierInvoiceView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SupplierInvoiceView>> Create(Guid companyId, SupplierInvoiceInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SupplierInvoiceView> Update(Guid companyId, Guid id, SupplierInvoiceInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    /// <summary>Posts a matched invoice, or routes a match exception for approval.</summary>
    [HttpPost("{id:guid}/post")] public Task<SupplierInvoiceView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<SupplierInvoiceView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);
    [HttpPost("{id:guid}/reject")] public Task<SupplierInvoiceView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SupplierInvoiceView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/supplier-payments")]
public class SupplierPaymentsController(SupplierPaymentService svc, Rajex.Infrastructure.Documents.ExtraDocumentPdfService pdfs,
    Rajex.Infrastructure.Documents.ChequePdfService cheques, SupplierAdvanceService advances) : PurchasingControllerBase
{
    /// <summary>Posted payments with an unadjusted (advance) balance.</summary>
    [HttpGet("advances")]
    public Task<List<OpenAdvanceView>> OpenAdvances(Guid companyId, [FromQuery] Guid? supplierId, CancellationToken ct) => advances.OpenAsync(Actor, supplierId, ct);

    [HttpGet("adjustments")]
    public Task<List<AdvanceAdjustmentView>> Adjustments(Guid companyId, [FromQuery] Guid? supplierInvoiceId, CancellationToken ct) =>
        advances.ListAsync(Actor, null, supplierInvoiceId, ct);

    [HttpGet("{id:guid}/adjustments")]
    public Task<List<AdvanceAdjustmentView>> PaymentAdjustments(Guid companyId, Guid id, CancellationToken ct) => advances.ListAsync(Actor, id, null, ct);

    [HttpPost("{id:guid}/adjustments")]
    public async Task<ActionResult<AdvanceAdjustmentView>> Adjust(Guid companyId, Guid id, AdvanceAdjustmentInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await advances.AdjustAsync(Actor, id, b, Key(key), ct);
        return replayed ? Ok(v) : StatusCode(StatusCodes.Status201Created, v);
    }

    [HttpPost("{id:guid}/adjustments/{adjustmentId:guid}/reverse")]
    public Task<AdvanceAdjustmentView> ReverseAdjustment(Guid companyId, Guid id, Guid adjustmentId, ReasonBody b, CancellationToken ct) =>
        advances.ReverseAsync(Actor, id, adjustmentId, b.Reason, ct);

    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.SupplierPaymentAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet("{id:guid}/cheque-pdf")]
    public async Task<IActionResult> ChequePdf(Guid companyId, Guid id, [FromQuery] bool accountPayee = true, CancellationToken ct = default)
    {
        var (pdf, name) = await cheques.SupplierChequeAsync(Actor, id, accountPayee, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet]
    public Task<Paged<SupplierPaymentView>> List(Guid companyId, [FromQuery] PaymentStatus? status, [FromQuery] Guid? supplierId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, supplierId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<SupplierPaymentView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SupplierPaymentView>> Create(Guid companyId, SupplierPaymentInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SupplierPaymentView> Update(Guid companyId, Guid id, SupplierPaymentInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<SupplierPaymentView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<SupplierPaymentView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<SupplierPaymentView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SupplierPaymentView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

/// <summary>Payment proposals (payment runs): due list, proposal, one approval, then execution into posted supplier payments.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/payment-proposals")]
public class PaymentProposalsController(PaymentProposalService svc) : PurchasingControllerBase
{
    [HttpGet("due-bills")]
    public Task<List<DueBillView>> DueBills(Guid companyId, [FromQuery] DateOnly dueOnOrBefore, [FromQuery] Guid? branchId, [FromQuery] Guid? supplierId,
        CancellationToken ct) => svc.DueListAsync(Actor, dueOnOrBefore, branchId, supplierId, ct);

    [HttpGet]
    public Task<Paged<PaymentProposalView>> List(Guid companyId, [FromQuery] PaymentProposalStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default) => svc.ListAsync(Actor, status, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<PaymentProposalView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<PaymentProposalView>> Create(Guid companyId, PaymentProposalInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<PaymentProposalView> Update(Guid companyId, Guid id, PaymentProposalInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<PaymentProposalView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<PaymentProposalView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);
    [HttpPost("{id:guid}/reject")] public Task<PaymentProposalView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/execute")] public Task<PaymentProposalView> Execute(Guid companyId, Guid id, CancellationToken ct) => svc.ExecuteAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<PaymentProposalView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports/purchasing")]
public class PurchaseReportsController(PurchaseReportService reports) : PurchasingControllerBase
{
    [HttpGet("supplier-aging")]
    public async Task<IActionResult> Aging(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.SupplierAgingAsync(Actor, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"payables-aging_{r.AsOf:yyyyMMdd}", "Payables aging", $"As of {r.AsOf:dd MMM yyyy}",
            ["Code", "Supplier", "Not due", "1-30 days", "31-60 days", "61-90 days", "Over 90 days", "Open invoices", "Unallocated", "Ledger balance"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.NotDue, x.Days1To30, x.Days31To60, x.Days61To90, x.Over90, x.OpenInvoices, x.Unallocated, x.LedgerBalance })
             .Append(["", "TOTAL", r.TotalNotDue, r.TotalDays1To30, r.TotalDays31To60, r.TotalDays61To90, r.TotalOver90, r.TotalOpenInvoices, r.TotalUnallocated, r.TotalLedgerBalance])
             .Append(["", "Payables control account", null, null, null, null, null, null, null, r.ControlAccountBalance]));
    }

    [HttpGet("supplier-ledger/{supplierId:guid}")]
    public async Task<IActionResult> Ledger(Guid companyId, Guid supplierId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? format, CancellationToken ct)
    {
        var l = await reports.SupplierLedgerAsync(Actor, supplierId, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(l);
        return await ReportExport.FileAsync(this, format, $"supplier-ledger_{l.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}", $"Supplier ledger {l.Code} {l.Name}",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy} · balance owed to the supplier (credit positive)",
            ["Date", "Number", "Narration", "Description", "Source", "Debit", "Credit", "Balance"],
            new[] { new object?[] { from, "", "Opening balance", "", "", null, null, l.OpeningBalance } }
                .Concat(l.Entries.Select(e => new object?[] { e.Date, e.Number ?? "", e.Narration, e.Description ?? "", e.SourceType, e.Debit, e.Credit, e.Balance }))
                .Append([to, "", "Closing balance", "", "", l.TotalDebit, l.TotalCredit, l.ClosingBalance]));
    }

    [HttpGet("po-variance")]
    public async Task<IActionResult> PoVariance(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? supplierId, [FromQuery] string? format,
        CancellationToken ct)
    {
        var r = await reports.PoVarianceAsync(Actor, from, to, supplierId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        static string Q(decimal v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        return await ReportExport.FileAsync(this, format, $"po-variance_{from:yyyyMMdd}_{to:yyyyMMdd}", "Purchase order vs receipt vs invoice",
            $"Orders dated {from:dd MMM yyyy} to {to:dd MMM yyyy}" + (supplierId is null ? "" : " · one supplier"),
            ["PO", "Order date", "Status", "Supplier", "Line", "Description", "Unit", "Ordered", "Received", "Invoiced", "PO rate", "Received value", "Invoiced value",
             "Cleared at PO rate", "Price variance", "Pending receipt", "Pending invoice"],
            r.Rows.Select(x => new object?[] { x.PoNumber ?? "", x.OrderDate, x.Status.ToString(), x.SupplierName, x.LineNo.ToString(), x.Description, x.Uom,
                Q(x.OrderedQuantity), Q(x.ReceivedQuantity), Q(x.InvoicedQuantity), x.PoRate, x.ReceivedValue, x.InvoicedValue, x.ClearedValue, x.PriceVariance,
                Q(x.PendingReceipt), Q(x.PendingInvoice) })
             .Append(["", null, "", "TOTAL", "", "", "", "", "", "", null, null, null, null, r.TotalPriceVariance, "", ""]));
    }

    [HttpGet("supplier-scorecard")]
    public async Task<IActionResult> SupplierScorecard(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.SupplierScorecardAsync(Actor, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        static string P(decimal? v) => v is null ? "" : v.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        return await ReportExport.FileAsync(this, format, $"supplier-scorecard_{from:yyyyMMdd}_{to:yyyyMMdd}", "Supplier evaluation",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy} · {r.Method}",
            ["Code", "Supplier", "Orders", "Ordered value", "Receipts", "On time", "On-time %", "Avg lead days", "Received value", "Returned value", "Return %",
             "Price/shortage notes", "Score", "Grade"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.Orders.ToString(), x.OrderedValue, x.Receipts.ToString(), $"{x.OnTimeReceipts}/{x.ReceiptsWithDueDate}",
                P(x.OnTimePercent), P(x.AverageLeadDays), x.ReceivedValue, x.ReturnedValue, P(x.ReturnPercent), x.IssueNotes.ToString(), P(x.Score), x.Grade }));
    }

    [HttpGet("grni")]
    public async Task<IActionResult> Grni(Guid companyId, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.GrniAsync(Actor, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"grni_{r.AsOf:yyyyMMdd}", "Goods received not invoiced", $"As of {r.AsOf:dd MMM yyyy}",
            ["GRN", "Receipt date", "Supplier", "PO", "Line", "Description", "Uninvoiced quantity", "Uninvoiced amount", "Age (days)"],
            r.Rows.Select(x => new object?[] { x.GrnNumber ?? "", x.ReceiptDate, x.SupplierName, x.PoNumber ?? "", x.LineNo.ToString(), x.Description,
                x.UninvoicedQuantity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), x.UninvoicedAmount, x.AgeDays.ToString() })
             .Append(["", null, "TOTAL", "", "", "", "", r.TotalUninvoiced, ""])
             .Append(["", null, "GRNI ledger balance", "", "", "", "", r.LedgerBalance, ""])
             .Append(["", null, "Difference", "", "", "", "", r.Difference, ""]));
    }

    [HttpGet("register")]
    public async Task<IActionResult> Register(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? groupBy,
        [FromQuery] Guid? supplierId, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.PurchaseRegisterAsync(Actor, from, to, groupBy, supplierId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"purchase-register_{from:yyyyMMdd}_{to:yyyyMMdd}", "Purchase register",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + (supplierId is null ? "" : " · one supplier"),
            ["Document", "Number", "Supplier bill", "Date", "Branch", "Supplier", "GSTIN", "Taxable", "CGST", "SGST", "IGST", "TDS", "Total", "Net payable"],
            r.Rows.Select(x => new object?[] { x.DocumentType, x.Number, x.SupplierBillNumber, x.Date, x.BranchName, x.SupplierName, x.SupplierGstin,
                x.TaxableAmount, x.Cgst, x.Sgst, x.Igst, x.TdsAmount, x.TotalAmount, x.NetPayable })
             .Append(["TOTAL", "", "", null, "", "", "", r.TotalTaxable, r.TotalCgst, r.TotalSgst, r.TotalIgst, r.TotalTds, r.TotalAmount, r.TotalNetPayable]));
    }
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/vendor-reconciliations")]
public class VendorReconciliationsController(VendorReconciliationService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<VendorReconciliationRow>> List(Guid companyId, [FromQuery] Guid? supplierId, CancellationToken ct) => svc.ListAsync(Actor, supplierId, ct);

    [HttpGet("{id:guid}")] public Task<VendorReconciliationView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<VendorReconciliationView>> Create(Guid companyId, VendorReconciliationInput b,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(idempotencyKey), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")]
    public Task<VendorReconciliationView> Update(Guid companyId, Guid id, VendorReconciliationInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);

    [HttpPut("{id:guid}/lines/{lineId:guid}/match")]
    public Task<VendorReconciliationView> Match(Guid companyId, Guid id, Guid lineId, VendorMatchInput b, CancellationToken ct) => svc.MatchAsync(Actor, id, lineId, b, ct);

    [HttpPost("{id:guid}/complete")] public Task<VendorReconciliationView> Complete(Guid companyId, Guid id, CancellationToken ct) => svc.CompleteAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<VendorReconciliationView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}
