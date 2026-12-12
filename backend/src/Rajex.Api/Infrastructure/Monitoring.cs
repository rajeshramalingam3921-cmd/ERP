using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Attachments;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Api.Infrastructure;

public sealed class MonitoringOptions
{
    /// <summary>Bearer token a metrics scraper must send to /metrics. Unset = the endpoint does not exist (404).</summary>
    public string? MetricsToken { get; set; }
    /// <summary>Requests slower than this are logged as warnings.</summary>
    public int SlowRequestMs { get; set; } = 2000;
    /// <summary>The worker is reported stalled when its last good cycle is older than this (or 5 polls, if longer).</summary>
    public int WorkerStallSeconds { get; set; } = 120;
}

/// <summary>In-process request counters and a latency histogram, exported in Prometheus text format on /metrics.</summary>
public sealed class AppMetrics
{
    public static readonly double[] Buckets = [0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10];
    private readonly object gate = new();
    private readonly Dictionary<(string Method, string Code), long> requests = [];
    private readonly long[] bucketCounts = new long[Buckets.Length];
    private long count;
    private double sumSeconds;
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public void Record(string method, int status, double seconds)
    {
        var code = status switch { < 200 => "1xx", < 300 => "2xx", < 400 => "3xx", < 500 => "4xx", _ => "5xx" };
        lock (gate)
        {
            var key = (method, code);
            requests[key] = requests.GetValueOrDefault(key) + 1;
            count++; sumSeconds += seconds;
            for (var i = 0; i < Buckets.Length; i++) if (seconds <= Buckets[i]) bucketCounts[i]++;
        }
    }

    public (IReadOnlyList<KeyValuePair<(string Method, string Code), long>> Requests, long[] Buckets, long Count, double Sum) Snapshot()
    {
        lock (gate) return (requests.OrderBy(r => r.Key.Method).ThenBy(r => r.Key.Code).ToList(), (long[])bucketCounts.Clone(), count, sumSeconds);
    }
}

/// <summary>The notification worker's last cycles, for the readiness check and metrics.</summary>
public sealed class WorkerHeartbeat
{
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSuccess { get; set; }
    public DateTimeOffset? LastFailure { get; set; }
    public int ConsecutiveFailures { get; set; }
    public void Success() { LastSuccess = DateTimeOffset.UtcNow; ConsecutiveFailures = 0; }
    public void Failure() { LastFailure = DateTimeOffset.UtcNow; ConsecutiveFailures++; }
}

/// <summary>
/// Logs one structured line per request (method, route template — not the raw path, so ids and query strings stay out of
/// the log — status and duration) inside the correlation-id scope, and feeds the request metrics. Slow requests are warnings.
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, AppMetrics metrics, IOptions<MonitoringOptions> options, ILogger<RequestLoggingMiddleware> log)
{
    public async Task Invoke(HttpContext ctx)
    {
        var started = Stopwatch.GetTimestamp();
        try { await next(ctx); }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            var status = ctx.Response.StatusCode;
            metrics.Record(ctx.Request.Method, status, elapsed.TotalSeconds);
            var route = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)";
            var quiet = ctx.Request.Path.StartsWithSegments("/health") || ctx.Request.Path.StartsWithSegments("/metrics");
            var level = elapsed.TotalMilliseconds >= options.Value.SlowRequestMs ? LogLevel.Warning
                : quiet ? LogLevel.Debug : LogLevel.Information;
            log.Log(level, "HTTP {Method} {Route} responded {StatusCode} in {ElapsedMs:0.0} ms", ctx.Request.Method, route, status, elapsed.TotalMilliseconds);
        }
    }
}

// ---------------------------------------------------------------- readiness checks
// Descriptions are fixed texts written here: exception details go to the log, never into the response.

public sealed class DatabaseHealthCheck(RajexDbContext db, ILogger<DatabaseHealthCheck> log) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await db.Database.ExecuteSqlRawAsync("SELECT 1", cts.Token);
            return HealthCheckResult.Healthy("Database reachable.");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Readiness: database check failed");
            return HealthCheckResult.Unhealthy("Database not reachable.");
        }
    }
}

public sealed class MigrationsHealthCheck(RajexDbContext db, ILogger<MigrationsHealthCheck> log) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).Count();
            return pending == 0 ? HealthCheckResult.Healthy("Schema up to date.")
                : HealthCheckResult.Unhealthy($"{pending} migration(s) not applied to the database.");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Readiness: migration check failed");
            return HealthCheckResult.Unhealthy("Could not read the migration history.");
        }
    }
}

