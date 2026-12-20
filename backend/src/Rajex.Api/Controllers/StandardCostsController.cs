using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Services.Manufacturing;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/standard-costs")]
public class StandardCostsController(StandardCostService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<StandardCostView>> List(Guid companyId, [FromQuery] Guid? itemId, [FromQuery] StandardCostStatus? status, CancellationToken ct) =>
        svc.ListAsync(Actor, itemId, status, ct);

    [HttpGet("{id:guid}")] public Task<StandardCostView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost("roll-up")]
    public async Task<ActionResult<StandardCostView>> RollUp(Guid companyId, StandardCostRollUpInput b, CancellationToken ct)
    {
        var v = await svc.RollUpAsync(Actor, b, ct);
        return Created(nameof(Get), companyId, v.Id, v, false);
    }

    [HttpPost]
    public async Task<ActionResult<StandardCostView>> Create(Guid companyId, StandardCostManualInput b, CancellationToken ct)
    {
        var v = await svc.CreateManualAsync(Actor, b, ct);
        return Created(nameof(Get), companyId, v.Id, v, false);
    }

    [HttpPost("{id:guid}/release")] public Task<StandardCostView> Release(Guid companyId, Guid id, CancellationToken ct) => svc.ReleaseAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<StandardCostView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}
