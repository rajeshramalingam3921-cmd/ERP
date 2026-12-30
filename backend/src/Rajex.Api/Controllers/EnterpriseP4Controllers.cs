using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Manufacturing;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/manufacturing")]
public class ShopFloorController(ShopFloorService svc) : PurchasingControllerBase
{
    [HttpGet("work-centres")] public Task<List<WorkCentreView>> WorkCentres(Guid companyId, CancellationToken ct) => svc.WorkCentresAsync(Actor, ct);
    [HttpPost("work-centres")] public Task<WorkCentreView> CreateWorkCentre(Guid companyId, WorkCentreInput b, CancellationToken ct) => svc.SaveWorkCentreAsync(Actor, null, b, ct);
    [HttpPut("work-centres/{id:guid}")] public Task<WorkCentreView> UpdateWorkCentre(Guid companyId, Guid id, WorkCentreInput b, CancellationToken ct) => svc.SaveWorkCentreAsync(Actor, id, b, ct);

    [HttpGet("boms/{bomId:guid}/routing")] public Task<RoutingView> Routing(Guid companyId, Guid bomId, CancellationToken ct) => svc.RoutingAsync(Actor, bomId, ct);
    [HttpPut("boms/{bomId:guid}/routing")] public Task<RoutingView> SaveRouting(Guid companyId, Guid bomId, RoutingInput b, CancellationToken ct) => svc.SaveRoutingAsync(Actor, bomId, b, ct);

    [HttpGet("orders/{orderId:guid}/confirmations")]
    public Task<List<ConfirmationView>> Confirmations(Guid companyId, Guid orderId, CancellationToken ct) => svc.ConfirmationsAsync(Actor, orderId, ct);

    [HttpPost("orders/{orderId:guid}/confirmations")]
    public async Task<ActionResult<ConfirmationView>> Confirm(Guid companyId, Guid orderId, ConfirmationInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.ConfirmAsync(Actor, orderId, b, Key(key), ct);
        return replayed ? Ok(v) : StatusCode(StatusCodes.Status201Created, v);
    }

