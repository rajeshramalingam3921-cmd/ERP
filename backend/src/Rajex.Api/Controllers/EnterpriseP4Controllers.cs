using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Manufacturing;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/manufacturing")]
public class ShopFloorController(ShopFloorService svc) : PurchasingControllerBase
{
    [HttpGet("work-centres")] public Task<List<WorkCentreView>> WorkCentres(Guid companyId, CancellationToken ct) => svc.WorkCentresAsync(Actor, ct);
    [HttpPost("work-centres")] public Task<WorkCentreView> CreateWorkCentre(Guid companyId, WorkCentreInput b, CancellationToken ct) => svc.SaveWorkCentreAsync(Actor, null, b, ct);
    [HttpPut("work-centres/{id:guid}")] public Task<WorkCentreView> UpdateWorkCentre(Guid companyId, Guid id, WorkCentreInput b, CancellationToken ct) => svc.SaveWorkCentreAsync(Actor, id, b, ct);

    [HttpGet("boms/{bomId:guid}/routing")] public Task<RoutingView> Routing(Guid companyId, Guid bomId, CancellationToken ct) => svc.RoutingAsync(Actor, bomId, ct);
    [HttpPut("boms/{bomId:guid}/routing")] public Task<RoutingView> SaveRouting(Guid companyId, Guid bomId, RoutingInput b, CancellationToken ct) => svc.SaveRoutingAsync(Actor, bomId, b, ct);

    [HttpGet("orders/{orderId:guid}/confirmations")]
    public Task<List<ConfirmationView>> Confirmations(Guid companyId, Guid orderId, CancellationToken ct) => svc.ConfirmationsAsync(Actor, orderId, ct);

    [HttpPost("orders/{orderId:guid}/confirmations")]
    public async Task<ActionResult<ConfirmationView>> Confirm(Guid companyId, Guid orderId, ConfirmationInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.ConfirmAsync(Actor, orderId, b, Key(key), ct);
        return replayed ? Ok(v) : StatusCode(StatusCodes.Status201Created, v);
    }

    [HttpPost("confirmations/{id:guid}/cancel")]
    public Task<ConfirmationView> CancelConfirmation(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelConfirmationAsync(Actor, id, b.Reason, ct);

    [HttpGet("orders/{orderId:guid}/variance")]
    public Task<ProductionVarianceReport> Variance(Guid companyId, Guid orderId, CancellationToken ct) => svc.VarianceAsync(Actor, orderId, ct);

    [HttpGet("shop-floor")]
    public Task<ShopFloorReport> ShopFloor(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? branchId, CancellationToken ct) =>
        svc.PerformanceAsync(Actor, from, to, branchId, ct);
}
