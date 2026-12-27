using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Admin;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

/// <summary>Work in the background: a job that cannot be done, or that waits for a server elsewhere, holds up nobody else.</summary>
[Collection("api")]
public class BackgroundJobsTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string? S(JsonNode n, string p) => n[p]?.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private async Task DoAsync<T>(Func<T, Task> work, IServiceProvider? sp = null) where T : notnull
    {
        using var scope = (sp ?? fx.Factory.Services).CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<T>());
    }

    private static async Task UntilAsync(Func<Task<bool>> done, string what)
    {
        for (var waited = Stopwatch.StartNew(); !await done(); await Task.Delay(100))
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), $"{what} within 20 seconds");
    }

    // ------------------------------------------------------------------ scheduled reports

    private static async Task<Guid> SavedReportAsync(CompanyCtx co, string name)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/report-builder/saved", new { name, dataSource = "journals", columns = new[] { "number", "status" }, isShared = true });
        r.EnsureStatus(HttpStatusCode.Created);
        return Id(r.Body!);
    }

    private static async Task<Guid> ScheduleAsync(CompanyCtx co, Api owner, string name, Guid savedReportId) =>
        Id(Ok(await owner.PostAsync($"{co.Base}/reports/schedules", new { name, savedReportId, frequency = "Daily", runHourUtc = 6, recipients = new[] { $"{co.Id:N}@example.test" } })));

    /// <summary>The time of these schedules has come, the first one's first.</summary>
    private Task DueAsync(params Guid[] schedules) => DoAsync<RajexDbContext>(async db =>
    {
        for (var i = 0; i < schedules.Length; i++)
        {
            var (id, at) = (schedules[i], DateTimeOffset.UtcNow.AddHours(i - schedules.Length));
            await db.ScheduledReports.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.NextRunAt, at));
        }
    });

    private Task RunDueAsync() => DoAsync<AutomationService>(a => a.ProcessDueSchedulesOnceAsync());

    private static async Task<JsonNode> ShownAsync(CompanyCtx co, Guid schedule, string? language = null) =>
        Ok(await co.Admin.SendAsync(HttpMethod.Get, $"{co.Base}/reports/schedules", null, language is null ? null : new Dictionary<string, string> { ["Accept-Language"] = language }))
            .AsArray().Single(s => Id(s!) == schedule)!;

    private static async Task<JsonArray> RunsAsync(CompanyCtx co, Guid schedule) => Ok(await co.Admin.GetAsync($"{co.Base}/reports/schedules/{schedule}/runs")).AsArray();

    [PgFact]
    public async Task A_scheduled_report_that_cannot_run_says_why_and_the_others_run()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var saved = await SavedReportAsync(co, "Journals");
        var (owner, ownerId) = await co.UserAsync("Viewer");
        var refused = await ScheduleAsync(co, owner, "Of someone who changes to the store", saved);
        var good = await ScheduleAsync(co, co.Admin, "Of the administrator", saved);
        (await co.Admin.PutAsync($"{co.Base}/users/{ownerId}/roles", new { roles = new[] { new { roleId = co.Roles["Storekeeper"] } } })).EnsureStatus(HttpStatusCode.NoContent);

        await DueAsync(refused, good);
        await RunDueAsync();

        var ran = await ShownAsync(co, good);
        Assert.Equal("GeneratedOnly", S(ran, "lastStatus"));        // no mail server in this test
        Assert.NotNull(S(ran, "lastRunAt"));
        var failed = await ShownAsync(co, refused);
        Assert.Equal("Failed", S(failed, "lastStatus"));
        Assert.Equal("Missing permission 'journal.view'.", S(failed, "lastError"));
        Assert.True(failed["nextRunAt"]!.GetValue<DateTimeOffset>() > DateTimeOffset.UtcNow, "it comes again at its next time, not at once");
        Assert.Contains("journal.view", S(await ShownAsync(co, refused, "ta"), "lastError"));
        Assert.DoesNotContain("Missing", S(await ShownAsync(co, refused, "ta"), "lastError"));
        var run = Assert.Single(await RunsAsync(co, refused))!;
        Assert.Equal(("Failed", 0, "Missing permission 'journal.view'."), (S(run, "status"), run["rowCount"]!.GetValue<int>(), S(run, "error")));

        await RunDueAsync();
        Assert.Single(await RunsAsync(co, refused));
        Assert.Single(await RunsAsync(co, good));

        // Someone who may see the journals runs it by hand: it works, and the old reason is gone. By hand, a refusal is an answer.
        Assert.Equal("GeneratedOnly", S(Ok(await co.Admin.PostAsync($"{co.Base}/reports/schedules/{refused}/run"))["run"]!, "status"));
        Assert.Equal("GeneratedOnly", S(await ShownAsync(co, refused), "lastStatus"));
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync($"{co.Base}/reports/schedules/{refused}/run")).Status);
    }

    [PgFact]
    public async Task What_went_wrong_inside_the_server_is_not_shown()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (broken, good) = (await SavedReportAsync(co, "Broken"), await SavedReportAsync(co, "Good"));
        var (first, second) = (await ScheduleAsync(co, co.Admin, "Broken", broken), await ScheduleAsync(co, co.Admin, "Good", good));
        await DoAsync<RajexDbContext>(db => db.SavedReports.Where(r => r.Id == broken).ExecuteUpdateAsync(u => u.SetProperty(r => r.ColumnsJson, "{\"secret\":")));

        await DueAsync(first, second);
        await RunDueAsync();

        Assert.Equal("GeneratedOnly", S(await ShownAsync(co, second), "lastStatus"));
        var failed = await ShownAsync(co, first);
        Assert.Equal(("Failed", "The report could not be generated."), (S(failed, "lastStatus"), S(failed, "lastError")));
        Assert.NotEqual(S(failed, "lastError"), S(await ShownAsync(co, first, "ta"), "lastError"));
    }

    [PgFact]
    public async Task The_schedule_of_someone_who_has_left_is_marked_and_the_others_run()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var saved = await SavedReportAsync(co, "Journals");
        var (owner, ownerId) = await co.UserAsync("Viewer");
        var (left, good) = (await ScheduleAsync(co, owner, "Of someone who left", saved), await ScheduleAsync(co, co.Admin, "Of the administrator", saved));
        (await co.Admin.DeleteAsync($"{co.Base}/users/{ownerId}")).EnsureStatus(HttpStatusCode.NoContent);

        await DueAsync(left, good);
        await RunDueAsync();

        Assert.Equal("GeneratedOnly", S(await ShownAsync(co, good), "lastStatus"));
        var failed = await ShownAsync(co, left);
        Assert.Equal(("Failed", "Schedule owner is inactive."), (S(failed, "lastStatus"), S(failed, "lastError")));
        Assert.NotEqual(S(failed, "lastError"), S(await ShownAsync(co, left, "ta"), "lastError"));
    }

    // ------------------------------------------------------------------ webhooks

    [PgFact]
    public async Task A_webhook_server_that_does_not_answer_has_failed_and_the_others_get_theirs()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        using var silent = new TcpListener(IPAddress.Loopback, 0);      // takes the connection and says nothing
        silent.Start();
        async Task<Guid> HookAsync(string name, int port)
        {
            var hook = Id(Ok(await co.Admin.PostAsync($"{co.Base}/admin/webhooks", new { name, url = "https://hooks.example.test/x", events = new[] { "journal.posted" } }))["webhook"]!);
            Ok(await co.Admin.PostAsync($"{co.Base}/admin/webhooks/{hook}/test"));
            await DoAsync<RajexDbContext>(db => db.WebhookSubscriptions.Where(w => w.Id == hook).ExecuteUpdateAsync(u => u.SetProperty(w => w.Url, $"https://127.0.0.1:{port}/")));
            return hook;
        }
        var waiting = await HookAsync("Silent", ((IPEndPoint)silent.LocalEndpoint).Port);
        var closed = await HookAsync("Nobody there", 1);

        await DoAsync<AutomationService>(a => a.ProcessWebhooksOnceAsync());

        var hooks = Ok(await co.Admin.GetAsync($"{co.Base}/admin/webhooks")).AsArray();
        foreach (var hook in new[] { waiting, closed })
        {
            var shown = hooks.Single(h => Id(h!) == hook)!;
            Assert.Equal(1, shown["consecutiveFailures"]!.GetValue<int>());
            Assert.False(string.IsNullOrEmpty(S(shown, "lastError")));
        }
        Assert.Contains("10", S(hooks.Single(h => Id(h!) == waiting)!, "lastError"));       // seconds without an answer
        // Both are tried again later, not in every round.
        await DoAsync<AutomationService>(a => a.ProcessWebhooksOnceAsync());
        await DoAsync<RajexDbContext>(async db => Assert.All(await db.WebhookDeliveries.AsNoTracking().Where(d => d.CompanyId == co.Id).ToListAsync(), d => Assert.Equal(1, d.Attempts)));
    }

    // ------------------------------------------------------------------ the worker

    /// <summary>Takes every mail, but never comes back from one to this address.</summary>
    private sealed class HangingSender(string address) : IEmailSender
    {
        public ConcurrentQueue<OutgoingEmail> Sent { get; } = new();
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Name => "Test sender";
        public bool IsConfigured => true;
        public async Task SendAsync(OutgoingEmail message, CancellationToken ct)
        {
            if (message.To == address)
            {
                Asked.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
            Sent.Enqueue(message);
        }
    }

    [PgFact]
    public async Task While_one_mail_hangs_people_are_notified_and_reports_are_sent()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (maker, _) = await co.UserAsync("Accountant");
        var (approver, _) = await co.UserAsync("Approver");
        var schedule = await ScheduleAsync(co, co.Admin, "Journals every day", await SavedReportAsync(co, "Journals"));
        var stuck = new EmailMessage { ToAddress = $"stuck-{Guid.NewGuid():N}@example.test", Subject = "x", Body = "x", NextAttemptAt = DateTimeOffset.UtcNow.AddHours(-1), CreatedAt = DateTimeOffset.UtcNow.AddYears(-1) };
        await DoAsync<RajexDbContext>(async db => { db.EmailMessages.Add(stuck); await db.SaveChangesAsync(); });
        var sender = new HangingSender(stuck.ToAddress);
        try
        {
            await using var app = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IEmailSender>(sender);
                s.Configure<NotificationOptions>(o => { o.WorkerEnabled = true; o.PollSeconds = 1; });
                s.AddHostedService<NotificationWorker>();
            }));
            _ = app.Server;     // starts the worker
            await sender.Asked.Task.WaitAsync(TimeSpan.FromSeconds(20));

            var journal = await co.CreateAsync(maker, "2026-06-01", [new("1110", 500, 0), new("3100", 0, 500)]);
            journal.EnsureStatus(HttpStatusCode.Created);
            (await maker.PostAsync($"{co.Base}/journals/{Id(journal.Body!)}/submit")).EnsureOk();
            await DueAsync(schedule);

            await UntilAsync(async () => Ok(await approver.GetAsync($"{co.Base}/notifications"))["page"]!["items"]!.AsArray().Count > 0, "The approver is notified");
            await UntilAsync(() => Task.FromResult(sender.Sent.Any(m => m.To == $"{co.Id:N}@example.test")), "The report is sent");
            var mail = sender.Sent.First(m => m.To == $"{co.Id:N}@example.test");
            Assert.Contains("Number", Encoding.UTF8.GetString(mail.Attachment!.Content));
        }
        finally
        {
            await DoAsync<RajexDbContext>(db => db.EmailMessages.Where(m => m.Id == stuck.Id).ExecuteDeleteAsync());
        }
    }

    [PgFact]
    public async Task When_notifications_fail_reports_are_sent_and_the_health_page_knows()
    {
        var co = await fx.NewCompanyAsync();
        var schedule = await ScheduleAsync(co, co.Admin, "Journals every day", await SavedReportAsync(co, "Journals"));
        await DueAsync(schedule);
        var sender = new HangingSender("");
        await using var app = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<IEmailSender>(sender);
            s.AddScoped<NotificationProcessor>(_ => throw new InvalidOperationException("broken"));
            s.Configure<NotificationOptions>(o => { o.WorkerEnabled = true; o.PollSeconds = 1; });
            s.AddHostedService<NotificationWorker>();
        }));
        var beat = app.Services.GetRequiredService<WorkerHeartbeat>();
        await UntilAsync(() => Task.FromResult(sender.Sent.Any(m => m.To == $"{co.Id:N}@example.test")), "The report is sent");
        await UntilAsync(() => Task.FromResult(beat.ConsecutiveFailures >= 3), "Three failures are counted");
        Assert.Null(beat.LastSuccess);
    }
}
