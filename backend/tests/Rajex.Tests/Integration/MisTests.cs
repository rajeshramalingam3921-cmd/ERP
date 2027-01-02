using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class MisTests(ApiFixture fx)
{
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();

    private static object Direct(CompanyCtx co, decimal qty, decimal rate, decimal gst = 18) =>
        new { accountId = co.Accounts["4200"], description = "Consulting", hsnCode = "998311", quantity = qty, uom = "nos", rate, discountPercent = 0m, gstRate = gst };

    private static async Task<JsonNode> PostedInvoiceAsync(CompanyCtx co, Guid branch, Guid customer, string date, params object[] lines)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/sales-invoices", new { branchId = branch, customerId = customer, invoiceDate = date, lines });
        r.EnsureStatus(HttpStatusCode.Created);
        var p = await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(r.Body!)}/post");
        p.EnsureOk();
        return p.Body!;
    }

    private static async Task PostJournalAtAsync(CompanyCtx co, Guid branch, string date, params Line[] lines)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/journals", new
        {
            branchId = branch, journalDate = date, narration = "Branch entry", type = "Manual",
            lines = lines.Select(l => new { accountId = co.Accounts[l.Account], debit = l.Debit, credit = l.Credit }),
        });
        r.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(r.Body!)}/post")).EnsureOk();
    }

    [PgFact]
    public async Task Executive_dashboard_reconciles_with_source_reports()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var br = await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" });
        br.EnsureOk();
        var blr = Id(br.Body!);
        var customer = await co.CustomerAsync();

        await co.PostJournalAsync("2026-04-01", new("1121", 500000, 0), new("3100", 0, 500000));
        await co.PostJournalAsync("2026-05-20", new("5400", 20000, 0), new("1121", 0, 20000));
        await PostJournalAtAsync(co, blr, "2026-06-10", new Line("5300", 15000, 0), new Line("1110", 0, 15000));
        // Previous period (March–April) for the comparison.
        await co.PostJournalAsync("2026-04-10", new("5400", 7000, 0), new("1121", 0, 7000));
        // Head office: two invoices; Bengaluru: one.
        await PostedInvoiceAsync(co, co.HeadOffice, customer, "2026-05-05", Direct(co, 1, 100000));
        await PostedInvoiceAsync(co, co.HeadOffice, customer, "2026-06-05", Direct(co, 2, 10000));
        await PostedInvoiceAsync(co, blr, customer, "2026-06-15", Direct(co, 1, 50000));
        // A journal waiting for approval and a draft.
        var pending = await co.CreateAsync(co.Admin, "2026-06-20", [new("5800", 100, 0), new("1121", 0, 100)]);
        pending.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(pending.Body!)}/submit")).EnsureOk();

        const string range = "from=2026-05-01&to=2026-06-30";
        var x = (await co.Admin.GetAsync($"{co.Base}/reports/executive?{range}")).Body!;
        Assert.Equal("2026-03-01", x["previousFrom"]!.GetValue<string>());
        Assert.Equal("2026-04-30", x["previousTo"]!.GetValue<string>());

        // Finance comes from the ledger: P&L and the bank/cash ledger balances.
        var pl = (await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?{range}")).Body!;
        var f = x["finance"]!;
        Assert.Equal(D(pl, "netProfit"), D(f, "netProfit"));
        Assert.Equal(170000m, D(f, "income"));
        Assert.Equal(35000m, D(f, "expenses"));
        Assert.Equal(7000m, D(f, "previousExpenses"));
        Assert.Equal(-7000m, D(f, "previousNetProfit"));
        var bank = (await co.Admin.GetAsync($"{co.Base}/reports/ledger/{co.Accounts["1121"]}?from=2026-04-01&to=2026-06-30")).Body!;
        var bankRow = f["cashAndBank"]!.AsArray().First(r => r!["code"]!.GetValue<string>() == "1121")!;
        Assert.Equal(D(bank, "closingBalance"), D(bankRow, "balance"));
        Assert.Equal(500000m - 20000 - 7000 - 15000, D(f, "cashAndBankTotal"));
        Assert.Equal(200600m, D(f, "receivables"));

        // Sales match the sales register.
        var reg = (await co.Admin.GetAsync($"{co.Base}/reports/sales/register?{range}")).Body!;
        var s = x["sales"]!;
        Assert.Equal(D(reg, "totalTaxable"), D(s, "netSales"));
        Assert.Equal(170000m, D(s, "netSales"));
        Assert.Equal(D(reg, "totalAmount"), D(s, "totalAmount"));
        Assert.Equal(3, s["invoices"]!.GetValue<int>());
        Assert.Equal(170000m, D(s["topCustomers"]![0]!, "amount"));
        var aging = (await co.Admin.GetAsync($"{co.Base}/reports/sales/customer-aging?asOf=2026-06-30")).Body!;
        Assert.Equal(D(aging, "totalOpenInvoices"), D(s["receivables"]!, "openDocuments"));

        var trade = x["trade"]!.AsArray();
        Assert.Equal(2, trade.Count);
        Assert.Equal(100000m, D(trade[0]!, "sales"));
        Assert.Equal(70000m, D(trade[1]!, "sales"));
        Assert.Equal(0m, D(trade[0]!, "purchases"));

        // Tax: output GST equals the output ledgers (18% of 170,000), nothing on the input side.
        var t = x["tax"]!;
        Assert.Equal(30600m, D(t, "outputGst"));
        Assert.Equal(0m, D(t, "inputGst"));
        Assert.Equal(30600m, D(t, "netGst"));

        // Branch performance adds up to the company.
        var perf = x["branches"]!.AsArray();
        Assert.Equal(2, perf.Count);
        Assert.Equal(D(f, "netProfit"), perf.Sum(p => D(p!, "netProfit")));
        Assert.Equal(50000m, D(perf.First(p => p!["code"]!.GetValue<string>() == "BLR")!, "netSales"));

        Assert.Equal(1, x["approvals"]!.AsArray().First(a => a!["kind"]!.GetValue<string>() == "journals")!["count"]!.GetValue<int>());

        // One branch: only its figures; no company-wide aging or branch table.
        var b = (await co.Admin.GetAsync($"{co.Base}/reports/executive?{range}&branchId={blr}")).Body!;
        Assert.Equal(50000m, D(b["sales"]!, "netSales"));
        Assert.Equal(-15000m, D(b["finance"]!, "cashAndBankTotal"));
        Assert.Equal(35000m, D(b["finance"]!, "netProfit"));
        Assert.Null(b["sales"]!["receivables"]);
        Assert.Null(b["branches"]);
        Assert.Equal(0, b["approvals"]!.AsArray().First(a => a!["kind"]!.GetValue<string>() == "journals")!["count"]!.GetValue<int>());
        Assert.NotEmpty(b["notes"]!.AsArray());
    }

    [PgFact]
    public async Task What_is_overdue_is_counted_today_also_when_the_period_is_still_running()
    {
        var today = CompanyClock.Today;
        var start = new DateOnly(today.Year, today.Month, 1).AddMonths(-2);
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: $"{start:yyyy-MM-dd}");
        var customer = await co.CustomerAsync();
        var supplier = await co.SupplierAsync();
        async Task InvoiceAsync(DateOnly date, decimal rate) => await PostedInvoiceAsync(co, co.HeadOffice, customer, $"{date:yyyy-MM-dd}", Direct(co, 1, rate, 0));
        async Task BillAsync(DateOnly date, decimal rate)
        {
            var r = await co.Admin.PostAsync($"{co.Base}/supplier-invoices", new
            {
                branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = $"B-{rate:0}", invoiceDate = $"{date:yyyy-MM-dd}", postingDate = $"{date:yyyy-MM-dd}",
                lines = new[] { new { accountId = co.Accounts["5400"], description = "Rent", quantity = 1m, uom = "nos", rate, gstRate = 0m } },
            });
            r.EnsureStatus(HttpStatusCode.Created);
            (await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(r.Body!)}/post")).EnsureOk();
        }
        // Both are due after 30 days.
        await InvoiceAsync(today, 700); await InvoiceAsync(start, 300);
        await BillAsync(today, 70); await BillAsync(start, 30);

        // The whole financial year, as the page opens. Everything would be overdue on its last day.
        var end = start.AddYears(1).AddDays(-1);
        var x = (await co.Admin.GetAsync($"{co.Base}/reports/executive?from={start:yyyy-MM-dd}&to={end:yyyy-MM-dd}")).Body!;
        foreach (var (section, side, report, notDue, overdue) in new[] { ("sales", "receivables", "sales/customer-aging", 700m, 300m), ("purchases", "payables", "purchasing/supplier-aging", 70m, 30m) })
        {
            var a = x[section]![side]!;
            Assert.Equal($"{today:yyyy-MM-dd}", a["asOf"]!.GetValue<string>());
            var r = (await co.Admin.GetAsync($"{co.Base}/reports/{report}?asOf={today:yyyy-MM-dd}")).Body!;
            Assert.Equal((D(r, "totalNotDue"), D(r, "totalOpenInvoices")), (D(a, "notDue"), D(a, "openDocuments")));
            Assert.Equal((notDue, overdue), (D(a, "notDue"), D(a, "overdue")));
        }
    }

    [PgFact]
    public async Task Sections_follow_the_users_permissions()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        const string q = "from=2026-04-01&to=2026-06-30";

        var (store, _) = await co.UserAsync("Storekeeper");
        var a = (await store.GetAsync($"{co.Base}/reports/executive?{q}")).Body!;
        Assert.Null(a["finance"]);
        Assert.Null(a["sales"]);
        Assert.Null(a["tax"]);
        Assert.Null(a["branches"]);
        Assert.NotNull(a["inventory"]);
        Assert.NotNull(a["purchases"]); // Storekeepers see purchase documents (goods receipts).
        Assert.Empty(a["approvals"]!.AsArray());

        var (assets, _) = await co.UserAsync("Asset approver");
        var b = (await assets.GetAsync($"{co.Base}/reports/executive?{q}")).Body!;
        Assert.Null(b["finance"]);
        Assert.Null(b["inventory"]);
        Assert.Null(b["purchases"]);
        Assert.Equal(["asset-transactions", "depreciation"], b["approvals"]!.AsArray().Select(x => x!["kind"]!.GetValue<string>()).ToArray());

        var (viewer, _) = await co.UserAsync("Viewer");
        var c = (await viewer.GetAsync($"{co.Base}/reports/executive?{q}")).Body!;
        Assert.NotNull(c["finance"]);
        Assert.NotNull(c["tax"]);
        Assert.Empty(c["approvals"]!.AsArray()); // viewers decide nothing
    }

    [PgFact]
    public async Task Executive_dashboard_validates_dates_and_branches()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        Assert.Equal("report.dates", (await co.Admin.GetAsync($"{co.Base}/reports/executive?from=2026-06-30&to=2026-04-01")).Code);
        Assert.Equal("report.dates", (await co.Admin.GetAsync($"{co.Base}/reports/executive?from=2023-04-01&to=2026-04-01")).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await co.Admin.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30&branchId={Guid.NewGuid()}")).Status);

        var br = await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" });
        var blr = Id(br.Body!);
        var email = $"b{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch viewer", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Viewer"], branchId = (Guid?)blr } } })).EnsureOk();
        var user = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30&branchId={co.HeadOffice}")).Status);
        var own = (await user.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30")).Body!;
        Assert.Null(own["branches"]); // only one branch visible
    }
}
