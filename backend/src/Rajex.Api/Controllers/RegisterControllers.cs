using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Services.Maintenance;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Api.Controllers;

/// <summary>Customer returns register (5.8): sales-return credit notes and their lines for a period. Read-only; sales.view.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sales-returns")]
public class SalesReturnsController(SalesReturnRegisterService register) : ControllerBase
{
    [HttpGet]
    public Task<SalesReturnRegister> Get(Guid companyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? customerId, CancellationToken ct) =>
        register.GetAsync(HttpContext.GetActor(), from, to, customerId, ct);
}

/// <summary>Maintenance registers (9.6 spare parts, 9.9 work-order history). Read-only; maintenance.view; under the maintenance module switch.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/maintenance/registers")]
public class MaintenanceRegistersController(MaintenanceRegisterService registers) : ControllerBase
{
    [HttpGet("spares")]
    public Task<SparePartRegister> Spares(Guid companyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        registers.SparesAsync(HttpContext.GetActor(), from, to, ct);

    [HttpGet("history")]
    public Task<WorkOrderHistory> History(Guid companyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? equipmentId,
        [FromQuery] MaintenanceType? type, CancellationToken ct) => registers.HistoryAsync(HttpContext.GetActor(), from, to, equipmentId, type, ct);
}
