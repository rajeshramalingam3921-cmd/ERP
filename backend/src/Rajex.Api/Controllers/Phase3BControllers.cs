using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Ehs;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services.Phase3;

namespace Rajex.Api.Controllers;

/// <summary>13 CRM accounts, contacts and customer activities with follow-ups. Under the CRM routes so the CRM module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/crm")]
public class CrmEngagementController(CustomerEngagementService svc) : PurchasingControllerBase
{
    [HttpGet("accounts")] public Task<List<AccountRow>> Accounts(Guid companyId, [FromQuery] string? search, CancellationToken ct) => svc.AccountsAsync(Actor, search, ct);
    [HttpGet("contacts")] public Task<List<ContactView>> Contacts(Guid companyId, [FromQuery] Guid? customerId, CancellationToken ct) => svc.ContactsAsync(Actor, customerId, ct);
    [HttpPost("contacts")] public Task<ContactView> CreateContact(Guid companyId, ContactInput b, CancellationToken ct) => svc.SaveContactAsync(Actor, null, b, ct);
    [HttpPut("contacts/{id:guid}")] public Task<ContactView> UpdateContact(Guid companyId, Guid id, ContactInput b, CancellationToken ct) => svc.SaveContactAsync(Actor, id, b, ct);
    [HttpGet("activities")]
    public Task<List<ActivityView>> Activities(Guid companyId, [FromQuery] Guid? customerId, [FromQuery] bool openFollowUps, CancellationToken ct) =>
        svc.ActivitiesAsync(Actor, customerId, openFollowUps, ct);
    [HttpPost("activities")] public Task<ActivityView> Log(Guid companyId, ActivityInput b, CancellationToken ct) => svc.LogAsync(Actor, b, ct);
    [HttpPost("activities/{id:guid}/follow-up-done")]
    public Task<ActivityView> FollowUpDone(Guid companyId, Guid id, FollowUpDoneInput b, CancellationToken ct) => svc.CompleteFollowUpAsync(Actor, id, b.Outcome, ct);
}

/// <summary>14 Project resource allocation. Under the project routes so the projects module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/projects")]
public class ProjectAllocationsController(ProjectAllocationService svc) : PurchasingControllerBase
{
    [HttpGet("{projectId:guid}/allocations")]
    public Task<List<AllocationView>> List(Guid companyId, Guid projectId, CancellationToken ct) => svc.ListAsync(Actor, projectId, ct);
    [HttpPost("{projectId:guid}/allocations")]
    public Task<AllocationView> Create(Guid companyId, Guid projectId, AllocationInput b, CancellationToken ct) => svc.CreateAsync(Actor, projectId, b, ct);
    [HttpPost("{projectId:guid}/allocations/{id:guid}/cancel")]
    public Task<AllocationView> Cancel(Guid companyId, Guid projectId, Guid id, AllocationCancelInput b, CancellationToken ct) => svc.CancelAsync(Actor, projectId, id, b.Reason, ct);
    [HttpGet("resource-load")]
    public Task<ResourceLoadView> Load(Guid companyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct)
    {
        var today = CompanyClock.Today;
        return svc.LoadAsync(Actor, from ?? today, to ?? today.AddDays(90), ct);
    }
}

/// <summary>15 Engineering change requests and product designs. Under the engineering-change routes so the PLM module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/engineering-changes")]
public class ProductLifecycleController(ProductLifecycleService svc) : PurchasingControllerBase
{
    [HttpGet("requests")] public Task<List<EcrView>> Requests(Guid companyId, [FromQuery] ChangeRequestStatus? status, CancellationToken ct) => svc.RequestsAsync(Actor, status, ct);
    [HttpGet("requests/{id:guid}")] public Task<EcrView> GetRequest(Guid companyId, Guid id, CancellationToken ct) => svc.RequestAsync(Actor, id, ct);
    [HttpPost("requests")] public Task<EcrView> CreateRequest(Guid companyId, EcrInput b, CancellationToken ct) => svc.CreateRequestAsync(Actor, b, ct);
    [HttpPut("requests/{id:guid}")] public Task<EcrView> UpdateRequest(Guid companyId, Guid id, EcrInput b, CancellationToken ct) => svc.UpdateRequestAsync(Actor, id, b, ct);
    [HttpPost("requests/{id:guid}/submit")] public Task<EcrView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitRequestAsync(Actor, id, ct);
    [HttpPost("requests/{id:guid}/accept")] public Task<EcrView> Accept(Guid companyId, Guid id, PlmNoteInput b, CancellationToken ct) => svc.AcceptRequestAsync(Actor, id, b.Note, ct);
    [HttpPost("requests/{id:guid}/reject")] public Task<EcrView> Reject(Guid companyId, Guid id, PlmReasonInput b, CancellationToken ct) => svc.RejectRequestAsync(Actor, id, b.Reason, ct);
    [HttpPost("requests/{id:guid}/cancel")] public Task<EcrView> Cancel(Guid companyId, Guid id, PlmReasonInput b, CancellationToken ct) => svc.CancelRequestAsync(Actor, id, b.Reason, ct);
    [HttpPost("requests/{id:guid}/link")] public Task<EcrView> Link(Guid companyId, Guid id, EcrLinkInput b, CancellationToken ct) => svc.LinkOrderAsync(Actor, id, b.EngineeringChangeId, ct);

