using Microsoft.Extensions.Options;
using Rajex.Infrastructure.Services.Admin;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Api.Infrastructure;

/// <summary>
/// Work in the background: new audit entries become notifications (with the hourly condition checks), due e-mails are sent, webhooks delivered
/// and scheduled reports run. Each of them has rounds of its own, so that one that fails, or waits for a server elsewhere, holds up no other.
/// </summary>
public sealed class NotificationWorker(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, WorkerHeartbeat beat, ILogger<NotificationWorker> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stop)
    {
        var o = options.Value;
        var started = DateTimeOffset.UtcNow;
        var nextScan = started.AddSeconds(30);
        return Task.WhenAll(
            RoundsAsync("Notifications", async sp =>
            {
                var notifications = sp.GetRequiredService<NotificationProcessor>();
                await notifications.RunOnceAsync(stop);
                if (DateTimeOffset.UtcNow < nextScan) return;
                await notifications.ScanBackupsAsync(DateTimeOffset.UtcNow >= started.AddMinutes(o.BackupGraceMinutes), null, stop);
                await notifications.ScanConditionsAsync(null, stop);
                nextScan = DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, o.ConditionScanMinutes));
            }, stop, beat),
            // These three show themselves what they could not do: in the outbox (health check "email_outbox") and at each webhook and schedule.
            RoundsAsync("E-mail", sp => sp.GetRequiredService<EmailDispatcher>().SendDueAsync(stop), stop),
            RoundsAsync("Webhooks", sp => sp.GetRequiredService<AutomationService>().ProcessWebhooksOnceAsync(stop), stop),
            RoundsAsync("Scheduled reports", sp => sp.GetRequiredService<AutomationService>().ProcessDueSchedulesOnceAsync(stop), stop));
    }

    private async Task RoundsAsync(string job, Func<IServiceProvider, Task> work, CancellationToken stop, WorkerHeartbeat? beat = null)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await work(scope.ServiceProvider);
                beat?.Success();
            }
            catch (Exception) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { beat?.Failure(); log.LogError(ex, "Background round failed: {Job}", job); }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, options.Value.PollSeconds)), stop); }
            catch (OperationCanceledException) { break; }
        }
    }
}
