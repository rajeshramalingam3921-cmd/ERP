using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>Open-item reconciliation of balance-sheet ledgers (suspense, clearing, advances, deposits).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/gl-clearings")]
public class GlClearingsController(GlClearingService svc) : PurchasingControllerBase
{
    [HttpGet("open-items")]
    public async Task<IActionResult> OpenItems(Guid companyId, Guid accountId, DateOnly asOf, string? format = null, CancellationToken ct = default)
    {
        var r = await svc.OpenItemsAsync(Actor, accountId, asOf, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"open-items_{r.AccountCode}_{asOf:yyyyMMdd}", $"Open items · {r.AccountCode} {r.AccountName}", $"As of {asOf:dd MMM yyyy}",
            ["Date", "Journal", "Narration", "Reference", "Debit", "Credit", "Age (days)"],
            r.Items.Select(i => new object?[] { i.Date.ToString("yyyy-MM-dd"), i.JournalNumber, i.Narration, i.Reference, i.Debit, i.Credit, i.AgeDays })
                .Append(["", "", "Open items", "", r.OpenDebit, r.OpenCredit, null])
                .Append(["", "", "Account balance (Dr − Cr)", "", r.Balance, null, null]));
    }

    [HttpGet("suggestions")]
    public Task<IReadOnlyList<GlClearingSuggestion>> Suggestions(Guid companyId, Guid accountId, DateOnly asOf, CancellationToken ct) =>
        svc.SuggestAsync(Actor, accountId, asOf, ct);

    [HttpGet]
    public Task<IReadOnlyList<GlClearingView>> List(Guid companyId, [FromQuery] Guid? accountId, CancellationToken ct) => svc.ListAsync(Actor, accountId, ct);

    [HttpGet("{id:guid}")] public Task<GlClearingView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<GlClearingView>> Clear(Guid companyId, GlClearingInput b, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var (v, replayed) = await svc.ClearAsync(Actor, b, Key(idempotencyKey), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPost("{id:guid}/reverse")]
    public Task<GlClearingView> Reverse(Guid companyId, Guid id, GlClearingReverseBody b, CancellationToken ct) => svc.ReverseAsync(Actor, id, b.Reason, ct);
}
