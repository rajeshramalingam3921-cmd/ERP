using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Services.Manufacturing;
using Rajex.Infrastructure.Services.Overview;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Api.Controllers;

/// <summary>3.8 Service entry sheets: the supplier's service work recorded against a purchase order, approved by someone else.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/service-entry-sheets")]
public class ServiceEntrySheetsController(ServiceEntrySheetService svc) : PurchasingControllerBase
{
    [HttpGet] public Task<IReadOnlyList<ServiceEntryView>> List(Guid companyId, [FromQuery] ServiceEntryStatus? status, [FromQuery] Guid? purchaseOrderId, CancellationToken ct) =>
        svc.ListAsync(Actor, status, purchaseOrderId, ct);
    [HttpGet("orders")] public Task<IReadOnlyList<ServiceOrder>> Orders(Guid companyId, CancellationToken ct) => svc.OrdersAsync(Actor, ct);
    [HttpGet("{id:guid}")] public Task<ServiceEntryView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<ServiceEntryView>> Create(Guid companyId, ServiceEntryInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<ServiceEntryView> Update(Guid companyId, Guid id, ServiceEntryInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<ServiceEntryView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<ServiceEntryView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<ServiceEntryView> Reject(Guid companyId, Guid id, ServiceEntryReasonInput b, CancellationToken ct) => svc.RejectAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<ServiceEntryView> Cancel(Guid companyId, Guid id, ServiceEntryReasonInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);
}

/// <summary>7.3 Operation start/stop clocks. Under the manufacturing routes so the production module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/manufacturing/clocks")]
public class OperationClocksController(OperationClockService svc) : PurchasingControllerBase
{
    [HttpGet] public Task<ClockBoard> List(Guid companyId, [FromQuery] ClockStatus? status, [FromQuery] Guid? orderId, CancellationToken ct) => svc.ListAsync(Actor, status, orderId, ct);
    [HttpGet("choices")] public Task<ClockChoices> Choices(Guid companyId, CancellationToken ct) => svc.ChoicesAsync(Actor, ct);
    [HttpPost] public async Task<ActionResult<ClockView>> Start(Guid companyId, ClockStartInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.StartAsync(Actor, b, ct));
    [HttpPost("{id:guid}/stop")] public Task<ClockView> Stop(Guid companyId, Guid id, ClockStopInput b, CancellationToken ct) => svc.StopAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<ClockView> Cancel(Guid companyId, Guid id, ClockCancelInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);
}

/// <summary>1.12 KPI dashboard of the signed-in person. Each KPI needs the permission of the overview it comes from.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/kpi-board")]
public class KpiBoardController(KpiDashboardService svc) : PurchasingControllerBase
{
    [HttpGet] public Task<KpiBoardView> Get(Guid companyId, [FromQuery] string? month, CancellationToken ct) => svc.GetAsync(Actor, month, ct);
    [HttpGet("catalogue")] public Task<IReadOnlyList<KpiCatalogueEntry>> Catalogue(Guid companyId, CancellationToken ct) => svc.CatalogueAsync(Actor, ct);
    [HttpPut] public Task<KpiBoardView> Save(Guid companyId, KpiBoardInput b, CancellationToken ct) => svc.SaveAsync(Actor, b, ct);
}
