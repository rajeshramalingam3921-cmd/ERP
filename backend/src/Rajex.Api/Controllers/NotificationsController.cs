using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Api.Controllers;

/// <summary>The signed-in user's notifications in one company, and their delivery settings (which apply to every company).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/notifications")]
public class NotificationsController(NotificationService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet]
    public Task<NotificationList> List(Guid companyId, [FromQuery] bool unreadOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default) => svc.ListAsync(Actor, unreadOnly, new PageRequest(page, pageSize), ct);

    [HttpGet("summary")] public Task<NotificationSummary> Summary(Guid companyId, CancellationToken ct) => svc.SummaryAsync(Actor, ct);

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.MarkReadAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(Guid companyId, CancellationToken ct) => Ok(new { marked = await svc.MarkAllReadAsync(Actor, ct) });

    [HttpGet("settings")] public Task<NotificationSettingsView> Settings(Guid companyId, CancellationToken ct) => svc.SettingsAsync(Actor, ct);
    [HttpPut("settings")]
    public Task<NotificationSettingsView> UpdateSettings(Guid companyId, NotificationSettingsInput b, CancellationToken ct) => svc.UpdateSettingsAsync(Actor, b, ct);
}
