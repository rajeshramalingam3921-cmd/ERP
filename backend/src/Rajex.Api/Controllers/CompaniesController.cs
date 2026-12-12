using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

[ApiController, Authorize]
[Route("api/v1/companies")]
public class CompaniesController(CompanyService companies, RajexDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<Company>> Create(CreateCompanyBody b, CancellationToken ct)
    {
        var c = await companies.CreateAsync(User.UserId()!.Value, new CreateCompanyRequest(b.Code, b.Name, b.LegalName, b.Gstin, b.Pan, b.StateCode,
            b.Address, b.FinancialYearStartMonth, b.FirstFinancialYearStart, b.RequireJournalApproval), ct);
        return CreatedAtAction(nameof(Get), new { companyId = c.Id }, c);
    }

    [HttpGet("{companyId:guid}"), CompanyAccess]
    public async Task<Company> Get(Guid companyId, CancellationToken ct)
    {
        HttpContext.GetActor().Require(Permissions.CompanyView);
        return await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId, ct);
    }

    [HttpPut("{companyId:guid}"), CompanyAccess]
    public Task<Company> Update(Guid companyId, UpdateCompanyBody b, CancellationToken ct) =>
        companies.UpdateAsync(HttpContext.GetActor(), new UpdateCompanyRequest(b.Name, b.LegalName, b.Gstin, b.Pan, b.StateCode, b.Address, b.RequireJournalApproval,
            b.RequirePurchaseApproval, b.RequirePaymentApproval, b.PurchasePriceTolerancePercent, b.RequireSalesOrderApproval,
            b.InventoryValuationMethod, b.RequireStockAdjustmentApproval, b.HardStockReservations), ct);

    [HttpGet("~/api/v1/permissions"), AllowAnonymous]
    public IEnumerable<object> PermissionCatalog() => Permissions.All.Select(p => new { code = p.Key, description = p.Value });
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class OrganizationController(MasterDataService master, FinancialYearService years) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("branches")]
    public Task<List<Branch>> Branches(Guid companyId, CancellationToken ct) { Actor.Require(Permissions.CompanyView); return master.BranchesAsync(Actor, ct); }

    [HttpPost("branches")]
    public Task<Branch> CreateBranch(Guid companyId, BranchBody b, CancellationToken ct) =>
        master.SaveBranchAsync(Actor, null, new BranchInput(b.Code, b.Name, b.Gstin, b.StateCode, b.Address, b.IsActive), ct);

    [HttpPut("branches/{id:guid}")]
    public Task<Branch> UpdateBranch(Guid companyId, Guid id, BranchBody b, CancellationToken ct) =>
        master.SaveBranchAsync(Actor, id, new BranchInput(b.Code, b.Name, b.Gstin, b.StateCode, b.Address, b.IsActive), ct);

    [HttpGet("departments")]
    public Task<List<Department>> Departments(Guid companyId, CancellationToken ct) { Actor.Require(Permissions.CompanyView); return master.DepartmentsAsync(companyId, ct); }

    [HttpPost("departments")]
    public Task<Department> CreateDepartment(Guid companyId, CodeNameBody b, CancellationToken ct) =>
        master.SaveDepartmentAsync(Actor, null, new DepartmentInput(b.Code, b.Name, b.IsActive), ct);

    [HttpPut("departments/{id:guid}")]
    public Task<Department> UpdateDepartment(Guid companyId, Guid id, CodeNameBody b, CancellationToken ct) =>
        master.SaveDepartmentAsync(Actor, id, new DepartmentInput(b.Code, b.Name, b.IsActive), ct);

    [HttpGet("financial-years")]
    public Task<List<FinancialYear>> FinancialYears(Guid companyId, CancellationToken ct) { Actor.Require(Permissions.CompanyView); return years.ListAsync(companyId, ct); }

    [HttpPost("financial-years")]
    public Task<FinancialYear> CreateFinancialYear(Guid companyId, FinancialYearBody b, CancellationToken ct) => years.CreateAsync(Actor, b.StartDate, b.EndDate, ct);

    [HttpPost("financial-years/{id:guid}/close")]
    public Task<FinancialYear> CloseYear(Guid companyId, Guid id, CancellationToken ct) => years.CloseYearAsync(Actor, id, ct);

    [HttpPost("periods/{id:guid}/close")]
    public Task<AccountingPeriod> ClosePeriod(Guid companyId, Guid id, CancellationToken ct) => years.SetPeriodStatusAsync(Actor, id, PeriodStatus.Closed, ct);

    [HttpPost("periods/{id:guid}/reopen")]
    public Task<AccountingPeriod> ReopenPeriod(Guid companyId, Guid id, CancellationToken ct) => years.SetPeriodStatusAsync(Actor, id, PeriodStatus.Open, ct);
}
