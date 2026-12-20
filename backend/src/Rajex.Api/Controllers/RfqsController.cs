using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Api.Controllers;

/// <summary>Requests for quotation with technical and commercial evaluation.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/rfqs")]
public class RfqsController(RfqService svc) : PurchasingControllerBase
{
    [HttpGet] public Task<IReadOnlyList<RfqView>> List(Guid companyId, [FromQuery] RfqStatus? status, CancellationToken ct) => svc.ListAsync(Actor, status, ct);
    [HttpGet("{id:guid}")] public Task<RfqView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<RfqView>> Create(Guid companyId, RfqInput b, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(idempotencyKey), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<RfqView> Update(Guid companyId, Guid id, RfqInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/issue")] public Task<RfqView> Issue(Guid companyId, Guid id, CancellationToken ct) => svc.IssueAsync(Actor, id, ct);
    [HttpGet("{id:guid}/evaluation")] public Task<RfqEvaluation> Evaluation(Guid companyId, Guid id, CancellationToken ct) => svc.EvaluateAsync(Actor, id, ct);
    [HttpPut("{id:guid}/evaluation")] public Task<RfqEvaluation> Score(Guid companyId, Guid id, RfqEvaluationInput b, CancellationToken ct) => svc.ScoreAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/award")] public Task<RfqView> Award(Guid companyId, Guid id, RfqAwardInput b, CancellationToken ct) => svc.AwardAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<RfqView> Cancel(Guid companyId, Guid id, RfqCancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);
}
