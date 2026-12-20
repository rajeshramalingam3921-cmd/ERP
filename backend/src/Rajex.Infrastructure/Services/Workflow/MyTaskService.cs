using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Crm;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Workflow;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Workflow;

public record UserTaskInput([Required, MaxLength(200)] string Title, [MaxLength(2000)] string? Notes, Guid? AssignedToUserId, DateOnly? DueDate,
    UserTaskPriority Priority, [MaxLength(200)] string? Link);
public record UserTaskCancelInput([Required, MaxLength(500)] string Reason);
public record UserTaskView(Guid Id, string Title, string? Notes, Guid AssignedToUserId, string AssignedToName, Guid? CreatedBy, string? CreatedByName,
    DateOnly? DueDate, UserTaskPriority Priority, UserTaskStatus Status, string? Link, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt,
    string? CancelReason, bool Overdue, bool CanEdit, bool CanComplete, bool CanCancel);
/// <summary>A service ticket assigned to the caller (shown on My Tasks; worked on the service ticket page).</summary>
public record MyTicketView(Guid Id, string Number, string Subject, TicketPriority Priority, TicketStatus Status, DateOnly OpenedOn, DateOnly? DueOn, bool Overdue);
public record MyTaskSummary(int Open, int Overdue, int DueToday);
/// <summary><see cref="Tickets"/> is null when the caller may not see service tickets or CRM is switched off.</summary>
public record MyTaskList(MyTaskSummary Summary, IReadOnlyList<UserTaskView> Tasks, IReadOnlyList<MyTicketView>? Tickets);
public record TaskAssignee(Guid UserId, string Name);

/// <summary>
/// My Tasks: to-dos for company members. Any member may raise a task for themselves or another active member of the company.
/// Only the person who raised a task may edit or cancel it; the assignee or the person who raised it may mark it done or reopen it.
/// A task is visible only to those two people. Every change is audited.
/// </summary>
public partial class MyTaskService(RajexDbContext db, AuditWriter audit)
{
    private const int MaxRows = 500;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*(/[a-z0-9-]+)*$")]
    private static partial Regex LinkPattern();

