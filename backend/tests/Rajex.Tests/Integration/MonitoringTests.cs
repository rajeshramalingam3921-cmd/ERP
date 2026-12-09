using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Attachments;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class MonitoringTests(ApiFixture fx)
{
    private sealed class BrokenStorage : IFileStorage
    {
        public string Name => "Broken";
        public bool IsConfigured => true;
        public Task SaveAsync(string key, Stream content, CancellationToken ct) => throw new IOException("disk /secret/path full");
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct) => throw new IOException("disk /secret/path full");
        public Task CheckAsync(CancellationToken ct) => throw new IOException("disk /secret/path full");
    }

    private static async Task<(HttpStatusCode Status, JsonNode Body, string Text)> GetAsync(HttpClient http, string url)
    {
        var res = await http.GetAsync(url);
        var text = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, text.StartsWith('{') ? JsonNode.Parse(text)! : new JsonObject(), text);
    }

    private static string Check(JsonNode body, string name) =>
        body["checks"]!.AsArray().Single(c => c!["name"]!.GetValue<string>() == name)!["status"]!.GetValue<string>();

    private WebApplicationFactory<Program> With(Action<IServiceCollection>? services = null, Dictionary<string, string?>? settings = null) =>
        fx.Factory.WithWebHostBuilder(b =>
        {
            if (settings is not null) b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
            if (services is not null) b.ConfigureTestServices(services);
        });

    [PgFact]
    public async Task Liveness_and_readiness_report_each_dependency()
    {
        var http = fx.Factory.CreateClient();
        var live = await GetAsync(http, "/health/live");
        Assert.Equal(HttpStatusCode.OK, live.Status);
        Assert.Equal("Healthy", live.Body["status"]!.GetValue<string>());
        Assert.Empty(live.Body["checks"]!.AsArray());   // liveness touches no dependency

        var ready = await GetAsync(http, "/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.Status);
        Assert.Equal("Healthy", ready.Body["status"]!.GetValue<string>());
        foreach (var name in new[] { "database", "migrations", "storage", "notification_worker", "email_outbox" })
            Assert.Equal("Healthy", Check(ready.Body, name));
        Assert.Contains("disabled", ready.Text);   // tests run without the worker
        Assert.Equal("no-store", (await http.GetAsync("/health/ready")).Headers.CacheControl?.ToString());
    }

    [PgFact]
    public async Task Broken_storage_degrades_without_leaking_details()
    {
        await using var app = With(s => s.Replace(ServiceDescriptor.Singleton<IFileStorage>(new BrokenStorage())));
        var ready = await GetAsync(app.CreateClient(), "/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.Status);          // still serving: accounting works without attachments
        Assert.Equal("Degraded", ready.Body["status"]!.GetValue<string>());
        Assert.Equal("Degraded", Check(ready.Body, "storage"));
        Assert.Equal("Healthy", Check(ready.Body, "database"));
        Assert.DoesNotContain("/secret/path", ready.Text);

        await using var off = With(s => s.Replace(ServiceDescriptor.Singleton<IFileStorage>(new UnconfiguredFileStorage())));
        var r2 = await GetAsync(off.CreateClient(), "/health/ready");
        Assert.Equal("Degraded", Check(r2.Body, "storage"));
        Assert.Contains("not configured", r2.Text);
    }

    [PgFact]
    public async Task Unreachable_database_makes_the_instance_not_ready()
    {
        await using var app = With(s =>
        {
            s.RemoveAll<DbContextOptions<RajexDbContext>>();
            s.AddDbContext<RajexDbContext>(o => DesignTimeFactory.Configure(o, "Host=127.0.0.1;Port=1;Database=none;Username=x;Password=x;Timeout=2"));
        }, new() { ["Database:MigrateOnStartup"] = "false", ["Bootstrap:AdminEmail"] = "", ["Bootstrap:AdminPassword"] = "" });
        var http = app.CreateClient();
        var ready = await GetAsync(http, "/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.Status);
        Assert.Equal("Unhealthy", Check(ready.Body, "database"));
        Assert.DoesNotContain("127.0.0.1", ready.Text);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/live")).StatusCode);   // alive, so not restarted in a loop
    }

    [PgFact]
    public async Task Stalled_worker_and_failed_email_degrade_readiness()
    {
        var stale = new WorkerHeartbeat { StartedAt = DateTimeOffset.UtcNow.AddHours(-1), LastSuccess = DateTimeOffset.UtcNow.AddMinutes(-30) };
        await using var app = With(s =>
        {
            s.Replace(ServiceDescriptor.Singleton(stale));
            s.Configure<NotificationOptions>(o => o.WorkerEnabled = true);
        });
        var ready = await GetAsync(app.CreateClient(), "/health/ready");
        Assert.Equal("Degraded", Check(ready.Body, "notification_worker"));
        Assert.Contains("stalled", ready.Text);
        stale.Success();
        Assert.Equal("Healthy", Check((await GetAsync(app.CreateClient(), "/health/ready")).Body, "notification_worker"));
        stale.Failure(); stale.Failure(); stale.Failure();
        Assert.Equal("Degraded", Check((await GetAsync(app.CreateClient(), "/health/ready")).Body, "notification_worker"));

        var co = await fx.NewCompanyAsync();
        var (_, userId) = await co.UserAsync("Viewer");
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var msg = new EmailMessage { UserId = userId, ToAddress = "x@test.rajex", Subject = "s", Body = "b", Status = EmailStatus.Failed, CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow };
        db.EmailMessages.Add(msg);
        await db.SaveChangesAsync();
        try
        {
            var r = await GetAsync(fx.Factory.CreateClient(), "/health/ready");
            Assert.Equal("Degraded", Check(r.Body, "email_outbox"));
            Assert.Contains("1 failed", r.Text);
        }
        finally
        {
            db.EmailMessages.Remove(msg);
            await db.SaveChangesAsync();
        }
    }

    [PgFact]
    public async Task Metrics_need_the_configured_token()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await fx.Factory.CreateClient().GetAsync("/metrics")).StatusCode);   // off unless configured

        await using var app = With(settings: new() { ["Monitoring:MetricsToken"] = "test-scrape-token-123" });
        var http = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/metrics")).StatusCode);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/metrics")).StatusCode);

        await http.GetAsync("/api/v1/does-not-exist");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-scrape-token-123");
        var res = await http.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.StartsWith("text/plain", res.Content.Headers.ContentType!.ToString());
        var text = await res.Content.ReadAsStringAsync();
        Assert.Contains("# TYPE rajex_http_requests_total counter", text);
        Assert.Matches(@"rajex_http_requests_total\{method=""GET"",code=""4xx""\} [1-9]", text);
        Assert.Contains("rajex_http_request_duration_seconds_bucket{le=\"+Inf\"}", text);
        Assert.Contains("rajex_database_up 1", text);
        Assert.Contains("rajex_email_outbox{state=\"pending\"}", text);
        Assert.Contains("rajex_notification_backlog", text);
        Assert.Contains("rajex_storage_configured 1", text);
    }

    [Fact]
    public async Task Local_storage_probe_leaves_nothing_behind()
    {
        var root = Path.Combine(Path.GetTempPath(), "rajex-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            await new LocalFileStorage(root).CheckAsync(default);
            Assert.Empty(Directory.GetFileSystemEntries(root));
        }
        finally { Directory.Delete(root, true); }
    }
}
