using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Documents;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Documents;

namespace Rajex.Api.Controllers;

/// <summary>
/// Controlled Document Management System (Module 18) and PLM Engineering Drawings &amp; CAD Specifications (Module 15.4).
/// Upload endpoints accept JSON with base64 file payloads so standard auth/RBAC middleware executes uniformly;
/// downloads stream raw validated binaries with X-Content-Type-Options: nosniff and record immutable audit events.
/// </summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/documents")]
public class DocumentsController(DocumentManagementService svc) : ControllerBase
{
    /// <summary>Hard ceiling for base64-encoded JSON upload requests (comfortably holds a 10 MB binary payload).</summary>
    public const long BodyCeiling = 24L * 1024 * 1024;

    private Actor Actor => HttpContext.GetActor();

    [HttpGet]
    public Task<List<ControlledDocumentSummaryDto>> List(
        Guid companyId,
        [FromQuery] DocumentCategory? category = null,
        [FromQuery] ControlledDocumentStatus? status = null,
        [FromQuery] string? linkedEntityType = null,
        [FromQuery] Guid? linkedEntityId = null,
        [FromQuery] string? search = null,
        [FromQuery] int? expiringWithinDays = null,
        CancellationToken ct = default) =>
        svc.ListAsync(Actor, category, status, linkedEntityType, linkedEntityId, search, expiringWithinDays, ct);

    [HttpGet("expiring")]
    public Task<List<ControlledDocumentSummaryDto>> Expiring(Guid companyId, [FromQuery] int days = 30, CancellationToken ct = default) =>
        svc.ListExpiringAsync(Actor, days, ct);

    [HttpGet("{id:guid}")]
    public Task<ControlledDocumentDetailDto> Get(Guid companyId, Guid id, CancellationToken ct = default) =>
        svc.GetAsync(Actor, id, ct);

    [HttpPost]
    [RequestSizeLimit(BodyCeiling)]
    public async Task<ActionResult<ControlledDocumentDetailDto>> Create(Guid companyId, [FromBody] CreateDocumentInput input, CancellationToken ct = default)
    {
        var dto = await svc.CreateAsync(Actor, input, ct);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPost("{id:guid}/versions")]
    [RequestSizeLimit(BodyCeiling)]
    public async Task<ActionResult<ControlledDocumentDetailDto>> UploadVersion(Guid companyId, Guid id, [FromBody] NewVersionInput input, CancellationToken ct = default)
    {
        var dto = await svc.UploadNewVersionAsync(Actor, id, input, ct);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpPost("{id:guid}/checkout")]
    public Task<ControlledDocumentDetailDto> CheckOut(Guid companyId, Guid id, CancellationToken ct = default) =>
        svc.CheckOutAsync(Actor, id, ct);

    [HttpPost("{id:guid}/cancel-checkout")]
    public Task<ControlledDocumentDetailDto> CancelCheckOut(Guid companyId, Guid id, CancellationToken ct = default) =>
        svc.CheckInCancelAsync(Actor, id, ct);

    [HttpPost("{id:guid}/submit")]
    public Task<ControlledDocumentDetailDto> Submit(Guid companyId, Guid id, CancellationToken ct = default) =>
        svc.SubmitForReviewAsync(Actor, id, ct);

    [HttpPost("{id:guid}/approve")]
    public Task<ControlledDocumentDetailDto> Approve(Guid companyId, Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DocumentActionNotes? body = null, CancellationToken ct = default) =>
        svc.ApproveAndPublishAsync(Actor, id, body?.Notes, ct);

    [HttpPost("{id:guid}/reject")]
    public Task<ControlledDocumentDetailDto> Reject(Guid companyId, Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DocumentActionNotes? body = null, CancellationToken ct = default) =>
        svc.RejectAsync(Actor, id, body?.Notes, ct);

    [HttpPost("{id:guid}/versions/{versionNo:int}/restore")]
    public Task<ControlledDocumentDetailDto> RestoreVersion(Guid companyId, Guid id, int versionNo, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DocumentActionNotes? body = null, CancellationToken ct = default) =>
        svc.RestoreVersionAsync(Actor, id, versionNo, body?.Notes, ct);

    [HttpPost("{id:guid}/archive")]
    public Task<ControlledDocumentDetailDto> Archive(Guid companyId, Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DocumentActionNotes? body = null, CancellationToken ct = default) =>
        svc.ArchiveAsync(Actor, id, body?.Notes, ct);

    [HttpGet("{id:guid}/versions/{versionNo:int}/download")]
    public async Task<IActionResult> Download(Guid companyId, Guid id, int versionNo, CancellationToken ct = default)
    {
        var d = await svc.DownloadVersionAsync(Actor, id, versionNo, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(d.Content, d.ContentType, d.FileName);
    }
}
