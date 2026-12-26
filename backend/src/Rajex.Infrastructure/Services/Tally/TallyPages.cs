using System.Buffers.Binary;
using System.Text;
using Rajex.Domain.Common;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>One value of a Tally record: a number (also dates, yes/no, amounts), a text, or fields inside a field.</summary>
internal sealed record TallyField(int Id, int Type, long Number, string? Text, IReadOnlyList<TallyField>? Fields)
{
    public const int Yes = 1, Small = 2, Reference = 3, Whole = 6, Quantity = 8, Amount = 9, Date = 0x0d, String = 0x0f, Group = 0x10;
}

internal static class TallyFields
{
    public static long? Number(this IReadOnlyList<TallyField> f, int id, int type) => f.FirstOrDefault(x => x.Id == id && x.Type == type)?.Number;
    public static bool Has(this IReadOnlyList<TallyField> f, int id) => f.Any(x => x.Id == id && x.Type == TallyField.Yes);
    public static IEnumerable<string> Texts(this IReadOnlyList<TallyField> f, int id) =>
        f.Where(x => x.Id == id && x.Type == TallyField.String).Select(x => x.Text!.Trim()).Where(x => x.Length > 0);
    public static string? Text(this IReadOnlyList<TallyField> f, int id) => f.Texts(id).FirstOrDefault();
    public static IEnumerable<IReadOnlyList<TallyField>> Groups(this IReadOnlyList<TallyField> f, int id) =>
        f.Where(x => x.Id == id && x.Type == TallyField.Group).Select(x => x.Fields!);
}

/// <summary>An entry of the chains Tally keeps per ledger, type, day …: the vouchers before and after, and the running total of the last <c>Count</c> vouchers.</summary>
internal readonly record struct TallyLink(int List, int Kind, int Key, int Keys, int NextPage, long Count, long Debit, long Credit);

/// <summary>
/// Reads the pages of a Tally company. The data is a row of files, each a number, a page count and pages of 512 bytes. A page names the record
/// it belongs to, the number of pages of its chain (on the first page only), the next page and the kind of content. Nothing here is guessed:
/// what does not fit is refused, so a layout of another Tally version stops the import instead of giving wrong figures.
/// </summary>
internal sealed class TallyPages
{
    public const int PageSize = 512;
    public const int Company = 0, Masters = 2, Vouchers = 4;
    private const int Record = 11, Parts = 66, ContentStart = 28;
    private readonly Dictionary<int, byte[]> files = [];

    /// <summary>What it is goes into the message as a short reference, the same in every language, for whoever extends the import.</summary>
    public static BusinessRuleException Unknown(string what) => new("tally_backup.unknown",
        $"This backup holds something the import does not know yet ({what}). Nothing was imported.");

    private TallyPages() { }

    /// <summary>Reads the files up to the end of the data and keeps those the import needs; null when this is not the data of a company at all.</summary>
    public static TallyPages? Read(Stream data, int max)
    {
        var pages = new TallyPages();
        var seen = new HashSet<int>();
        var head = new byte[8];
        var skipped = new byte[81920];
        long total = 0;
        while (true)
        {
            int got;
            try { got = data.ReadAtLeast(head, head.Length, throwOnEndOfStream: false); }
            catch (Exception ex) when (seen.Count == 0 && ex is InvalidDataException or IOException) { return null; }
            var (id, count) = (U32(head, 0), U32(head, 4));
            if (seen.Count == 0 && (got < head.Length || id != Company || count is < 2 or > 1_000_000)) return null;
            if (got == 0) break;
            if (got < head.Length) throw TallyBackupFile.Damaged();
            if (id is < 0 or > 1000 || count <= 0 || !seen.Add(id)) throw Unknown("FILES");
            var size = (long)count * PageSize;
            if ((total += size) > max) throw TallyBackupFile.TooLarge(max);
            if (id is Company or Masters or Vouchers) data.ReadExactly(pages.files[id] = new byte[size]);
            else for (var left = size; left > 0; left -= skipped.Length) data.ReadExactly(skipped, 0, (int)Math.Min(left, skipped.Length));
        }
        return pages.files.Count == 3 ? pages : throw Unknown("FILES");
    }

    private static int U32(ReadOnlySpan<byte> b, int at) => (int)BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    private ReadOnlySpan<byte> Page(int file, int page) => files[file].AsSpan(page * PageSize, PageSize);
    private int PageCount(int file) => files[file].Length / PageSize;

    /// <summary>The first pages of one kind in the file: page, record and part.</summary>
    private IEnumerable<(int Page, int Record, int Part)> Heads(int file, int kind)
    {
        for (var i = 1; i < PageCount(file); i++)
            if (Of(file, i) is var h && h.Kind == kind && h.Count != 0) yield return (i, h.Record, U32(Page(file, i), 20));
    }
    private (int Record, int Count, int Kind) Of(int file, int page)
    {
        var p = Page(file, page);
        return (U32(p, 4), U32(p, 8), U32(p, 16));
    }

    /// <summary>The content of the chain of pages that starts at a first page.</summary>
    private byte[] Content(int file, int page)
    {
        var (record, count, kind) = Of(file, page);
        if (count < 1 || count > PageCount(file)) throw TallyBackupFile.Damaged();
        const int size = PageSize - ContentStart;
        var content = new byte[count * size];
        Page(file, page)[ContentStart..].CopyTo(content);
        var next = U32(Page(file, page), 12);
        for (var n = 1; n < count; n++)
        {
            if (next <= 0 || next >= PageCount(file) || Of(file, next) != (record, 0, kind)) throw TallyBackupFile.Damaged();
            Page(file, next)[ContentStart..].CopyTo(content.AsSpan(n * size));
            next = U32(Page(file, next), 12);
        }
        return next == 0 ? content : throw TallyBackupFile.Damaged();
    }

