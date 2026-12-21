using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Overview;

namespace Rajex.Api.Controllers;

/// <summary>HRMS dashboard. Read-only; needs hr.view (payroll figures need payroll.view).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/overview/hr")]
public class HrOverviewController(HrOverviewService svc) : ControllerBase
{
    [HttpGet] public Task<HrOverview> Get(Guid companyId, [FromQuery] string? month, CancellationToken ct) => svc.GetAsync(HttpContext.GetActor(), month, ct);
}

/// <summary>CRM dashboard, under the CRM routes so the CRM module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/crm/overview")]
public class CrmOverviewController(CrmOverviewService svc) : ControllerBase
{
    [HttpGet] public Task<CrmOverview> Get(Guid companyId, [FromQuery] string? month, CancellationToken ct) => svc.GetAsync(HttpContext.GetActor(), month, ct);
}

/// <summary>Project dashboard and timeline, under the project routes so the projects module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/projects/overview")]
public class ProjectOverviewController(ProjectOverviewService svc) : ControllerBase
{
    [HttpGet] public Task<ProjectOverview> Get(Guid companyId, CancellationToken ct) => svc.GetAsync(HttpContext.GetActor(), ct);
}