public sealed class StorageHealthCheck(IFileStorage storage, ILogger<StorageHealthCheck> log) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (!storage.IsConfigured) return HealthCheckResult.Degraded("File storage not configured; attachments are off.");
        try
        {
            await storage.CheckAsync(ct);
            return HealthCheckResult.Healthy("File storage writable.");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Readiness: storage check failed");
            return HealthCheckResult.Degraded("File storage not writable; attachment uploads and downloads will fail.");
        }
    }
}

public sealed class NotificationWorkerHealthCheck(WorkerHeartbeat beat, IOptions<NotificationOptions> notifications, IOptions<MonitoringOptions> monitoring) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (!notifications.Value.WorkerEnabled) return Task.FromResult(HealthCheckResult.Healthy("Worker disabled on this instance."));
        var limit = TimeSpan.FromSeconds(Math.Max(monitoring.Value.WorkerStallSeconds, 5 * Math.Max(1, notifications.Value.PollSeconds)));
        var now = DateTimeOffset.UtcNow;
        var last = beat.LastSuccess ?? beat.StartedAt;
        if (now - last > limit)
            return Task.FromResult(HealthCheckResult.Degraded(beat.LastSuccess is null
                ? "Worker has not completed a cycle since start; notifications and e-mail are not being processed."
                : $"Worker stalled: last good cycle {(int)(now - last).TotalSeconds} s ago; notifications and e-mail are delayed."));
        if (beat.ConsecutiveFailures >= 3)
            return Task.FromResult(HealthCheckResult.Degraded($"Worker failed its last {beat.ConsecutiveFailures} cycles."));
        return Task.FromResult(HealthCheckResult.Healthy("Worker running."));
    }
}

public sealed class EmailOutboxHealthCheck(RajexDbContext db, Rajex.Infrastructure.Services.Notifications.IEmailSender sender, ILogger<EmailOutboxHealthCheck> log) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var dayAgo = now.AddHours(-24);
            var overdue = now.AddMinutes(-30);
            var failed = await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Failed && m.CreatedAt >= dayAgo, ct);
            // With no provider configured, queued messages (payslips) simply wait for one; that is not an outbox fault.
            var stuck = sender.IsConfigured ? await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Pending && m.NextAttemptAt < overdue, ct) : 0;
            if (failed > 0 || stuck > 0)
                return HealthCheckResult.Degraded($"E-mail outbox: {failed} failed in 24 h, {stuck} overdue by more than 30 min.");
            return HealthCheckResult.Healthy("E-mail outbox clear.");
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Readiness: outbox check failed");
            return HealthCheckResult.Degraded("Could not read the e-mail outbox.");
        }
    }
}

public static class Monitoring
{
    public static IServiceCollection AddRajexMonitoring(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<MonitoringOptions>(config.GetSection("Monitoring"));
        services.AddSingleton<AppMetrics>();
        services.AddSingleton<WorkerHeartbeat>();
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<MigrationsHealthCheck>("migrations", tags: ["ready"])
            .AddCheck<StorageHealthCheck>("storage", tags: ["ready"])
            .AddCheck<NotificationWorkerHealthCheck>("notification_worker", tags: ["ready"])
            .AddCheck<EmailOutboxHealthCheck>("email_outbox", tags: ["ready"]);
        return services;
    }

    public static void MapRajexMonitoring(this WebApplication app)
    {
        // Liveness: the process answers. No dependencies, so a database outage does not get the container restarted.
        app.MapHealthChecks("/health/live", new() { Predicate = _ => false, ResponseWriter = WriteAsync }).DisableRateLimiting();
        // Readiness: Healthy and Degraded answer 200 (keep serving; degraded parts are named), Unhealthy answers 503.
        app.MapHealthChecks("/health/ready", new()
        {
            Predicate = c => c.Tags.Contains("ready"),
            ResponseWriter = WriteAsync,
            ResultStatusCodes = { [HealthStatus.Healthy] = 200, [HealthStatus.Degraded] = 200, [HealthStatus.Unhealthy] = 503 },
        }).DisableRateLimiting();
        app.MapGet("/metrics", MetricsAsync).DisableRateLimiting();
    }

