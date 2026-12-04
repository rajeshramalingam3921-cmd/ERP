using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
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
