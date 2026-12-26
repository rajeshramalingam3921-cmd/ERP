using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Services.Tally;

namespace Rajex.Api.Controllers;

/// <summary>Confirm: the code of the company, typed by the user.</summary>
public record UndoBody(string? Confirm);

/// <summary>Takes over the books from a TallyPrime backup file: first a look at what it holds, then the import, which runs on after the answer.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/tally-xml/backup")]
public class TallyBackupController(TallyBackupService svc, TallyImportUndoService undo, TallyImportJobs jobs) : PurchasingControllerBase
{
    private const long BodyCeiling = AttachmentsController.BodyCeiling;

    [HttpPost("preview")]
    [RequestSizeLimit(BodyCeiling), RequestFormLimits(MultipartBodyLengthLimit = BodyCeiling)]
    public async Task<TallyBackupPreview> Preview(Guid companyId, IFormFile? file, CancellationToken ct)
    {
        TallyBackupService.Authorize(Actor);
        return await svc.PreviewAsync(Actor, await BytesAsync(file, ct), ct);
    }

    [HttpPost("import")]
    [RequestSizeLimit(BodyCeiling), RequestFormLimits(MultipartBodyLengthLimit = BodyCeiling)]
    public async Task<ActionResult<TallyImportStatus>> Import(Guid companyId, IFormFile? file, CancellationToken ct)
    {
        TallyBackupService.Authorize(Actor);
        return Accepted(jobs.Start(Actor, HttpContext, await BytesAsync(file, ct)));
    }

    [HttpGet("import")]
    public TallyImportStatus Status(Guid companyId) => jobs.Status(Actor);

    /// <summary>The import that can be undone; no content when there is none.</summary>
    [HttpGet("undo")]
    public Task<TallyUndoPreview?> UndoPreview(Guid companyId, CancellationToken ct) => undo.PreviewAsync(Actor, ct);

    [HttpPost("undo")]
    public async Task<TallyUndoResult> Undo(Guid companyId, UndoBody b, CancellationToken ct)
    {
        TallyImportUndoService.Authorize(Actor);
        jobs.Forget(companyId);
        return await undo.UndoAsync(Actor, b.Confirm, ct);
    }

    private static async Task<ReadOnlyMemory<byte>> BytesAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) throw new BusinessRuleException("attachment.file", "Choose a file to upload.");
        var bytes = new byte[file.Length];
        await using var s = file.OpenReadStream();
        await s.ReadExactlyAsync(bytes, ct);
        return bytes;
    }
}
