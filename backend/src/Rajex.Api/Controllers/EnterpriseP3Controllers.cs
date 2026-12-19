using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/purchase-contracts")]
public class PurchaseContractsController(PurchaseContractService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<PurchaseContractView>> List(Guid companyId, [FromQuery] PurchaseContractStatus? status, [FromQuery] Guid? supplierId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, supplierId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<PurchaseContractView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<PurchaseContractView>> Create(Guid companyId, PurchaseContractInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<PurchaseContractView> Update(Guid companyId, Guid id, PurchaseContractInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<PurchaseContractView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<PurchaseContractView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<PurchaseContractView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/close")] public Task<PurchaseContractView> Close(Guid companyId, Guid id, CancellationToken ct) => svc.CloseAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<PurchaseContractView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}