    /// <summary>Records whose fields follow the record's own header (the masters): record number and fields.</summary>
    public IEnumerable<(int Record, IReadOnlyList<TallyField> Fields)> Records(int file)
    {
        foreach (var (page, record, _) in Heads(file, Record))
        {
            var content = Content(file, page);
            var start = 22 + U32(content, 0);
            if (start is < 22 or > 200) throw Unknown($"RECORD {record}");
            yield return (record, Fields(content, start, content.Length));
        }
    }

    /// <summary>First page of each record of the file, which is how the chains point at a record.</summary>
    public Dictionary<int, int> RecordPages(int file) => Heads(file, Record).ToDictionary(h => h.Page, h => h.Record);

    /// <summary>Both parts of each record in the order of the records: part 1 holds its fields, part 2 the chains and the entries.</summary>
    public IEnumerable<(int Record, byte[] Fields, byte[] Entries)> RecordParts(int file)
    {
        foreach (var r in Heads(file, Parts).GroupBy(h => h.Record).OrderBy(g => g.Key))
        {
            var (fields, entries) = (r.Where(h => h.Part == 1).ToList(), r.Where(h => h.Part == 2).ToList());
            if (fields.Count != 1 || entries.Count != 1) throw Unknown($"RECORD {r.Key}");
            yield return (r.Key, Content(file, fields[0].Page), Content(file, entries[0].Page));
        }
    }

    /// <summary>Reads the chains at the start of a part and returns where the fields behind them begin.</summary>
    public static (List<TallyLink> Links, int End) Links(ReadOnlySpan<byte> b, int record)
    {
        var links = new List<TallyLink>();
        var at = 0;
        while (at + 6 <= b.Length)
        {
            var (kind, type) = (b[at + 4], b[at + 5]);
            var chain = type == 0 && (kind & 0x70) != 0 && (kind & 0x07) != 0 && (kind & 0x88) == 0;
            var amount = kind == 0 && type == TallyField.Amount;
            if (!chain && !amount) break;
            var list = BinaryPrimitives.ReadUInt16LittleEndian(b[(at + 2)..]);
            var keys = System.Numerics.BitOperations.PopCount((uint)(b[at + 1] & 0x7c));
            var values = !chain ? 8 : 16 + (kind & 0x06) switch { 0 => 0, 2 => 4, 4 => 16, _ => 24 };
            at += 6;
            if (at + 4 * keys + values > b.Length) throw Unknown($"VOUCHER {record}");
            var key = keys > 0 ? U32(b, at) : 0;
            at += 4 * keys;
            if (chain)
            {
                var v = b[(at + 16)..];
                var money = (kind & 0x04) != 0;
                links.Add(new(list, kind, key, keys, U32(b, at + 12), (kind & 0x06) == 2 ? BinaryPrimitives.ReadUInt32LittleEndian(v) : 0,
                    money ? BinaryPrimitives.ReadInt64LittleEndian(v) : 0, money ? BinaryPrimitives.ReadInt64LittleEndian(v[8..]) : 0));
            }
            at += values;
        }
        return (links, at);
    }

    public static IReadOnlyList<TallyField> Fields(ReadOnlySpan<byte> b, int at, int end, int depth = 0)
    {
        var fields = new List<TallyField>();
        while (at + 6 <= end)
        {
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
            int id = BinaryPrimitives.ReadUInt16LittleEndian(b[(at + 2)..]), type = b[at + 5];
            if (flags == 0 && id == 0 && b[at + 4] == 0 && type == 0)
            {
                if (b[at..end].ContainsAnyExcept((byte)0)) throw Unknown("FIELD 0");
                break;
            }
            at += 6;
            var size = type switch { TallyField.Yes => 0, 2 or 3 or 5 or 6 or 0x0d => 4, 7 or 8 or 9 => 8, 0x0b => 12, 0x0c => 20, 0x0e => 50, TallyField.String or TallyField.Group or 0x11 => -1, _ => throw Unknown($"TYPE {type}") };
            if (size >= 0)
            {
                if (at + size > end) throw Unknown($"FIELD {id}");
                var number = size switch { 0 => 1, 4 => BinaryPrimitives.ReadInt32LittleEndian(b[at..]), 8 => BinaryPrimitives.ReadInt64LittleEndian(b[at..]), _ => 0 };
                fields.Add(new(id, type, number, null, null));
                at += size;
                continue;
            }
            if (type == TallyField.Group && (flags & 0x0400) != 0) at += 4;
            var wide = (flags & 0x2000) != 0;
            if (at + (wide ? 4 : 2) > end) throw Unknown($"FIELD {id}");
            var length = wide ? U32(b, at) : BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
            at += wide ? 4 : 2;
            if (length < 0 || length > end - at || depth > 40) throw Unknown($"FIELD {id}");
            if (type == TallyField.String) fields.Add(new(id, type, 0, Encoding.Unicode.GetString(b.Slice(at, length & ~1)).TrimEnd('\0'), null));
            else if (type == TallyField.Group) fields.Add(new(id, type, 0, null, Fields(b, at, at + length, depth + 1)));
            at += length;
        }
        return fields;
    }
}
