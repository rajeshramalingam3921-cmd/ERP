using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Hr;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class EmployeesController(EmployeeService svc) : PurchasingControllerBase
{
    [HttpGet("designations")] public Task<List<DesignationView>> Designations(Guid companyId, CancellationToken ct) => svc.DesignationsAsync(Actor, ct);
    [HttpPost("designations")] public Task<DesignationView> CreateDesignation(Guid companyId, DesignationInput b, CancellationToken ct) => svc.SaveDesignationAsync(Actor, null, b, ct);
    [HttpPut("designations/{id:guid}")] public Task<DesignationView> UpdateDesignation(Guid companyId, Guid id, DesignationInput b, CancellationToken ct) => svc.SaveDesignationAsync(Actor, id, b, ct);

    [HttpGet("employees")]
    public Task<Paged<EmployeeView>> List(Guid companyId, [FromQuery] string? search, [FromQuery] EmployeeStatus? status, [FromQuery] Guid? branchId,
        [FromQuery] Guid? departmentId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, search, status, branchId, departmentId, new PageRequest(page, pageSize), ct);

    [HttpGet("employees/{id:guid}")] public Task<EmployeeView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);
    [HttpGet("employees/{id:guid}/history")] public Task<List<EmploymentEventView>> History(Guid companyId, Guid id, CancellationToken ct) => svc.EventsAsync(Actor, id, ct);

    [HttpPost("employees")]
    public async Task<ActionResult<EmployeeView>> Create(Guid companyId, EmployeeInput b, CancellationToken ct)
    {
        var v = await svc.SaveAsync(Actor, null, b, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = v.Id }, v);
    }

    [HttpPut("employees/{id:guid}")] public Task<EmployeeView> Update(Guid companyId, Guid id, EmployeeInput b, CancellationToken ct) => svc.SaveAsync(Actor, id, b, ct);
    [HttpPost("employees/{id:guid}/exit")] public Task<EmployeeView> Exit(Guid companyId, Guid id, ExitInput b, CancellationToken ct) => svc.ExitAsync(Actor, id, b, ct);
    [HttpPost("employees/{id:guid}/reinstate")] public Task<EmployeeView> Reinstate(Guid companyId, Guid id, ReinstateInput b, CancellationToken ct) => svc.ReinstateAsync(Actor, id, b, ct);
}
