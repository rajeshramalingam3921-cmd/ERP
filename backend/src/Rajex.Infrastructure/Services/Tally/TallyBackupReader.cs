using System.Text.RegularExpressions;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>
/// Reads a TallyPrime backup: groups, ledgers, stock items and every voucher that touches the accounts.
/// <para>Tally publishes no description of its backup, so the reader proves its own result before anything is used. Every voucher must balance, and Tally's
/// own figures must agree: per ledger Tally links its vouchers in a chain and stores running totals in it, so a voucher that was missed or misread
/// breaks the chain or a total. Anything else is refused (see <see cref="TallyPages.Unknown"/>).</para>
/// </summary>
public static partial class TallyBackupReader
{
    /// <summary>Kinds of master records, and the fields used.</summary>
    private const int GroupKind = 2, LedgerKind = 3, StockGroupKind = 7, ItemKind = 9, VoucherTypeKind = 10, UnitKind = 12;
    private const int Names = 3, Parent = 3, Kind = 3;
    /// <summary>Contra 1, Payment 2, Receipt 3, Journal 4, Credit note 5, Debit note 6, Sales 7, Purchase 8, Payroll 25. Orders, memos, stock and other vouchers do not post to the accounts.</summary>
    private static readonly HashSet<long> AccountingTypes = [1, 2, 3, 4, 5, 6, 7, 8, 25];
    private const int OpeningType = 33;
    private const decimal Scale = 100_000m;
    /// <summary>Tally counts days from 31 December 1899.</summary>
    private static readonly DateOnly DayZero = new(1899, 12, 31);
    private const int VouchersOfLedger = 0x12e, TotalsOfLedger = 0x1f6, Entries = 0x2713;

    [GeneratedRegex(@"^(\d{1,3})\s*Day", RegexOptions.IgnoreCase)] private static partial Regex Days();
    [GeneratedRegex(@"^(\d{4}|\d{6}|\d{8})$")] private static partial Regex HsnCode();

    public static TallyBackup Read(ReadOnlyMemory<byte> upload)
    {
        var pages = TallyBackupFile.Open(upload);
        var (company, companyId, booksFrom) = Company(pages);
        var masters = Masters(pages);

        var groups = masters.Where(m => m.Value.Kind == GroupKind).ToDictionary(m => m.Key, m => m.Value);
        IReadOnlyList<int> Path(int? id)
        {
            var path = new List<int>();
            for (; id is { } g; id = groups[g].ParentId)
            {
                if (!groups.ContainsKey(g) || path.Contains(g)) throw TallyPages.Unknown($"GROUP {g}");
                path.Add(g);
            }
            return path;
        }

        var ledgers = masters.Where(m => m.Value.Kind == LedgerKind).OrderBy(m => m.Key).Select(m => Ledger(m.Key, m.Value, Path(m.Value.ParentId))).ToList();
        if (ledgers.Count == 0) throw TallyPages.Unknown("LEDGERS");
        // Amounts are kept in the company's own currency; a ledger in another one would need the exchange rates as well.
        if (masters.Where(m => m.Value.Kind == LedgerKind).Select(m => m.Value.Fields.Number(0xa2b, TallyField.Reference)).Distinct().Count() > 1) throw TallyPages.Unknown("CURRENCY");

        var (vouchers, cancelled, outside) = Vouchers(pages, masters, ledgers);
        if ((booksFrom ?? vouchers.Select(v => (DateOnly?)v.Date).Min()) is not { } from || vouchers.Any(v => v.Date < from)) throw TallyPages.Unknown("DATE");
        return new(company, companyId, from,
            groups.OrderBy(g => g.Key).Select(g => new TallyGroup(g.Key, g.Value.Name, g.Value.ParentId, Path(g.Key))).ToList(),
            ledgers, masters.Where(m => m.Value.Kind == ItemKind).OrderBy(m => m.Key).Select(m => Item(m.Key, m.Value, masters)).ToList(), vouchers, cancelled, outside);
    }

    // ── Company and masters ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Master(int Kind, string Name, int? ParentId, IReadOnlyList<TallyField> Fields);

    private static (string Name, string Id, DateOnly? BooksFrom) Company(TallyPages pages)
    {
        var company = pages.RecordParts(TallyPages.Company).ToList();
        if (company.Count != 1) throw TallyPages.Unknown("COMPANY");
        var f = TallyPages.Fields(company[0].Fields, 0, company[0].Fields.Length);
        // The books begin with the financial year or, for a company started within a year, later: the ledgers open on the later date.
        var from = new[] { Date(f.Number(0x1b, TallyField.Date)), Date(f.Number(0x1c, TallyField.Date)) }.Max();
        return (OneLine(f.Text(0x1b)) ?? throw TallyPages.Unknown("COMPANY"), f.Text(0x1e) ?? throw TallyPages.Unknown("COMPANY"), from);
    }

