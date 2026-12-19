using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Accounting;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class AccountsController(MasterDataService master) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("accounts")]
    public Task<List<Account>> List(Guid companyId, CancellationToken ct) { Actor.Require(Permissions.AccountsView); return master.AccountsAsync(companyId, ct); }

    [HttpPost("accounts")]
    public Task<Account> Create(Guid companyId, AccountBody b, CancellationToken ct) => master.SaveAccountAsync(Actor, null, Map(b), ct);

    [HttpPut("accounts/{id:guid}")]
    public Task<Account> Update(Guid companyId, Guid id, AccountBody b, CancellationToken ct) => master.SaveAccountAsync(Actor, id, Map(b), ct);

    [HttpGet("cost-centres")]
    public Task<List<CostCentre>> CostCentres(Guid companyId, CancellationToken ct) { Actor.Require(Permissions.AccountsView); return master.CostCentresAsync(companyId, ct); }

    [HttpPost("cost-centres")]
    public Task<CostCentre> CreateCostCentre(Guid companyId, CostCentreBody b, CancellationToken ct) =>
        master.SaveCostCentreAsync(Actor, null, new CostCentreInput(b.Code, b.Name, b.IsProfitCentre, b.IsActive, b.ProfitCentreId), ct);

    [HttpPut("cost-centres/{id:guid}")]
    public Task<CostCentre> UpdateCostCentre(Guid companyId, Guid id, CostCentreBody b, CancellationToken ct) =>
        master.SaveCostCentreAsync(Actor, id, new CostCentreInput(b.Code, b.Name, b.IsProfitCentre, b.IsActive, b.ProfitCentreId), ct);

    private static AccountInput Map(AccountBody b) => new(b.Code, b.Name, b.Type, b.Subtype, b.ParentId, b.IsGroup, b.Description, b.IsActive, b.CashFlowCategory);
}
