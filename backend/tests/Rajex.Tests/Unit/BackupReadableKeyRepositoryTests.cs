using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Rajex.Api.Auth;

namespace Rajex.Tests.Unit;

public class BackupReadableKeyRepositoryTests
{
    private const UnixFileMode GroupReadable = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;

    [Fact]
    public void Keys_are_owner_writable_and_group_readable_but_never_world_readable()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = Directory.CreateTempSubdirectory("rajex-keys-");
        try
        {
            // A key written by an earlier version (owner-only) is opened up to the group when the repository starts.
            var old = Path.Combine(dir.FullName, "key-old.xml");
            File.WriteAllText(old, "<key id=\"old\" />");
            File.SetUnixFileMode(old, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            var repo = new BackupReadableKeyRepository(dir, NullLoggerFactory.Instance);
            Assert.Equal(GroupReadable, File.GetUnixFileMode(old));

            repo.StoreElement(new XElement("key", new XAttribute("id", "new")), "key-new");
            var stored = Path.Combine(dir.FullName, "key-new.xml");
            Assert.True(File.Exists(stored));
            Assert.Equal(GroupReadable, File.GetUnixFileMode(stored));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute,
                File.GetUnixFileMode(dir.FullName));
            Assert.Equal(2, repo.GetAllElements().Count);
        }
        finally { dir.Delete(true); }
    }
}
