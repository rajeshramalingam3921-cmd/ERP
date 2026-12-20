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

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class PayrollController(PayrollService svc, Rajex.Infrastructure.Documents.DocumentPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet("payroll-runs/{id:guid}/payslips/{employeeId:guid}/pdf")]
    public async Task<IActionResult> PayslipPdf(Guid companyId, Guid id, Guid employeeId, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.PayslipAsync(Actor, id, employeeId, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpGet("payroll-settings")] public Task<PayrollSettingsView> Settings(Guid companyId, CancellationToken ct) => svc.SettingsAsync(Actor, ct);
    [HttpPut("payroll-settings")]
    public Task<PayrollSettingsView> UpdateSettings(Guid companyId, PayrollSettingsInput b, CancellationToken ct) => svc.UpdateSettingsAsync(Actor, b, ct);

    // advances
    [HttpGet("employee-advances")]
    public Task<List<AdvanceView>> Advances(Guid companyId, [FromQuery] Guid? employeeId, [FromQuery] AdvanceStatus? status, CancellationToken ct) =>
        svc.AdvancesAsync(Actor, employeeId, status, ct);
    [HttpGet("employee-advances/{id:guid}")] public Task<AdvanceView> Advance(Guid companyId, Guid id, CancellationToken ct) => svc.AdvanceAsync(Actor, id, ct);
    [HttpPost("employee-advances")]
    public async Task<ActionResult<AdvanceView>> CreateAdvance(Guid companyId, AdvanceInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAdvanceAsync(Actor, b, Key(key), ct);
        return Created(nameof(Advance), companyId, v.Id, v, replayed);
    }
    [HttpPost("employee-advances/{id:guid}/approve")]
    public Task<AdvanceView> ApproveAdvance(Guid companyId, Guid id, DecisionInput? b, CancellationToken ct) => svc.ApproveAdvanceAsync(Actor, id, b ?? new(null), ct);
    [HttpPost("employee-advances/{id:guid}/reject")]
    public Task<AdvanceView> RejectAdvance(Guid companyId, Guid id, DecisionInput b, CancellationToken ct) => svc.RejectAdvanceAsync(Actor, id, b, ct);
    [HttpPost("employee-advances/{id:guid}/cancel")]
    public Task<AdvanceView> CancelAdvance(Guid companyId, Guid id, CancelInput b, CancellationToken ct) => svc.CancelAdvanceAsync(Actor, id, b, ct);

    // reimbursements
    [HttpGet("reimbursements")]
    public Task<List<ReimbursementView>> Reimbursements(Guid companyId, [FromQuery] Guid? employeeId, [FromQuery] ReimbursementStatus? status, CancellationToken ct) =>
        svc.ReimbursementsAsync(Actor, employeeId, status, ct);
    [HttpPost("reimbursements")]
    public async Task<ActionResult<ReimbursementView>> CreateReimbursement(Guid companyId, ReimbursementInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.CreateReimbursementAsync(Actor, b, ct));
    [HttpPost("reimbursements/{id:guid}/approve")]
    public Task<ReimbursementView> ApproveReimbursement(Guid companyId, Guid id, DecisionInput? b, CancellationToken ct) =>
        svc.DecideReimbursementAsync(Actor, id, true, b ?? new(null), ct);
    [HttpPost("reimbursements/{id:guid}/reject")]
    public Task<ReimbursementView> RejectReimbursement(Guid companyId, Guid id, DecisionInput b, CancellationToken ct) =>
        svc.DecideReimbursementAsync(Actor, id, false, b, ct);

    // runs
    [HttpGet("payroll-runs")] public Task<List<PayrollRunListItem>> Runs(Guid companyId, CancellationToken ct) => svc.RunsAsync(Actor, ct);
    [HttpGet("payroll-runs/{id:guid}")] public Task<PayrollRunView> Run(Guid companyId, Guid id, CancellationToken ct) => svc.RunAsync(Actor, id, ct);
    [HttpPost("payroll-runs")]
    public async Task<ActionResult<PayrollRunView>> CreateRun(Guid companyId, PayrollRunInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateRunAsync(Actor, b, Key(key), ct);
        return Created(nameof(Run), companyId, v.Id, v, replayed);
    }
    [HttpPost("payroll-runs/{id:guid}/recalculate")] public Task<PayrollRunView> Recalculate(Guid companyId, Guid id, CancellationToken ct) => svc.RecalculateAsync(Actor, id, ct);
    [HttpPost("payroll-runs/{id:guid}/submit")] public Task<PayrollRunView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("payroll-runs/{id:guid}/approve")] public Task<PayrollRunView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("payroll-runs/{id:guid}/reject")]
    public Task<PayrollRunView> Reject(Guid companyId, Guid id, CancelInput b, CancellationToken ct) => svc.RejectAsync(Actor, id, b, ct);
    [HttpPost("payroll-runs/{id:guid}/cancel")]
    public Task<PayrollRunView> Cancel(Guid companyId, Guid id, CancelInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);
    [HttpGet("payroll-runs/{id:guid}/payslips/{employeeId:guid}")]
    public Task<PayslipView> Payslip(Guid companyId, Guid id, Guid employeeId, CancellationToken ct) => svc.PayslipAsync(Actor, id, employeeId, ct);

    // payments
    [HttpPost("payroll-runs/{id:guid}/payments")]
    public async Task<ActionResult<SalaryPaymentView>> Pay(Guid companyId, Guid id, SalaryPaymentInput b, [FromHeader(Name = "Idempotency-Key")] string? key,
        CancellationToken ct)
    {
        var (v, replayed) = await svc.PayAsync(Actor, id, b, Key(key), ct);
        if (replayed) Response.Headers["Idempotent-Replayed"] = "true";
        return replayed ? Ok(v) : StatusCode(StatusCodes.Status201Created, v);
    }
    [HttpPost("salary-payments/{id:guid}/cancel")]
    public Task<SalaryPaymentView> CancelPayment(Guid companyId, Guid id, CancelInput b, CancellationToken ct) => svc.CancelPaymentAsync(Actor, id, b, ct);

    // reports
    [HttpGet("employees/{id:guid}/payslips")]
    public Task<List<EmployeePayslipItem>> EmployeePayslips(Guid companyId, Guid id, CancellationToken ct) => svc.EmployeePayslipsAsync(Actor, id, ct);
    [HttpGet("reports/payroll-summary")]
    public async Task<IActionResult> Summary(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.SummaryAsync(Actor, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"payroll-summary_{from:yyyyMM}_{to:yyyyMM}", "Payroll summary", $"{from:MMM yyyy} to {to:MMM yyyy} · {r.Runs} posted run(s)",
            ["Month", "Kind", "Code", "Component", "Amount"],
            r.Rows.Select(x => new object?[] { x.Month.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), x.Kind.ToString(), x.Code, x.Name, x.Amount })
             .Append(["", "", "", "Gross", r.Gross]).Append(["", "", "", "Deductions", r.Deductions]).Append(["", "", "", "Advance recovery", r.AdvanceRecovery])
             .Append(["", "", "", "Reimbursements", r.Reimbursements]).Append(["", "", "", "Net pay", r.Net]).Append(["", "", "", "Employer contributions", r.EmployerContributions]));
    }
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class StatutoryReturnsController(StatutoryReturnService svc) : PurchasingControllerBase
{
    [HttpGet("statutory-return-settings")]
    public Task<StatutoryReturnSettingsView> Settings(Guid companyId, CancellationToken ct) => svc.SettingsAsync(Actor, ct);
    [HttpPut("statutory-return-settings")]
    public Task<StatutoryReturnSettingsView> SaveSettings(Guid companyId, StatutoryReturnSettingsInput b, CancellationToken ct) => svc.SaveSettingsAsync(Actor, b, ct);

    /// <summary>PF ECR preview (JSON) or, with format=txt, the upload file.</summary>
    [HttpGet("payroll-runs/{id:guid}/pf-ecr")]
    public async Task<IActionResult> Ecr(Guid companyId, Guid id, [FromQuery] string? format, CancellationToken ct)
    {
        if (!string.Equals(format, "txt", StringComparison.OrdinalIgnoreCase)) return Ok(await svc.EcrAsync(Actor, id, ct));
        var (bytes, name) = await svc.EcrFileAsync(Actor, id, ct);
        return File(bytes, "text/plain; charset=utf-8", name);
    }

    /// <summary>ESI contribution preview (JSON) or, with format=csv, the upload file.</summary>
    [HttpGet("payroll-runs/{id:guid}/esi-return")]
    public async Task<IActionResult> Esi(Guid companyId, Guid id, [FromQuery] string? format, CancellationToken ct)
    {
        if (!string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase)) return Ok(await svc.EsiAsync(Actor, id, ct));
        var (bytes, name) = await svc.EsiFileAsync(Actor, id, ct);
        return File(bytes, "text/csv; charset=utf-8", name);
    }
}
