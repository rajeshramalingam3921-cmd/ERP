using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>My Tasks: raise and assign, who may see and change a task, completing and cancelling, links stay inside the application,
/// and service tickets assigned to the caller appear only while CRM is on.</summary>
[Collection("api")]
public class MyTaskTests(ApiFixture fx)
{
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }

    [PgFact]
    public async Task Tasks_are_private_to_the_raiser_and_assignee_and_follow_their_lifecycle()
    {
        var co = await fx.NewCompanyAsync();
        var (sales, salesId) = await co.UserAsync("Sales");
        var (viewer, _) = await co.UserAsync("Viewer");

        // Assignees are the company's active members, by name only.
        var assignees = OkBody(await sales.GetAsync($"{co.Base}/my-tasks/assignees")).AsArray();
        Assert.Contains(assignees, a => a!["userId"]!.GetValue<Guid>() == salesId);
        Assert.Null(assignees[0]!["email"]);

        // The administrator raises a task for the sales user; an overdue one and a later one.
        var t = OkBody(await co.Admin.PostAsync($"{co.Base}/my-tasks", new
        {
            title = "Call back customer about the quote", notes = "Wants a revised price", assignedToUserId = salesId,
            dueDate = "2026-01-05", priority = "High", link = "/quotations/",
        }));
        Assert.Equal("quotations", S(t, "link"));
        Assert.Equal("Open", S(t, "status"));
        var taskId = Id(t);
        OkBody(await co.Admin.PostAsync($"{co.Base}/my-tasks", new { title = "Own reminder", priority = "Low" }));

        // Links must be pages of the application, and the assignee must belong to the company.
        var bad = await co.Admin.PostAsync($"{co.Base}/my-tasks", new { title = "x", priority = "Normal", link = "https://example.com" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.Status);
        Assert.Equal("task.link", bad.Code);
        var other = await fx.NewCompanyAsync();
        var (outsider, outsiderId) = await other.UserAsync("Sales");
        var stranger = await co.Admin.PostAsync($"{co.Base}/my-tasks", new { title = "x", priority = "Normal", assignedToUserId = outsiderId });
        Assert.Equal("task.assignee", stranger.Code);

        // The assignee sees it as theirs, overdue; the raiser sees it under "assigned by me"; nobody else sees it.
        var mine = OkBody(await sales.GetAsync($"{co.Base}/my-tasks"));
        var row = mine["tasks"]!.AsArray().Single()!;
        Assert.Equal(taskId, Id(row));
        Assert.True(row["overdue"]!.GetValue<bool>());
        Assert.False(row["canEdit"]!.GetValue<bool>());
        Assert.True(row["canComplete"]!.GetValue<bool>());
        Assert.Equal(1, mine["summary"]!["open"]!.GetValue<int>());
        Assert.Equal(1, mine["summary"]!["overdue"]!.GetValue<int>());
        var assigned = OkBody(await co.Admin.GetAsync($"{co.Base}/my-tasks?view=assigned")).AsObject()["tasks"]!.AsArray();
        Assert.Equal(taskId, Id(assigned.Single()!));
        Assert.Empty(OkBody(await viewer.GetAsync($"{co.Base}/my-tasks?status=all"))["tasks"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.PostAsync($"{co.Base}/my-tasks/{taskId}/complete")).Status);

        // Only the raiser edits or cancels; the assignee completes, repeats are harmless, and can reopen.
        var edit = new { title = "Changed", priority = "Normal", assignedToUserId = salesId };
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PutAsync($"{co.Base}/my-tasks/{taskId}", edit)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync($"{co.Base}/my-tasks/{taskId}/cancel", new { reason = "no" })).Status);
        Assert.Equal("Done", S(OkBody(await sales.PostAsync($"{co.Base}/my-tasks/{taskId}/complete")), "status"));
        Assert.Equal("Done", S(OkBody(await sales.PostAsync($"{co.Base}/my-tasks/{taskId}/complete")), "status"));
        Assert.Empty(OkBody(await sales.GetAsync($"{co.Base}/my-tasks"))["tasks"]!.AsArray());
        Assert.Single(OkBody(await sales.GetAsync($"{co.Base}/my-tasks?status=closed"))["tasks"]!.AsArray());
        Assert.Equal("task.closed", (await co.Admin.PutAsync($"{co.Base}/my-tasks/{taskId}", edit)).Code);
        Assert.Equal("Open", S(OkBody(await sales.PostAsync($"{co.Base}/my-tasks/{taskId}/reopen")), "status"));
        Assert.Equal("Changed", S(OkBody(await co.Admin.PutAsync($"{co.Base}/my-tasks/{taskId}", edit)), "title"));
        var cancelled = OkBody(await co.Admin.PostAsync($"{co.Base}/my-tasks/{taskId}/cancel", new { reason = "Customer placed the order" }));
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.Equal("task.cancelled", (await sales.PostAsync($"{co.Base}/my-tasks/{taskId}/reopen")).Code);
        Assert.Equal("task.closed", (await sales.PostAsync($"{co.Base}/my-tasks/{taskId}/complete")).Code);

        // Tasks belong to one company: the outsider cannot reach them through their own company either.
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync($"{other.Base}/my-tasks/{taskId}/complete")).Status);
        Assert.Equal("task.view", (await sales.GetAsync($"{co.Base}/my-tasks?view=everyone")).Code);
    }

    [PgFact]
    public async Task Service_tickets_assigned_to_me_are_listed_while_crm_is_on()
    {
        var co = await fx.NewCompanyAsync();
        var (sales, salesId) = await co.UserAsync("Sales");
        var (hr, _) = await co.UserAsync("HR");
        var customerId = await co.CustomerAsync();
        var ticket = OkBody(await co.Admin.PostAsync($"{co.Base}/crm/tickets", new
        {
            customerId, subject = "Pump noise", priority = "High", status = "Open", openedOn = "2026-05-15", dueOn = "2026-05-18", assignedToUserId = salesId,
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/crm/tickets", new { customerId, subject = "Not mine", priority = "Low", status = "Open", openedOn = "2026-05-15" }));

        var list = OkBody(await sales.GetAsync($"{co.Base}/my-tasks"));
        var mine = list["tickets"]!.AsArray().Single()!;
        Assert.Equal(Id(ticket), Id(mine));
        Assert.True(mine["overdue"]!.GetValue<bool>());
        // Without the sales permission there is no ticket list at all.
        Assert.Null(OkBody(await hr.GetAsync($"{co.Base}/my-tasks"))["tickets"]);

        OkBody(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "CRM" } }));
        Assert.Null(OkBody(await sales.GetAsync($"{co.Base}/my-tasks"))["tickets"]);
    }
}
