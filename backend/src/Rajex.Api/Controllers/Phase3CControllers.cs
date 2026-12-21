using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Services.Admin;

namespace Rajex.Api.Controllers;

/// <summary>12 Administration: notification templates, localization, master data quality, API keys and integration status.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/admin")]
public class AdministrationSettingsController(NotificationTemplateService templates, LocalizationService localization,
    MasterDataQualityService quality, ApiKeyService keys) : PurchasingControllerBase
{
    [HttpGet("notification-templates")]
    public Task<List<NotificationTemplateView>> Templates(Guid companyId, CancellationToken ct) => templates.ListAsync(Actor, ct);
    [HttpPut("notification-templates/{key}")]
    public Task<NotificationTemplateView> SaveTemplate(Guid companyId, NotificationTemplateKey key, NotificationTemplateInput b, CancellationToken ct) =>
        templates.SaveAsync(Actor, key, b, ct);
    [HttpDelete("notification-templates/{key}")]
    public Task<NotificationTemplateView> ResetTemplate(Guid companyId, NotificationTemplateKey key, CancellationToken ct) => templates.ResetAsync(Actor, key, ct);

    [HttpGet("localization")] public Task<LocalizationView> Localization(Guid companyId, CancellationToken ct) => localization.GetAsync(Actor, ct);
    [HttpPut("localization")] public Task<LocalizationView> SaveLocalization(Guid companyId, LocalizationInput b, CancellationToken ct) => localization.SaveAsync(Actor, b, ct);

    [HttpGet("data-quality")] public Task<DataQualityView> DataQuality(Guid companyId, CancellationToken ct) => quality.CheckAsync(Actor, ct);

    [HttpGet("api-keys")] public Task<List<ApiKeyView>> Keys(Guid companyId, CancellationToken ct) => keys.ListAsync(Actor, ct);
    [HttpPost("api-keys")]
    public async Task<ActionResult<ApiKeyCreated>> CreateKey(Guid companyId, ApiKeyInput b, CancellationToken ct)
    {
        var created = await keys.CreateAsync(Actor, b, ct);
        Response.Headers.CacheControl = "no-store";
        return StatusCode(201, created);
    }
    [HttpPost("api-keys/{id:guid}/revoke")] public Task<ApiKeyView> Revoke(Guid companyId, Guid id, CancellationToken ct) => keys.RevokeAsync(Actor, id, ct);
    [HttpGet("integrations")] public Task<IntegrationStatusView> Integrations(Guid companyId, CancellationToken ct) => keys.StatusAsync(Actor, ct);
}

/// <summary>
/// Read-only data for other systems, authenticated by an API key in the <c>X-Api-Key</c> header (not a user login). Each route needs its
/// scope on the key; the company is the key's own. Rate-limited per client address.
/// </summary>
[ApiController, AllowAnonymous, EnableRateLimiting("integration")]
[Route("api/v1/integration")]
public class IntegrationApiController(ApiKeyService keys, IntegrationReadService data) : ControllerBase
{
    [HttpGet("items")]
    public Task<IActionResult> Items([FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default) =>
        Serve("items.read", c => data.ItemsAsync(c, page, pageSize, ct), ct);
    [HttpGet("customers")]
    public Task<IActionResult> Customers([FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default) =>
        Serve("customers.read", c => data.CustomersAsync(c, page, pageSize, ct), ct);
    [HttpGet("suppliers")]
    public Task<IActionResult> Suppliers([FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default) =>
        Serve("suppliers.read", c => data.SuppliersAsync(c, page, pageSize, ct), ct);
    [HttpGet("stock")]
    public Task<IActionResult> Stock([FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default) =>
        Serve("stock.read", c => data.StockAsync(c, page, pageSize, ct), ct);

    private async Task<IActionResult> Serve<T>(string scope, Func<Guid, Task<T>> read, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var key = await keys.AuthenticateAsync(Request.Headers["X-Api-Key"].ToString(), scope, ct);
        if (key is null)
            return Problem(statusCode: 401, title: "A valid, unexpired API key with the needed scope is required in the X-Api-Key header.");
        return Ok(await read(key.CompanyId));
    }
}
