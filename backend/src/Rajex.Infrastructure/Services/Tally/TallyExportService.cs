using System.Data;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>
/// The books of a period as two XML files TallyPrime and Tally.ERP 9 import into a new company: first the masters (groups, ledgers with their opening balances, customers,
/// suppliers, units, items), then the vouchers. Afterwards every ledger has the balance in Tally that it has in the ERP. Not in the files: item lines and stock
/// quantities, bill-by-bill dues and cost centres. The company is not named in them, since Tally refuses a file that names a company which is not open under just that name.
/// </summary>
public class TallyExportService(RajexDbContext db)
{
    public const int MaxVouchers = 50_000;

    public async Task<(byte[] Bytes, string FileName)> MastersAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        // Everything in a file is read as of one moment.
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var company = await CompanyAsync(actor, from, to, ct);
        var (accounts, customers, suppliers, chart) = await ChartAsync(actor, ct);
        var opening = await OpeningAsync(actor, chart, company.FinancialYearStartMonth, from, to, ct);
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId && u.IsActive).OrderBy(u => u.Code).ToListAsync(ct);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.IsActive).OrderBy(i => i.Code).ToListAsync(ct);

        IEnumerable<XElement> Masters()
        {
            foreach (var g in chart.Groups) yield return Master("GROUP", g.Name, null, new XElement("PARENT", g.Parent));
            foreach (var a in accounts) if (chart.Accounts.TryGetValue(a.Id, out var l)) yield return Ledger(l);
            // What earlier years earned stands in Tally's own profit and loss account, also when the ERP has no account for it.
            if (opening.ContainsKey(TallyExportChart.ProfitAndLoss) && chart.Accounts.Values.All(l => l.Group is not null)) yield return Ledger(new(TallyExportChart.ProfitAndLoss, null, false));
            foreach (var c in customers) if (chart.Parties.TryGetValue(c.Id, out var l)) yield return Ledger(l, Party(c.LegalName ?? c.Name, c.Gstin, c.Pan, c.StateCode, c.BillingAddress, c.Email, c.Phone));
            foreach (var s in suppliers) if (chart.Parties.TryGetValue(s.Id, out var l)) yield return Ledger(l, Party(s.LegalName ?? s.Name, s.Gstin, s.Pan, s.StateCode, s.Address, s.Email, s.Phone));
            foreach (var u in units) yield return Master("UNIT", TallyExportChart.Clean(u.Code), null, new XElement("ISSIMPLEUNIT", "Yes"), new XElement("DECIMALPLACES", 2));
            foreach (var i in Items()) yield return i;
        }
        XElement Ledger(TallyExportChart.Ledger l, params object?[] more) => Master("LEDGER", l.Name, l.Alias,
            l.Group is null ? null : new XElement("PARENT", l.Group), more, new XElement("OPENINGBALANCE", Amount(opening.GetValueOrDefault(l.Name))));
        object?[] Party(string name, string? gstin, string? pan, string? state, string? address, string? email, string? phone) => PartyDetails(from, name, gstin, pan, state, address, email, phone);
        IEnumerable<XElement> Items()
        {
            var unitOf = units.ToDictionary(u => u.Id, u => TallyExportChart.Clean(u.Code));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var named = items.Select(i => (Item: i, Name: TallyExportChart.Unique(names, i.Name, i.Code))).ToList();
            foreach (var (i, name) in named)
                yield return Master("STOCKITEM", name, names.Add(TallyExportChart.Clean(i.Code)) ? TallyExportChart.Clean(i.Code) : null,
                    new XElement("BASEUNITS", unitOf.GetValueOrDefault(i.UnitId, "NOS")), new XElement("GSTAPPLICABLE", "Applicable"),
                    new XElement("GSTTYPEOFSUPPLY", i.Type == ItemType.Service ? "Services" : "Goods"), Text("HSNCODE", i.HsnCode),
                    i.GstRate > 0 ? new XElement("GSTRATE", i.GstRate.ToString("0.##", CultureInfo.InvariantCulture)) : null,
                    i.SalesRate is { } sr ? new XElement("STANDARDPRICE", Amount(sr)) : null, i.PurchaseRate is { } pr ? new XElement("STANDARDCOST", Amount(pr)) : null);
        }

        var file = new TallyXmlFile("All Masters");
        foreach (var m in Masters()) file.Add(m);
        return (file.Bytes(), $"tally-masters_{company.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}.xml");
    }

    public async Task<(byte[] Bytes, string FileName)> VouchersAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var company = await CompanyAsync(actor, from, to, ct);
        var chart = (await ChartAsync(actor, ct)).Chart;
        // Opening entries are the opening balances of the ledgers. Tally carries the year's profit forward by itself, so the year-end closing stays out.
        var vouchers = Books(actor).Where(j => j.JournalDate >= from && j.JournalDate <= to && j.Type != JournalType.Opening && j.SourceType != YearEndClosing.SourceType);
        var count = await vouchers.CountAsync(ct);
        if (count > MaxVouchers) throw new BusinessRuleException("tally.too_many_vouchers", $"The period has {count} vouchers; at most {MaxVouchers} go into one file. Choose a shorter period.");

        var file = new TallyXmlFile("Vouchers");
        await foreach (var j in vouchers.AsNoTracking().Include(j => j.Lines).OrderBy(j => j.JournalDate).ThenBy(j => j.Number).ThenBy(j => j.Id).AsAsyncEnumerable().WithCancellation(ct))
            file.Add(Voucher(j, chart));
        return (file.Bytes(), $"tally-vouchers_{company.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}.xml");
    }

    private async Task<Domain.Organization.Company> CompanyAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("tally.dates", "'To' date must be on or after 'from' date.");
        return await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
    }

    private IQueryable<Journal> Books(Actor actor)
    {
        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status));
        return actor.BranchScope is { } scope ? journals.Where(j => scope.Contains(j.BranchId)) : journals;
    }

    private async Task<(List<Account> Accounts, List<Domain.Sales.Customer> Customers, List<Supplier> Suppliers, TallyExportChart Chart)> ChartAsync(Actor actor, CancellationToken ct)
    {
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).OrderBy(a => a.Code).ToListAsync(ct);
        var customers = await db.Customers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code).ToListAsync(ct);
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).OrderBy(s => s.Code).ToListAsync(ct);
        // Of the whole company, so that a name does not depend on the branches a user sees.
        var used = await (from l in db.JournalLines
                          join j in db.Journals on l.JournalId equals j.Id
                          where j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status)
                          group j.PostedAt by new { l.AccountId, l.PartyId } into g
                          select new { g.Key.AccountId, g.Key.PartyId, First = g.Min() }).ToListAsync(ct);
        var subtypes = accounts.ToDictionary(a => a.Id, a => a.Subtype);
        var parties = customers.Select(c => c.Id).Concat(suppliers.Select(s => s.Id)).ToHashSet();
        var firstUsed = used.GroupBy(u => TallyExportChart.IsPartyLine(subtypes[u.AccountId], u.PartyId) && parties.Contains(u.PartyId!.Value) ? u.PartyId.Value : u.AccountId)
            .ToDictionary(g => g.Key, g => g.Min(u => u.First ?? DateTimeOffset.MinValue));
        return (accounts, customers, suppliers, new(accounts, customers, suppliers, firstUsed));
    }

    /// <summary>The balance of each ledger at the start of the period, credits positive. Income and expenses of earlier years that were not closed are in Tally's profit and loss account.</summary>
    private async Task<Dictionary<string, decimal>> OpeningAsync(Actor actor, TallyExportChart chart, int yearStartMonth, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var yearStart = await db.FinancialYears.Where(y => y.CompanyId == actor.CompanyId && y.StartDate <= from && y.EndDate >= from).Select(y => (DateOnly?)y.StartDate).FirstOrDefaultAsync(ct)
            ?? new DateOnly(from.Month >= yearStartMonth ? from.Year : from.Year - 1, yearStartMonth, 1);
        var sums = await (from l in db.JournalLines
                          join j in Books(actor) on l.JournalId equals j.Id
                          where j.JournalDate < @from || (j.Type == JournalType.Opening && j.JournalDate <= to)
                          group l.Credit - l.Debit by new { l.AccountId, l.PartyId, EarlierYear = j.JournalDate < yearStart } into g
                          select new { g.Key.AccountId, g.Key.PartyId, g.Key.EarlierYear, Net = g.Sum() }).ToListAsync(ct);
        return sums.GroupBy(s => s.EarlierYear && chart.IsProfitOrLoss(s.AccountId) ? TallyExportChart.ProfitAndLoss : chart.LedgerOf(s.AccountId, s.PartyId).Name)
            .Select(g => (Name: g.Key, Net: g.Sum(s => s.Net))).Where(b => b.Net != 0).ToDictionary(b => b.Name, b => b.Net);
    }

    private static XElement Voucher(Journal j, TallyExportChart chart)
    {
        var lines = j.Lines.OrderBy(l => l.LineNo).Where(l => l.Debit != l.Credit).Select(l => (Ledger: chart.LedgerOf(l.AccountId, l.PartyId), Net: l.Credit - l.Debit)).ToList();
        var type = VoucherType(j, lines);
        // The number of an invoice or of a voucher taken over from Tally is the reference of its journal.
        var number = type is "Sales" or "Credit Note" || j.SourceType == JournalService.TallySource ? j.Reference ?? j.Number : j.Number;
        var creditFirst = type is "Receipt" or "Contra" or "Purchase" or "Credit Note";
        return new XElement("VOUCHER",
            // Tally replaces a voucher it has under this id, so importing a file again enters nothing twice.
            new XAttribute("REMOTEID", j.Id), new XAttribute("VCHTYPE", type), new XAttribute("ACTION", "Create"), new XAttribute("OBJVIEW", "Accounting Voucher View"),
            new XElement("DATE", Date(j.JournalDate)), new XElement("EFFECTIVEDATE", Date(j.JournalDate)),
            new XElement("VOUCHERTYPENAME", type), Text("VOUCHERNUMBER", number), Text("REFERENCE", j.Reference),
            lines.FirstOrDefault(l => l.Ledger.Group is TallyExportChart.Debtors or TallyExportChart.Creditors).Ledger is { } party ? new XElement("PARTYLEDGERNAME", party.Name) : null,
            // Tally may number vouchers itself, so the number the ERP knows this one by is in the narration.
            Text("NARRATION", $"{j.Narration} [{j.Number}]"), new XElement("PERSISTEDVIEW", "Accounting Voucher View"), new XElement("ISINVOICE", "No"),
            lines.OrderBy(l => l.Net > 0 != creditFirst).Select(l => new XElement("ALLLEDGERENTRIES.LIST",
                new XElement("LEDGERNAME", l.Ledger.Name), new XElement("ISDEEMEDPOSITIVE", l.Net < 0 ? "Yes" : "No"), new XElement("AMOUNT", Amount(l.Net)))));
    }

    /// <summary>Tally wants a cash or bank ledger in every receipt, payment and contra entry, and none in a journal.</summary>
    private static string VoucherType(Journal j, List<(TallyExportChart.Ledger Ledger, decimal Net)> lines)
    {
        if (lines.All(l => l.Ledger.IsCash)) return "Contra";
        var type = j.Type == JournalType.Reversal ? null : j.SourceType switch
        {
            SalesInvoiceService.Source => "Sales",
            SupplierInvoiceService.Source => "Purchase",
            CustomerNoteService.Source => lines.Where(l => l.Ledger.Group == TallyExportChart.Debtors).Sum(l => l.Net) > 0 ? "Credit Note" : "Debit Note",
            SupplierDebitNoteService.Source => "Debit Note",
            JournalService.TallySource => TypeInTally(j),
            _ => null,
        };
        if (type is not null) return type;
        if (!lines.Any(l => l.Ledger.IsCash)) return "Journal";
        return lines.Where(l => l.Ledger.IsCash).Sum(l => l.Net) < 0 ? "Receipt" : "Payment";
    }

    /// <summary>A voucher taken over from Tally names its type at the start of its narration, for example "GST sales S/2: Rice"; other than by name the type is not known.</summary>
    private static string? TypeInTally(Journal j)
    {
        var end = j.Reference is { Length: > 0 } number ? j.Narration.IndexOf(" " + number, StringComparison.Ordinal) : j.Narration.IndexOf(':');
        var type = end < 0 ? j.Narration : j.Narration[..end];
        return new[] { "Credit Note", "Debit Note", "Sales", "Purchase" }.FirstOrDefault(t => type.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    private static object?[] PartyDetails(DateOnly from, string name, string? gstin, string? pan, string? stateCode, string? address, string? email, string? phone)
    {
        var state = TallyState(stateCode);
        var lines = (address ?? "").Split('\n').Select(TallyExportChart.Clean).Where(l => l.Length > 0).Select(l => new XElement("ADDRESS", l)).ToList();
        XElement? Address() => lines.Count == 0 ? null : new XElement("ADDRESS.LIST", new XAttribute("TYPE", "String"), lines);
        // TallyPrime 3 and later read the two dated lists, earlier releases the tags before them.
        return
        [
            Text("MAILINGNAME", name), Address(), Text("LEDSTATENAME", state), Text("PARTYGSTIN", gstin), gstin is null ? null : new XElement("GSTREGISTRATIONTYPE", "Regular"),
            Text("INCOMETAXNUMBER", pan), Text("EMAIL", email), Text("LEDGERPHONE", phone), new XElement("ISBILLWISEON", "No"),
            gstin is null ? null : new XElement("LEDGSTREGDETAILS.LIST", new XElement("APPLICABLEFROM", Date(from)), new XElement("GSTREGISTRATIONTYPE", "Regular"),
                Text("PLACEOFSUPPLY", state), Text("GSTIN", gstin)),
            state is null && lines.Count == 0 ? null : new XElement("LEDMAILINGDETAILS.LIST", Address(), new XElement("APPLICABLEFROM", Date(from)), Text("MAILINGNAME", name),
                Text("STATE", state), state is null ? null : new XElement("COUNTRY", "India")),
        ];
    }

    /// <summary>The state as Tally writes it; null for a code that is no state of India.</summary>
    private static string? TallyState(string? code) => code switch
    {
        null or "96" or "97" or "99" => null,
        "26" => "Dadra & Nagar Haveli and Daman & Diu",
        _ => TaxRules.StateCodes.GetValueOrDefault(code)?.Replace(" and ", " & ", StringComparison.Ordinal),
    };

    private static XElement Master(string kind, string name, string? alias, params object?[] content) =>
        new(kind, new XAttribute("NAME", name), new XAttribute("ACTION", "Create"), new XElement("NAME", name), content,
            alias is null ? null : new XElement("LANGUAGENAME.LIST", new XElement("NAME.LIST", new XAttribute("TYPE", "String"), new XElement("NAME", name), new XElement("NAME", alias))));

    private static XElement? Text(string tag, string? value) => TallyExportChart.Clean(value) is { Length: > 0 } text ? new XElement(tag, text) : null;
    /// <summary>Tally writes debits as negative amounts.</summary>
    private static string Amount(decimal credit) => credit.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Date(DateOnly d) => d.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>An import file as Tally writes it: plain ASCII, or UTF-16 with its mark when a text needs more.</summary>
    private sealed class TallyXmlFile
    {
        private readonly StringBuilder _text = new();
        private readonly XmlWriter _xml;

        public TallyXmlFile(string report)
        {
            _xml = XmlWriter.Create(_text, new XmlWriterSettings { Indent = true, IndentChars = " ", OmitXmlDeclaration = true });
            foreach (var tag in new[] { "ENVELOPE", "HEADER" }) _xml.WriteStartElement(tag);
            _xml.WriteElementString("TALLYREQUEST", "Import Data");
            _xml.WriteEndElement();
            foreach (var tag in new[] { "BODY", "IMPORTDATA", "REQUESTDESC" }) _xml.WriteStartElement(tag);
            _xml.WriteElementString("REPORTNAME", report);
            _xml.WriteEndElement();
            _xml.WriteStartElement("REQUESTDATA");
        }

        public void Add(XElement message) => new XElement("TALLYMESSAGE", message).WriteTo(_xml);

        public byte[] Bytes()
        {
            _xml.Close();
            var text = _text.ToString();
            return Ascii.IsValid(text) ? Encoding.ASCII.GetBytes(text) : [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)];
        }
    }
}
