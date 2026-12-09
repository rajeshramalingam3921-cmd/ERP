using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>
/// One approval inbox over every document type the caller may decide (used by the mobile app). Decisions go through each
/// document's own service, with the same permissions and rules as the document's own endpoints.
/// </summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/approvals")]
public class ApprovalsController(ApprovalInboxService inbox) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet]
    public Task<ApprovalInbox> List(Guid companyId, string? kind, CancellationToken ct) => inbox.ListAsync(Actor, kind, ct);

    [HttpGet("{kind}/{id:guid}")]
    public Task<ApprovalDetail> Get(Guid companyId, string kind, Guid id, CancellationToken ct) => inbox.GetAsync(Actor, kind, id, ct);

    [HttpPost("{kind}/{id:guid}/approve")]
    public Task<ApprovalDetail> Approve(Guid companyId, string kind, Guid id, ApprovalDecision? b, CancellationToken ct) =>
        inbox.ApproveAsync(Actor, kind, id, b ?? new(null), ct);

    [HttpPost("{kind}/{id:guid}/reject")]
    public Task<ApprovalDetail> Reject(Guid companyId, string kind, Guid id, ReasonBody b, CancellationToken ct) =>
        inbox.RejectAsync(Actor, kind, id, b.Reason, ct);
}
