using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services.Manufacturing;

namespace Rajex.Api.Controllers;

/// <summary>Work-centre capacity planning and production scheduling (PP module).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/manufacturing/capacity-plan")]
public class CapacityPlanningController(CapacityPlanningService svc) : PurchasingControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Plan(
        Guid companyId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid? branchId,
        [FromQuery] Guid? workCentreId,
        [FromQuery] bool includeDrafts = false,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var today = CompanyClock.Today;
        var start = from ?? today;
        var end = to ?? start.AddDays(13);
        var report = await svc.PlanAsync(Actor, start, end, branchId, workCentreId, includeDrafts, ct);

        if (!CsvExport.IsCsv(format)) return Ok(report);

        return CsvExport.File(
            this,
            $"capacity-plan_{report.From:yyyyMMdd}_{report.To:yyyyMMdd}.csv",
            [
                "Date", "Work Centre", "Available Minutes", "Scheduled Minutes", "Utilisation %", "Overloaded",
                "Order #", "Item Code", "Item Name", "Status", "On Hold", "Op Seq", "Operation", "Remaining Minutes"
            ],
            report.DailyLoad.SelectMany(b => b.Orders.Select(o => new object?[]
            {
                b.Date,
                b.WorkCentreCode,
                b.AvailableMinutes,
                b.ScheduledMinutes,
                b.UtilisationPercent,
                b.IsOverloaded ? "Yes" : "No",
                o.OrderNumber ?? "(Draft)",
                o.FinishedItemCode,
                o.FinishedItemName,
                o.Status,
                o.OnHold ? "Yes" : "No",
                o.OperationSequence,
                o.OperationDescription,
                o.RemainingMinutes,
            })));
    }
}
