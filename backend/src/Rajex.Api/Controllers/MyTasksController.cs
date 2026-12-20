using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Workflow;

namespace Rajex.Api.Controllers;

/// <summary>My Tasks: to-dos raised for company members, plus service tickets assigned to the caller. A task is visible only to the
/// person who raised it and the assignee.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/my-tasks")]
public class MyTasksController(MyTaskService tasks) : ControllerBase
{
    private Rajex.Infrastructure.Services.Actor Actor => HttpContext.GetActor();

    [HttpGet] public Task<MyTaskList> List(Guid companyId, [FromQuery] string? view, [FromQuery] string? status, CancellationToken ct) => tasks.ListAsync(Actor, view, status, ct);
    [HttpGet("assignees")] public Task<IReadOnlyList<TaskAssignee>> Assignees(Guid companyId, CancellationToken ct) => tasks.AssigneesAsync(Actor, ct);
    [HttpPost] public Task<UserTaskView> Create(Guid companyId, UserTaskInput body, CancellationToken ct) => tasks.CreateAsync(Actor, body, ct);
    [HttpPut("{id:guid}")] public Task<UserTaskView> Update(Guid companyId, Guid id, UserTaskInput body, CancellationToken ct) => tasks.UpdateAsync(Actor, id, body, ct);
    [HttpPost("{id:guid}/complete")] public Task<UserTaskView> Complete(Guid companyId, Guid id, CancellationToken ct) => tasks.CompleteAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reopen")] public Task<UserTaskView> Reopen(Guid companyId, Guid id, CancellationToken ct) => tasks.ReopenAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<UserTaskView> Cancel(Guid companyId, Guid id, UserTaskCancelInput body, CancellationToken ct) => tasks.CancelAsync(Actor, id, body, ct);
}
