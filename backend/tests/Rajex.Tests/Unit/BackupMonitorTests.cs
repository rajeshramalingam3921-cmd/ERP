using Microsoft.Extensions.Options;
using Rajex.Infrastructure.Services.Admin;

namespace Rajex.Tests.Unit;

/// <summary>What the server says about its backups from the files of the backup service: clear limits, and nothing guessed.</summary>
public sealed class BackupMonitorTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("backup-status-");
    public void Dispose() => folder.Delete(recursive: true);

    private string Wrote(string name, string text)
    {
        var file = Path.Combine(folder.FullName, name);
        File.WriteAllText(file, text);
        return file;
    }
    private string Wrote(string name, double hoursAgo) => Wrote(name, DateTimeOffset.UtcNow.AddHours(-hoursAgo).ToUnixTimeSeconds() + "\n");
    private static BackupReport Read(string? backup, string? drill = null, string? copy = null) =>
        new BackupMonitor(Options.Create(new BackupOptions { StatusFile = backup, DrillStatusFile = drill, OffsiteStatusFile = copy })).Read();
    private static string Told(BackupReport r) => string.Join(' ', r.Problems.Select(p => p.Event));

    [Theory]
    [InlineData(25.9, 215, BackupState.Healthy, BackupState.Healthy, "", "A backup completed in the last 26 hours.")]
    [InlineData(27.5, 100, BackupState.Stale, BackupState.Healthy, "backup.stale", "The last backup is 27 hours old; backups are expected daily.")]
    [InlineData(2, 242, BackupState.Healthy, BackupState.Stale, "backup.drill",
        "A backup completed in the last 26 hours. The last verified restore drill is 10 days old; one is expected every week.")]
    [InlineData(300.5, 312.5, BackupState.Stale, BackupState.Stale, "backup.stale backup.drill",
        "The last backup is 300 hours old; backups are expected daily. The last verified restore drill is 13 days old; one is expected every week.")]
    public void The_age_of_the_last_backup_and_the_last_drill_decides(double backup, double drill, BackupState backups, BackupState drills, string told, string explanation)
    {
        var r = Read(Wrote("backup", backup), Wrote("drill", drill));
        Assert.Equal((backups, drills, told, explanation), (r.Backups, r.Drills, Told(r), r.Explanation));
        Assert.Equal(backup, (DateTimeOffset.UtcNow - r.LastBackupAt!.Value).TotalHours, 0.1);
        Assert.Equal(drill, (DateTimeOffset.UtcNow - r.LastDrillAt!.Value).TotalHours, 0.1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_server_that_was_not_told_where_to_look_knows_nothing_and_warns_nobody(string? file)
    {
        var r = Read(file, file);
        Assert.Equal((BackupState.Unknown, BackupState.Unknown, ""), (r.Backups, r.Drills, Told(r)));
        Assert.StartsWith("The backup status file is not visible to this server", r.Explanation);
    }

    [Fact]
    public void Times_that_are_missing_or_unreadable_are_reported_as_such()
    {
        var missing = Read(Path.Combine(folder.FullName, "nothing"), Path.Combine(folder.FullName, "nothing either"));
        Assert.Equal((BackupState.Unknown, "backup.unknown"), (missing.Backups, Told(missing)));     // no word of its own about the drill: it needs a backup
        Assert.StartsWith("The backup status file is not visible to this server", missing.Explanation);

        foreach (var text in new[] { "", "soon", "99999999999999" })
        {
            var r = Read(Wrote("backup", text), Wrote("drill", 1));
            Assert.Equal((BackupState.Unknown, BackupState.Healthy, "backup.unknown", "The backup status file could not be read."), (r.Backups, r.Drills, Told(r), r.Explanation));
        }
    }

    [Fact]
    public void Backups_without_a_drill_are_news_only_where_drills_are_reported()
    {
        var backup = Wrote("backup", 1);
        var expected = Read(backup, Path.Combine(folder.FullName, "nothing"));
        Assert.Equal((BackupState.Healthy, BackupState.Unknown, "backup.drill"), (expected.Backups, expected.Drills, Told(expected)));
        Assert.Equal("A backup completed in the last 26 hours. No verified restore drill is recorded.", expected.Explanation);
        Assert.Equal("", Told(Read(backup)));
    }

    [Theory]
    [InlineData(2, 2, BackupState.Healthy, "", "A backup completed in the last 26 hours.")]
    [InlineData(2, 49.9, BackupState.Healthy, "", "A backup completed in the last 26 hours.")]      // it is tried again; nobody has to do anything yet
    [InlineData(2, 51.5, BackupState.Stale, "backup.offsite", "A backup completed in the last 26 hours. The last copy outside this server is 51 hours old; every backup should get one.")]
    [InlineData(72.5, 72.5, BackupState.Healthy, "backup.stale", "The last backup is 72 hours old; backups are expected daily.")]     // the newest backup has its copy
    [InlineData(72.5, 96.5, BackupState.Stale, "backup.stale backup.offsite",
        "The last backup is 72 hours old; backups are expected daily. The last copy outside this server is 96 hours old; every backup should get one.")]
    public void A_copy_outside_the_server_is_late_when_there_is_a_newer_backup(double backup, double copy, BackupState copies, string told, string explanation)
    {
        var r = Read(Wrote("backup", backup), Wrote("drill", 1), Wrote("copy", copy));
        Assert.Equal((copies, told, explanation), (r.Copies, Told(r), r.Explanation));
        Assert.Equal(copy, (DateTimeOffset.UtcNow - r.LastCopyAt!.Value).TotalHours, 0.1);
    }

    [Fact]
    public void Copies_are_said_to_be_missing_only_where_that_can_be_seen()
    {
        string backup = Wrote("backup", 1), drill = Wrote("drill", 1), nothing = Path.Combine(folder.FullName, "nothing");
        const string well = "A backup completed in the last 26 hours.";
        var none = Read(backup, drill, nothing);        // the owner's choice: shown, but nobody is warned
        Assert.Equal((BackupState.NotConfigured, "", well + " The backups are only on this server; if it is lost, they are lost too."), (none.Copies, Told(none), none.Explanation));
        var untold = Read(backup, drill);
        Assert.Equal((BackupState.Unknown, "", well), (untold.Copies, Told(untold), untold.Explanation));
        var blind = Read(nothing, drill, nothing);      // the folder of the backup service cannot be seen
        Assert.Equal((BackupState.Unknown, "backup.unknown"), (blind.Copies, Told(blind)));
        var unreadable = Read(backup, drill, Wrote("copy", "soon"));
        Assert.Equal((BackupState.Unknown, "backup.offsite", well), (unreadable.Copies, Told(unreadable), unreadable.Explanation));
    }
}
