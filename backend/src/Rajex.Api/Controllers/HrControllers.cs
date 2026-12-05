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

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class AttendanceController(AttendanceService svc) : PurchasingControllerBase
{
    [HttpGet("hr-settings")] public Task<HrSettingsView> Settings(Guid companyId, CancellationToken ct) => svc.SettingsAsync(Actor, ct);
    [HttpPut("hr-settings")] public Task<HrSettingsView> UpdateSettings(Guid companyId, HrSettingsInput b, CancellationToken ct) => svc.UpdateSettingsAsync(Actor, b, ct);

    [HttpGet("holidays")] public Task<List<HolidayView>> Holidays(Guid companyId, [FromQuery] int? year, CancellationToken ct) => svc.HolidaysAsync(Actor, year, ct);
    [HttpPost("holidays")] public Task<HolidayView> AddHoliday(Guid companyId, HolidayInput b, CancellationToken ct) => svc.AddHolidayAsync(Actor, b, ct);
    [HttpDelete("holidays/{id:guid}")]
    public async Task<IActionResult> DeleteHoliday(Guid companyId, Guid id, CancellationToken ct) { await svc.DeleteHolidayAsync(Actor, id, ct); return NoContent(); }

    [HttpGet("leave-types")] public Task<List<LeaveTypeView>> LeaveTypes(Guid companyId, CancellationToken ct) => svc.LeaveTypesAsync(Actor, ct);
    [HttpPost("leave-types")] public Task<LeaveTypeView> CreateLeaveType(Guid companyId, LeaveTypeInput b, CancellationToken ct) => svc.SaveLeaveTypeAsync(Actor, null, b, ct);
    [HttpPut("leave-types/{id:guid}")] public Task<LeaveTypeView> UpdateLeaveType(Guid companyId, Guid id, LeaveTypeInput b, CancellationToken ct) => svc.SaveLeaveTypeAsync(Actor, id, b, ct);

    [HttpPost("leave-credits")] public Task<LeaveLedgerView> Credit(Guid companyId, LeaveCreditInput b, CancellationToken ct) => svc.CreditAsync(Actor, b, ct);
    [HttpGet("employees/{id:guid}/leave-balances")]
    public Task<List<LeaveBalanceView>> Balances(Guid companyId, Guid id, [FromQuery] DateOnly? asOf, CancellationToken ct) => svc.BalancesAsync(Actor, id, asOf, ct);
    [HttpGet("employees/{id:guid}/leave-ledger")]
    public Task<List<LeaveLedgerView>> Ledger(Guid companyId, Guid id, [FromQuery] Guid? leaveTypeId, CancellationToken ct) => svc.LedgerAsync(Actor, id, leaveTypeId, ct);

    [HttpGet("leave-applications")]
    public Task<Paged<LeaveApplicationView>> Applications(Guid companyId, [FromQuery] Guid? employeeId, [FromQuery] LeaveStatus? status, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ApplicationsAsync(Actor, employeeId, status, from, to, new PageRequest(page, pageSize), ct);
    [HttpGet("leave-applications/{id:guid}")] public Task<LeaveApplicationView> Application(Guid companyId, Guid id, CancellationToken ct) => svc.GetApplicationAsync(Actor, id, ct);
    [HttpPost("leave-applications")]
    public async Task<ActionResult<LeaveApplicationView>> Apply(Guid companyId, LeaveApplicationInput b, CancellationToken ct)
    {
        var v = await svc.ApplyAsync(Actor, b, ct);
        return CreatedAtAction(nameof(Application), new { companyId, id = v.Id }, v);
    }
    [HttpPost("leave-applications/{id:guid}/approve")]
    public Task<LeaveApplicationView> Approve(Guid companyId, Guid id, LeaveDecisionInput? b, CancellationToken ct) => svc.ApproveAsync(Actor, id, b ?? new(null), ct);
    [HttpPost("leave-applications/{id:guid}/reject")]
    public Task<LeaveApplicationView> Reject(Guid companyId, Guid id, LeaveDecisionInput b, CancellationToken ct) => svc.RejectAsync(Actor, id, b, ct);
    [HttpPost("leave-applications/{id:guid}/cancel")]
    public Task<LeaveApplicationView> Cancel(Guid companyId, Guid id, LeaveDecisionInput? b, CancellationToken ct) => svc.CancelAsync(Actor, id, b ?? new(null), ct);

    [HttpGet("attendance")]
    public Task<AttendanceSheetView> Sheet(Guid companyId, [FromQuery] DateOnly month, [FromQuery] Guid? branchId, CancellationToken ct) => svc.SheetAsync(Actor, month, branchId, ct);
    [HttpPost("attendance")]
    public async Task<object> Mark(Guid companyId, AttendanceMarkInput b, CancellationToken ct) => new { changed = await svc.MarkAsync(Actor, b, ct) };
    [HttpGet("attendance/summary")]
    public Task<AttendanceMonthView> Summary(Guid companyId, [FromQuery] DateOnly month, [FromQuery] Guid? branchId, CancellationToken ct) => svc.SummaryAsync(Actor, month, branchId, ct);
    [HttpPost("attendance/months/{month}/lock")]
    public Task<AttendanceMonthView> Lock(Guid companyId, DateOnly month, CancellationToken ct) => svc.LockAsync(Actor, month, ct);
    [HttpPost("attendance/months/{month}/unlock")]
    public Task<AttendanceMonthView> Unlock(Guid companyId, DateOnly month, UnlockInput b, CancellationToken ct) => svc.UnlockAsync(Actor, month, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class SalaryController(SalaryService svc) : PurchasingControllerBase
{
    [HttpGet("pay-components")] public Task<List<PayComponentView>> Components(Guid companyId, CancellationToken ct) => svc.ComponentsAsync(Actor, ct);
    [HttpPost("pay-components")] public Task<PayComponentView> CreateComponent(Guid companyId, PayComponentInput b, CancellationToken ct) => svc.SaveComponentAsync(Actor, null, b, ct);
    [HttpPut("pay-components/{id:guid}")]
    public Task<PayComponentView> UpdateComponent(Guid companyId, Guid id, PayComponentInput b, CancellationToken ct) => svc.SaveComponentAsync(Actor, id, b, ct);

    [HttpGet("employees/{id:guid}/salary")]
    public Task<List<SalaryRevisionView>> Revisions(Guid companyId, Guid id, CancellationToken ct) => svc.RevisionsAsync(Actor, id, ct);
    [HttpPost("employees/{id:guid}/salary")]
    public async Task<ActionResult<SalaryRevisionView>> Revise(Guid companyId, Guid id, SalaryRevisionInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.ReviseAsync(Actor, id, b, ct));
    [HttpDelete("employees/{id:guid}/salary/{revisionId:guid}")]
    public async Task<IActionResult> DeleteRevision(Guid companyId, Guid id, Guid revisionId, CancellationToken ct)
    {
        await svc.DeleteRevisionAsync(Actor, id, revisionId, ct);
        return NoContent();
    }
    [HttpGet("employees/{id:guid}/salary/preview")]
    public Task<SalaryPreviewView> Preview(Guid companyId, Guid id, [FromQuery] DateOnly month, [FromQuery] decimal? payableDays, CancellationToken ct) =>
        svc.PreviewAsync(Actor, id, month, payableDays, ct);
}
