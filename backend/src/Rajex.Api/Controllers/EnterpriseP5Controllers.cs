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
