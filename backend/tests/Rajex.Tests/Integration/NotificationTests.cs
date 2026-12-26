using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class NotificationTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private async Task<int> ProcessAsync(IServiceProvider? services = null)
    {
        using var scope = (services ?? fx.Factory.Services).CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationProcessor>().RunOnceAsync();
    }

    private static async Task<JsonNode> ListAsync(Api api, CompanyCtx co, bool unreadOnly = false) =>
        Ok(await api.GetAsync($"{co.Base}/notifications?unreadOnly={unreadOnly}"));

    private static JsonArray Items(JsonNode list) => list["page"]!["items"]!.AsArray();

    private async Task<Guid> SubmittedJournalAsync(CompanyCtx co, Api maker, decimal amount = 1000)
    {
        var j = await co.CreateAsync(maker, "2026-06-01", [new("1110", amount, 0), new("3100", 0, amount)]);
        j.EnsureStatus(HttpStatusCode.Created);
        (await maker.PostAsync($"{co.Base}/journals/{Id(j.Body!)}/submit")).EnsureOk();
        return Id(j.Body!);
    }

    [PgFact]
    public async Task Approvers_are_told_and_the_maker_hears_the_decision()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (maker, _) = await co.UserAsync("Accountant");
        var (approver, _) = await co.UserAsync("Approver");
        var (viewer, _) = await co.UserAsync("Viewer");
        (await co.Admin.PostAsync($"{co.Base}/roles", new { name = "Small approver", approvalLimit = 500m, permissions = new[] { "company.view", "journal.view", "journal.approve" } })).EnsureOk();
        await co.LoadAsync();
        var (small, _) = await co.UserAsync("Small approver");
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var branchEmail = $"u{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email = branchEmail, fullName = "Branch approver", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Approver"], branchId = (Guid?)blr } } })).EnsureOk();
        var branchApprover = await fx.LoginAsync(branchEmail, ApiFixture.UserPassword);

        var j1 = await SubmittedJournalAsync(co, maker);
        Assert.True(await ProcessAsync() >= 2);   // approver and the company administrator
        // Processing again must not notify twice. The queue is shared with tests running in parallel, so the count can be
        // non-zero; the single notification asserted below is what proves no duplicate was made.
        await ProcessAsync();

        var list = await ListAsync(approver, co);
        var n = Assert.Single(Items(list));
        Assert.Equal("ApprovalRequest", n!["kind"]!.GetValue<string>());
        Assert.Contains("awaits your approval", n["title"]!.GetValue<string>());
        Assert.Equal($"journals/{j1}", n["link"]!.GetValue<string>());
        Assert.Contains("₹1,000.00", n["body"]!.GetValue<string>());
        Assert.Equal(1, list["unread"]!.GetValue<int>());
        Assert.Single(Items(await ListAsync(co.Admin, co)));
        Assert.Empty(Items(await ListAsync(maker, co)));            // the maker is not asked to approve their own journal
        Assert.Empty(Items(await ListAsync(viewer, co)));           // no approval permission
        Assert.Empty(Items(await ListAsync(branchApprover, co)));   // head-office journal, Bengaluru-only approver
        Assert.Empty(Items(await ListAsync(small, co)));            // above the role's approval limit

        var summary = Ok(await approver.GetAsync($"{co.Base}/notifications/summary"));
        Assert.Equal(1, summary["unread"]!.GetValue<int>());
        Assert.Equal(1, summary["openRequests"]!.GetValue<int>());

        // A decision resolves the request for every approver and tells the maker.
        (await approver.PostAsync($"{co.Base}/journals/{j1}/approve")).EnsureOk();
        await ProcessAsync();
        Assert.Equal(0, (await ListAsync(approver, co))["unread"]!.GetValue<int>());
        Assert.NotNull(Items(await ListAsync(co.Admin, co))[0]!["resolvedAt"]);
        var decided = Assert.Single(Items(await ListAsync(maker, co)));
        Assert.Equal("Decision", decided!["kind"]!.GetValue<string>());
        Assert.Contains("was approved and posted by Test Approver", decided["title"]!.GetValue<string>());

        // Rejection carries the reason; a small journal reaches the limited approver.
        var j2 = await SubmittedJournalAsync(co, maker, 200);
        await ProcessAsync();
        Assert.Single(Items(await ListAsync(small, co)));
        (await approver.PostAsync($"{co.Base}/journals/{j2}/reject", new { reason = "Wrong account" })).EnsureOk();
        await ProcessAsync();
        var rejected = Items(await ListAsync(maker, co, unreadOnly: true)).Single(x => x!["title"]!.GetValue<string>().Contains("rejected"));
        Assert.Equal("Reason: Wrong account", rejected!["body"]!.GetValue<string>());
        Assert.Equal(0, (await ListAsync(small, co))["unread"]!.GetValue<int>());

        // A Bengaluru journal reaches the Bengaluru approver.
        var body = new
        {
            branchId = blr, journalDate = "2026-06-02", narration = "Branch entry", type = "Manual",
            lines = new[] { new { accountId = co.Accounts["1110"], debit = 300m, credit = 0m }, new { accountId = co.Accounts["3100"], debit = 0m, credit = 300m } },
        };
        var bj = await maker.PostAsync($"{co.Base}/journals", body);
        bj.EnsureStatus(HttpStatusCode.Created);
        (await maker.PostAsync($"{co.Base}/journals/{Id(bj.Body!)}/submit")).EnsureOk();
        await ProcessAsync();
        Assert.Contains("Branch entry", Assert.Single(Items(await ListAsync(branchApprover, co)))!["body"]!.GetValue<string>());

        // Reading: only one's own notifications.
        var mine = Id(rejected);
        Assert.Equal(HttpStatusCode.NotFound, (await approver.PostAsync($"{co.Base}/notifications/{mine}/read")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await maker.PostAsync($"{co.Base}/notifications/{mine}/read")).Status);
        Assert.Equal(1, (await ListAsync(maker, co))["unread"]!.GetValue<int>());
        (await maker.PostAsync($"{co.Base}/notifications/read-all")).EnsureOk();
        Assert.Equal(0, (await ListAsync(maker, co))["unread"]!.GetValue<int>());

        var other = await fx.NewCompanyAsync();
        var (outsider, _) = await other.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{co.Base}/notifications")).Status);
        Assert.Empty(Items(await ListAsync(outsider, other)));
    }

    [PgFact]
    public async Task Low_stock_is_raised_once_and_resolved_when_the_item_no_longer_qualifies()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (viewer, _) = await co.UserAsync("Viewer");
        var unit = (await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => u!["code"]!.GetValue<string>() == "NOS")!;
        var item = new
        {
            code = "LS1", name = "Bearing", unitId = Id(unit), type = "Stock", hsnCode = "8482", gstRate = 18m, salesRate = 50m,
            reorderLevel = 10m, reorderQuantity = 25m, incomeAccountId = co.Accounts["4100"],
        };
        var r = await co.Admin.PostAsync($"{co.Base}/items", item);
        r.EnsureStatus(HttpStatusCode.Created);

        using (var scope = fx.Factory.Services.CreateScope())
        {
            var p = scope.ServiceProvider.GetRequiredService<NotificationProcessor>();
            Assert.True(await p.ScanConditionsAsync(co.Id) >= 1);
            Assert.Equal(0, await p.ScanConditionsAsync(co.Id));
        }
        var n = Items(await ListAsync(co.Admin, co)).Single(x => x!["event"]!.GetValue<string>() == "stock.low")!;
        Assert.Equal("Low stock: LS1 Bearing", n["title"]!.GetValue<string>());
        Assert.Contains("Suggested reorder quantity 25", n["body"]!.GetValue<string>());
        Assert.Contains(Items(await ListAsync(viewer, co)), x => x!["event"]!.GetValue<string>() == "stock.low");   // viewer has inventory.view

        (await co.Admin.PutAsync($"{co.Base}/items/{Id(r.Body!)}", item with { reorderLevel = 0m, reorderQuantity = 0m })).EnsureOk();
        using (var scope = fx.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<NotificationProcessor>().ScanConditionsAsync(co.Id);
        Assert.NotNull(Items(await ListAsync(co.Admin, co)).Single(x => x!["event"]!.GetValue<string>() == "stock.low")!["resolvedAt"]);
    }

    private sealed class CapturingSender : IEmailSender
    {
        public ConcurrentQueue<OutgoingEmail> Sent { get; } = new();
        public bool Fail { get; set; }
        public string Name => "Test sender";
        public bool IsConfigured => true;
        public Task SendAsync(OutgoingEmail message, CancellationToken ct)
        {
            if (Fail) throw new InvalidOperationException("relay refused");
            Sent.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    [PgFact]
    public async Task Email_is_opt_in_sent_through_the_provider_and_retried_on_failure()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (maker, _) = await co.UserAsync("Accountant");
        var (approver, approverId) = await co.UserAsync("Approver");

        // Without a provider nothing is queued, even when a user has switched e-mail on.
        var settings = Ok(await approver.PutAsync($"{co.Base}/notifications/settings", new { emailEnabled = true }));
        Assert.True(settings["emailEnabled"]!.GetValue<bool>());
        Assert.False(settings["channel"]!["configured"]!.GetValue<bool>());
        Assert.Null(settings["outbox"]);   // only administrators see the outbox
        await SubmittedJournalAsync(co, maker);
        await ProcessAsync();
        using (var scope = fx.Factory.Services.CreateScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<RajexDbContext>().EmailMessages.CountAsync(m => m.UserId == approverId));

        var sender = new CapturingSender();
        await using var withMail = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(sender)));
        var j = await SubmittedJournalAsync(co, maker, 750);
        await ProcessAsync(withMail.Services);

        using (var scope = withMail.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            var queued = await db.EmailMessages.AsNoTracking().Where(m => m.UserId == approverId).ToListAsync();
            var m = Assert.Single(queued);      // the administrator did not opt in
            Assert.Equal(EmailStatus.Pending, m.Status);

            sender.Fail = true;
            await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().SendDueAsync();
            var failed = await db.EmailMessages.AsNoTracking().SingleAsync(x => x.Id == m.Id);
            Assert.Equal(EmailStatus.Pending, failed.Status);
            Assert.Equal(1, failed.Attempts);
            Assert.Contains("relay refused", failed.LastError);
            Assert.True(failed.NextAttemptAt > DateTimeOffset.UtcNow.AddMinutes(1));
            Assert.Empty(sender.Sent);

            // Retry is due: move the attempt time back, then the provider accepts it.
            await db.EmailMessages.Where(x => x.Id == m.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
            sender.Fail = false;
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().SendDueAsync());
            var sent = await db.EmailMessages.AsNoTracking().SingleAsync(x => x.Id == m.Id);
            Assert.Equal(EmailStatus.Sent, sent.Status);
            Assert.NotNull(sent.SentAt);
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().SendDueAsync());   // never sent twice
        }
        var mail = Assert.Single(sender.Sent);
        Assert.Contains("awaits your approval", mail.Subject);
        Assert.Contains("₹750.00", mail.Body);

        Assert.Contains($"journals/{j}", (await ListAsync(approver, co))["page"]!["items"]![0]!["link"]!.GetValue<string>());
        var admin = Ok(await co.Admin.GetAsync($"{co.Base}/notifications/settings"));
        Assert.Equal(1, admin["outbox"]!["sent"]!.GetValue<int>());
    }

    /// <summary>The API next to a backup service: the times that service has left are what a test says.</summary>
    private sealed class BackedUp(ApiFixture fx, IEmailSender? mail = null) : IAsyncDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("backup-status-");
        private WebApplicationFactory<Program>? app;
        private WebApplicationFactory<Program> App => app ??= fx.Factory.WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
                { ["Backup:StatusFile"] = Path.Combine(folder.FullName, "backup"), ["Backup:DrillStatusFile"] = Path.Combine(folder.FullName, "drill"),
                  ["Backup:OffsiteStatusFile"] = Path.Combine(folder.FullName, "copy") }));
            if (mail is not null) b.ConfigureTestServices(s => s.AddSingleton(mail));
        });

        public void Reports(double backupHoursAgo, double drillHoursAgo, double? copyHoursAgo = null)
        {
            foreach (var (file, hours) in new[] { ("backup", backupHoursAgo), ("drill", drillHoursAgo), ("copy", copyHoursAgo) })
                if (hours is { } h) File.WriteAllText(Path.Combine(folder.FullName, file), DateTimeOffset.UtcNow.AddHours(-h).ToUnixTimeSeconds() + "\n");
        }
        public async Task<int> ScanAsync(bool warn, params Guid[] companies)
        {
            using var scope = App.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<NotificationProcessor>().ScanBackupsAsync(warn, companies);
        }
        public async Task<JsonNode> HealthAsync(Api user, CompanyCtx co)
        {
            var http = App.CreateClient();
            http.DefaultRequestHeaders.Authorization = user.Http.DefaultRequestHeaders.Authorization;
            return Ok(await new Api(http).GetAsync($"{co.Base}/system/health"))["backup"]!;
        }
        public async ValueTask DisposeAsync()
        {
            if (app is not null) await app.DisposeAsync();
            folder.Delete(recursive: true);
        }
    }

    [PgFact]
    public async Task Administrators_are_told_when_backups_or_restore_drills_stop()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (owner, _) = await co.UserAsync("Administrator");
        var (viewer, _) = await co.UserAsync("Viewer");
        await using var server = new BackedUp(fx);
        static string S(JsonNode n, string field) => n[field]!.GetValue<string>();
        async Task<JsonNode> LastAsync() => Items(await ListAsync(owner, co))[0]!;

        server.Reports(backupHoursAgo: 20, drillHoursAgo: 100);
        Assert.Equal(0, await server.ScanAsync(true, co.Id));

        server.Reports(backupHoursAgo: 30, drillHoursAgo: 100);
        Assert.Equal(0, await server.ScanAsync(false, co.Id));      // just started: the backup service may still be making up for it
        Assert.Empty(Items(await ListAsync(owner, co)));
        Assert.Equal(2, await server.ScanAsync(true, co.Id));       // the owner and the administrator who created the company
        Assert.Equal(0, await server.ScanAsync(true, co.Id));       // told once
        var n = Assert.Single(Items(await ListAsync(owner, co)))!;
        Assert.Equal(("Exception", "backup.stale", "No backup in the last 26 hours", "system-health"), (S(n, "kind"), S(n, "event"), S(n, "title"), S(n, "link")));
        Assert.Equal("A backup is expected every day. Open System health and check the backup service on the server.", S(n, "body"));
        Assert.Empty(Items(await ListAsync(viewer, co)));           // may not open System health
        var summary = Ok(await owner.GetAsync($"{co.Base}/notifications/summary"));
        Assert.Equal((1, 0), (summary["unread"]!.GetValue<int>(), summary["openRequests"]!.GetValue<int>()));       // nothing to approve
        var health = await server.HealthAsync(owner, co);
        Assert.Equal(("Stale", "Healthy", "NotConfigured", "The last backup is 30 hours old; backups are expected daily. The backups are only on this server; if it is lost, they are lost too."),
            (S(health, "status"), S(health, "restoreDrillStatus"), S(health, "offsiteCopyStatus"), S(health, "explanation")));
        Assert.Null(health["lastOffsiteCopyAt"]);

        // Read and then forgotten: the same notification is new again after a week.
        (await owner.PostAsync($"{co.Base}/notifications/{Id(n)}/read")).EnsureStatus(HttpStatusCode.NoContent);
        Assert.Equal(0, await server.ScanAsync(true, co.Id));
        Assert.NotNull((await LastAsync())["readAt"]);
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var id = Id(n);
            await scope.ServiceProvider.GetRequiredService<RajexDbContext>().Notifications.Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.CreatedAt, DateTimeOffset.UtcNow.AddDays(-8)));
        }
        Assert.Equal(1, await server.ScanAsync(true, co.Id));
        n = Assert.Single(Items(await ListAsync(owner, co)))!;
        Assert.Null(n["readAt"]);
        Assert.True(n["createdAt"]!.GetValue<DateTimeOffset>() > DateTimeOffset.UtcNow.AddMinutes(-5));

        // The next backup solves it, right after a start too. The drill is a matter of its own.
        server.Reports(backupHoursAgo: 1, drillHoursAgo: 245);
        Assert.Equal(0, await server.ScanAsync(false, co.Id));
        Assert.NotNull((await LastAsync())["resolvedAt"]);
        Assert.Equal(2, await server.ScanAsync(true, co.Id));
        n = await LastAsync();
        Assert.Equal(("backup.drill", "No verified restore drill in the last 9 days"), (S(n, "event"), S(n, "title")));
        Assert.Null(n["resolvedAt"]);
        Assert.Equal(1, (await ListAsync(owner, co))["unread"]!.GetValue<int>());
        health = await server.HealthAsync(owner, co);
        Assert.Equal(("Healthy", "Stale"), (S(health, "status"), S(health, "restoreDrillStatus")));

        server.Reports(backupHoursAgo: 1, drillHoursAgo: 1);
        Assert.Equal(0, await server.ScanAsync(true, co.Id));
        Assert.Equal(0, (await ListAsync(owner, co))["unread"]!.GetValue<int>());

        // Copies outside the server are up to the owner; once there were some, administrators are told when they stop.
        server.Reports(backupHoursAgo: 1, drillHoursAgo: 1, copyHoursAgo: 60);
        Assert.Equal(2, await server.ScanAsync(true, co.Id));
        n = await LastAsync();
        Assert.Equal(("backup.offsite", "No copy of the backups outside the server in the last 2 days", "system-health"), (S(n, "event"), S(n, "title"), S(n, "link")));
        Assert.Equal("Every backup should get a copy in Google Drive, in case the server is lost. Open System health and check the backup service on the server.", S(n, "body"));
        health = await server.HealthAsync(owner, co);
        Assert.Equal(("Healthy", "Stale"), (S(health, "status"), S(health, "offsiteCopyStatus")));
        Assert.Equal(60, (DateTimeOffset.UtcNow - health["lastOffsiteCopyAt"]!.GetValue<DateTimeOffset>()).TotalHours, 0.1);
        server.Reports(backupHoursAgo: 1, drillHoursAgo: 1, copyHoursAgo: 1);
        Assert.Equal(0, await server.ScanAsync(true, co.Id));
        Assert.Equal(0, (await ListAsync(owner, co))["unread"]!.GetValue<int>());
    }

    [PgFact]
    public async Task A_warning_about_backups_is_mailed_once_however_many_companies_someone_manages()
    {
        var one = await fx.NewCompanyAsync();
        var two = await fx.NewCompanyAsync();
        var email = $"u{Guid.NewGuid():N}@test.rajex";
        foreach (var co in new[] { one, two })
            (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Owner", initialPassword = ApiFixture.UserPassword, roles = new[] { new { roleId = co.Roles["Administrator"] } } })).EnsureOk();
        var owner = await fx.LoginAsync(email, ApiFixture.UserPassword);
        (await owner.PutAsync($"{one.Base}/notifications/settings", new { emailEnabled = true })).EnsureOk();

        await using var server = new BackedUp(fx, new CapturingSender());
        server.Reports(backupHoursAgo: 48, drillHoursAgo: 48);
        Assert.Equal(4, await server.ScanAsync(true, one.Id, two.Id));      // the owner and the administrator, in both companies
        foreach (var co in new[] { one, two }) Assert.Single(Items(await ListAsync(owner, co)));
        using var scope = fx.Factory.Services.CreateScope();
        var mail = await scope.ServiceProvider.GetRequiredService<RajexDbContext>().EmailMessages.AsNoTracking().SingleAsync(m => m.ToAddress == email);
        Assert.EndsWith("No backup in the last 26 hours", mail.Subject);
    }
}
