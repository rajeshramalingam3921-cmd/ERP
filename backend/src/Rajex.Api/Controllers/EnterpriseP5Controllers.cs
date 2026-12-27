using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Hr;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/workforce")]
public class WorkforceController(WorkforceService svc) : PurchasingControllerBase
{
    [HttpGet("shifts")] public Task<List<ShiftView>> Shifts(Guid companyId, CancellationToken ct) => svc.ShiftsAsync(Actor, ct);
    [HttpPost("shifts")] public Task<ShiftView> CreateShift(Guid companyId, ShiftInput b, CancellationToken ct) => svc.SaveShiftAsync(Actor, null, b, ct);
    [HttpPut("shifts/{id:guid}")] public Task<ShiftView> UpdateShift(Guid companyId, Guid id, ShiftInput b, CancellationToken ct) => svc.SaveShiftAsync(Actor, id, b, ct);
    [HttpGet("roster")] public Task<RosterView> Roster(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) => svc.RosterAsync(Actor, from, to, ct);
    [HttpPost("shift-assignments")] public Task<ShiftAssignmentView> Assign(Guid companyId, ShiftAssignInput b, CancellationToken ct) => svc.AssignShiftAsync(Actor, b, ct);

    [HttpGet("employees/{employeeId:guid}/cost-rates")] public Task<List<CostRateView>> Rates(Guid companyId, Guid employeeId, CancellationToken ct) => svc.CostRatesAsync(Actor, employeeId, ct);
    [HttpPost("employees/{employeeId:guid}/cost-rates")]
    public Task<List<CostRateView>> AddRate(Guid companyId, Guid employeeId, CostRateInput b, CancellationToken ct) => svc.AddCostRateAsync(Actor, employeeId, b, ct);

