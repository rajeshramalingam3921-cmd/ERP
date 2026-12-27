using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Admin;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/admin/webhooks")]
public class WebhooksController(AutomationService svc) : PurchasingControllerBase
{
    public record ToggleBody(bool IsActive);

    [HttpGet("events")]
    public IReadOnlyList<string> Events(Guid companyId) => AutomationService.SupportedEvents;

    [HttpGet]
    public Task<List<WebhookView>> List(Guid companyId, CancellationToken ct) => svc.ListWebhooksAsync(Actor, ct);

    [HttpPost]
    public Task<WebhookCreated> Create(Guid companyId, WebhookInput body, CancellationToken ct) => svc.CreateWebhookAsync(Actor, body, ct);

    [HttpPost("{id:guid}/toggle")]
    public Task<WebhookView> Toggle(Guid companyId, Guid id, ToggleBody body, CancellationToken ct) => svc.ToggleWebhookAsync(Actor, id, body.IsActive, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.DeleteWebhookAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/test")]
    public Task<WebhookDeliveryView> Test(Guid companyId, Guid id, CancellationToken ct) => svc.TestWebhookAsync(Actor, id, ct);

    [HttpGet("deliveries")]
    public Task<List<WebhookDeliveryView>> Deliveries(Guid companyId, [FromQuery] Guid? subscriptionId, [FromQuery] int limit = 50, CancellationToken ct = default) =>
        svc.ListDeliveriesAsync(Actor, subscriptionId, limit, ct);

    [HttpPost("deliveries/{deliveryId:guid}/retry")]
    public Task<WebhookDeliveryView> Retry(Guid companyId, Guid deliveryId, CancellationToken ct) => svc.RetryDeliveryAsync(Actor, deliveryId, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports/schedules")]
public class ScheduledReportsController(AutomationService svc) : PurchasingControllerBase
{
    public record ToggleBody(bool IsActive);

    [HttpGet]
    public Task<List<ScheduledReportView>> List(Guid companyId, CancellationToken ct) => svc.ListSchedulesAsync(Actor, ct);

    [HttpPost]
    public Task<ScheduledReportView> Create(Guid companyId, ScheduledReportInput body, CancellationToken ct) => svc.CreateScheduleAsync(Actor, body, ct);

    [HttpPost("{id:guid}/toggle")]
    public Task<ScheduledReportView> Toggle(Guid companyId, Guid id, ToggleBody body, CancellationToken ct) => svc.ToggleScheduleAsync(Actor, id, body.IsActive, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.DeleteScheduleAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/runs")]
    public Task<List<ScheduledReportRunView>> Runs(Guid companyId, Guid id, CancellationToken ct) => svc.ListScheduleRunsAsync(Actor, id, ct);

    [HttpPost("{id:guid}/run")]
    public Task<RunScheduleResult> RunNow(Guid companyId, Guid id, CancellationToken ct) => svc.RunScheduleNowAsync(Actor, id, ct);
}
