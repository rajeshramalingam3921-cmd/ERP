using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Maintenance;

namespace Rajex.Api.Controllers;

public record MaintenanceCostJournalResult(Guid JournalId, JournalStatus Status, decimal Amount, bool Replayed);

/// <summary>Maintenance cost to the ledger: completed work orders and their cost journals.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/maintenance")]
public class MaintenanceCostsController(MaintenanceCostService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("costs")]
    public Task<MaintenanceCostList> List(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, bool openOnly = false, CancellationToken ct = default) =>
        svc.ListAsync(Actor, from, to, branchId, openOnly, ct);

    /// <summary>Raises a draft journal for the work order's outside cost and labour. Send an Idempotency-Key header for safe retries.</summary>
    [HttpPost("work-orders/{id:guid}/cost-journal")]
    public async Task<ActionResult<MaintenanceCostJournalResult>> Raise(Guid companyId, Guid id, MaintenanceCostJournalInput b,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        if (idempotencyKey is { Length: > 100 }) throw new BusinessRuleException("idempotency.key_too_long", "Idempotency-Key must be at most 100 characters.");
        var r = await svc.RaiseJournalAsync(Actor, id, b, string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey, ct);
        var body = new MaintenanceCostJournalResult(r.Journal.Id, r.Journal.Status, r.Journal.TotalDebit, r.Replayed);
        if (r.Replayed) { Response.Headers["Idempotent-Replayed"] = "true"; return Ok(body); }
        return StatusCode(StatusCodes.Status201Created, body);
    }
}
