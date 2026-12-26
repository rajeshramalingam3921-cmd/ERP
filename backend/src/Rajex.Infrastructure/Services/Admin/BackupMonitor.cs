using Microsoft.Extensions.Options;

namespace Rajex.Infrastructure.Services.Admin;

/// <summary>
/// Settings under <c>Backup</c>: the files in which the backup service leaves the times (Unix seconds) of its last backup, of its last
/// restore drill that passed, and of the newest backup that has a copy outside this server. It has no such file when it makes no copies.
/// </summary>
public sealed class BackupOptions
{
    public string? StatusFile { get; set; }
    public string? DrillStatusFile { get; set; }
    public string? OffsiteStatusFile { get; set; }
}

/// <summary><c>NotConfigured</c> is only for the copies outside this server, which are up to the owner.</summary>
public enum BackupState { Unknown, Healthy, Stale, NotConfigured }

/// <summary>Something administrators are told about, with the event and the wording of their notification.</summary>
public sealed record BackupProblem(string Event, string Title, string Body);

/// <param name="LastCopyAt">When the newest backup was made that has a copy outside this server.</param>
/// <param name="Explanation">The states in words, for System health.</param>
/// <param name="Problems">None when all is well, and none when this server was not told where to look: nothing is known then.</param>
public sealed record BackupReport(BackupState Backups, DateTimeOffset? LastBackupAt, BackupState Drills, DateTimeOffset? LastDrillAt,
    BackupState Copies, DateTimeOffset? LastCopyAt, string Explanation, IReadOnlyList<BackupProblem> Problems);

/// <summary>
/// What this server knows about its backups, for System health and for the warnings to administrators. It reads what the backup service has
/// written and never guesses: what it cannot see is unknown.
/// </summary>
public sealed class BackupMonitor(IOptions<BackupOptions> options)
{
    // The service repeats a failed backup or copy after half an hour and a failed drill after a day; later than this, somebody has to look.
    private static readonly TimeSpan BackupLimit = TimeSpan.FromHours(26), DrillLimit = TimeSpan.FromDays(9), CopyLimit = TimeSpan.FromHours(50);

    public BackupReport Read()
    {
        var o = options.Value;
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset? backup = Time(o.StatusFile), drill = Time(o.DrillStatusFile), copy = Time(o.OffsiteStatusFile);
        BackupState backups = State(now - backup, BackupLimit), drills = State(now - drill, DrillLimit);
        // When the newest backup has its copy, only the backups can be late. No copies are made when their file is not next to that of the backups.
        var copies = copy >= backup ? BackupState.Healthy
            : backup is not null && !string.IsNullOrWhiteSpace(o.OffsiteStatusFile) && !File.Exists(o.OffsiteStatusFile) ? BackupState.NotConfigured
            : State(now - copy, CopyLimit);

        List<string> said =
        [
            backups switch
            {
                BackupState.Healthy => "A backup completed in the last 26 hours.",
                BackupState.Stale => $"The last backup is {(int)(now - backup!.Value).TotalHours} hours old; backups are expected daily.",
                _ when File.Exists(o.StatusFile) => "The backup status file could not be read.",
                _ => "The backup status file is not visible to this server, so the app cannot confirm backups. " +
                    "Check the backup service on the host, and run a restore drill before relying on a backup.",
            },
        ];
        if (backups != BackupState.Unknown && drills != BackupState.Healthy)
            said.Add(drills == BackupState.Unknown ? "No verified restore drill is recorded."
                : $"The last verified restore drill is {(int)(now - drill!.Value).TotalDays} days old; one is expected every week.");
        if (copies == BackupState.NotConfigured) said.Add("The backups are only on this server; if it is lost, they are lost too.");
        if (copies == BackupState.Stale) said.Add($"The last copy outside this server is {(int)(now - copy!.Value).TotalHours} hours old; every backup should get one.");

        const string look = "Open System health and check the backup service on the server.";
        var problems = new List<BackupProblem>();
        if (!string.IsNullOrWhiteSpace(o.StatusFile))
        {
            if (backups == BackupState.Unknown)
                problems.Add(new("backup.unknown", "Backups cannot be confirmed", $"The app cannot see when the last backup completed. {look}"));
            if (backups == BackupState.Stale)
                problems.Add(new("backup.stale", "No backup in the last 26 hours", $"A backup is expected every day. {look}"));
            // Without a backup there can be no drill, so a drill that was never seen is only news once there are backups.
            if (drills == BackupState.Stale || drills == BackupState.Unknown && backups != BackupState.Unknown && !string.IsNullOrWhiteSpace(o.DrillStatusFile))
                problems.Add(new("backup.drill", "No verified restore drill in the last 9 days",
                    $"A restore drill is expected every week; it shows that a backup can really be restored. {look}"));
            if (copies == BackupState.Stale || copies == BackupState.Unknown && File.Exists(o.OffsiteStatusFile))
                problems.Add(new("backup.offsite", "No copy of the backups outside the server in the last 2 days",
                    $"Every backup should get a copy in Google Drive, in case the server is lost. {look}"));
        }
        return new(backups, backup, drills, drill, copies, copy, string.Join(' ', said), problems);
    }

    private static BackupState State(TimeSpan? age, TimeSpan limit) =>
        age is null ? BackupState.Unknown : age < limit ? BackupState.Healthy : BackupState.Stale;

    private static DateTimeOffset? Time(string? file)
    {
        try { return File.Exists(file) && long.TryParse(File.ReadAllText(file), out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { return null; }
    }
}
