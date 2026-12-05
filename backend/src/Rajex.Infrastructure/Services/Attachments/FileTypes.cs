namespace Rajex.Infrastructure.Services.Attachments;

public sealed record AllowedType(string Extension, string ContentType, string Label);

/// <summary>
/// The file types that may be attached. A file is accepted only when its extension is on the list <b>and</b> its first bytes
/// match that type, so an executable renamed to .pdf is refused. The stored content type comes from this table, never from the
/// browser.
/// </summary>
public static class FileTypes
{
    public static readonly IReadOnlyList<AllowedType> All =
    [
        new(".pdf", "application/pdf", "PDF"),
        new(".png", "image/png", "PNG image"),
        new(".jpg", "image/jpeg", "JPEG image"),
        new(".jpeg", "image/jpeg", "JPEG image"),
        new(".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Excel workbook"),
        new(".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "Word document"),
        new(".csv", "text/csv", "CSV"),
        new(".txt", "text/plain", "Text"),
    ];

    public static AllowedType? ForName(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return All.FirstOrDefault(t => t.Extension == ext);
    }

    /// <summary>Checks the leading bytes against the declared type.</summary>
    public static bool Matches(AllowedType type, ReadOnlySpan<byte> head)
    {
        static bool Starts(ReadOnlySpan<byte> h, params byte[] sig) => h.Length >= sig.Length && h[..sig.Length].SequenceEqual(sig);
        return type.Extension switch
        {
            ".pdf" => Starts(head, "%PDF-"u8.ToArray()),
            ".png" => Starts(head, 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
            ".jpg" or ".jpeg" => Starts(head, 0xFF, 0xD8, 0xFF),
            ".xlsx" or ".docx" => Starts(head, 0x50, 0x4B, 0x03, 0x04),
            ".csv" or ".txt" => IsText(head),
            _ => false,
        };
    }

    /// <summary>Plain text: no NUL bytes and no other control characters except tab, CR, LF (UTF-8 bytes above 0x7F are fine).</summary>
    private static bool IsText(ReadOnlySpan<byte> head)
    {
        foreach (var b in head)
            if (b < 0x20 && b is not (0x09 or 0x0A or 0x0D)) return false;
        return true;
    }

    /// <summary>A safe display name: no path, no control or reserved characters, at most 150 characters, extension kept.</summary>
    public static string CleanName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        var chars = name.Where(c => !char.IsControl(c) && c is not ('"' or '<' or '>' or ':' or '|' or '?' or '*' or '/')).ToArray();
        var clean = new string(chars).Trim().TrimStart('.');
        if (clean.Length > 150)
        {
            var ext = Path.GetExtension(clean);
            clean = clean[..(150 - ext.Length)] + ext;
        }
        return clean.Length == 0 ? "file" : clean;
    }
}
