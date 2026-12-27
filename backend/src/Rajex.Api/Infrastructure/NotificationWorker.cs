using Microsoft.Extensions.Options;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Api.Infrastructure;

/// <summary>Background loop: turn new audit entries into notifications, run the hourly condition checks and send due e-mails.</summary>
public sealed class NotificationWorker(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, WorkerHeartbeat beat, ILogger<NotificationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var o = options.Value;
        var started = DateTimeOffset.UtcNow;
        var nextScan = started.AddSeconds(30);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sp = scope.ServiceProvider;
                await sp.GetRequiredService<NotificationProcessor>().RunOnceAsync(stop);
                if (DateTimeOffset.UtcNow >= nextScan)
                {
                    var conditions = sp.GetRequiredService<NotificationProcessor>();
                    await conditions.ScanBackupsAsync(DateTimeOffset.UtcNow >= started.AddMinutes(o.BackupGraceMinutes), null, stop);
                    await conditions.ScanConditionsAsync(null, stop);
                    nextScan = DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, o.ConditionScanMinutes));
                }
                await sp.GetRequiredService<EmailDispatcher>().SendDueAsync(stop);
                var automation = sp.GetRequiredService<Rajex.Infrastructure.Services.Admin.AutomationService>();
                await automation.ProcessWebhooksOnceAsync(stop);
                await automation.ProcessDueSchedulesOnceAsync(stop);
                beat.Success();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (Exception ex) { beat.Failure(); log.LogError(ex, "Notification worker cycle failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, o.PollSeconds)), stop); }
            catch (OperationCanceledException) { break; }
        }
    }
}
