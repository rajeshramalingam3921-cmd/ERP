using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>Budgets and budget-versus-actual. Add ?format=csv to the report to download it.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class BudgetsController(BudgetService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("budgets")]
    public Task<List<BudgetSummary>> List(Guid companyId, [FromQuery] Guid? financialYearId, CancellationToken ct) => svc.ListAsync(Actor, financialYearId, ct);

    [HttpGet("budgets/{id:guid}")] public Task<BudgetView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost("budgets")]
    public async Task<ActionResult<BudgetView>> Create(Guid companyId, BudgetInput b, CancellationToken ct)
    {
        var v = await svc.CreateAsync(Actor, b, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = v.Summary.Id }, v);
    }

    [HttpPut("budgets/{id:guid}")] public Task<BudgetView> Update(Guid companyId, Guid id, BudgetUpdateInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);

    [HttpDelete("budgets/{id:guid}")]
    public async Task<IActionResult> Delete(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.DeleteAsync(Actor, id, ct);
        return NoContent();
    }

    [HttpPost("budgets/{id:guid}/submit")] public Task<BudgetView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("budgets/{id:guid}/approve")] public Task<BudgetView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("budgets/{id:guid}/reject")] public Task<BudgetView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("budgets/{id:guid}/revise")] public Task<BudgetView> Revise(Guid companyId, Guid id, CancellationToken ct) => svc.ReviseAsync(Actor, id, ct);

    [HttpGet("reports/budget-vs-actual")]
    public async Task<IActionResult> VersusActual(Guid companyId, Guid financialYearId, DateOnly? from, DateOnly? to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await svc.VersusActualAsync(Actor, financialYearId, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"budget-vs-actual_{r.FinancialYear}_{r.From:yyyyMM}_{r.To:yyyyMM}", "Budget vs actual", $"{r.FinancialYear} · {r.From:MMM yyyy} to {r.To:MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Type", "Code", "Account", "Budget", "Actual", "Variance", "Variance %", "Favourable"],
            r.Rows.Select(x => new object[] { x.Type, x.Code, x.Name, x.Budget, x.Actual, x.Variance, x.VariancePercent?.ToString() ?? "", x.Favourable ? "Yes" : "No" })
             .Append(["", "", "Total income", r.IncomeBudget, r.IncomeActual, r.IncomeActual - r.IncomeBudget, "", ""])
             .Append(["", "", "Total expenses", r.ExpenseBudget, r.ExpenseActual, r.ExpenseActual - r.ExpenseBudget, "", ""])
             .Append(["", "", "Net profit", r.NetBudget, r.NetActual, r.NetActual - r.NetBudget, "", ""]));
    }
}
