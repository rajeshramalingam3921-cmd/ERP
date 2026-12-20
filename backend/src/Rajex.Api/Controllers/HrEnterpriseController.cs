using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Hr;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Api.Controllers;

/// <summary>
/// Enterprise HRMS endpoints: Recruitment (10.2), Performance Management (10.8),
/// and Employee Self-Service / ESS (10.10).
/// </summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class HrEnterpriseController(HrEnterpriseService svc) : PurchasingControllerBase
{
    // ------------------------------------------------------------------ 10.2 Recruitment

    [HttpGet("recruitment/requisitions")]
    public Task<List<JobRequisitionView>> ListRequisitions(
        Guid companyId,
        [FromQuery] JobRequisitionStatus? status,
        [FromQuery] Guid? branchId,
        [FromQuery] Guid? departmentId,
        [FromQuery] string? search,
        CancellationToken ct) =>
        svc.ListRequisitionsAsync(Actor, status, branchId, departmentId, search, ct);

    [HttpGet("recruitment/requisitions/{id:guid}")]
    public Task<JobRequisitionDetailView> GetRequisition(Guid companyId, Guid id, CancellationToken ct) =>
        svc.GetRequisitionAsync(Actor, id, ct);

    [HttpPost("recruitment/requisitions")]
    public async Task<ActionResult<JobRequisitionView>> CreateRequisition(Guid companyId, JobRequisitionInput b, CancellationToken ct)
    {
        var view = await svc.CreateRequisitionAsync(Actor, b, ct);
        return CreatedAtAction(nameof(GetRequisition), new { companyId, id = view.Id }, view);
    }

    [HttpPost("recruitment/requisitions/{id:guid}/submit")]
    public Task<JobRequisitionView> SubmitRequisition(Guid companyId, Guid id, CancellationToken ct) =>
        svc.SubmitRequisitionAsync(Actor, id, ct);

    [HttpPost("recruitment/requisitions/{id:guid}/approve")]
    public Task<JobRequisitionView> ApproveRequisition(Guid companyId, Guid id, CancellationToken ct) =>
        svc.ApproveRequisitionAsync(Actor, id, ct);

    [HttpPost("recruitment/requisitions/{id:guid}/reject")]
    public Task<JobRequisitionView> RejectRequisition(Guid companyId, Guid id, RequisitionDecisionInput? b, CancellationToken ct) =>
        svc.RejectRequisitionAsync(Actor, id, b ?? new(null), ct);

    [HttpPost("recruitment/requisitions/{id:guid}/close")]
    public Task<JobRequisitionView> CloseRequisition(Guid companyId, Guid id, CancellationToken ct) =>
        svc.CloseRequisitionAsync(Actor, id, ct);

    [HttpGet("recruitment/candidates")]
    public Task<List<CandidateApplicationView>> ListCandidates(
        Guid companyId,
        [FromQuery] Guid? requisitionId,
        [FromQuery] CandidateStage? stage,
        [FromQuery] string? search,
        CancellationToken ct) =>
        svc.ListCandidatesAsync(Actor, requisitionId, stage, search, ct);

    [HttpPost("recruitment/candidates")]
    public async Task<ActionResult<CandidateApplicationView>> AddCandidate(Guid companyId, CandidateCreateInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.AddCandidateAsync(Actor, b, ct));

    [HttpPost("recruitment/candidates/{id:guid}/stage")]
    public Task<CandidateApplicationView> UpdateCandidateStage(Guid companyId, Guid id, CandidateStageUpdateInput b, CancellationToken ct) =>
        svc.UpdateCandidateStageAsync(Actor, id, b, ct);

    [HttpPost("recruitment/candidates/{id:guid}/convert")]
    public Task<ConvertCandidateResult> ConvertCandidate(Guid companyId, Guid id, ConvertCandidateInput? b, CancellationToken ct) =>
        svc.ConvertCandidateToEmployeeAsync(Actor, id, b ?? new(), ct);

    // ------------------------------------------------------------------ 10.8 Performance Management

    [HttpGet("performance/cycles")]
    public Task<List<PerformanceCycleView>> ListCycles(Guid companyId, [FromQuery] PerformanceCycleStatus? status, CancellationToken ct) =>
        svc.ListCyclesAsync(Actor, status, ct);

    [HttpPost("performance/cycles")]
    public async Task<ActionResult<PerformanceCycleView>> CreateCycle(Guid companyId, PerformanceCycleInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.CreateCycleAsync(Actor, b, ct));

    [HttpPost("performance/cycles/{id:guid}/activate")]
    public Task<PerformanceCycleView> ActivateCycle(Guid companyId, Guid id, CancellationToken ct) =>
        svc.ActivateCycleAsync(Actor, id, ct);

    [HttpPost("performance/cycles/{id:guid}/close")]
    public Task<PerformanceCycleView> CloseCycle(Guid companyId, Guid id, CancellationToken ct) =>
        svc.CloseCycleAsync(Actor, id, ct);

    [HttpGet("performance/reviews")]
    public Task<List<PerformanceReviewView>> ListReviews(
        Guid companyId,
        [FromQuery] Guid? cycleId,
        [FromQuery] Guid? employeeId,
        [FromQuery] PerformanceReviewStatus? status,
        CancellationToken ct) =>
        svc.ListReviewsAsync(Actor, cycleId, employeeId, status, ct);

    [HttpGet("performance/reviews/{id:guid}")]
    public Task<PerformanceReviewView> GetReview(Guid companyId, Guid id, CancellationToken ct) =>
        svc.GetReviewAsync(Actor, id, ct);

    [HttpPost("performance/reviews")]
    public async Task<ActionResult<PerformanceReviewView>> CreateReview(Guid companyId, PerformanceReviewCreateInput b, CancellationToken ct)
    {
        var view = await svc.CreateReviewAsync(Actor, b, ct);
        return CreatedAtAction(nameof(GetReview), new { companyId, id = view.Id }, view);
    }

    [HttpPut("performance/reviews/{id:guid}/goals")]
    public Task<PerformanceReviewView> UpdateReviewGoals(Guid companyId, Guid id, UpdateReviewGoalsInput b, CancellationToken ct) =>
        svc.UpdateReviewGoalsAsync(Actor, id, b, ct);

    [HttpPost("performance/reviews/{id:guid}/open-self-review")]
    public Task<PerformanceReviewView> OpenSelfReview(Guid companyId, Guid id, CancellationToken ct) =>
        svc.OpenSelfReviewAsync(Actor, id, ct);

    [HttpPost("performance/reviews/{id:guid}/self-assessment")]
    public Task<PerformanceReviewView> SubmitSelfAssessment(Guid companyId, Guid id, SelfAssessmentInput? b, CancellationToken ct) =>
        svc.SubmitSelfAssessmentAsync(Actor, id, b ?? new(), ct);

    [HttpPost("performance/reviews/{id:guid}/manager-review")]
    public Task<PerformanceReviewView> SubmitManagerReview(Guid companyId, Guid id, ManagerReviewInput? b, CancellationToken ct) =>
        svc.SubmitManagerReviewAsync(Actor, id, b ?? new(), ct);

    // ------------------------------------------------------------------ 10.10 Employee Self-Service (ESS)

    [HttpPut("ess/employees/{employeeId:guid}/link-user")]
    public Task<EssLinkResult> LinkEmployeeUser(Guid companyId, Guid employeeId, LinkEmployeeUserInput b, CancellationToken ct) =>
        svc.LinkEmployeeUserAsync(Actor, employeeId, b, ct);

    [HttpGet("ess/profile")]
    public Task<EssProfileView> EssProfile(Guid companyId, CancellationToken ct) =>
        svc.GetEssProfileAsync(Actor, ct);

    [HttpGet("ess/payslips")]
    public Task<List<EssPayslipView>> EssPayslips(Guid companyId, CancellationToken ct) =>
        svc.GetEssPayslipsAsync(Actor, ct);

    [HttpGet("ess/leave")]
    public Task<EssLeaveOverview> EssLeave(Guid companyId, CancellationToken ct) =>
        svc.GetEssLeaveAsync(Actor, ct);

    [HttpPost("ess/leave")]
    public async Task<ActionResult<LeaveApplicationView>> ApplyEssLeave(Guid companyId, EssLeaveApplyInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.ApplyEssLeaveAsync(Actor, b, ct));

    [HttpGet("ess/attendance")]
    public Task<EssAttendanceView> EssAttendance(Guid companyId, [FromQuery] DateOnly? month, CancellationToken ct) =>
        svc.GetEssAttendanceAsync(Actor, month, ct);

    [HttpGet("ess/reimbursements")]
    public Task<EssReimbursementsView> EssReimbursements(Guid companyId, CancellationToken ct) =>
        svc.GetEssReimbursementsAsync(Actor, ct);

    [HttpPost("ess/reimbursements")]
    public async Task<ActionResult<ReimbursementView>> SubmitEssReimbursement(Guid companyId, EssReimbursementInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.SubmitEssReimbursementAsync(Actor, b, ct));

    [HttpGet("ess/training")]
    public Task<List<TrainingRecordView>> EssTraining(Guid companyId, CancellationToken ct) =>
        svc.GetEssTrainingAsync(Actor, ct);

    [HttpGet("ess/reviews")]
    public Task<List<PerformanceReviewView>> EssReviews(Guid companyId, CancellationToken ct) =>
        svc.GetEssReviewsAsync(Actor, ct);

    [HttpPost("ess/reviews/{id:guid}/self-assessment")]
    public Task<PerformanceReviewView> SubmitEssSelfAssessment(Guid companyId, Guid id, SelfAssessmentInput? b, CancellationToken ct) =>
        svc.SubmitEssSelfAssessmentAsync(Actor, id, b ?? new(), ct);
}
