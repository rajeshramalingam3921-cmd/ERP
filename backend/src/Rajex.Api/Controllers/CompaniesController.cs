using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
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

    public record ModuleSwitchBody(IReadOnlyList<string> Disabled);
    public record ModuleSwitchView(string Code, string Name, bool Enabled);

    /// <summary>Optional modules and whether each is on for this company.</summary>
    [HttpGet("{companyId:guid}/modules"), CompanyAccess]
    public async Task<IEnumerable<ModuleSwitchView>> Modules(Guid companyId, CancellationToken ct)
    {
        HttpContext.GetActor().Require(Permissions.CompanyView);
        var off = ModuleSwitches.Parse(await db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => c.DisabledModules).FirstAsync(ct));
        return ModuleSwitches.Optional.Select(m => new ModuleSwitchView(m.Code, m.Name, !off.Contains(m.Code)));
    }

    /// <summary>Switches optional modules off or back on. Data is kept; a module switched back on shows it again.</summary>
    [HttpPut("{companyId:guid}/modules"), CompanyAccess]
    public async Task<IEnumerable<ModuleSwitchView>> SetModules(Guid companyId, ModuleSwitchBody b, CancellationToken ct, [FromServices] AuditWriter audit)
    {
        var actor = HttpContext.GetActor();
        actor.Require(Permissions.CompanyManage);
        var requested = (b.Disabled ?? []).Select(x => x.Trim().ToUpperInvariant()).Distinct().ToList();
        if (requested.FirstOrDefault(x => ModuleSwitches.Optional.All(m => m.Code != x)) is { } unknown)
            throw new BusinessRuleException("modules.unknown", $"'{unknown}' is not an optional module; core modules cannot be switched off.");
        var company = await db.Companies.FirstAsync(c => c.Id == companyId, ct);
        var before = company.DisabledModules;
        company.DisabledModules = string.Join(',', ModuleSwitches.Optional.Select(m => m.Code).Where(requested.Contains));
        audit.Add(companyId, "company.modules", nameof(Company), companyId, new { before, after = company.DisabledModules });
        await db.SaveChangesAsync(ct);
        var off = ModuleSwitches.Parse(company.DisabledModules);
        return ModuleSwitches.Optional.Select(m => new ModuleSwitchView(m.Code, m.Name, !off.Contains(m.Code)));
    }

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