    [HttpGet("designs")]
    public Task<List<DesignView>> Designs(Guid companyId, [FromQuery] Guid? itemId, [FromQuery] ProductDesignStatus? status, CancellationToken ct) =>
        svc.DesignsAsync(Actor, itemId, status, ct);
    [HttpPost("designs")] public Task<DesignView> CreateDesign(Guid companyId, DesignInput b, CancellationToken ct) => svc.CreateDesignAsync(Actor, b, ct);
    [HttpPut("designs/{id:guid}")] public Task<DesignView> UpdateDesign(Guid companyId, Guid id, DesignInput b, CancellationToken ct) => svc.UpdateDesignAsync(Actor, id, b, ct);
    [HttpPost("designs/{id:guid}/submit")] public Task<DesignView> SubmitDesign(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitDesignAsync(Actor, id, ct);
    [HttpPost("designs/{id:guid}/release")] public Task<DesignView> Release(Guid companyId, Guid id, PlmNoteInput b, CancellationToken ct) => svc.ReleaseDesignAsync(Actor, id, b.Note, ct);
    [HttpPost("designs/{id:guid}/return")] public Task<DesignView> Return(Guid companyId, Guid id, PlmReasonInput b, CancellationToken ct) => svc.ReturnDesignAsync(Actor, id, b.Reason, ct);
}

/// <summary>16 Risk assessment (HIRA) and safety-training compliance. Under the EHS routes so the EHS module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/ehs")]
public class EhsRiskController(EhsRiskService svc) : PurchasingControllerBase
{
    [HttpGet("risk-assessments")]
    public Task<List<RiskAssessmentView>> List(Guid companyId, [FromQuery] RiskAssessmentStatus? status, CancellationToken ct) => svc.ListAsync(Actor, status, ct);
    [HttpGet("risk-assessments/{id:guid}")] public Task<RiskAssessmentView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);
    [HttpPost("risk-assessments")] public Task<RiskAssessmentView> Create(Guid companyId, RiskAssessmentInput b, CancellationToken ct) => svc.CreateAsync(Actor, b, ct);
    [HttpPut("risk-assessments/{id:guid}")]
    public Task<RiskAssessmentView> Update(Guid companyId, Guid id, RiskAssessmentInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("risk-assessments/{id:guid}/submit")] public Task<RiskAssessmentView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("risk-assessments/{id:guid}/approve")] public Task<RiskAssessmentView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("risk-assessments/{id:guid}/return")]
    public Task<RiskAssessmentView> Return(Guid companyId, Guid id, PlmReasonInput b, CancellationToken ct) => svc.ReturnAsync(Actor, id, b.Reason, ct);
    [HttpPost("risk-assessments/{id:guid}/cancel")]
    public Task<RiskAssessmentView> Cancel(Guid companyId, Guid id, PlmReasonInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);
    [HttpPost("risk-assessments/{id:guid}/revise")] public Task<RiskAssessmentView> Revise(Guid companyId, Guid id, CancellationToken ct) => svc.ReviseAsync(Actor, id, ct);
    [HttpGet("training")] public Task<SafetyTrainingView> Training(Guid companyId, CancellationToken ct) => svc.TrainingAsync(Actor, ct);
}

/// <summary>17 Dispatch planning board and freight &amp; transport cost. Under the transport routes so the transport module switch applies.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/transport")]
public class DispatchPlanningController(DispatchPlanningService svc) : PurchasingControllerBase
{
    [HttpGet("dispatch-board")] public Task<DispatchBoardView> Board(Guid companyId, CancellationToken ct) => svc.BoardAsync(Actor, ct);
    [HttpGet("freight-cost")]
    public Task<FreightCostView> Freight(Guid companyId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct)
    {
        var today = CompanyClock.Today;
        return svc.FreightCostAsync(Actor, from ?? new DateOnly(today.Year, today.Month, 1).AddMonths(-5), to ?? today, ct);
    }
}
