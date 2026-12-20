using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Overview;

namespace Rajex.Api.Controllers;

/// <summary>Module overview dashboards for a month (yyyy-MM, default the current month). Read-only; each needs its module's view permission.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/overview")]
public class OverviewController(FinanceOverviewService finance, ProcurementOverviewService procurement, InventoryOverviewService inventory,
    SalesOverviewService sales) : ControllerBase
{
    private Rajex.Infrastructure.Services.Actor Actor => HttpContext.GetActor();

    [HttpGet("finance")] public Task<FinanceOverview> Finance(Guid companyId, [FromQuery] string? month, CancellationToken ct) => finance.GetAsync(Actor, month, ct);
    [HttpGet("procurement")] public Task<ProcurementOverview> Procurement(Guid companyId, [FromQuery] string? month, CancellationToken ct) => procurement.GetAsync(Actor, month, ct);
    [HttpGet("inventory")] public Task<InventoryOverview> Inventory(Guid companyId, [FromQuery] string? month, CancellationToken ct) => inventory.GetAsync(Actor, month, ct);
    [HttpGet("sales")] public Task<SalesOverview> Sales(Guid companyId, [FromQuery] string? month, CancellationToken ct) => sales.GetAsync(Actor, month, ct);
}

/// <summary>The production planning overview sits under the manufacturing routes so the production module switch applies to it.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/manufacturing/overview")]
public class ProductionOverviewController(ProductionOverviewService production) : ControllerBase
{
    [HttpGet] public Task<ProductionOverview> Get(Guid companyId, [FromQuery] string? month, CancellationToken ct) => production.GetAsync(HttpContext.GetActor(), month, ct);
}