    private static Task WriteAsync(HttpContext ctx, HealthReport report)
    {
        ctx.Response.ContentType = "application/json";
        ctx.Response.Headers.CacheControl = "no-store";
        return ctx.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            durationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            checks = report.Entries.Select(e => new { name = e.Key, status = e.Value.Status.ToString(), description = e.Value.Description, durationMs = Math.Round(e.Value.Duration.TotalMilliseconds, 1) }),
        });
    }

    private static async Task<IResult> MetricsAsync(HttpContext ctx, IOptions<MonitoringOptions> options, AppMetrics metrics, WorkerHeartbeat beat,
        IFileStorage storage, IOptions<NotificationOptions> notifications, RajexDbContext db, ILogger<AppMetrics> log)
    {
        var token = options.Value.MetricsToken;
        if (string.IsNullOrEmpty(token)) return Results.NotFound();
        var given = ctx.Request.Headers.Authorization.ToString();
        var expected = "Bearer " + token;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected))) return Results.Unauthorized();

        var now = DateTimeOffset.UtcNow;
        var sb = new StringBuilder();
        void Metric(string name, string type, string help) => sb.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n').Append("# TYPE ").Append(name).Append(' ').Append(type).Append('\n');
        void Value(string name, double v, string labels = "") => sb.Append(name).Append(labels).Append(' ').Append(v.ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');

        Metric("rajex_uptime_seconds", "gauge", "Seconds since this API instance started.");
        Value("rajex_uptime_seconds", (now - metrics.StartedAt).TotalSeconds);

        var snap = metrics.Snapshot();
        Metric("rajex_http_requests_total", "counter", "HTTP requests by method and status class.");
        foreach (var (key, n) in snap.Requests) Value("rajex_http_requests_total", n, $"{{method=\"{key.Method}\",code=\"{key.Code}\"}}");
        Metric("rajex_http_request_duration_seconds", "histogram", "HTTP request duration.");
        for (var i = 0; i < AppMetrics.Buckets.Length; i++)
            Value("rajex_http_request_duration_seconds_bucket", snap.Buckets[i], $"{{le=\"{AppMetrics.Buckets[i].ToString(CultureInfo.InvariantCulture)}\"}}");
        Value("rajex_http_request_duration_seconds_bucket", snap.Count, "{le=\"+Inf\"}");
        Value("rajex_http_request_duration_seconds_sum", snap.Sum);
        Value("rajex_http_request_duration_seconds_count", snap.Count);

        Metric("rajex_process_working_set_bytes", "gauge", "Process working set.");
        Value("rajex_process_working_set_bytes", Environment.WorkingSet);
        Metric("rajex_dotnet_gc_heap_bytes", "gauge", "Managed heap size.");
        Value("rajex_dotnet_gc_heap_bytes", GC.GetTotalMemory(false));
        Metric("rajex_threadpool_queue_length", "gauge", "Work items waiting for a thread-pool thread.");
        Value("rajex_threadpool_queue_length", ThreadPool.PendingWorkItemCount);

        Metric("rajex_worker_enabled", "gauge", "1 when the notification worker runs on this instance.");
        Value("rajex_worker_enabled", notifications.Value.WorkerEnabled ? 1 : 0);
        Metric("rajex_worker_last_success_age_seconds", "gauge", "Seconds since the worker's last good cycle (since start if none).");
        Value("rajex_worker_last_success_age_seconds", (now - (beat.LastSuccess ?? beat.StartedAt)).TotalSeconds);
        Metric("rajex_worker_consecutive_failures", "gauge", "Worker cycles failed in a row.");
        Value("rajex_worker_consecutive_failures", beat.ConsecutiveFailures);
        Metric("rajex_storage_configured", "gauge", "1 when attachment storage is configured.");
        Value("rajex_storage_configured", storage.IsConfigured ? 1 : 0);

        Metric("rajex_database_up", "gauge", "1 when the database answered this scrape.");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var lookback = now.AddMinutes(-Math.Max(1, notifications.Value.LookbackMinutes));
            var backlog = await db.AuditLogs.CountAsync(a => a.Timestamp >= lookback && !db.NotificationSources.Any(s => s.AuditLogId == a.Id), cts.Token);
            var dayAgo = now.AddHours(-24);
            var pending = await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Pending, cts.Token);
            var failed = await db.EmailMessages.CountAsync(m => m.Status == EmailStatus.Failed && m.CreatedAt >= dayAgo, cts.Token);
            Value("rajex_database_up", 1);
            Metric("rajex_notification_backlog", "gauge", "Recent audit entries not yet turned into notifications.");
            Value("rajex_notification_backlog", backlog);
            Metric("rajex_email_outbox", "gauge", "E-mail messages waiting, and failed in the last 24 hours.");
            Value("rajex_email_outbox", pending, "{state=\"pending\"}");
            Value("rajex_email_outbox", failed, "{state=\"failed_24h\"}");
        }
        catch (Exception ex) when (!ctx.RequestAborted.IsCancellationRequested)
        {
            log.LogWarning(ex, "Metrics: database queries failed");
            Value("rajex_database_up", 0);
        }
        return Results.Text(sb.ToString(), "text/plain; version=0.0.4; charset=utf-8");
    }
}
