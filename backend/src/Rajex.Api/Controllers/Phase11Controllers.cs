using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Crm;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services.Crm;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Api.Controllers;

// -------------------- Retail POS (Tally POS) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/pos")]
public class PosController(PosService svc) : PurchasingControllerBase
{
    [HttpGet("items")]
    public Task<List<PosItemLookup>> Lookup(Guid companyId, [FromQuery] Guid warehouseId, [FromQuery] string? search, [FromQuery] Guid? customerId, CancellationToken ct) =>
        svc.LookupItemsAsync(Actor, warehouseId, search, customerId, ct);

    [HttpPost("checkout")]
    public Task<PosCheckoutResult> Checkout(Guid companyId, PosCheckoutInput body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        svc.CheckoutAsync(Actor, body, Key(key), ct);

    [HttpGet("receipt/{invoiceId:guid}/pdf")]
    public async Task<IActionResult> ReceiptPdf(Guid companyId, Guid invoiceId, CancellationToken ct)
    {
        var (pdf, name) = await svc.ReceiptPdfAsync(Actor, invoiceId, ct);
        return File(pdf, "application/pdf", name);
    }
}

// -------------------- CRM Leads, Pipeline & Service Tickets (SAP SD/CRM) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/crm")]
public class CrmController(CrmService svc) : PurchasingControllerBase
{
    public record ConvertLeadBody(string? CustomerCode);

    [HttpGet("leads")]
    public Task<List<LeadView>> ListLeads(Guid companyId, [FromQuery] LeadStage? stage, [FromQuery] string? search, CancellationToken ct) =>
        svc.ListLeadsAsync(Actor, stage, search, ct);

    [HttpGet("pipeline")]
    public Task<PipelineSummary> Pipeline(Guid companyId, CancellationToken ct) => svc.PipelineAsync(Actor, ct);

    [HttpPost("leads")]
    public Task<LeadView> CreateLead(Guid companyId, LeadInput body, CancellationToken ct) => svc.SaveLeadAsync(Actor, null, body, ct);

    [HttpPut("leads/{id:guid}")]
    public Task<LeadView> UpdateLead(Guid companyId, Guid id, LeadInput body, CancellationToken ct) => svc.SaveLeadAsync(Actor, id, body, ct);

    [HttpPost("leads/{id:guid}/activities")]
    public Task<LeadView> AddActivity(Guid companyId, Guid id, LeadActivityInput body, CancellationToken ct) => svc.AddActivityAsync(Actor, id, body, ct);

    [HttpPost("leads/{id:guid}/convert")]
    public async Task<object> ConvertLead(Guid companyId, Guid id, ConvertLeadBody? body, CancellationToken ct)
    {
        var (lead, customer) = await svc.ConvertToCustomerAsync(Actor, id, body?.CustomerCode, ct);
        return new { lead, customer };
    }

    [HttpGet("tickets")]
    public Task<List<ServiceTicketView>> ListTickets(Guid companyId, [FromQuery] TicketStatus? status, [FromQuery] Guid? customerId, CancellationToken ct) =>
        svc.ListTicketsAsync(Actor, status, customerId, ct);

    [HttpPost("tickets")]
    public Task<ServiceTicketView> CreateTicket(Guid companyId, ServiceTicketInput body, CancellationToken ct) => svc.SaveTicketAsync(Actor, null, body, ct);

    [HttpPut("tickets/{id:guid}")]
    public Task<ServiceTicketView> UpdateTicket(Guid companyId, Guid id, ServiceTicketInput body, CancellationToken ct) => svc.SaveTicketAsync(Actor, id, body, ct);
}

// -------------------- Overdue Bill Interest Calculation (Tally) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports/sales/interest-calculation")]
public class InterestCalculationController(InterestCalculationService svc) : PurchasingControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Calculate(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] decimal annualRate = 18m,
        [FromQuery] int graceDays = 0, [FromQuery] Guid? customerId = null, [FromQuery] string? format = null, CancellationToken ct = default)
    {
        var date = asOf ?? CompanyClock.Today;
        var r = await svc.CalculateAsync(Actor, date, annualRate, graceDays, customerId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"overdue-interest_{date:yyyyMMdd}", "Overdue bill interest calculation",
            $"As of {date:dd MMM yyyy} · Rate {annualRate:0.##}% p.a. · Grace {graceDays} days",
            ["Invoice #", "Customer", "Invoice date", "Due date", "Invoice total", "Outstanding", "Overdue days", "Rate %", "Interest (₹)"],
            r.Rows.Select(x => new object?[] { x.InvoiceNumber, x.CustomerName, x.InvoiceDate, x.DueDate, x.InvoiceTotal, x.Outstanding, x.OverdueDays, x.AnnualRatePercent, x.InterestAmount })
             .Append(["TOTAL", "", "", "", "", r.TotalOutstanding, "", "", r.TotalInterest]));
    }
}