    public async Task<MyTaskList> ListAsync(Actor actor, string? view, string? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var me = actor.UserId;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var mine = db.UserTasks.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId);
        var q = view switch
        {
            null or "" or "mine" => mine.Where(t => t.AssignedToUserId == me),
            "assigned" => mine.Where(t => t.CreatedBy == me && t.AssignedToUserId != me),
            _ => throw new BusinessRuleException("task.view", "View must be mine or assigned."),
        };
        q = status switch
        {
            null or "" or "open" => q.Where(t => t.Status == UserTaskStatus.Open),
            "closed" => q.Where(t => t.Status != UserTaskStatus.Open),
            "all" => q,
            _ => throw new BusinessRuleException("task.status", "Status must be open, closed or all."),
        };
        var rows = await q.OrderBy(t => t.Status).ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate)
            .ThenByDescending(t => t.Priority).ThenBy(t => t.CreatedAt).Take(MaxRows).ToListAsync(ct);
        var names = await NamesAsync(rows.SelectMany(r => new[] { r.AssignedToUserId, r.CreatedBy ?? Guid.Empty }), ct);

        var open = db.UserTasks.Where(t => t.CompanyId == actor.CompanyId && t.AssignedToUserId == me && t.Status == UserTaskStatus.Open);
        var summary = new MyTaskSummary(await open.CountAsync(ct), await open.CountAsync(t => t.DueDate < today, ct), await open.CountAsync(t => t.DueDate == today, ct));

        IReadOnlyList<MyTicketView>? tickets = null;
        if (actor.Has(Permissions.SalesView) && await CrmOnAsync(actor, ct))
        {
            tickets = (await db.ServiceTickets.AsNoTracking()
                    .Where(t => t.CompanyId == actor.CompanyId && t.AssignedToUserId == me && (t.Status == TicketStatus.Open || t.Status == TicketStatus.InProgress))
                    .OrderBy(t => t.DueOn == null).ThenBy(t => t.DueOn).ThenBy(t => t.OpenedOn).Take(MaxRows).ToListAsync(ct))
                .Select(t => new MyTicketView(t.Id, t.Number, t.Subject, t.Priority, t.Status, t.OpenedOn, t.DueOn, t.DueOn < today)).ToList();
        }
        return new MyTaskList(summary, rows.Select(r => View(actor, r, names, today)).ToList(), tickets);
    }

    /// <summary>Active members of the company, for choosing an assignee. Names only.</summary>
    public async Task<IReadOnlyList<TaskAssignee>> AssigneesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        return await (from r in db.UserCompanyRoles join u in db.Users on r.UserId equals u.Id
                      where r.CompanyId == actor.CompanyId && u.IsActive
                      select new { u.Id, u.FullName }).Distinct().OrderBy(x => x.FullName)
            .Select(x => new TaskAssignee(x.Id, x.FullName)).ToListAsync(ct);
    }

    public async Task<UserTaskView> CreateAsync(Actor actor, UserTaskInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var t = new UserTask { CompanyId = actor.CompanyId, CreatedBy = actor.UserId };
        await ApplyAsync(actor, t, input, ct);
        db.UserTasks.Add(t);
        audit.Add(actor.CompanyId, "user_task.created", nameof(UserTask), t.Id, new { t.Title, t.AssignedToUserId, t.DueDate, t.Priority });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, t.Id, ct);
    }

    public async Task<UserTaskView> UpdateAsync(Actor actor, Guid id, UserTaskInput input, CancellationToken ct = default)
    {
        var t = await LoadAsync(actor, id, ct);
        if (t.CreatedBy != actor.UserId) throw new ForbiddenException("Only the person who raised this task can change it.");
        if (t.Status != UserTaskStatus.Open) throw new BusinessRuleException("task.closed", "Only open tasks can be changed.");
        var before = new { t.Title, t.AssignedToUserId, t.DueDate, t.Priority };
        await ApplyAsync(actor, t, input, ct);
        audit.Add(actor.CompanyId, "user_task.updated", nameof(UserTask), t.Id, new { before, after = new { t.Title, t.AssignedToUserId, t.DueDate, t.Priority } });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, t.Id, ct);
    }

    public async Task<UserTaskView> CompleteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var t = await LoadAsync(actor, id, ct);
        if (t.Status == UserTaskStatus.Done) return await GetAsync(actor, id, ct); // a repeated click changes nothing
        if (t.Status != UserTaskStatus.Open) throw new BusinessRuleException("task.closed", "This task was cancelled.");
        t.Status = UserTaskStatus.Done;
        t.CompletedAt = DateTimeOffset.UtcNow;
        t.CompletedBy = actor.UserId;
        audit.Add(actor.CompanyId, "user_task.completed", nameof(UserTask), t.Id, new { t.Title });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<UserTaskView> ReopenAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var t = await LoadAsync(actor, id, ct);
        if (t.Status == UserTaskStatus.Open) return await GetAsync(actor, id, ct);
        if (t.Status != UserTaskStatus.Done) throw new BusinessRuleException("task.cancelled", "A cancelled task cannot be reopened.");
        t.Status = UserTaskStatus.Open;
        t.CompletedAt = null;
        t.CompletedBy = null;
        audit.Add(actor.CompanyId, "user_task.reopened", nameof(UserTask), t.Id, new { t.Title });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<UserTaskView> CancelAsync(Actor actor, Guid id, UserTaskCancelInput input, CancellationToken ct = default)
    {
        var t = await LoadAsync(actor, id, ct);
        if (t.CreatedBy != actor.UserId) throw new ForbiddenException("Only the person who raised this task can cancel it.");
        if (t.Status != UserTaskStatus.Open) throw new BusinessRuleException("task.closed", "Only open tasks can be cancelled.");
        t.CancelReason = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("task.reason", "A reason is required.");
        t.Status = UserTaskStatus.Cancelled;
        audit.Add(actor.CompanyId, "user_task.cancelled", nameof(UserTask), t.Id, new { t.Title, reason = t.CancelReason });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private async Task<UserTaskView> GetAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var t = await LoadAsync(actor, id, ct, tracking: false);
        var names = await NamesAsync([t.AssignedToUserId, t.CreatedBy ?? Guid.Empty], ct);
        return View(actor, t, names, DateOnly.FromDateTime(DateTime.UtcNow));
    }

    /// <summary>A task of the company that the caller raised or is assigned; anything else reads as not found.</summary>
    private async Task<UserTask> LoadAsync(Actor actor, Guid id, CancellationToken ct, bool tracking = true)
    {
        actor.Require(Permissions.CompanyView);
        var q = tracking ? db.UserTasks : db.UserTasks.AsNoTracking();
        return await q.FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == actor.CompanyId
                                               && (t.AssignedToUserId == actor.UserId || t.CreatedBy == actor.UserId), ct)
               ?? throw new NotFoundException("Task not found.");
    }

    private async Task ApplyAsync(Actor actor, UserTask t, UserTaskInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Priority)) throw new BusinessRuleException("validation", "Unknown priority.");
        t.Title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("task.title", "A title is required.");
        t.Notes = PurchasingSupport.Clean(input.Notes, 2000);
        var link = PurchasingSupport.Clean(input.Link, 200)?.Trim('/').ToLowerInvariant();
        if (link is not null && !LinkPattern().IsMatch(link))
            throw new BusinessRuleException("task.link", "The link must be a page of this application, such as purchase-orders.");
        t.Link = link;
        var assignee = input.AssignedToUserId ?? actor.UserId;
        if (assignee != actor.UserId)
        {
            var member = await (from r in db.UserCompanyRoles join u in db.Users on r.UserId equals u.Id
                                where r.CompanyId == actor.CompanyId && r.UserId == assignee && u.IsActive select r.Id).AnyAsync(ct);
            if (!member) throw new BusinessRuleException("task.assignee", "The assignee is not an active member of this company.");
        }
        t.AssignedToUserId = assignee;
        t.DueDate = input.DueDate;
        t.Priority = input.Priority;
    }

    private async Task<bool> CrmOnAsync(Actor actor, CancellationToken ct) =>
        !ModuleSwitches.Parse(await db.Companies.Where(x => x.Id == actor.CompanyId).Select(x => x.DisabledModules).FirstAsync(ct)).Contains("CRM");

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var set = ids.Where(i => i != Guid.Empty).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => set.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    private static UserTaskView View(Actor actor, UserTask t, Dictionary<Guid, string> names, DateOnly today)
    {
        var open = t.Status == UserTaskStatus.Open;
        var raisedByMe = t.CreatedBy == actor.UserId;
        return new UserTaskView(t.Id, t.Title, t.Notes, t.AssignedToUserId, names.GetValueOrDefault(t.AssignedToUserId, "—"), t.CreatedBy,
            t.CreatedBy is { } c ? names.GetValueOrDefault(c) : null, t.DueDate, t.Priority, t.Status, t.Link, t.CreatedAt, t.CompletedAt, t.CancelReason,
            open && t.DueDate < today, open && raisedByMe, t.Status != UserTaskStatus.Cancelled, open && raisedByMe);
    }
}
