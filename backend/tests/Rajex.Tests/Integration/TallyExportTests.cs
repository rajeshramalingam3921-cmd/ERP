using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Rajex.Tests.Unit;

namespace Rajex.Tests.Integration;

/// <summary>The books of the ERP in Tally: the two files are entered in an empty company by Tally's rules, and every ledger must end with the balance it has in the ERP.</summary>
[Collection("api")]
public class TallyExportTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }

    /// <summary>An empty Tally company the files are imported into. Amounts are as in Tally: debits negative.</summary>
    private sealed class Tally
    {
        public sealed record Ledger(string Name, string? Group, decimal Opening, XElement? Xml) { public decimal Balance { get; set; } = Opening; }
        public sealed record Voucher(string Type, string? Number, string Date, string Narration, string Lines);

        private static readonly string[] Own =
        [
            "Branch / Divisions", "Capital Account", "Current Assets", "Current Liabilities", "Direct Expenses", "Direct Incomes", "Fixed Assets", "Indirect Expenses", "Indirect Incomes",
            "Investments", "Loans (Liability)", "Misc. Expenses (ASSET)", "Purchase Accounts", "Sales Accounts", "Suspense A/c", "Bank Accounts", "Bank OD A/c", "Cash-in-Hand", "Deposits (Asset)",
            "Duties & Taxes", "Loans & Advances (Asset)", "Provisions", "Reserves & Surplus", "Secured Loans", "Sundry Creditors", "Sundry Debtors", "Unsecured Loans",
        ];
        /// <summary>Group and the group above it; Tally's own groups are above none here.</summary>
        public Dictionary<string, string?> Groups { get; } = Own.ToDictionary(g => g, _ => (string?)null, StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Ledger> Ledgers { get; } = new(StringComparer.OrdinalIgnoreCase) { ["Cash"] = new("Cash", "Cash-in-Hand", 0, null), ["Profit & Loss A/c"] = new("Profit & Loss A/c", null, 0, null) };
        public List<Voucher> Vouchers { get; } = [];
        public bool Unicode { get; private set; }

        public decimal this[string ledger] => Ledgers[ledger].Balance;
        public Dictionary<string, decimal> Balances => Ledgers.Values.Where(l => l.Balance != 0).ToDictionary(l => l.Name, l => l.Balance);

        private bool IsCash(string ledger)
        {
            for (var g = Ledgers[ledger].Group; g is not null; g = Groups[g]) if (g is "Cash-in-Hand" or "Bank Accounts" or "Bank OD A/c") return true;
            return false;
        }

        public static async Task<Tally> ImportAsync(CompanyCtx co, string from, string to, Api? user = null)
        {
            var tally = new Tally();
            foreach (var file in new[] { "masters", "vouchers" })
            {
                var r = await (user ?? co.Admin).Http.GetAsync($"{co.Base}/tally-xml/export/{file}?from={from}&to={to}");
                Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                var bytes = await r.Content.ReadAsByteArrayAsync();
                var unicode = bytes[0] == 0xff && bytes[1] == 0xfe;
                if (!unicode) Assert.All(bytes, b => Assert.InRange(b, 1, 127));
                tally.Unicode |= unicode;
                var xml = XDocument.Parse(unicode ? Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2) : Encoding.ASCII.GetString(bytes));
                Assert.Empty(xml.Descendants("SVCURRENTCOMPANY"));                  // Tally refuses a file for a company that is not open under that very name
                Assert.Equal(file == "masters" ? "All Masters" : "Vouchers", xml.Descendants("REPORTNAME").Single().Value);
                foreach (var m in xml.Descendants("TALLYMESSAGE").Elements())
                    if (file == "vouchers") tally.Enter(m, from, to); else tally.Create(m);
                if (file == "masters") Assert.Equal(0m, tally.Ledgers.Values.Sum(l => l.Opening));
            }
            return tally;
        }

        private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
        private void Create(XElement m)
        {
            var name = m.Attribute("NAME")!.Value;
            foreach (var n in m.Descendants("NAME.LIST").Elements("NAME").Select(n => n.Value).DefaultIfEmpty(name))
                Assert.True(_names.Add($"{m.Name} {n}"), $"{m.Name} {n} is there twice");
            var parent = m.Element("PARENT")?.Value;
            if (m.Name == "GROUP") { Assert.Contains(parent!, Groups.Keys, StringComparer.OrdinalIgnoreCase); Groups.Add(name, parent); }
            if (m.Name != "LEDGER") return;
            if (parent is null) Assert.Equal("Profit & Loss A/c", name); else Assert.Contains(parent, Groups.Keys, StringComparer.OrdinalIgnoreCase);
            Ledgers[name] = new(name, parent, decimal.Parse(m.Element("OPENINGBALANCE")!.Value, CultureInfo.InvariantCulture), m);
        }

        private void Enter(XElement v, string from, string to)
        {
            Assert.True(_names.Add(v.Attribute("REMOTEID")!.Value));
            string type = v.Attribute("VCHTYPE")!.Value, date = v.Element("DATE")!.Value;
            Assert.InRange(string.CompareOrdinal(date, from.Replace("-", "")), 0, int.MaxValue);
            Assert.InRange(string.CompareOrdinal(date, to.Replace("-", "")), int.MinValue, 0);
            var lines = v.Elements("ALLLEDGERENTRIES.LIST").Select(l => (Name: l.Element("LEDGERNAME")!.Value, Debit: l.Element("ISDEEMEDPOSITIVE")!.Value == "Yes",
                Amount: decimal.Parse(l.Element("AMOUNT")!.Value, CultureInfo.InvariantCulture))).ToList();
            Assert.Equal(0m, lines.Sum(l => l.Amount));
            Assert.All(lines, l => { Assert.Contains(l.Name, Ledgers.Keys, StringComparer.OrdinalIgnoreCase); Assert.Equal(l.Debit, l.Amount < 0); Ledgers[l.Name].Balance += l.Amount; });
            if (type == "Contra") Assert.All(lines, l => Assert.True(IsCash(l.Name)));
            if (type == "Journal") Assert.All(lines, l => Assert.False(IsCash(l.Name)));
            if (type is "Receipt" or "Payment") Assert.Contains(lines, l => IsCash(l.Name) && l.Debit == (type == "Receipt"));
            Vouchers.Add(new(type, v.Element("VOUCHERNUMBER")?.Value, date, v.Element("NARRATION")!.Value, string.Join(", ", lines.Select(l => $"{l.Name} {l.Amount:0.##}"))));
        }
    }

    [PgFact]
    public async Task Books_taken_over_from_Tally_go_back_under_their_names()
    {
        var co = await fx.NewCompanyAsync();
        using (var form = new MultipartFormDataContent { { new ByteArrayContent(new TallySample().Build()), "file", "TDBK1800_100005.001" } })
            Assert.Equal(HttpStatusCode.Accepted, (await co.Admin.Http.PostAsync($"{co.Base}/tally-xml/backup/import", form)).StatusCode);
        for (var i = 0; i < 600 && Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/import"))["state"]!.GetValue<string>() == "Running"; i++) await Task.Delay(100);

        var t = await Tally.ImportAsync(co, "2026-04-01", "2027-03-31");
        Assert.False(t.Unicode);
        Assert.Equal(new Dictionary<string, decimal>
        {
            ["Cash"] = -1999.50m, ["HDFC Bank"] = -18820m, ["Owner's capital"] = 24000m, ["Output tax"] = 150m, ["Sales of rice"] = 3000m, ["Purchase of rice"] = -1000m, ["Shop rent"] = -3000.50m,
            ["Anbu Stores"] = -3150m, ["Bharat Foods"] = 1000m, ["Opening Balance Adjustment"] = -180m,
        }, t.Balances);
        Assert.Equal((-5000m, -1180m, 2360m), (t.Ledgers["Cash"].Opening, t.Ledgers["Anbu Stores"].Opening, t.Ledgers["Bharat Foods"].Opening));
        Assert.Equal(["Cash-in-Hand", "Bank Accounts", "Capital Account", "Duties & Taxes", "Sales Accounts", "Purchase Accounts", "Indirect Expenses", "Sundry Debtors", "Sundry Creditors"],
            new[] { "Cash", "HDFC Bank", "Owner's capital", "Output tax", "Sales of rice", "Purchase of rice", "Shop rent", "Anbu Stores", "Bharat Foods" }.Select(l => t.Ledgers[l].Group));
        Assert.Equal(["Sales S/1", "Payment 1", "Receipt 1", "Payment 2", "Sales S/2", "Journal 2"], t.Vouchers.OrderBy(v => v.Date).ThenBy(v => v.Type).Select(v => $"{v.Type} {v.Number}"));
        Assert.Equal("Anbu Stores -1050, Sales of rice 1000, Output tax 50", t.Vouchers.Single(v => v.Number == "S/1").Lines);

        var anbu = t.Ledgers["Anbu Stores"].Xml!;
        Assert.Equal(("33AABCA1234B1Z5", "Regular", "Tamil Nadu"), (anbu.Element("LEDGSTREGDETAILS.LIST")!.Element("GSTIN")!.Value, anbu.Element("LEDGSTREGDETAILS.LIST")!.Element("GSTREGISTRATIONTYPE")!.Value,
            anbu.Element("LEDMAILINGDETAILS.LIST")!.Element("STATE")!.Value));
        Assert.Equal("12 Market Street, Salem, 636001", anbu.Element("LEDMAILINGDETAILS.LIST")!.Element("ADDRESS.LIST")!.Element("ADDRESS")!.Value);
    }

    [PgFact]
    public async Task Entries_made_in_the_ERP_arrive_party_by_party_with_the_balances_of_earlier_years()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: "2025-04-01");
        (await co.Admin.PostAsync($"{co.Base}/financial-years", new { startDate = "2026-04-01", endDate = "2027-03-31" })).EnsureOk();
        async Task<Guid> PartyAsync(string kind, string code, string name) => Id((await co.Admin.PostAsync($"{co.Base}/{kind}", new { code, name, stateCode = "01", paymentTermsDays = 30 })).Body!);
        Guid kumar = await PartyAsync("customers", "C1", "Kumar & Sons"), kumarToo = await PartyAsync("suppliers", "S1", "KUMAR & SONS"), cash = await PartyAsync("customers", "C2", "Cash"), tamil = await PartyAsync("customers", "C3", "முருகன்  கடை");
        await PartyAsync("customers", "1110", "Never used");                       // its code is that of the cash account

        await co.PostJournalAsync("2025-04-01", new Line("1121", 100000, 0), new Line("3100", 0, 100000));
        await co.PostJournalAsync("2025-06-10", new Line("1130", 9000, 0, Customer: kumar), new Line("4100", 0, 9000));
        await co.PostJournalAsync("2025-07-01", new Line("5400", 2500, 0), new Line("1121", 0, 2500));
        await co.PostJournalAsync("2026-04-20", new Line("5400", 700, 0), new Line("2110", 0, 700, kumarToo));
        // The period
        await co.PostJournalAsync("2026-05-02", new Line("1110", 4000, 0), new Line("1121", 0, 4000));
        await co.PostJournalAsync("2026-05-03", new Line("4100", 0, 1500), new Line("1130", 1500, 0, Customer: cash));
        await co.PostJournalAsync("2026-05-04", new Line("1110", 1000, 0), new Line("1130", 0, 1000, Customer: cash));
        await co.PostJournalAsync("2026-05-05", new Line("2110", 300, 0, kumarToo), new Line("1121", 0, 300));
        await co.PostJournalAsync("2026-05-06", new Line("1130", 800, 0, Customer: tamil), new Line("4300", 0, 800));
        var wrong = await co.PostJournalAsync("2026-05-07", new Line("5500", 50, 0), new Line("1110", 0, 50));
        Ok(await co.Admin.PostAsync($"{co.Base}/journals/{Id(wrong)}/reverse", new { reversalDate = "2026-05-08", reason = "Entered twice" }));
        await co.PostJournalAsync("2026-06-01", new Line("5500", 60, 0), new Line("1110", 0, 60));      // after it

        var t = await Tally.ImportAsync(co, "2026-05-01", "2026-05-31");
        Assert.True(t.Unicode);
        // Last year's profit of 6500 was not closed; Tally carries it in its profit and loss account. This year's rent before the period is still an expense.
        Assert.Equal((6500m, -700m, 0m, -9000m, 700m, -97500m), (t.Ledgers["Profit & Loss A/c"].Opening, t.Ledgers["Rent"].Opening, t.Ledgers["Sales Revenue"].Opening, t.Ledgers["Kumar & Sons"].Opening,
            t.Ledgers["KUMAR & SONS (S1)"].Opening, t.Ledgers["Primary Bank Account"].Opening));
        Assert.Equal(new Dictionary<string, decimal>
        {
            ["Primary Bank Account"] = -93200m, ["Cash in Hand"] = -5000m, ["Share Capital / Owner's Capital"] = 100000m, ["Profit & Loss A/c"] = 6500m, ["Rent"] = -700m, ["Sales Revenue"] = 1500m, ["Other Income"] = 800m,
            ["Kumar & Sons"] = -9000m, ["KUMAR & SONS (S1)"] = 400m, ["Cash (C2)"] = -500m, ["முருகன் கடை"] = -800m,
        }, t.Balances);
        Assert.Equal(["Contra: Primary Bank Account 4000, Cash in Hand -4000", "Journal: Cash (C2) -1500, Sales Revenue 1500", "Receipt: Cash (C2) 1000, Cash in Hand -1000",
                "Payment: KUMAR & SONS (S1) -300, Primary Bank Account 300", "Journal: முருகன் கடை -800, Other Income 800", "Payment: Utilities -50, Cash in Hand 50", "Receipt: Utilities 50, Cash in Hand -50"],
            t.Vouchers.OrderBy(v => v.Date).Select(v => $"{v.Type}: {v.Lines}"));
        Assert.EndsWith($"[{wrong["number"]!.GetValue<string>()}]", t.Vouchers.Single(v => v.Date == "20260507").Narration);
        Assert.Equal(("Jammu & Kashmir", null), (t.Ledgers["Kumar & Sons"].Xml!.Element("LEDSTATENAME")!.Value, t.Ledgers["Kumar & Sons"].Xml!.Element("LEDGSTREGDETAILS.LIST")));
        Assert.Equal(["Sales Accounts", "Indirect Incomes", "Indirect Expenses", "Purchase Accounts", "Fixed Assets", "Loans (Liability)", "Duties & Taxes", "GST Input Tax Credit"],
            new[] { "Sales Revenue", "Other Income", "Rent", "Purchases", "Property, Plant and Equipment", "Long-term Borrowings", "Output CGST", "Input CGST" }.Select(l => t.Ledgers[l].Group));
        Assert.DoesNotContain("Trade Receivables (Sundry Debtors)", t.Ledgers.Keys);

        // The whole of both years: the balances at the end are the same, whatever the period starts with.
        var both = await Tally.ImportAsync(co, "2025-04-01", "2026-05-31");
        Assert.Equal((9000m + 1500m, -2500m - 700m), (both["Sales Revenue"], both["Rent"]));
        Assert.Equal(t.Balances.Where(b => b.Key is not ("Sales Revenue" or "Rent" or "Profit & Loss A/c")).ToDictionary(), both.Balances.Where(b => b.Key is not ("Sales Revenue" or "Rent")).ToDictionary());
    }

    [PgFact]
    public async Task A_closed_year_shows_its_profit_and_the_next_one_starts_with_it()
    {
        var co = await fx.NewCompanyAsync(fyStart: "2025-04-01");
        (await co.Admin.PostAsync($"{co.Base}/financial-years", new { startDate = "2026-04-01", endDate = "2027-03-31" })).EnsureOk();
        await co.PostJournalAsync("2025-06-10", new Line("1121", 9000, 0), new Line("4100", 0, 9000));
        await co.PostJournalAsync("2025-07-01", new Line("5400", 2500, 0), new Line("1121", 0, 2500));
        var year = Id(Ok(await co.Admin.GetAsync($"{co.Base}/financial-years")).AsArray().Single(y => y!["startDate"]!.GetValue<string>() == "2025-04-01")!);
        var closing = Id(Ok(await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = year })));
        (await (await co.UserAsync("Approver")).Api.PostAsync($"{co.Base}/year-end/closings/{closing}/approve")).EnsureOk();

        Assert.Equal(new() { ["Primary Bank Account"] = -6500m, ["Sales Revenue"] = 9000m, ["Rent"] = -2500m }, (await Tally.ImportAsync(co, "2025-04-01", "2026-03-31")).Balances);
        Assert.Equal(new() { ["Primary Bank Account"] = -6500m, ["Retained Earnings"] = 6500m }, (await Tally.ImportAsync(co, "2026-04-01", "2027-03-31")).Balances);
    }

    [PgFact]
    public async Task The_period_and_the_right_to_see_reports_are_required()
    {
        var co = await fx.NewCompanyAsync();
        foreach (var file in new[] { "masters", "vouchers" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await co.Admin.GetAsync($"{co.Base}/tally-xml/export/{file}?to=2026-05-31")).Status);
            Assert.Equal("tally.dates", (await co.Admin.GetAsync($"{co.Base}/tally-xml/export/{file}?from=2026-06-01&to=2026-05-31")).Code);
            Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Storekeeper")).Api.GetAsync($"{co.Base}/tally-xml/export/{file}?from=2026-04-01&to=2026-05-31")).Status);
        }
        Assert.Empty((await Tally.ImportAsync(co, "2026-04-01", "2027-03-31")).Balances);
    }
}
