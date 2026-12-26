using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Rajex.Tests.Unit;

/// <summary>
/// Writes a made-up company the way Tally writes a backup: pages of 512 bytes in numbered files, compressed behind a header. The vouchers stand in the chain of each of
/// their ledgers, with running totals, as in Tally. Amounts: credit positive, debit negative.
/// </summary>
internal sealed class TallySample
{
    public record Master(int Id, int Kind, string Name, int? Parent = null, params byte[][] Fields);
    public record Voucher(int Id, int Type, string? Number, DateOnly Date, string? Narration, params (int Ledger, decimal Amount)[] Entries) { public bool InBooks { get; init; } = true; public bool Cancelled { get; init; } }

    public const int Cash = 21, Bank = 22, Capital = 23, Anbu = 24, Bharat = 25, Tax = 26, Sales = 27, Purchase = 28, Rent = 29, ProfitAndLoss = 20;
    public const int SalesType = 40, ReceiptType = 41, PaymentType = 42, MemoType = 43, OpeningType = 44, JournalType = 45;

    public List<Master> Masters { get; }
    public List<Voucher> Vouchers { get; }
    public string Company { get; set; } = "Sample Traders";
    public DateOnly From { get; set; } = new(2026, 4, 1);
    /// <summary>Changes the amount written in a voucher without changing Tally's totals.</summary>
    public (int Voucher, decimal Factor)? Misread { get; set; }
    /// <summary>Leaves the voucher out of the file although the others point at it.</summary>
    public int? Lost { get; set; }

    public TallySample()
    {
        Master Group(int id, string name, int? parent = null) => new(id, 2, name, parent);
        Master Ledger(int id, string name, int? parent, decimal opening = 0, params byte[][] more) => new(id, 3, name, parent, [Money(0xa2b, opening), .. more]);
        Masters =
        [
            Group(1, "Capital Account"), Group(2, "Current Assets"), Group(3, "Cash-in-Hand", 2), Group(4, "Bank Accounts", 2), Group(5, "Sundry Debtors", 2),
            Group(6, "Current Liabilities"), Group(7, "Sundry Creditors", 6), Group(8, "Duties & Taxes", 6), Group(9, "Sales Accounts"), Group(10, "Purchase Accounts"),
            Group(11, "Indirect Expenses"), Group(12, "South customers", 5), Group(13, "Investments"),
            Ledger(ProfitAndLoss, "Profit & Loss A/c", null), Ledger(Cash, "Cash", 3, -5000), Ledger(Bank, "HDFC Bank", 4, -20000), Ledger(Capital, "Owner's capital", 1, 24000),
            Ledger(Anbu, "Anbu Stores", 12, -1180, Text(0xaca, "33AABCA1234B1Z5"), Text(0x1f8, "12 Market Street"), Text(0x1f8, "Salem"), Text(0xa8f, "636001"), Text(0xa2b, "45 Days"),
                Bill("INV-7", -1180)),
            Ledger(Bharat, "Bharat Foods", 7, 2360, Inside(0xe36, Text(3, "29AABCB1234B1Z"), Text(4, "Karnataka")), Bill("B-1", 2000)),
            Ledger(Tax, "Output tax", 8), Ledger(Sales, "Sales of rice", 9), Ledger(Purchase, "Purchase of rice", 10), Ledger(Rent, "Shop rent", 11),
            new(30, 12, "KGS"), new(31, 7, "Rice"),
            new(32, 9, "Ponni rice", 31, Inside(0xeda, Number(0x1f8, 3, 30)), Money(0xeda, -900),
                Inside(0x103c, Inside(0x1039, Text(3, "10063010")), Inside(2, Quantity(2, 2.5m), Quantity(2, 5m)))),
            new(33, 9, "Delivery", null, Inside(0x103c, Inside(0x1039, Text(3, "996511")))),
            Type(SalesType, "GST sales", 7), Type(ReceiptType, "Receipt", 3), Type(PaymentType, "Payment", 2), Type(MemoType, "Memorandum", 15), Type(OpeningType, "Opening Balance", 33), Type(JournalType, "Journal", 4),
        ];
        Vouchers =
        [
            new(1, OpeningType, null, new(2026, 3, 31), null, (Bank, -10), (Cash, 10)) { InBooks = false },
            new(2, SalesType, "S/1", new(2026, 4, 2), "Rice for the feast", (Anbu, -1050), (Sales, 1000), (Tax, 50)),
            new(3, ReceiptType, "1", new(2026, 4, 5), null, (Bank, -1180), (Anbu, 1180)),
            new(4, PaymentType, "1", new(2026, 4, 5), "April", (Rent, -3000.50m), (Cash, 3000.50m)),
            new(5, PaymentType, "2", new(2026, 4, 9), null, (Bharat, -2360), (Bank, 2360)),
            new(6, MemoType, "1", new(2026, 4, 9), null, (Rent, -99), (Cash, 99)) { InBooks = false },
            new(7, PaymentType, "3", new(2026, 4, 10), null) { Cancelled = true, InBooks = false },
            new(8, JournalType, "1", new(2026, 4, 11), "Optional", (Rent, -77), (Cash, 77)) { InBooks = false },
            new(9, SalesType, "S/2", new(2026, 5, 2), null, (Anbu, -2100), (Sales, 2000), (Tax, 100)),
            new(10, JournalType, "2", new(2026, 5, 3), "Purchase on credit", (Purchase, -700), (Purchase, -300), (Bharat, 1000)),
        ];
    }