    private static Dictionary<int, Master> Masters(TallyPages pages)
    {
        var all = new Dictionary<int, Master>();
        foreach (var (id, fields) in pages.Records(TallyPages.Masters))
        {
            var kind = (int)(fields.Number(Kind, TallyField.Whole) ?? 0);
            var name = OneLine(fields.Groups(Names).Select(g => g.Text(2)).FirstOrDefault(n => n is not null));
            if (name is null && kind is GroupKind or LedgerKind or ItemKind or VoucherTypeKind) throw TallyPages.Unknown($"RECORD {id}");
            var parent = fields.Number(Parent, TallyField.Reference);
            if (!all.TryAdd(id, new(kind, name ?? "", parent is > 0 ? (int)parent : null, fields))) throw TallyPages.Unknown($"RECORD {id}");
        }
        return all;
    }

    private static TallyLedger Ledger(int id, Master m, IReadOnlyList<int> groups)
    {
        var f = m.Fields;
        var mailing = f.Groups(0xe37).ToList();
        var tax = f.Groups(0xe36).ToList();
        var address = f.Texts(0x1f8).ToList();
        if (address.Count == 0) address = mailing.SelectMany(g => g.Texts(6)).ToList();
        if ((f.Text(0xa8f) ?? mailing.Select(g => g.Text(5)).FirstOrDefault(p => p is not null)) is { } pin && !address.Any(a => a.Contains(pin, StringComparison.Ordinal))) address.Add(pin);
        var bills = new List<decimal>();
        Bills(f);
        var days = Days().Match(f.Text(0xa2b) ?? "");
        return new(id, m.Name, groups, Money(f.Number(0xa2b, TallyField.Amount) ?? 0, m.Name),
            f.Text(0xaca) ?? tax.Select(g => g.Text(3)).FirstOrDefault(t => t is not null), f.Text(0xac1), f.Text(0xacc) ?? tax.Select(g => g.Text(4)).FirstOrDefault(t => t is not null),
            address.Count == 0 ? null : OneLine(string.Join(", ", address)), days.Success ? int.Parse(days.Groups[1].Value) : null, bills.Count == 0 ? null : bills.Sum());

        void Bills(IReadOnlyList<TallyField> of)
        {
            foreach (var g in of.Where(x => x.Type == TallyField.Group))
                if (g.Id == 0xe13) bills.Add(Money(g.Fields!.FirstOrDefault(x => x.Type == TallyField.Amount)?.Number ?? 0, m.Name));
                else Bills(g.Fields!);
        }
    }

    private static TallyItem Item(int id, Master m, Dictionary<int, Master> masters)
    {
        string? NameOf(long? record, int kind) => record is { } r && masters.TryGetValue((int)r, out var x) && x.Kind == kind ? x.Name : null;
        var rates = new List<decimal>();
        string? hsn = null;
        foreach (var gst in m.Fields.Groups(0x103c))
        {
            Rates(gst);
            hsn ??= gst.Groups(0x1039).SelectMany(g => g.Texts(3)).FirstOrDefault(t => HsnCode().IsMatch(t));
        }
        var unit = m.Fields.Groups(0xeda).Select(g => NameOf(g.Number(0x1f8, TallyField.Reference), UnitKind)).FirstOrDefault(u => u is not null);
        return new(id, m.Name, NameOf(m.ParentId, StockGroupKind), unit, hsn, rates.Count == 0 ? null : rates.Max(),
            (m.Fields.Number(0xeda, TallyField.Amount) ?? 0) / Scale);

        // Central, state and integrated tax stand side by side; the integrated rate, the largest, is the item's rate.
        void Rates(IReadOnlyList<TallyField> of)
        {
            foreach (var x in of)
                if (x.Type == TallyField.Group) Rates(x.Fields!);
                else if (x is { Id: 2, Type: TallyField.Quantity }) rates.Add(x.Number / Scale);
        }
    }

    // ── Vouchers ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static (List<TallyVoucher> Vouchers, int Cancelled, int Outside) Vouchers(TallyPages pages, Dictionary<int, Master> masters, List<TallyLedger> ledgers)
    {
        var known = ledgers.Select(l => l.Id).ToHashSet();
        var vouchers = new List<TallyVoucher>();
        var chains = new Dictionary<int, Dictionary<int, Node>>();
        int cancelled = 0, outside = 0;
        foreach (var (id, head, body) in pages.RecordParts(TallyPages.Vouchers))
        {
            var f = TallyPages.Fields(head, 0, head.Length);
            if (f.Number(0xcb, TallyField.Reference) is not { } typeId || !masters.TryGetValue((int)typeId, out var type) || type.Kind != VoucherTypeKind
                || type.Fields.Number(0xfa2, TallyField.Whole) is not { } sort) throw TallyPages.Unknown($"VOUCHER {id}");
            if (sort == OpeningType) continue; // open cheques of the bank reconciliation, not an entry
            if (!AccountingTypes.Contains(sort)) { outside++; continue; }

            var (links, end) = TallyPages.Links(body, id);
            var entries = ReadEntries(TallyPages.Fields(body, end, body.Length), id);
            if (entries.Count == 0)
            {
                if (!f.Has(0xcb)) throw TallyPages.Unknown($"VOUCHER {id}");
                cancelled++;
                continue;
            }
            if (entries.Any(e => !known.Contains(e.LedgerId)) || entries.Sum(e => e.Amount) != 0 || Date(f.Number(0x69, TallyField.Date)) is not { } date) throw TallyPages.Unknown($"VOUCHER {id}");

            // A voucher in the books stands in the chain of each of its ledgers. An optional one is in none of them and does not count.
            var nodes = NodesOf(links, entries);
            if (nodes.Count == 0) { outside++; continue; }
            if (nodes.Count != entries.Select(e => e.LedgerId).Distinct().Count()) throw TallyPages.Unknown($"VOUCHER {id}");
            foreach (var (ledger, node) in nodes)
            {
                if (!chains.TryGetValue(ledger, out var chain)) chains[ledger] = chain = [];
                chain.Add(id, node);
            }
            entries.RemoveAll(e => e.Amount == 0);
            if (entries.Count == 0) outside++;
            else vouchers.Add(new(id, type.Name, f.Text(0xcb), date, OneLine(f.Text(0xcd)), entries));
        }
        Prove(chains, pages.RecordPages(TallyPages.Vouchers), ledgers);
        return (vouchers, cancelled, outside);
    }

