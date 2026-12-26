using System.IO.Compression;
using System.Text.RegularExpressions;
using Rajex.Domain.Common;
using SharpCompress.Archives.Rar;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>
/// Takes the company data out of an uploaded backup: the file Tally writes (…\TDBK1800_100005.001), alone or inside a zip or rar archive.
/// Everything is read in memory and never written to disk; the unpacked size is limited because an upload can claim any size.
/// A year of vouchers unpacks to some 250 MB, of which only the parts the import needs are kept.
/// </summary>
internal static partial class TallyBackupFile
{
    public const int MaxUnpacked = 512 * 1024 * 1024;
    /// <summary>A backup file inside an archive is itself compressed, so it is about as large as the archive.</summary>
    private const int MaxArchived = 64 * 1024 * 1024;
    /// <summary>The company data starts within the first pages of the file, after its names and dates.</summary>
    private const int HeaderEnd = 64 * 1024;

    [GeneratedRegex(@"\.\d{3}$")] private static partial Regex BackupName();

    public static TallyPages Open(ReadOnlyMemory<byte> upload, int maxUnpacked = MaxUnpacked)
    {
        try
        {
            return Find(FromArchive(upload) ?? upload, maxUnpacked);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or SharpCompress.Common.SharpCompressException or NotSupportedException
                                       or ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
        {
            throw Damaged();
        }
    }

    /// <summary>The one Tally backup inside a zip or rar archive; null when the upload is not an archive.</summary>
    private static ReadOnlyMemory<byte>? FromArchive(ReadOnlyMemory<byte> upload)
    {
        using var input = Stream(upload);
        if (upload.Span.StartsWith("PK\u0003\u0004"u8))
        {
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            var file = Only(zip.Entries.Where(e => BackupName().IsMatch(e.FullName)).ToList());
            using var s = file.Open();
            return ReadAll(s, MaxArchived);
        }
        if (upload.Span.StartsWith("Rar!\u001a\u0007"u8))
        {
            using var rar = RarArchive.OpenArchive(input);
            var file = Only(rar.Entries.Where(e => !e.IsDirectory && BackupName().IsMatch(e.Key ?? "")).ToList());
            if (file.IsEncrypted) throw new BusinessRuleException("tally_backup.password", "This archive has a password. Upload it without one, or upload the backup file itself.");
            using var s = file.OpenEntryStream();
            return ReadAll(s, MaxArchived);
        }
        return null;
    }

    private static T Only<T>(List<T> backups) => backups.Count switch
    {
        0 => throw NotABackup(),
        1 => backups[0],
        _ => throw new BusinessRuleException("tally_backup.several", "This archive holds more than one Tally backup. Upload the backup of one company at a time."),
    };

    /// <summary>The compressed company data follows the header; its place depends on the header, so the first stream that opens as company data is taken.</summary>
    private static TallyPages Find(ReadOnlyMemory<byte> file, int maxUnpacked)
    {
        for (var at = 0; at + 2 <= Math.Min(file.Length, HeaderEnd); at++)
        {
            // Bit 0x20 asks for a preset dictionary, which Tally has none of: there "x " is text in the header, such as a company name.
            if (file.Span[at] != 0x78 || (0x7800 + file.Span[at + 1]) % 31 != 0 || (file.Span[at + 1] & 0x20) != 0) continue;
            using var packed = Stream(file[at..]);
            using var data = new ZLibStream(packed, CompressionMode.Decompress, leaveOpen: true);
            if (TallyPages.Read(data, maxUnpacked) is not { } pages) continue;
            // Only the file's closing marks may follow; anything longer is a part of the backup that would be left out.
            if (packed.Length - packed.Position > HeaderEnd) throw TallyPages.Unknown("DATA");
            return pages;
        }
        throw NotABackup();
    }

    private static ReadOnlyMemory<byte> ReadAll(Stream s, int max)
    {
        var to = new MemoryStream();
        var part = new byte[81920];
        for (int n; (n = s.Read(part)) > 0;)
        {
            if (to.Length + n > max) throw TooLarge(max);
            to.Write(part, 0, n);
        }
        return to.GetBuffer().AsMemory(0, (int)to.Length);
    }

    private static MemoryStream Stream(ReadOnlyMemory<byte> b) =>
        System.Runtime.InteropServices.MemoryMarshal.TryGetArray(b, out var a) ? new(a.Array!, a.Offset, a.Count, writable: false) : new(b.ToArray(), writable: false);

    private static BusinessRuleException NotABackup() => new("tally_backup.not_a_backup",
        "This is not a Tally backup. Choose the file Tally writes when you take a backup (its name ends in .001), or a zip or rar archive with that file.");
    internal static BusinessRuleException TooLarge(int max) => new("tally_backup.size", $"This backup is too large: at most {max / (1024 * 1024)} MB unpacked.");
    internal static BusinessRuleException Damaged() => new("tally_backup.damaged", "This backup is damaged or incomplete. Take a new backup in Tally and upload that.");
}