    // ── Fields ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static byte[] Field(int id, int type, byte[] value, int flags = 0) => [(byte)flags, (byte)(flags >> 8), (byte)id, (byte)(id >> 8), 0, (byte)type, .. value];
    public static byte[] Number(int id, int type, int value) => Field(id, type, U32(value));
    private static byte[] Long(int id, int type, decimal value) { var b = new byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, (long)(value * 100_000)); return Field(id, type, b); }
    public static byte[] Money(int id, decimal value) => Long(id, 9, value);
    private static byte[] Quantity(int id, decimal value) => Long(id, 8, value);
    public static byte[] Text(int id, string value) { var b = Encoding.Unicode.GetBytes(value); return Field(id, 0x0f, [(byte)b.Length, (byte)(b.Length >> 8), .. b]); }
    public static byte[] Date(int id, DateOnly value) => Number(id, 0x0d, value.DayNumber - new DateOnly(1899, 12, 31).DayNumber);
    public static byte[] Inside(int id, params byte[][] fields)
    {
        var b = fields.SelectMany(f => f).ToArray();
        return b.Length > 300 ? Field(id, 0x10, [.. U32(b.Length), .. b], 0x7000) : Field(id, 0x10, [(byte)b.Length, (byte)(b.Length >> 8), .. b], 0x5000);
    }
    private static byte[] Bill(string number, decimal amount) => Inside(0xe10, Inside(0xe13, Money(2, amount), Text(2, number)));
    private static Master Type(int id, string name, int sort) => new(id, 10, name, null, Number(0xfa2, 6, sort));
    private static byte[] U32(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); return b; }

    // ── Pages ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class Pages
    {
        private readonly List<byte[]> pages = [new byte[512]];
        public int Count => pages.Count;
        public int Add(int record, int kind, int part, byte[] content)
        {
            var first = pages.Count;
            var count = Math.Max(1, (content.Length + 483) / 484);
            for (var i = 0; i < count; i++)
            {
                var p = new byte[512];
                int[] head = [0, record, i == 0 ? count : 0, i + 1 < count ? first + i + 1 : 0, kind, part];
                for (var h = 0; h < head.Length; h++) U32(head[h]).CopyTo(p, h * 4);
                content.AsSpan(i * 484, Math.Min(484, content.Length - i * 484)).CopyTo(p.AsSpan(28));
                pages.Add(p);
            }
            return first;
        }
        public byte[] File(int id) => [.. U32(id), .. U32(pages.Count), .. pages.SelectMany(p => p)];
    }

    /// <summary>The company data before it is compressed.</summary>
    public byte[] Data()
    {
        var company = new Pages();
        company.Add(1, 66, 1, [.. Text(0x1b, Company), .. Date(0x1b, new(From.Year, 4, 1)), .. Date(0x1c, From), .. Text(0x1e, "sample-0001")]);
        company.Add(1, 66, 2, new byte[8]);

        var masters = new Pages();
        foreach (var m in Masters)
            masters.Add(m.Id, 11, -1, [.. U32(16), .. new byte[34], .. (m.Parent is { } p ? Number(3, 3, p) : []), .. Number(3, 6, m.Kind), .. Inside(3, Text(2, m.Name)), .. m.Fields.SelectMany(f => f)]);

        var vouchers = new Pages();
        var pageOf = Vouchers.ToDictionary(v => v.Id, v => vouchers.Add(v.Id, 11, -1, new byte[60]));
        foreach (var v in Vouchers.Where(v => v.Id != Lost))
        {
            vouchers.Add(v.Id, 66, 1, [.. Number(0xcb, 3, v.Type), .. (v.Number is null ? [] : Text(0xcb, v.Number)), .. Date(0x69, v.Date), .. (v.Narration is null ? [] : Text(0xcd, v.Narration)),
                .. (v.Cancelled ? Field(0xcb, 1, []) : [])]);
            var links = v.InBooks ? v.Entries.Select(e => e.Ledger).Distinct().SelectMany(l => Links(l, v, pageOf)) : [];
            var factor = Misread is { } m && m.Voucher == v.Id ? m.Factor : 1;
            var entries = v.Entries.Select(e => Inside(2, Number(2, 3, e.Ledger), Money(2, e.Amount * factor))).ToArray();
            vouchers.Add(v.Id, 66, 2, [.. links, .. (entries.Length == 0 ? [] : Inside(0x2713, Number(2, 6, 1), Inside(2, entries)))]);
        }
        return [.. company.File(0), .. company.File(1), .. masters.File(2), .. new Pages().File(3), .. vouchers.File(4), .. new Pages().File(9)];
    }

    /// <summary>Two chains of a ledger as a voucher holds them: the vouchers before and after it, with the number and the totals of the vouchers it covers.</summary>
    private byte[] Links(int ledger, Voucher v, Dictionary<int, int> pageOf)
    {
        var chain = Vouchers.Where(x => x.InBooks && x.Entries.Any(e => e.Ledger == ledger)).ToList();
        var at = chain.IndexOf(v);
        var covers = at % 2 == 0 ? 1 : at % 4 == 1 ? 2 : at + 1;
        int Page(int i) => i >= 0 && i < chain.Count ? pageOf[chain[i].Id] : 0;
        var amounts = chain.Skip(at + 1 - covers).Take(covers).SelectMany(x => x.Entries.Where(e => e.Ledger == ledger)).Select(e => e.Amount).ToList();
        byte[] Link(int list, int kind, byte[] value) => [4, 4, (byte)list, (byte)(list >> 8), (byte)kind, 0, .. U32(ledger), .. U32(Page(at - 1)), .. U32(0), .. U32(0), .. U32(Page(at + 1)), .. value];
        return [.. Link(0x12e, 0x42, U32(covers)), .. Link(0x1f6, 0x44, [.. Money(0, amounts.Where(a => a < 0).Sum())[6..], .. Money(0, amounts.Where(a => a > 0).Sum())[6..]])];
    }

    // ── Files ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public byte[] Build() => Compress(Data());
    public static byte[] Compress(byte[] data)
    {
        using var to = new MemoryStream();
        to.Write(new byte[512]);
        to.Write(Encoding.Unicode.GetBytes("x\u0178x\u0001 Sample Traders 2026-27 "));    // holds bytes that look like the start of the data
        to.Write("Apex Traders"u8);
        using (var z = new ZLibStream(to, CompressionLevel.Fastest, leaveOpen: true)) z.Write(data);
        to.Write(new byte[186]);
        return to.ToArray();
    }

    public static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var to = new MemoryStream();
        using (var zip = new ZipArchive(to, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in files) { using var s = zip.CreateEntry(name).Open(); s.Write(content); }
        return to.ToArray();
    }

    /// <summary>A rar archive (version 4) that stores one file without compressing it.</summary>
    public static byte[] Rar(string name, byte[] content)
    {
        static byte[] Block(int type, int flags, byte[] rest)
        {
            byte[] b = [(byte)type, (byte)flags, (byte)(flags >> 8), (byte)(rest.Length + 7), (byte)((rest.Length + 7) >> 8), .. rest];
            var crc = Crc(b);
            return [(byte)crc, (byte)(crc >> 8), .. b];
        }
        var n = Encoding.ASCII.GetBytes(name);
        byte[] file = [.. U32(content.Length), .. U32(content.Length), 0, .. U32((int)Crc(content)), .. U32(0x5A210000), 29, 0x30, (byte)n.Length, (byte)(n.Length >> 8), .. U32(0x20), .. n];
        return [.. "Rar!\u001a\u0007\0"u8, .. Block(0x73, 0, new byte[6]), .. Block(0x74, 0x8000, file), .. content, .. Block(0x7b, 0x4000, [])];
    }
    private static uint Crc(byte[] b) { var crc = uint.MaxValue; foreach (var x in b) { crc ^= x; for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; } return ~crc; }
}
