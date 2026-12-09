using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Attachments;

namespace Rajex.Api.Controllers;

/// <summary>Files attached to business documents. Permissions follow the document the file is attached to.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/attachments")]
public class AttachmentsController(AttachmentService svc) : ControllerBase
{
    /// <summary>Hard ceiling on the request body; the configured Attachments:MaxBytes (default 10 MB) is enforced by the service.</summary>
    public const long BodyCeiling = 32L * 1024 * 1024;

    private Actor Actor => HttpContext.GetActor();

    [HttpGet("storage")] public AttachmentStorageStatus Storage(Guid companyId) => svc.Status();

    [HttpGet]
    public Task<AttachmentList> List(Guid companyId, [FromQuery] string entityType, [FromQuery] Guid entityId, [FromQuery] bool includeRemoved = false) =>
        svc.ListAsync(Actor, entityType, entityId, includeRemoved);

    [HttpPost]
    [RequestSizeLimit(BodyCeiling), RequestFormLimits(MultipartBodyLengthLimit = BodyCeiling)]
    public async Task<ActionResult<AttachmentDto>> Upload(Guid companyId, [FromForm] string entityType, [FromForm] Guid entityId, IFormFile? file,
        [FromForm] string? description, CancellationToken ct)
    {
        if (file is null) throw new BusinessRuleException("attachment.file", "Choose a file to upload.");
        await using var stream = file.OpenReadStream();
        var dto = await svc.UploadAsync(Actor, entityType, entityId, file.FileName, stream, description, ct);
        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid companyId, Guid id, CancellationToken ct)
    {
        var d = await svc.DownloadAsync(Actor, id, ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(d.Content, d.ContentType, d.FileName);
    }

    public record RemoveRequest(string? Reason);

    [HttpPost("{id:guid}/remove")]
    public async Task<IActionResult> Remove(Guid companyId, Guid id, RemoveRequest req)
    {
        await svc.RemoveAsync(Actor, id, req.Reason);
        return NoContent();
    }
}