    [HttpGet("bookable-projects")] public Task<List<BookableProject>> Bookable(Guid companyId, CancellationToken ct) => svc.BookableAsync(Actor, ct);
    [HttpGet("timesheets")]
    public Task<List<TimesheetView>> Timesheets(Guid companyId, [FromQuery] DateOnly? weekStart, [FromQuery] TimesheetStatus? status, [FromQuery] Guid? employeeId, CancellationToken ct) =>
        svc.TimesheetsAsync(Actor, weekStart, status, employeeId, ct);
    [HttpGet("timesheets/{id:guid}")] public Task<TimesheetView> Timesheet(Guid companyId, Guid id, CancellationToken ct) => svc.TimesheetAsync(Actor, id, ct);
    [HttpPut("timesheets")] public Task<TimesheetView> SaveTimesheet(Guid companyId, TimesheetInput b, CancellationToken ct) => svc.SaveTimesheetAsync(Actor, b, ct);
    [HttpPost("timesheets/{id:guid}/submit")] public Task<TimesheetView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("timesheets/{id:guid}/approve")] public Task<TimesheetView> Approve(Guid companyId, Guid id, DecisionBody b, CancellationToken ct) => svc.DecideAsync(Actor, id, true, b.Note, ct);
    [HttpPost("timesheets/{id:guid}/reject")] public Task<TimesheetView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.DecideAsync(Actor, id, false, b.Reason, ct);

    [HttpGet("courses")] public Task<List<CourseView>> Courses(Guid companyId, CancellationToken ct) => svc.CoursesAsync(Actor, ct);
    [HttpPost("courses")] public Task<CourseView> CreateCourse(Guid companyId, CourseInput b, CancellationToken ct) => svc.SaveCourseAsync(Actor, null, b, ct);
    [HttpPut("courses/{id:guid}")] public Task<CourseView> UpdateCourse(Guid companyId, Guid id, CourseInput b, CancellationToken ct) => svc.SaveCourseAsync(Actor, id, b, ct);
    [HttpGet("training")]
    public Task<List<TrainingRecordView>> Training(Guid companyId, [FromQuery] Guid? employeeId, [FromQuery] Guid? courseId, [FromQuery] DateOnly? expiringBy, CancellationToken ct) =>
        svc.RecordsAsync(Actor, employeeId, courseId, expiringBy, ct);
    [HttpPost("training")] public Task<TrainingRecordView> AddTraining(Guid companyId, TrainingRecordInput b, CancellationToken ct) => svc.AddRecordAsync(Actor, b, ct);
    [HttpPost("training/{id:guid}/void")] public Task<TrainingRecordView> VoidTraining(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.VoidRecordAsync(Actor, id, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/projects/{projectId:guid}/wbs")]
public class ProjectWbsController(ProjectWbsService svc) : PurchasingControllerBase
{
    [HttpGet] public Task<WbsReport> Get(Guid companyId, Guid projectId, CancellationToken ct) => svc.ReportAsync(Actor, projectId, ct);
    [HttpPost] public Task<WbsReport> Create(Guid companyId, Guid projectId, WbsInput b, CancellationToken ct) => svc.SaveAsync(Actor, projectId, null, b, ct);
    [HttpPut("{id:guid}")] public Task<WbsReport> Update(Guid companyId, Guid projectId, Guid id, WbsInput b, CancellationToken ct) => svc.SaveAsync(Actor, projectId, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/supply-chain")]
public class SupplyChainController(Rajex.Infrastructure.Services.Inventory.SupplyChainService svc) : PurchasingControllerBase
{
    [HttpGet("demand")]
    public Task<Rajex.Infrastructure.Services.Inventory.DemandReport> Demand(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] int historyMonths = 12, [FromQuery] int horizonMonths = 3,
        [FromQuery] Rajex.Infrastructure.Services.Inventory.ForecastMethod method = Rajex.Infrastructure.Services.Inventory.ForecastMethod.MovingAverage3, [FromQuery] Guid? itemId = null,
        CancellationToken ct = default) => svc.DemandAsync(Actor, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), historyMonths, horizonMonths, method, itemId, ct);
    [HttpGet("lead-times")]
    public Task<Rajex.Infrastructure.Services.Inventory.LeadTimeReport> LeadTimes(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        svc.LeadTimesAsync(Actor, from, to, ct);
    [HttpGet("items/{itemId:guid}/planning")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Inventory.PlanningProfileView>> Profile(Guid companyId, Guid itemId, CancellationToken ct) =>
        await svc.ProfileAsync(Actor, itemId, ct) is { } p ? p : NoContent();
    [HttpPut("items/{itemId:guid}/planning")]
    public Task<Rajex.Infrastructure.Services.Inventory.PlanningProfileView> SaveProfile(Guid companyId, Guid itemId, Rajex.Infrastructure.Services.Inventory.PlanningProfileInput b, CancellationToken ct) =>
        svc.SaveProfileAsync(Actor, itemId, b, ct);
    [HttpPost("items/{itemId:guid}/apply-reorder-point")]
    public Task<Rajex.Infrastructure.Services.Inventory.DemandRow> Apply(Guid companyId, Guid itemId, [FromQuery] DateOnly? asOf, [FromQuery] int historyMonths = 12, CancellationToken ct = default) =>
        svc.ApplyReorderPointAsync(Actor, itemId, asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), historyMonths, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/engineering-changes")]
public class EngineeringChangesController(Rajex.Infrastructure.Services.Manufacturing.EngineeringChangeService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<List<Rajex.Infrastructure.Services.Manufacturing.EcoView>> List(Guid companyId, [FromQuery] Rajex.Domain.Manufacturing.EngineeringChangeStatus? status, [FromQuery] Guid? bomId,
        CancellationToken ct) => svc.ListAsync(Actor, status, bomId, ct);
    [HttpGet("{id:guid}")] public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);
    [HttpPost]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Manufacturing.EcoView>> Create(Guid companyId, Rajex.Infrastructure.Services.Manufacturing.EcoInput b, CancellationToken ct)
    {
        var v = await svc.CreateAsync(Actor, b, ct);
        return Created(nameof(Get), companyId, v.Id, v, false);
    }
    [HttpPut("{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Update(Guid companyId, Guid id, Rajex.Infrastructure.Services.Manufacturing.EcoInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")]
    public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Approve(Guid companyId, Guid id, DecisionBody b, CancellationToken ct) => svc.DecideAsync(Actor, id, true, b.Note, ct);
    [HttpPost("{id:guid}/reject")]
    public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.DecideAsync(Actor, id, false, b.Reason, ct);
    [HttpPost("{id:guid}/implement")] public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Implement(Guid companyId, Guid id, CancellationToken ct) => svc.ImplementAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")]
    public Task<Rajex.Infrastructure.Services.Manufacturing.EcoView> Cancel(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);

    [HttpGet("boms/{bomId:guid}/versions")]
    public Task<Rajex.Infrastructure.Services.Manufacturing.BomVersionsView> Versions(Guid companyId, Guid bomId, CancellationToken ct) => svc.VersionsAsync(Actor, bomId, ct);
    [HttpPut("boms/{bomId:guid}/change-control")]
    public Task<Rajex.Infrastructure.Services.Manufacturing.BomVersionsView> ChangeControl(Guid companyId, Guid bomId, Rajex.Infrastructure.Services.Manufacturing.ChangeControlInput b, CancellationToken ct) =>
        svc.SetChangeControlAsync(Actor, bomId, b.Enabled, ct);
}

/// <summary>Transport management: carriers, shipments carrying dispatched deliveries, proof of delivery and carrier performance.</summary>
[ApiController, Authorize, CompanyAccess, Route("api/v1/companies/{companyId:guid}/transport")]
public class TransportController(Rajex.Infrastructure.Services.Logistics.TransportService svc) : PurchasingControllerBase
{
    [HttpGet("carriers")]
    public Task<List<Rajex.Infrastructure.Services.Logistics.CarrierView>> Carriers(Guid companyId, CancellationToken ct) => svc.CarriersAsync(Actor, ct);
    [HttpPost("carriers")]
    public Task<Rajex.Infrastructure.Services.Logistics.CarrierView> CreateCarrier(Guid companyId, Rajex.Infrastructure.Services.Logistics.CarrierInput b, CancellationToken ct) =>
        svc.SaveCarrierAsync(Actor, null, b, ct);
    [HttpPut("carriers/{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Logistics.CarrierView> UpdateCarrier(Guid companyId, Guid id, Rajex.Infrastructure.Services.Logistics.CarrierInput b, CancellationToken ct) =>
        svc.SaveCarrierAsync(Actor, id, b, ct);

    [HttpGet("open-deliveries")]
    public Task<List<Rajex.Infrastructure.Services.Logistics.OpenDeliveryView>> OpenDeliveries(Guid companyId, [FromQuery] Guid? branchId, CancellationToken ct) =>
        svc.OpenDeliveriesAsync(Actor, branchId, ct);
    [HttpGet("report")]
    public Task<Rajex.Infrastructure.Services.Logistics.TransportReport> Report(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        svc.ReportAsync(Actor, from, to, ct);

    [HttpGet("shipments")]
    public Task<Paged<Rajex.Infrastructure.Services.Logistics.ShipmentView>> Shipments(Guid companyId, [FromQuery] Rajex.Domain.Logistics.ShipmentStatus? status,
        [FromQuery] Guid? carrierId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, carrierId, new PageRequest(page, pageSize), ct);
    [HttpGet("shipments/{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Logistics.ShipmentView> Shipment(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);
    [HttpPost("shipments")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Logistics.ShipmentView>> CreateShipment(Guid companyId, Rajex.Infrastructure.Services.Logistics.ShipmentInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Shipment), companyId, v.Id, v, replayed);
    }
    [HttpPut("shipments/{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Logistics.ShipmentView> UpdateShipment(Guid companyId, Guid id, Rajex.Infrastructure.Services.Logistics.ShipmentInput b, CancellationToken ct) =>
        svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("shipments/{id:guid}/dispatch")]
    public Task<Rajex.Infrastructure.Services.Logistics.ShipmentView> Dispatch(Guid companyId, Guid id, CancellationToken ct) => svc.DispatchAsync(Actor, id, ct);
    [HttpPost("shipments/{id:guid}/deliver")]
    public Task<Rajex.Infrastructure.Services.Logistics.ShipmentView> Deliver(Guid companyId, Guid id, Rajex.Infrastructure.Services.Logistics.PodInput b, CancellationToken ct) =>
        svc.DeliverAsync(Actor, id, b, ct);
    [HttpPost("shipments/{id:guid}/cancel")]
    public Task<Rajex.Infrastructure.Services.Logistics.ShipmentView> Cancel(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);
}

/// <summary>Warranty and AMC service contracts; tickets are raised under them.</summary>
[ApiController, Authorize, CompanyAccess, Route("api/v1/companies/{companyId:guid}/service-contracts")]
public class ServiceContractsController(Rajex.Infrastructure.Services.Crm.ServiceContractService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<List<Rajex.Infrastructure.Services.Crm.ServiceContractView>> List(Guid companyId, [FromQuery] Rajex.Domain.Crm.ServiceContractStatus? status,
        [FromQuery] Guid? customerId, [FromQuery] DateOnly? expiringBy, CancellationToken ct) => svc.ListAsync(Actor, status, customerId, expiringBy, ct);
    [HttpGet("coverage")]
    public Task<List<Rajex.Infrastructure.Services.Crm.ServiceContractView>> Coverage(Guid companyId, [FromQuery] Guid customerId, [FromQuery] Guid? itemId,
        [FromQuery] string? serial, [FromQuery] DateOnly? on, CancellationToken ct) =>
        svc.CoverageAsync(Actor, customerId, itemId, serial, on ?? DateOnly.FromDateTime(DateTime.UtcNow), ct);
    [HttpGet("{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Crm.ServiceContractView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);
    [HttpPost]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Crm.ServiceContractView>> Create(Guid companyId, Rajex.Infrastructure.Services.Crm.ServiceContractInput b, CancellationToken ct)
    {
        var v = await svc.CreateAsync(Actor, b, ct);
        return Created(nameof(Get), companyId, v.Id, v, false);
    }
    [HttpPut("{id:guid}")]
    public Task<Rajex.Infrastructure.Services.Crm.ServiceContractView> Update(Guid companyId, Guid id, Rajex.Infrastructure.Services.Crm.ServiceContractInput b, CancellationToken ct) =>
        svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/activate")]
    public Task<Rajex.Infrastructure.Services.Crm.ServiceContractView> Activate(Guid companyId, Guid id, CancellationToken ct) => svc.ActivateAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")]
    public Task<Rajex.Infrastructure.Services.Crm.ServiceContractView> Cancel(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/renew")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Crm.ServiceContractView>> Renew(Guid companyId, Guid id, CancellationToken ct)
    {
        var v = await svc.RenewAsync(Actor, id, ct);
        return Created(nameof(Get), companyId, v.Id, v, false);
    }
}

/// <summary>Business assistant: answers from the user's own permitted data inside Vornlo. An external AI service is asked only when the server's settings name one.</summary>
[ApiController, Authorize, CompanyAccess, Route("api/v1/companies/{companyId:guid}/assistant")]
public class AssistantController(Rajex.Infrastructure.Services.Assistant.AssistantService svc) : PurchasingControllerBase
{
    [HttpGet("status")]
    public Rajex.Infrastructure.Services.Assistant.AssistantStatus Status(Guid companyId) => svc.Status(Actor);
    [HttpGet("topics")]
    public Task<IReadOnlyList<Rajex.Infrastructure.Services.Assistant.AssistantTopic>> Topics(Guid companyId, CancellationToken ct) => svc.TopicsAsync(Actor, ct);
    [HttpPost("ask")]
    public Task<Rajex.Infrastructure.Services.Assistant.AssistantAnswer> Ask(Guid companyId, Rajex.Infrastructure.Services.Assistant.AssistantQuestion b, CancellationToken ct) =>
        svc.AskAsync(Actor, b.Question, ct);
    [HttpPost("extract-invoice"), RequestSizeLimit(10_500_000)]
    public async Task<Rajex.Infrastructure.Services.Assistant.ExtractedInvoiceDraft> ExtractInvoice(Guid companyId, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) throw new Rajex.Domain.Common.BusinessRuleException("assistant.file_size", "Upload a file between 1 byte and 10 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        return await svc.ExtractInvoiceAsync(Actor, ms.ToArray(), file.ContentType ?? "application/octet-stream", file.FileName, ct);
    }
    [HttpPost("actions/draft-requisition")]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Purchasing.RequisitionView>> DraftRequisition(Guid companyId,
        Rajex.Infrastructure.Services.Assistant.DraftRequisitionInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.DraftRequisitionAsync(Actor, b, Key(key), ct);
        if (replayed) { Response.Headers["Idempotent-Replayed"] = "true"; return Ok(v); }
        return Created($"/api/v1/companies/{companyId}/purchase-requisitions/{v.Id}", v);
    }
}