    [HttpPost("confirmations/{id:guid}/cancel")]
    public Task<ConfirmationView> CancelConfirmation(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelConfirmationAsync(Actor, id, b.Reason, ct);

    [HttpGet("orders/{orderId:guid}/variance")]
    public Task<ProductionVarianceReport> Variance(Guid companyId, Guid orderId, CancellationToken ct) => svc.VarianceAsync(Actor, orderId, ct);

    [HttpGet("shop-floor")]
    public Task<ShopFloorReport> ShopFloor(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? branchId, CancellationToken ct) =>
        svc.PerformanceAsync(Actor, from, to, branchId, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/quality")]
public class QualityController(Rajex.Infrastructure.Services.Quality.QualityService svc) : PurchasingControllerBase
{
    [HttpGet("plans/{itemId:guid}")] public Task<Rajex.Infrastructure.Services.Quality.InspectionPlanView> Plan(Guid companyId, Guid itemId, CancellationToken ct) => svc.PlanAsync(Actor, itemId, ct);
    [HttpPut("plans/{itemId:guid}")]
    public Task<Rajex.Infrastructure.Services.Quality.InspectionPlanView> SavePlan(Guid companyId, Guid itemId, Rajex.Infrastructure.Services.Quality.InspectionPlanInput b, CancellationToken ct) =>
        svc.SavePlanAsync(Actor, itemId, b, ct);

    [HttpGet("lots")]
    public Task<Paged<Rajex.Infrastructure.Services.Quality.InspectionLotView>> Lots(Guid companyId, [FromQuery] Rajex.Domain.Quality.InspectionStatus? status, [FromQuery] Guid? itemId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) => svc.LotsAsync(Actor, status, itemId, new PageRequest(page, pageSize), ct);
    [HttpGet("lots/{id:guid}")] public Task<Rajex.Infrastructure.Services.Quality.InspectionLotView> Lot(Guid companyId, Guid id, CancellationToken ct) => svc.LotAsync(Actor, id, ct);
    [HttpPost("lots")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Quality.InspectionLotView>> CreateLot(Guid companyId, Rajex.Infrastructure.Services.Quality.InspectionLotInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateLotAsync(Actor, b, Key(key), ct);
        return Created(nameof(Lot), companyId, v.Id, v, replayed);
    }
    [HttpPut("lots/{id:guid}/results")]
    public Task<Rajex.Infrastructure.Services.Quality.InspectionLotView> Results(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.ResultsInput b, CancellationToken ct) =>
        svc.RecordResultsAsync(Actor, id, b, ct);
    [HttpPost("lots/{id:guid}/decision")]
    public Task<Rajex.Infrastructure.Services.Quality.InspectionLotView> Decide(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.DecisionInput b, CancellationToken ct) =>
        svc.DecideAsync(Actor, id, b, ct);
    [HttpPost("lots/{id:guid}/release-blocked")]
    public Task<Rajex.Infrastructure.Services.Quality.InspectionLotView> ReleaseBlocked(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.ReleaseBlockedInput b, CancellationToken ct) =>
        svc.ReleaseBlockedAsync(Actor, id, b, ct);

    [HttpGet("ncrs")] public Task<List<Rajex.Infrastructure.Services.Quality.NcrView>> Ncrs(Guid companyId, [FromQuery] Rajex.Domain.Quality.NcrStatus? status, CancellationToken ct) => svc.NcrsAsync(Actor, status, ct);
    [HttpGet("ncrs/{id:guid}")] public Task<Rajex.Infrastructure.Services.Quality.NcrView> Ncr(Guid companyId, Guid id, CancellationToken ct) => svc.NcrAsync(Actor, id, ct);
    [HttpPost("ncrs")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Quality.NcrView>> CreateNcr(Guid companyId, Rajex.Infrastructure.Services.Quality.NcrInput b, CancellationToken ct)
    {
        var v = await svc.CreateNcrAsync(Actor, b, ct);
        return Created(nameof(Ncr), companyId, v.Id, v, false);
    }
    [HttpPut("ncrs/{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Quality.NcrView> UpdateNcr(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.NcrUpdateInput b, CancellationToken ct) => svc.UpdateNcrAsync(Actor, id, b, ct);
    [HttpPost("ncrs/{id:guid}/actions")]
    public Task<Rajex.Infrastructure.Services.Quality.NcrView> AddAction(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.CapaInput b, CancellationToken ct) => svc.AddActionAsync(Actor, id, b, ct);
    [HttpPost("ncrs/{id:guid}/actions/{actionId:guid}/complete")]
    public Task<Rajex.Infrastructure.Services.Quality.NcrView> CompleteAction(Guid companyId, Guid id, Guid actionId, Rajex.Infrastructure.Services.Quality.CapaDoneInput b, CancellationToken ct) =>
        svc.CompleteActionAsync(Actor, id, actionId, b, ct);
    [HttpPost("ncrs/{id:guid}/close")]
    public Task<Rajex.Infrastructure.Services.Quality.NcrView> CloseNcr(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.CloseNcrInput b, CancellationToken ct) => svc.CloseNcrAsync(Actor, id, b, ct);
    [HttpPost("ncrs/{id:guid}/cancel")]
    public Task<Rajex.Infrastructure.Services.Quality.NcrView> CancelNcr(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelNcrAsync(Actor, id, b.Reason, ct);

    [HttpGet("gauges")] public Task<List<Rajex.Infrastructure.Services.Quality.GaugeView>> Gauges(Guid companyId, CancellationToken ct) => svc.GaugesAsync(Actor, ct);
    [HttpPost("gauges")] public Task<Rajex.Infrastructure.Services.Quality.GaugeView> CreateGauge(Guid companyId, Rajex.Infrastructure.Services.Quality.GaugeInput b, CancellationToken ct) => svc.SaveGaugeAsync(Actor, null, b, ct);
    [HttpPut("gauges/{id:guid}")] public Task<Rajex.Infrastructure.Services.Quality.GaugeView> UpdateGauge(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.GaugeInput b, CancellationToken ct) => svc.SaveGaugeAsync(Actor, id, b, ct);
    [HttpPost("gauges/{id:guid}/calibrations")]
    public Task<Rajex.Infrastructure.Services.Quality.GaugeView> Calibrate(Guid companyId, Guid id, Rajex.Infrastructure.Services.Quality.CalibrationInput b, CancellationToken ct) => svc.CalibrateAsync(Actor, id, b, ct);

    [HttpGet("summary")]
    public Task<Rajex.Infrastructure.Services.Quality.QualitySummary> Summary(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) => svc.SummaryAsync(Actor, from, to, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/maintenance")]
public class MaintenanceController(Rajex.Infrastructure.Services.Maintenance.MaintenanceService svc) : PurchasingControllerBase
{
    [HttpGet("equipment")] public Task<List<Rajex.Infrastructure.Services.Maintenance.EquipmentView>> Equipment(Guid companyId, CancellationToken ct) => svc.EquipmentAsync(Actor, ct);
    [HttpPost("equipment")]
    public Task<Rajex.Infrastructure.Services.Maintenance.EquipmentView> CreateEquipment(Guid companyId, Rajex.Infrastructure.Services.Maintenance.EquipmentInput b, CancellationToken ct) =>
        svc.SaveEquipmentAsync(Actor, null, b, ct);
    [HttpPut("equipment/{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Maintenance.EquipmentView> UpdateEquipment(Guid companyId, Guid id, Rajex.Infrastructure.Services.Maintenance.EquipmentInput b, CancellationToken ct) =>
        svc.SaveEquipmentAsync(Actor, id, b, ct);

    [HttpGet("plans")] public Task<List<Rajex.Infrastructure.Services.Maintenance.PlanView>> Plans(Guid companyId, [FromQuery] Guid? equipmentId, CancellationToken ct) => svc.PlansAsync(Actor, equipmentId, ct);
    [HttpPost("plans")]
    public Task<Rajex.Infrastructure.Services.Maintenance.PlanView> CreatePlan(Guid companyId, Rajex.Infrastructure.Services.Maintenance.PlanInput b, CancellationToken ct) => svc.SavePlanAsync(Actor, null, b, ct);
    [HttpPut("plans/{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Maintenance.PlanView> UpdatePlan(Guid companyId, Guid id, Rajex.Infrastructure.Services.Maintenance.PlanInput b, CancellationToken ct) => svc.SavePlanAsync(Actor, id, b, ct);
    [HttpPost("plans/generate")]
    public Task<Rajex.Infrastructure.Services.Maintenance.GenerateResult> Generate(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] int lookAheadDays = 0, CancellationToken ct = default) =>
        svc.GenerateDueAsync(Actor, asOf ?? CompanyClock.Today, lookAheadDays, ct);

    [HttpGet("work-orders")]
    public Task<Paged<Rajex.Infrastructure.Services.Maintenance.WorkOrderView>> WorkOrders(Guid companyId, [FromQuery] Rajex.Domain.Maintenance.MaintenanceStatus? status, [FromQuery] Guid? equipmentId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) => svc.WorkOrdersAsync(Actor, status, equipmentId, new PageRequest(page, pageSize), ct);
    [HttpGet("work-orders/{id:guid}")] public Task<Rajex.Infrastructure.Services.Maintenance.WorkOrderView> WorkOrder(Guid companyId, Guid id, CancellationToken ct) => svc.WorkOrderAsync(Actor, id, ct);
    [HttpPost("work-orders")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Maintenance.WorkOrderView>> CreateWorkOrder(Guid companyId, Rajex.Infrastructure.Services.Maintenance.WorkOrderInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateWorkOrderAsync(Actor, b, Key(key), ct);
        return Created(nameof(WorkOrder), companyId, v.Id, v, replayed);
    }
    [HttpPost("work-orders/{id:guid}/start")] public Task<Rajex.Infrastructure.Services.Maintenance.WorkOrderView> Start(Guid companyId, Guid id, CancellationToken ct) => svc.StartAsync(Actor, id, ct);
    [HttpPost("work-orders/{id:guid}/complete")]
    public Task<Rajex.Infrastructure.Services.Maintenance.WorkOrderView> Complete(Guid companyId, Guid id, Rajex.Infrastructure.Services.Maintenance.WorkOrderCompleteInput b, CancellationToken ct) =>
        svc.CompleteAsync(Actor, id, b, ct);
    [HttpPost("work-orders/{id:guid}/cancel")]
    public Task<Rajex.Infrastructure.Services.Maintenance.WorkOrderView> Cancel(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);

    [HttpGet("report")]
    public Task<Rajex.Infrastructure.Services.Maintenance.MaintenanceReport> Report(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        svc.ReportAsync(Actor, from, to, ct);
}
