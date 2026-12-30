using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Infrastructure.Services.Admin;

// ───────────────────────────── Webhooks DTOs ─────────────────────────────

public record WebhookInput([Required, MaxLength(120)] string Name, [Required, MaxLength(500)] string Url,
    [Required, MinLength(1)] List<string> Events);

public record WebhookView(Guid Id, string Name, string Url, IReadOnlyList<string> Events, bool IsActive,
    DateTimeOffset? LastDeliveredAt, string? LastError, int ConsecutiveFailures, DateTimeOffset CreatedAt);

public record WebhookCreated(WebhookView Webhook, string SigningSecret);

public record WebhookDeliveryView(Guid Id, Guid SubscriptionId, string SubscriptionName, string Event, string Status,
    int Attempts, int? LastHttpStatus, string? LastError, DateTimeOffset NextAttemptAt, DateTimeOffset? DeliveredAt, DateTimeOffset CreatedAt);

// ───────────────────────────── Scheduled Reports DTOs ─────────────────────────────

public record ScheduledReportInput([Required, MaxLength(120)] string Name, Guid SavedReportId,
    [Required, MaxLength(20)] string Frequency, [Range(0, 23)] int RunHourUtc,
    [Required, MinLength(1)] List<string> Recipients);

public record ScheduledReportView(Guid Id, string Name, Guid SavedReportId, string SavedReportName, string DataSource,
    string Frequency, int RunHourUtc, IReadOnlyList<string> Recipients, string Format, bool IsActive,
    DateTimeOffset? LastRunAt, DateTimeOffset NextRunAt, string? LastStatus, [property: ServerText] string? LastError);

public record ScheduledReportRunView(Guid Id, Guid ScheduleId, DateTimeOffset RunAt, string Status, int RowCount, [property: ServerText] string? Error);

public record RunScheduleResult(ScheduledReportRunView Run, string CsvContent, string FileName);

