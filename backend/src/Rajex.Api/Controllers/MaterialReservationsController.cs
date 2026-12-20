using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Api.Controllers;

/// <summary>Hard stock reservations for production orders and maintenance work orders.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class MaterialReservationsController(MaterialReservationService svc) : PurchasingControllerBase
{
    [HttpGet("material-reservations")]
    public Task<IReadOnlyList<MaterialReservationView>> List(Guid companyId, [FromQuery] Guid? sourceId, [FromQuery] Guid? itemId, [FromQuery] bool openOnly = false,
        CancellationToken ct = default) => svc.ListAsync(Actor, sourceId, itemId, openOnly, ct);

    [HttpPost("manufacturing/orders/{id:guid}/reserve")]
    public Task<MaterialReservationResult> ReserveProduction(Guid companyId, Guid id, CancellationToken ct) => svc.ReserveProductionAsync(Actor, id, ct);

    [HttpPut("maintenance/work-orders/{id:guid}/reservations")]
    public Task<MaterialReservationResult> ReserveWorkOrder(Guid companyId, Guid id, WorkOrderReservationInput b, CancellationToken ct) =>
        svc.ReserveWorkOrderAsync(Actor, id, b, ct);

    [HttpPost("material-reservations/{sourceId:guid}/release")]
    public Task<IReadOnlyList<MaterialReservationView>> Release(Guid companyId, Guid sourceId, MaterialReservationReleaseBody b, CancellationToken ct) =>
        svc.ReleaseAsync(Actor, sourceId, b.Reason, ct);
}
