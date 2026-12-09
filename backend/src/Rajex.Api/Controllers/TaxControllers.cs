using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Api.Contracts;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Tax;

namespace Rajex.Api.Controllers;

/// <summary>Company tax configuration: settings, GST rate slabs and TDS sections (no statutory values are built in).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class TaxConfigController(TaxConfigService svc) : PurchasingControllerBase
{
    [HttpGet("tax-settings")] public Task<TaxSettingsView> Settings(Guid companyId, CancellationToken ct) => svc.SettingsAsync(Actor, ct);
    [HttpPut("tax-settings")] public Task<TaxSettingsView> UpdateSettings(Guid companyId, TaxSettingsInput b, CancellationToken ct) => svc.UpdateSettingsAsync(Actor, b, ct);

    [HttpGet("gst-rates")] public Task<List<GstRateSlabView>> GstRates(Guid companyId, CancellationToken ct) => svc.GstRatesAsync(Actor, ct);
    [HttpGet("gst-rates/on/{date}")] public Task<GstRatesOn> GstRatesOn(Guid companyId, DateOnly date, CancellationToken ct) => svc.GstRatesOnAsync(Actor, date, ct);
    [HttpPost("gst-rates")] public async Task<ActionResult<GstRateSlabView>> CreateGstRate(Guid companyId, GstRateSlabInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.SaveGstRateAsync(Actor, null, b, ct));
    [HttpPut("gst-rates/{id:guid}")] public Task<GstRateSlabView> UpdateGstRate(Guid companyId, Guid id, GstRateSlabInput b, CancellationToken ct) => svc.SaveGstRateAsync(Actor, id, b, ct);

    [HttpGet("tds-sections")] public Task<List<TdsSectionView>> TdsSections(Guid companyId, CancellationToken ct) => svc.TdsSectionsAsync(Actor, ct);
    [HttpPost("tds-sections")] public async Task<ActionResult<TdsSectionView>> CreateTdsSection(Guid companyId, TdsSectionInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.SaveTdsSectionAsync(Actor, null, b, ct));
    [HttpPut("tds-sections/{id:guid}")] public Task<TdsSectionView> UpdateTdsSection(Guid companyId, Guid id, TdsSectionInput b, CancellationToken ct) => svc.SaveTdsSectionAsync(Actor, id, b, ct);
}

/// <summary>TDS deposits recorded from bank challans (maker-checker when payment approval is required).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/tds-challans")]
public class TdsChallansController(TdsService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<TdsChallanView>> List(Guid companyId, [FromQuery] TdsChallanStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default) => svc.ListAsync(Actor, status, new PageRequest(page, pageSize), ct);

    [HttpGet("pending/{month}")] public Task<List<TdsPendingRow>> Pending(Guid companyId, DateOnly month, CancellationToken ct) => svc.PendingAsync(Actor, month, ct);
    [HttpGet("{id:guid}")] public Task<TdsChallanView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<TdsChallanView>> Create(Guid companyId, TdsChallanInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<TdsChallanView> Update(Guid companyId, Guid id, TdsChallanInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<TdsChallanView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<TdsChallanView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<TdsChallanView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<TdsChallanView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

/// <summary>E-invoice (IRN) and e-way bill for a sales invoice through the configured provider. Without one, calls are refused (503).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sales-invoices/{id:guid}")]
public class EInvoiceController(EInvoiceService svc) : PurchasingControllerBase
{
    [HttpGet("einvoice")] public Task<EInvoiceState> State(Guid companyId, Guid id, CancellationToken ct) => svc.StateAsync(Actor, id, ct);
    [HttpGet("einvoice/readiness")] public Task<EInvoiceReadiness> Readiness(Guid companyId, Guid id, CancellationToken ct) => svc.ReadinessAsync(Actor, id, ct);
    [HttpGet("einvoice/log")] public Task<List<GstPortalLogView>> Log(Guid companyId, Guid id, CancellationToken ct) => svc.LogAsync(Actor, id, ct);
    [HttpPost("einvoice/generate")] public Task<EInvoiceState> Generate(Guid companyId, Guid id, CancellationToken ct) => svc.GenerateIrnAsync(Actor, id, ct);
    [HttpPost("einvoice/cancel")] public Task<EInvoiceState> Cancel(Guid companyId, Guid id, PortalCancelInput b, CancellationToken ct) => svc.CancelIrnAsync(Actor, id, b, ct);
    [HttpPost("eway-bill/generate")] public Task<EInvoiceState> GenerateEwb(Guid companyId, Guid id, EwayBillInput b, CancellationToken ct) => svc.GenerateEwayBillAsync(Actor, id, b, ct);
    [HttpPost("eway-bill/cancel")] public Task<EInvoiceState> CancelEwb(Guid companyId, Guid id, PortalCancelInput b, CancellationToken ct) => svc.CancelEwayBillAsync(Actor, id, b, ct);
}
