using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;

namespace Rajex.Api.Auth;

/// <summary>
/// Stores Data Protection keys in a folder like <see cref="FileSystemXmlRepository"/>, but leaves the folder and key files
/// readable by the API user's group (0750 / 0640) instead of the owner only. The backup container joins that group
/// (compose <c>group_add</c>) so that backup sets include the keys; nobody else can read them. Losing the keys would
/// make every two-factor secret unreadable. On Windows nothing changes.
/// </summary>
public sealed class BackupReadableKeyRepository : IXmlRepository
{
    private const UnixFileMode DirMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                                         | UnixFileMode.GroupRead | UnixFileMode.GroupExecute;
    private const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;

    private readonly FileSystemXmlRepository inner;
    private readonly DirectoryInfo directory;
    private readonly ILogger logger;

    public BackupReadableKeyRepository(DirectoryInfo directory, ILoggerFactory loggerFactory)
    {
        this.directory = directory;
        logger = loggerFactory.CreateLogger<BackupReadableKeyRepository>();
        inner = new FileSystemXmlRepository(directory, loggerFactory);
        ApplyModes(); // keys written by an earlier version may still be owner-only
    }

    public IReadOnlyCollection<XElement> GetAllElements() => inner.GetAllElements();

    public void StoreElement(XElement element, string friendlyName)
    {
        inner.StoreElement(element, friendlyName);
        ApplyModes();
    }

    private void ApplyModes()
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            directory.Refresh();
            if (!directory.Exists) return;
            File.SetUnixFileMode(directory.FullName, DirMode);
            foreach (var f in directory.EnumerateFiles("*.xml")) File.SetUnixFileMode(f.FullName, FileMode);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Never stop sign-in over this; the backup job reports an unreadable key file loudly instead.
            logger.LogWarning(e, "Could not make the Data Protection keys in {Path} readable for backups", directory.FullName);
        }
    }
}