    private static List<TallyEntry> ReadEntries(IReadOnlyList<TallyField> fields, int voucher)
    {
        var entries = new List<TallyEntry>();
        foreach (var line in fields.Groups(Entries).SelectMany(e => e.Where(x => x.Type == TallyField.Group)).SelectMany(x => x.Fields!.Groups(2)))
        {
            if (line.Number(2, TallyField.Reference) is not { } ledger) throw TallyPages.Unknown($"VOUCHER {voucher}");
            entries.Add(new((int)ledger, Money(line.Number(2, TallyField.Amount) ?? 0, $"VOUCHER {voucher}")));
        }
        return entries;
    }

    /// <summary>A voucher's place in the chain of one ledger: the voucher behind it, how many vouchers its stored total covers, the total, and its own amounts.</summary>
    private sealed record Node(int NextPage, long Covers, decimal TotalDebit, decimal TotalCredit, decimal Debit, decimal Credit);

    private static Dictionary<int, Node> NodesOf(List<TallyLink> links, List<TallyEntry> entries)
    {
        var count = links.Where(l => l is { List: VouchersOfLedger, Kind: 0x42, Keys: 1 }).ToDictionary(l => l.Key);
        var total = links.Where(l => l is { List: TotalsOfLedger, Kind: 0x44, Keys: 1 }).ToDictionary(l => l.Key);
        return entries.GroupBy(e => e.LedgerId).Where(g => count.ContainsKey(g.Key) && total.ContainsKey(g.Key)).ToDictionary(g => g.Key, g => new Node(
            count[g.Key].NextPage, count[g.Key].Count, total[g.Key].Debit / Scale, total[g.Key].Credit / Scale, g.Where(e => e.Amount < 0).Sum(e => e.Amount), g.Where(e => e.Amount > 0).Sum(e => e.Amount)));
    }

    /// <summary>Follows the chain of every ledger from its first to its last voucher: all vouchers must be in it, and Tally's running totals must equal those of the vouchers read.</summary>
    private static void Prove(Dictionary<int, Dictionary<int, Node>> chains, Dictionary<int, int> voucherOfPage, List<TallyLedger> ledgers)
    {
        foreach (var (ledger, chain) in chains)
        {
            var name = ledgers.First(l => l.Id == ledger).Name;
            var behind = new Dictionary<int, int>();
            foreach (var (id, node) in chain)
                if (node.NextPage != 0) behind[id] = voucherOfPage.TryGetValue(node.NextPage, out var next) && chain.ContainsKey(next) ? next : throw TallyPages.Unknown($"VOUCHERS {name}");
            var first = chain.Keys.Except(behind.Values).ToList();
            if (first.Count != 1) throw TallyPages.Unknown($"VOUCHERS {name}");

            decimal[] debit = new decimal[chain.Count + 1], credit = new decimal[chain.Count + 1];
            var n = 0;
            for (int? id = first[0]; id is { } v; id = behind.TryGetValue(v, out var next) ? next : null)
            {
                var node = chain[v];
                if (++n > chain.Count || node.Covers < 1 || node.Covers > n) throw TallyPages.Unknown($"VOUCHERS {name}");
                debit[n] = debit[n - 1] + node.Debit;
                credit[n] = credit[n - 1] + node.Credit;
                if (debit[n] - debit[n - (int)node.Covers] != node.TotalDebit || credit[n] - credit[n - (int)node.Covers] != node.TotalCredit) throw TallyPages.Unknown($"TOTALS {name}");
            }
            if (n != chain.Count) throw TallyPages.Unknown($"VOUCHERS {name}");
        }
    }

    // ── Values ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static decimal Money(long stored, string where)
    {
        var amount = stored / Scale;
        return decimal.Round(amount, 2) == amount ? amount : throw TallyPages.Unknown($"AMOUNT {where}");
    }

    private static DateOnly? Date(long? days) => days is > 0 and < 100_000 ? DayZero.AddDays((int)days) : null;
    private static string? OneLine(string? s) => string.IsNullOrWhiteSpace(s) ? null : string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