/// <summary>
/// Outgoing HMAC-signed webhooks with SSRF protection and retry queue, plus recurring scheduled report delivery built on saved reports.
/// </summary>
public class AutomationService(RajexDbContext db, AuditWriter audit, ReportBuilderService reportBuilder,
    IEmailSender emailSender, CompanyTimeZones zones, ILogger<AutomationService> log)
{
    private static readonly HttpClient WebhookHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(10) };

    public static readonly IReadOnlyList<string> SupportedEvents =
    [
        "journal.posted", "purchase_order.approved", "goods_receipt.posted", "supplier_invoice.posted",
        "payment_proposal.approved", "sales_order.approved", "sales_invoice.posted",
        "stock_adjustment.posted", "production_order.completed", "webhook.test",
    ];

    private static readonly string[] ValidFrequencies = ["Daily", "Weekly", "Monthly"];
    private static readonly int[] RetryMinutes = [1, 5, 15, 60];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ───────────────────────────── Webhooks ─────────────────────────────

    public async Task<List<WebhookView>> ListWebhooksAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var rows = await db.WebhookSubscriptions.AsNoTracking()
            .Where(w => w.CompanyId == actor.CompanyId).OrderBy(w => w.Name).ToListAsync(ct);
        return rows.Select(ToView).ToList();
    }

    public async Task<WebhookCreated> CreateWebhookAsync(Actor actor, WebhookInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var name = input.Name.Trim();
        var url = ValidateWebhookUrl(input.Url);
        var events = input.Events.Select(e => e.Trim().ToLowerInvariant()).Where(e => e.Length > 0).Distinct().ToList();
        if (events.Count == 0 || events.Any(e => !SupportedEvents.Contains(e)))
            throw new BusinessRuleException("webhook.events", "Select one or more supported webhook events.");
        if (await db.WebhookSubscriptions.AnyAsync(w => w.CompanyId == actor.CompanyId && w.Name == name, ct))
            throw new BusinessRuleException("webhook.duplicate", $"A webhook named '{name}' already exists.");

        var secret = "whsec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var sub = new WebhookSubscription
        {
            CompanyId = actor.CompanyId, Name = name, Url = url, SigningSecret = secret,
            EventsCsv = string.Join(',', events), IsActive = true,
        };
        db.WebhookSubscriptions.Add(sub);
        audit.Add(actor.CompanyId, "webhook.created", nameof(WebhookSubscription), sub.Id, new { sub.Name, sub.Url, events });
        await db.SaveChangesAsync(ct);
        return new(ToView(sub), secret);
    }

    public async Task<WebhookView> ToggleWebhookAsync(Actor actor, Guid id, bool isActive, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var sub = await db.WebhookSubscriptions.FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Webhook subscription not found.");
        sub.IsActive = isActive;
        if (isActive) sub.ConsecutiveFailures = 0;
        audit.Add(actor.CompanyId, "webhook.updated", nameof(WebhookSubscription), sub.Id, new { sub.Name, sub.IsActive });
        await db.SaveChangesAsync(ct);
        return ToView(sub);
    }

    public async Task DeleteWebhookAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var sub = await db.WebhookSubscriptions.FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Webhook subscription not found.");
        db.WebhookSubscriptions.Remove(sub);
        audit.Add(actor.CompanyId, "webhook.deleted", nameof(WebhookSubscription), sub.Id, new { sub.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task<WebhookDeliveryView> TestWebhookAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var sub = await db.WebhookSubscriptions.FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Webhook subscription not found.");
        var payload = JsonSerializer.Serialize(new
        {
            @event = "webhook.test", companyId = actor.CompanyId, subscriptionId = sub.Id,
            sentAt = DateTimeOffset.UtcNow, message = "Test webhook from Vornlo ERP",
        }, Json);
        var delivery = new WebhookDelivery
        {
            CompanyId = actor.CompanyId, SubscriptionId = sub.Id, AuditLogId = 0, Event = "webhook.test",
            PayloadJson = payload, Status = "Pending", Attempts = 0, NextAttemptAt = DateTimeOffset.UtcNow,
        };
        db.WebhookDeliveries.Add(delivery);
        await db.SaveChangesAsync(ct);
        return ToDeliveryView(delivery, sub.Name);
    }

    public async Task<List<WebhookDeliveryView>> ListDeliveriesAsync(Actor actor, Guid? subscriptionId, int limit = 50, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var q = db.WebhookDeliveries.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId);
        if (subscriptionId is { } sid) q = q.Where(d => d.SubscriptionId == sid);
        var rows = await q.OrderByDescending(d => d.CreatedAt).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
        var names = await db.WebhookSubscriptions.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId)
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return rows.Select(r => ToDeliveryView(r, names.GetValueOrDefault(r.SubscriptionId, ""))).ToList();
    }

    public async Task<WebhookDeliveryView> RetryDeliveryAsync(Actor actor, Guid deliveryId, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var d = await db.WebhookDeliveries.FirstOrDefaultAsync(x => x.Id == deliveryId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Webhook delivery not found.");
        var subName = await db.WebhookSubscriptions.AsNoTracking().Where(s => s.Id == d.SubscriptionId).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? "";
        d.Status = "Pending";
        d.NextAttemptAt = DateTimeOffset.UtcNow;
        d.LastError = null;
        await db.SaveChangesAsync(ct);
        return ToDeliveryView(d, subName);
    }

    /// <summary>Background hook: queues webhook deliveries for recent matching audit events and dispatches due deliveries.</summary>
    public async Task ProcessWebhooksOnceAsync(CancellationToken ct = default)
    {
        var activeSubs = await db.WebhookSubscriptions.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        if (activeSubs.Count > 0)
        {
            var companyIds = activeSubs.Select(s => s.CompanyId).Distinct().ToList();
            var cutoff = DateTimeOffset.UtcNow.AddMinutes(-15);
            var maxAuditId = await db.WebhookDeliveries.AsNoTracking().Where(d => d.AuditLogId > 0)
                .Select(d => (long?)d.AuditLogId).MaxAsync(ct) ?? 0L;
            var events = SupportedEvents.Where(e => e != "webhook.test").ToList();
            var recentAudits = await db.AuditLogs.AsNoTracking()
                .Where(a => a.Id > maxAuditId && a.Timestamp >= cutoff && a.CompanyId != null
                            && companyIds.Contains(a.CompanyId.Value) && events.Contains(a.Action))
                .OrderBy(a => a.Id).Take(100).ToListAsync(ct);

            foreach (var a in recentAudits)
            {
                var subs = activeSubs.Where(s => s.CompanyId == a.CompanyId && SplitCsv(s.EventsCsv).Contains(a.Action)).ToList();
                foreach (var s in subs)
                {
                    var payload = JsonSerializer.Serialize(new
                    {
                        id = a.Id, @event = a.Action, companyId = a.CompanyId, entityType = a.EntityType,
                        entityId = a.EntityId, timestamp = a.Timestamp,
                    }, Json);
                    db.WebhookDeliveries.Add(new WebhookDelivery
                    {
                        CompanyId = s.CompanyId, SubscriptionId = s.Id, AuditLogId = a.Id, Event = a.Action,
                        PayloadJson = payload, Status = "Pending", Attempts = 0, NextAttemptAt = DateTimeOffset.UtcNow,
                    });
                }
            }
            if (recentAudits.Count > 0) await db.SaveChangesAsync(ct);
        }

        // Dispatch due deliveries
        var now = DateTimeOffset.UtcNow;
        var due = await db.WebhookDeliveries.Where(d => (d.Status == "Pending" || d.Status == "Failed") && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt).Take(25).ToListAsync(ct);
        if (due.Count == 0) return;

        var subIds = due.Select(d => d.SubscriptionId).Distinct().ToList();
        var subMap = await db.WebhookSubscriptions.Where(s => subIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

        foreach (var d in due)
        {
            if (!subMap.TryGetValue(d.SubscriptionId, out var sub) || !sub.IsActive)
            {
                d.Status = "DeadLetter";
                d.LastError = "Subscription inactive.";
                continue;
            }
            d.Attempts++;
            try
            {
                var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                var sig = SignPayload(sub.SigningSecret, $"{ts}.{d.PayloadJson}");
                using var req = new HttpRequestMessage(HttpMethod.Post, sub.Url)
                {
                    Content = new StringContent(d.PayloadJson, Encoding.UTF8, "application/json"),
                };
                req.Headers.Add("X-Vornlo-Event", d.Event);
                req.Headers.Add("X-Vornlo-Timestamp", ts);
                req.Headers.Add("X-Vornlo-Signature", $"sha256={sig}");
                req.Headers.Add("X-Vornlo-Delivery", d.Id.ToString());

                using var resp = await WebhookHttp.SendAsync(req, ct);
                d.LastHttpStatus = (int)resp.StatusCode;
                if (resp.IsSuccessStatusCode)
                {
                    d.Status = "Delivered";
                    d.DeliveredAt = DateTimeOffset.UtcNow;
                    d.LastError = null;
                    sub.LastDeliveredAt = d.DeliveredAt;
                    sub.LastError = null;
                    sub.ConsecutiveFailures = 0;
                }
                else
                {
                    MarkFailed(d, sub, $"HTTP {(int)resp.StatusCode}");
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Webhook delivery {DeliveryId} failed", d.Id);
                MarkFailed(d, sub, Short(ex is OperationCanceledException ? $"No answer within {WebhookHttp.Timeout.TotalSeconds:0} seconds." : ex.Message));
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static void MarkFailed(WebhookDelivery d, WebhookSubscription sub, string error)
    {
        d.LastError = error;
        sub.LastError = error;
        sub.ConsecutiveFailures++;
        if (d.Attempts > RetryMinutes.Length)
        {
            d.Status = "DeadLetter";
        }
        else
        {
            d.Status = "Failed";
            d.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(RetryMinutes[d.Attempts - 1]);
        }
    }

    /// <summary>As much of an error as the column holds.</summary>
    private static string Short(string error) => error.Length > 450 ? error[..450] : error;

    public static string SignPayload(string secret, string payload)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    public static string ValidateWebhookUrl(string raw)
    {
        var trimmed = (raw ?? "").Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new BusinessRuleException("webhook.url", "Webhook URL must be a valid HTTPS address.");
        var host = uri.Host.ToLowerInvariant();
        if (host is "localhost" or "127.0.0.1" or "::1" or "0.0.0.0" || host.EndsWith(".local", StringComparison.Ordinal) || host.EndsWith(".internal", StringComparison.Ordinal))
            throw new BusinessRuleException("webhook.url_private", "Webhook URL cannot point to a private or local network address.");
        if (IPAddress.TryParse(host, out var ip) && IsPrivateIp(ip))
            throw new BusinessRuleException("webhook.url_private", "Webhook URL cannot point to a private or local network address.");
        return uri.ToString();
    }

    private static bool IsPrivateIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || (b[0] == 169 && b[1] == 254)
                   || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
        }
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
    }

    private static WebhookView ToView(WebhookSubscription s) =>
        new(s.Id, s.Name, s.Url, SplitCsv(s.EventsCsv), s.IsActive, s.LastDeliveredAt, s.LastError, s.ConsecutiveFailures, s.CreatedAt);

    private static WebhookDeliveryView ToDeliveryView(WebhookDelivery d, string subName) =>
        new(d.Id, d.SubscriptionId, subName, d.Event, d.Status, d.Attempts, d.LastHttpStatus, d.LastError, d.NextAttemptAt, d.DeliveredAt, d.CreatedAt);

    // ───────────────────────────── Scheduled Reports ─────────────────────────────

    public async Task<List<ScheduledReportView>> ListSchedulesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var rows = await db.ScheduledReports.AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId).OrderBy(s => s.Name).ToListAsync(ct);
        var repIds = rows.Select(r => r.SavedReportId).Distinct().ToList();
        var reps = repIds.Count == 0 ? [] : await db.SavedReports.AsNoTracking().Where(r => repIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, ct);
        return rows.Select(s =>
        {
            reps.TryGetValue(s.SavedReportId, out var rep);
            return ToScheduleView(s, rep?.Name ?? "", rep?.DataSource ?? "");
        }).ToList();
    }

    public async Task<ScheduledReportView> CreateScheduleAsync(Actor actor, ScheduledReportInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var name = input.Name.Trim();
        var freq = ValidFrequencies.FirstOrDefault(f => f.Equals(input.Frequency.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessRuleException("schedule.frequency", "Frequency must be Daily, Weekly or Monthly.");
        var recipients = input.Recipients.Select(r => r.Trim().ToLowerInvariant()).Where(r => r.Length > 0).Distinct().ToList();
        if (recipients.Count == 0 || recipients.Any(r => !r.Contains('@') || r.Length > 150))
            throw new BusinessRuleException("schedule.recipients", "Enter at least one valid recipient e-mail address.");
        var saved = await db.SavedReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == input.SavedReportId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Saved report not found.");
        if (await db.ScheduledReports.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Name == name, ct))
            throw new BusinessRuleException("schedule.duplicate", $"A scheduled report named '{name}' already exists.");

        var nextRun = ComputeNextRun(freq, input.RunHourUtc, DateTimeOffset.UtcNow);
        var s = new ScheduledReport
        {
            CompanyId = actor.CompanyId, SavedReportId = saved.Id, OwnerUserId = actor.UserId,
            Name = name, Frequency = freq, RunHourUtc = input.RunHourUtc,
            RecipientsCsv = string.Join(',', recipients), Format = "csv", IsActive = true, NextRunAt = nextRun,
        };
        db.ScheduledReports.Add(s);
        audit.Add(actor.CompanyId, "scheduled_report.created", nameof(ScheduledReport), s.Id, new { s.Name, report = saved.Name, freq, recipients = recipients.Count });
        await db.SaveChangesAsync(ct);
        return ToScheduleView(s, saved.Name, saved.DataSource);
    }

    public async Task<ScheduledReportView> ToggleScheduleAsync(Actor actor, Guid id, bool isActive, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var s = await db.ScheduledReports.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Scheduled report not found.");
        s.IsActive = isActive;
        if (isActive && s.NextRunAt <= DateTimeOffset.UtcNow) s.NextRunAt = ComputeNextRun(s.Frequency, s.RunHourUtc, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        var saved = await db.SavedReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == s.SavedReportId, ct);
        return ToScheduleView(s, saved?.Name ?? "", saved?.DataSource ?? "");
    }

    public async Task DeleteScheduleAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var s = await db.ScheduledReports.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Scheduled report not found.");
        db.ScheduledReports.Remove(s);
        audit.Add(actor.CompanyId, "scheduled_report.deleted", nameof(ScheduledReport), s.Id, new { s.Name });
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<ScheduledReportRunView>> ListScheduleRunsAsync(Actor actor, Guid scheduleId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (!await db.ScheduledReports.AsNoTracking().AnyAsync(s => s.Id == scheduleId && s.CompanyId == actor.CompanyId, ct))
            throw new NotFoundException("Scheduled report not found.");
        return await db.ScheduledReportRuns.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.ScheduleId == scheduleId)
            .OrderByDescending(r => r.RunAt).Take(30)
            .Select(r => new ScheduledReportRunView(r.Id, r.ScheduleId, r.RunAt, r.Status, r.RowCount, r.Error))
            .ToListAsync(ct);
    }

    public async Task<RunScheduleResult> RunScheduleNowAsync(Actor actor, Guid scheduleId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var s = await db.ScheduledReports.FirstOrDefaultAsync(x => x.Id == scheduleId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Scheduled report not found.");
        var (run, csv, fileName) = await ExecuteScheduleAsync(actor, s, ct);
        return new(new ScheduledReportRunView(run.Id, run.ScheduleId, run.RunAt, run.Status, run.RowCount, run.Error), csv, fileName);
    }

    /// <summary>
    /// Background hook: runs the reports that are due, of all companies. One that cannot run (its owner has lost the permission, the saved report
    /// is damaged) is marked as failed with the reason and comes again at its next time; it does not hold up the others.
    /// </summary>
    public async Task ProcessDueSchedulesOnceAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var due = await db.ScheduledReports.AsNoTracking().Where(s => s.IsActive && s.NextRunAt <= now)
            .OrderBy(s => s.NextRunAt).Take(10).Select(s => s.Id).ToListAsync(ct);
        foreach (var id in due)
        {
            try
            {
                if (await DueAsync(id, ct) is not { } s) continue;
                CompanyClock.Use(await zones.GetAsync(s.CompanyId, ct));
                var owner = await BuildOwnerActorAsync(s.CompanyId, s.OwnerUserId, ct) ?? throw new ForbiddenException("Schedule owner is inactive.");
                await ExecuteScheduleAsync(owner, s, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Scheduled report {ScheduleId} could not run", id);
                if (await DueAsync(id, ct) is { } s) await RecordRunAsync(s, now, "Failed", 0, Reason(ex), ct);
            }
        }
    }

    /// <summary>The schedule as it is in the database now, without anything a run before has left unfinished; null when it was paused or deleted meanwhile.</summary>
    private Task<ScheduledReport?> DueAsync(Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        return db.ScheduledReports.FirstOrDefaultAsync(s => s.Id == id && s.IsActive, ct);
    }

    /// <summary>What users read about a run that failed: a refusal in its own words, but nothing from inside the server.</summary>
    private static string Reason(Exception ex) =>
        ex is BusinessRuleException or NotFoundException or ForbiddenException or ConflictException ? Short(ex.Message) : "The report could not be generated.";

    /// <summary>Writes down how a run ended and when the next one is.</summary>
    private async Task<ScheduledReportRun> RecordRunAsync(ScheduledReport s, DateTimeOffset at, string status, int rows, string? error, CancellationToken ct)
    {
        var run = new ScheduledReportRun { CompanyId = s.CompanyId, ScheduleId = s.Id, RunAt = at, Status = status, RowCount = rows, Error = error };
        db.ScheduledReportRuns.Add(run);
        s.LastRunAt = at;
        s.LastStatus = status;
        s.LastError = error;
        s.NextRunAt = ComputeNextRun(s.Frequency, s.RunHourUtc, at);
        audit.Add(s.CompanyId, "scheduled_report.executed", nameof(ScheduledReport), s.Id, new { s.Name, status, rows });
        await db.SaveChangesAsync(ct);
        return run;
    }

    private async Task<(ScheduledReportRun Run, string Csv, string FileName)> ExecuteScheduleAsync(Actor actor, ScheduledReport s, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var saved = await db.SavedReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == s.SavedReportId && r.CompanyId == s.CompanyId, ct)
            ?? throw new NotFoundException("Saved report not found.");

        var cols = JsonSerializer.Deserialize<List<string>>(saved.ColumnsJson, Json);
        var filters = JsonSerializer.Deserialize<SavedReportFilters>(saved.FiltersJson, Json) ?? new SavedReportFilters();
        var query = JsonSerializer.Deserialize<ReportBuilderQuery>(JsonSerializer.Serialize(new
        {
            saved.DataSource, Columns = cols, filters.From, filters.To, filters.Status, filters.Search,
            saved.GroupBy, saved.SortBy, saved.SortDescending, Limit = 500,
        }, Json), Json)!;
        var result = await reportBuilder.RunAsync(actor, query, ct);
        var csv = BuildCsv(result);
        var safeName = new string(s.Name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray()).Trim('_');
        var fileName = $"{(string.IsNullOrEmpty(safeName) ? "report" : safeName)}_{CompanyClock.DateOf(now):yyyyMMdd}.csv";

        var status = "GeneratedOnly";
        string? err = null;
        if (emailSender.IsConfigured)
        {
            try
            {
                var bytes = Encoding.UTF8.GetBytes(csv);
                var recipients = SplitCsv(s.RecipientsCsv);
                foreach (var to in recipients)
                {
                    await emailSender.SendAsync(new OutgoingEmail(
                        to,
                        $"[Vornlo ERP] Scheduled report: {s.Name}",
                        $"Attached is the scheduled report '{s.Name}' ({result.Rows.Count} row(s), generated {CompanyClock.Local(now):dd MMM yyyy HH:mm}).",
                        new EmailAttachment(fileName, "text/csv", bytes)), ct);
                }
                status = "Sent";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                status = "Failed";
                err = Short(ex.Message);
            }
        }
        else
        {
            err = "SMTP is not configured on this server; CSV generated for manual download.";
        }

        var run = await RecordRunAsync(s, now, status, result.Rows.Count, err, ct);
        return (run, csv, fileName);
    }

    private async Task<Actor?> BuildOwnerActorAsync(Guid companyId, Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null) return null;
        var grants = await db.UserCompanyRoles.AsNoTracking().Where(g => g.CompanyId == companyId && g.UserId == userId).ToListAsync(ct);
        if (grants.Count == 0) return null;
        var roleIds = grants.Select(g => g.RoleId).Distinct().ToList();
        var perms = await db.RolePermissions.AsNoTracking().Where(p => roleIds.Contains(p.RoleId)).Select(p => p.Permission).Distinct().ToListAsync(ct);
        IReadOnlyCollection<Guid>? branchScope = grants.Any(g => g.BranchId is null) ? null : grants.Where(g => g.BranchId is not null).Select(g => g.BranchId!.Value).Distinct().ToList();
        return new Actor(user.Id, companyId, perms.ToHashSet(StringComparer.Ordinal), branchScope, null, user.IsSystemAdmin);
    }

    private static string BuildCsv(ReportBuilderResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', r.Columns.Select(c => CsvEscape(c.Label))));
        foreach (var row in r.Rows)
            sb.AppendLine(string.Join(',', r.Columns.Select(c => CsvEscape(ReportBuilderService.Shown(c, row.GetValueOrDefault(c.Key)) switch
            {
                DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                var v => v?.ToString() ?? "",
            }))));
        return sb.ToString();
    }

    private static string CsvEscape(string s)
    {
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r') s = "'" + s;
        return s.Contains(',') || s.Contains('"') || s.Contains('\n') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }

    private static DateTimeOffset ComputeNextRun(string freq, int hourUtc, DateTimeOffset fromUtc)
    {
        var baseDay = new DateTimeOffset(fromUtc.Year, fromUtc.Month, fromUtc.Day, hourUtc, 0, 0, TimeSpan.Zero);
        return freq switch
        {
            "Daily" => baseDay > fromUtc ? baseDay : baseDay.AddDays(1),
            "Weekly" => baseDay.AddDays(7),
            "Monthly" => baseDay.AddMonths(1),
            _ => baseDay.AddDays(1),
        };
    }

    private static ScheduledReportView ToScheduleView(ScheduledReport s, string repName, string dataSource) =>
        new(s.Id, s.Name, s.SavedReportId, repName, dataSource, s.Frequency, s.RunHourUtc, SplitCsv(s.RecipientsCsv),
            s.Format, s.IsActive, s.LastRunAt, s.NextRunAt, s.LastStatus, s.LastError);

    private static List<string> SplitCsv(string csv) =>
        csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
