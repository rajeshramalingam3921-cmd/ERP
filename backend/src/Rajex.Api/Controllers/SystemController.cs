using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Api.Controllers;

/// <summary>
/// System health for administrators: the same checks as /health/ready, the database and its migrations, the integrity guards
/// and the backup status. Nothing here is estimated: a value the API cannot see is reported as unknown.
/// </summary>
[ApiController, Authorize, CompanyAccess, Route("api/v1/companies/{companyId:guid}/system")]
public class SystemController(RajexDbContext db, HealthCheckService health, AppMetrics metrics, IConfiguration config, IWebHostEnvironment env,
    ILogger<SystemController> log) : ControllerBase
{
    public record CheckView(string Name, string Status, [property: ServerText] string? Description);
    public record DatabaseView(bool Connected, string? ServerVersion, string? Size, int AppliedMigrations, string? LastMigration, IReadOnlyList<string> PendingMigrations,
        int IntegrityGuards);
    public record BackupView(string Status, DateTimeOffset? LastBackupAt, DateTimeOffset? LastRestoreDrillAt, [property: ServerText] string Explanation);
    public record HealthView(string Overall, string Version, string Environment, DateTimeOffset ServerTime, DateTimeOffset StartedAt, IReadOnlyList<CheckView> Checks,
        DatabaseView Database, BackupView Backup, bool ServerDetails);

    [HttpGet("health")]
    public async Task<HealthView> Health(Guid companyId, CancellationToken ct)
    {
        var actor = HttpContext.GetActor();
        actor.Require(Permissions.CompanyManage);
        // The database and the server are shared by every company on this installation. A company administrator sees the overall status;
        // server versions, database size and migration names are shown only to system administrators.
        var systemAdmin = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId && u.IsActive).Select(u => u.IsSystemAdmin).FirstOrDefaultAsync(ct);
        var report = await health.CheckHealthAsync(ct);
        var checks = report.Entries.Select(e => new CheckView(e.Key, e.Value.Status.ToString(), e.Value.Description)).OrderBy(c => c.Name).ToList();

        DatabaseView database;
        try
        {
            var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
            var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
            var serverVersion = await db.Database.SqlQueryRaw<string>("SELECT current_setting('server_version') AS \"Value\"").FirstAsync(ct);
            var size = await db.Database.SqlQueryRaw<string>("SELECT pg_size_pretty(pg_database_size(current_database())) AS \"Value\"").FirstAsync(ct);
            // Trigger functions that raise ledger_integrity protect posted and final records at the database level.
            var guards = await db.Database.SqlQueryRaw<int>(
                "SELECT count(DISTINCT t.tgname)::int AS \"Value\" FROM pg_trigger t JOIN pg_proc p ON p.oid = t.tgfoid WHERE NOT t.tgisinternal AND p.prosrc LIKE '%ledger_integrity%'")
                .FirstAsync(ct);
            database = new(true, serverVersion, size, applied.Count, applied.LastOrDefault(), pending, guards);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "System health: database details could not be read");
            database = new(false, null, null, 0, null, [], 0);
        }

        var overall = report.Status == HealthStatus.Healthy && database.Connected && database.PendingMigrations.Count == 0 ? "Healthy"
            : report.Status == HealthStatus.Unhealthy || !database.Connected ? "Unhealthy" : "Degraded";
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        if (!systemAdmin)
            return new(overall, "hidden", "hidden", DateTimeOffset.UtcNow, metrics.StartedAt, checks,
                database with { ServerVersion = null, Size = null, LastMigration = null, PendingMigrations = [] }, Backup(), false);
        return new(overall, version.Split('+')[0], env.EnvironmentName, DateTimeOffset.UtcNow, metrics.StartedAt, checks, database, Backup(), true);
    }

    /// <summary>
    /// The backup service writes the time of its last backup and last verified restore drill to status files. The API reads them only
    /// when those files are mounted and configured (Backup:StatusFile, Backup:DrillStatusFile); otherwise the status is unknown.
    /// </summary>
    private BackupView Backup()
    {
        var file = config["Backup:StatusFile"];
        if (string.IsNullOrWhiteSpace(file) || !System.IO.File.Exists(file))
            return new("Unknown", null, null, "The backup status file is not visible to this server, so the app cannot confirm backups. " +
                "Check the backup service on the host, and run a restore drill before relying on a backup.");
        static DateTimeOffset? Read(string? path) =>
            !string.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path) && long.TryParse(System.IO.File.ReadAllText(path).Trim(), out var s)
                ? DateTimeOffset.FromUnixTimeSeconds(s) : null;
        var last = Read(file);
        var drill = Read(config["Backup:DrillStatusFile"]);
        if (last is null) return new("Unknown", null, drill, "The backup status file could not be read.");
        var age = DateTimeOffset.UtcNow - last.Value;
        var status = age < TimeSpan.FromHours(26) ? "Healthy" : "Stale";
        return new(status, last, drill, status == "Healthy"
            ? "A backup completed in the last 26 hours." + (drill is null ? " No verified restore drill is recorded." : "")
            : $"The last backup is {(int)age.TotalHours} hours old; backups are expected daily.");
    }
}
