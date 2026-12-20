using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Crm;
using Rajex.Domain.Enterprise;
using Rajex.Infrastructure.Services.Enterprise;

namespace Rajex.Api.Controllers;

/// <summary>
/// Enterprise CRM (Module 13: Campaigns, Pipeline Board &amp; Analytics, Customer 360)
/// and Project Execution (Module 14: Tasks, Resource Allocation, Risks/Issues, Project Summary).
/// CRM routes sit under <c>crm/...</c> (governed by the CRM module switch) and Project routes under <c>projects/...</c> (governed by PS).
/// </summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class CrmProjectsEnterpriseController(CrmProjectsEnterpriseService svc) : PurchasingControllerBase
{
    // -------------------- Module 13: CRM Campaigns, Pipeline Board & Customer 360 --------------------

    [HttpGet("crm/campaigns")]
    public Task<List<CrmCampaignView>> ListCampaigns(
        Guid companyId,
        [FromQuery] CampaignStatus? status = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default) =>
        svc.ListCampaignsAsync(Actor, status, search, ct);

    [HttpPost("crm/campaigns")]
    public Task<CrmCampaignView> CreateCampaign(Guid companyId, CrmCampaignInput body, CancellationToken ct) =>
        svc.SaveCampaignAsync(Actor, null, body, ct);

    [HttpPut("crm/campaigns/{id:guid}")]
    public Task<CrmCampaignView> UpdateCampaign(Guid companyId, Guid id, CrmCampaignInput body, CancellationToken ct) =>
        svc.SaveCampaignAsync(Actor, id, body, ct);

    [HttpPost("crm/leads/{leadId:guid}/campaign")]
    public Task<LeadCampaignAssignmentView> AssignLeadCampaign(
        Guid companyId,
        Guid leadId,
        AssignLeadCampaignInput body,
        CancellationToken ct) =>
        svc.AssignLeadCampaignAsync(Actor, leadId, body.CampaignId, ct);

    /// <summary>Full Kanban pipeline board, weighted forecast, conversion metrics and lost-reason analytics.</summary>
    [HttpGet("crm/pipeline/board")]
    public Task<CrmPipelineBoardView> GetPipelineBoard(
        Guid companyId,
        [FromQuery] Guid? campaignId = null,
        [FromQuery] Guid? salespersonId = null,
        CancellationToken ct = default) =>
        svc.GetPipelineAsync(Actor, campaignId, salespersonId, ct);

    [HttpGet("crm/customers/{customerId:guid}/360")]
    public Task<Customer360View> GetCustomer360(Guid companyId, Guid customerId, CancellationToken ct) =>
        svc.GetCustomer360Async(Actor, customerId, ct);

    // -------------------- Module 14: Project Tasks, Risks/Issues & Project Summary --------------------

    [HttpGet("projects/{projectId:guid}/tasks")]
    public Task<List<ProjectTaskView>> ListTasks(
        Guid companyId,
        Guid projectId,
        [FromQuery] ProjectTaskStatus? status = null,
        [FromQuery] Guid? wbsElementId = null,
        [FromQuery] Guid? assigneeEmployeeId = null,
        CancellationToken ct = default) =>
        svc.ListTasksAsync(Actor, projectId, status, wbsElementId, assigneeEmployeeId, ct);

    [HttpPost("projects/{projectId:guid}/tasks")]
    public Task<ProjectTaskView> CreateTask(Guid companyId, Guid projectId, ProjectTaskInput body, CancellationToken ct) =>
        svc.CreateTaskAsync(Actor, projectId, body, ct);

    [HttpPut("projects/{projectId:guid}/tasks/{taskId:guid}")]
    public Task<ProjectTaskView> UpdateTask(Guid companyId, Guid projectId, Guid taskId, ProjectTaskInput body, CancellationToken ct) =>
        svc.UpdateTaskAsync(Actor, projectId, taskId, body, ct);

    [HttpDelete("projects/{projectId:guid}/tasks/{taskId:guid}")]
    public async Task<IActionResult> DeleteTask(Guid companyId, Guid projectId, Guid taskId, CancellationToken ct)
    {
        await svc.DeleteTaskAsync(Actor, projectId, taskId, ct);
        return NoContent();
    }

    [HttpGet("projects/{projectId:guid}/risks")]
    public Task<List<ProjectRiskView>> ListRisks(
        Guid companyId,
        Guid projectId,
        [FromQuery] ProjectRiskKind? kind = null,
        [FromQuery] ProjectRiskStatus? status = null,
        CancellationToken ct = default) =>
        svc.ListRisksAsync(Actor, projectId, kind, status, ct);

    [HttpPost("projects/{projectId:guid}/risks")]
    public Task<ProjectRiskView> CreateRisk(Guid companyId, Guid projectId, ProjectRiskInput body, CancellationToken ct) =>
        svc.CreateRiskAsync(Actor, projectId, body, ct);

    [HttpPut("projects/{projectId:guid}/risks/{riskId:guid}")]
    public Task<ProjectRiskView> UpdateRisk(Guid companyId, Guid projectId, Guid riskId, ProjectRiskInput body, CancellationToken ct) =>
        svc.UpdateRiskAsync(Actor, projectId, riskId, body, ct);

    [HttpDelete("projects/{projectId:guid}/risks/{riskId:guid}")]
    public async Task<IActionResult> DeleteRisk(Guid companyId, Guid projectId, Guid riskId, CancellationToken ct)
    {
        await svc.DeleteRiskAsync(Actor, projectId, riskId, ct);
        return NoContent();
    }

    [HttpGet("projects/{projectId:guid}/summary")]
    public Task<ProjectSummaryView> GetProjectSummary(Guid companyId, Guid projectId, CancellationToken ct) =>
        svc.GetProjectSummaryAsync(Actor, projectId, ct);
}
