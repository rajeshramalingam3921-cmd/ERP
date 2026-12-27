using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>
/// Phase 12 integration tests covering Tally XML Import/Export, Job Work / Subcontracting (GST Sec 143 / ITC-04),
/// Project / Job Costing Profitability, and SAP Group Reporting Multi-Company Consolidation.
/// </summary>
[Collection("api")]
public class Phase12EnterpriseTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0m : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task TallyXml_ImportsMasters_And_ExportsMastersAndVouchers()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        var xml = """
            <ENVELOPE>
              <BODY>
                <IMPORTDATA>
                  <REQUESTDATA>
                    <TALLYMESSAGE>
                      <LEDGER NAME="Southern Retail Mart" ACTION="Create">
                        <PARENT>Sundry Debtors</PARENT>
                        <LEDSTATENAME>33</LEDSTATENAME>
                        <LANGUAGENAME.LIST><NAME.LIST><NAME>Southern Retail Mart</NAME><NAME>TALLY-C1</NAME></NAME.LIST></LANGUAGENAME.LIST>
                      </LEDGER>
                    </TALLYMESSAGE>
                    <TALLYMESSAGE>
                      <LEDGER NAME="Deccan Metal Works" ACTION="Create">
                        <PARENT>Sundry Creditors</PARENT>
                        <LEDSTATENAME>29</LEDSTATENAME>
                        <LANGUAGENAME.LIST><NAME.LIST><NAME>Deccan Metal Works</NAME><NAME>TALLY-S1</NAME></NAME.LIST></LANGUAGENAME.LIST>
                      </LEDGER>
                    </TALLYMESSAGE>
                    <TALLYMESSAGE>
                      <LEDGER NAME="Courier and Dispatch" ACTION="Create">
                        <PARENT>Indirect Expenses</PARENT>
                        <LANGUAGENAME.LIST><NAME.LIST><NAME>Courier and Dispatch</NAME><NAME>5825</NAME></NAME.LIST></LANGUAGENAME.LIST>
                      </LEDGER>
                    </TALLYMESSAGE>
                    <TALLYMESSAGE>
                      <STOCKITEM NAME="Brass Coupling 1in" ACTION="Create">
                        <BASEUNITS>NOS</BASEUNITS>
                        <HSNCODE>7412</HSNCODE>
                        <GSTRATE>18</GSTRATE>
                        <STANDARDPRICE>220.00</STANDARDPRICE>
                        <STANDARDCOST>130.00</STANDARDCOST>
                        <LANGUAGENAME.LIST><NAME.LIST><NAME>Brass Coupling 1in</NAME><NAME>BRASS-01</NAME></NAME.LIST></LANGUAGENAME.LIST>
                      </STOCKITEM>
                    </TALLYMESSAGE>
                  </REQUESTDATA>
                </IMPORTDATA>
              </BODY>
            </ENVELOPE>
            """;

        // Dry run first -> validates without persisting.
        var dry = OkBody(await co.Admin.PostAsync($"{co.Base}/tally-xml/import/masters", new { xmlContent = xml, dryRun = true, skipExisting = true }));
        Assert.Equal(1, dry["accountsImported"]!.GetValue<int>());
        Assert.Equal(1, dry["customersImported"]!.GetValue<int>());
        Assert.Equal(1, dry["suppliersImported"]!.GetValue<int>());
        Assert.Equal(1, dry["itemsImported"]!.GetValue<int>());
        Assert.Empty(dry["errors"]!.AsArray());

        // Atomic commit -> persists all 4 masters cleanly.
        var commit = OkBody(await co.Admin.PostAsync($"{co.Base}/tally-xml/import/masters", new { xmlContent = xml, dryRun = false, skipExisting = true }));
        Assert.Equal(1, commit["customersImported"]!.GetValue<int>());
        Assert.Equal(1, commit["itemsImported"]!.GetValue<int>());

        // Export Masters XML and verify Tally envelope contains imported customer & item.
        var mastersRes = await co.Admin.GetAsync($"{co.Base}/tally-xml/export/masters?from=2026-04-01&to=2027-03-31");
        mastersRes.EnsureOk();
        var mastersXml = await mastersRes.Raw.Content.ReadAsStringAsync();
        Assert.Contains("<ENVELOPE>", mastersXml);
        Assert.Contains("Southern Retail Mart", mastersXml);
        Assert.Contains("Brass Coupling 1in", mastersXml);

        // Post a journal and export Vouchers XML verifying Tally Debit negative / Credit positive convention.
        var j = CreatedBody(await co.Admin.PostAsync($"{co.Base}/journals", new
        {
            branchId = co.HeadOffice, journalDate = "2026-05-15", narration = "Cash deposit",
            lines = new[]
            {
                new { accountId = co.Accounts["1121"], debit = 5000m, credit = 0m },
                new { accountId = co.Accounts["1110"], debit = 0m, credit = 5000m },
            }
        }));
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(j)}/post")).EnsureOk();

        var vchRes = await co.Admin.GetAsync($"{co.Base}/tally-xml/export/vouchers?from=2026-05-01&to=2026-05-31");
        vchRes.EnsureOk();
        var vchXml = await vchRes.Raw.Content.ReadAsStringAsync();
        Assert.Contains("VCHTYPE=\"Contra\"", vchXml);
        Assert.Contains("<AMOUNT>-5000.00</AMOUNT>", vchXml);
        Assert.Contains("<AMOUNT>5000.00</AMOUNT>", vchXml);
    }

    [PgFact]
    public async Task JobWork_Dispatch_Receive_And_Itc04Report_MaintainExactGlAndStock()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var mainWh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var jobWorker = await co.SupplierAsync("33");

        var raw = Id(CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "JW-RAW", name = "Raw Castings", unitId = nos, type = "Stock", hsnCode = "7325", gstRate = 18m, purchaseRate = 50m
        })));
        var fg = Id(CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "JW-FG", name = "Machined Housing", unitId = nos, type = "Stock", hsnCode = "8483", gstRate = 18m, salesRate = 250m
        })));

        // Seed 20 raw castings @ 50 = 1000.
        var approver = (await co.UserAsync("Approver")).Api;
        var adj = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            branchId = co.HeadOffice, warehouseId = mainWh, kind = "Opening", adjustmentDate = "2026-05-01", reason = "Job work raw stock",
            lines = new[] { new { itemId = raw, quantity = 20m, unitCost = 50m } }
        }));
        (await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/approve")).EnsureOk();

        // Create Job Work Challan: send 10 raw castings for 10 machined housings.
        var jw = CreatedBody(await co.Admin.PostAsync($"{co.Base}/job-work", new
        {
            branchId = co.HeadOffice, supplierId = jobWorker, sourceWarehouseId = mainWh, targetWarehouseId = mainWh,
            finishedItemId = fg, plannedOutputQty = 10m, dispatchDate = "2026-05-05", materialKind = "Input",
            processingExpenseAccountId = co.Accounts["2150"], notes = "CNC machining job work",
            lines = new[] { new { itemId = raw, quantity = 10m } }
        }));
        var jwId = Id(jw);
        Assert.Equal("2027-05-05", S(jw, "statutoryReturnBy")); // 1-year Sec 143 rule for inputs

        // Dispatch -> Dr 1149 Stock with Job Worker 500 / Cr 1140 Inventory 500.
        var disp = OkBody(await co.Admin.PostAsync($"{co.Base}/job-work/{jwId}/dispatch", new { dispatchDate = "2026-05-05" }));
        Assert.Equal("Dispatched", S(disp, "status"));
        Assert.Equal(500m, D(disp, "totalDispatchedCost"));
        Assert.Equal(500m, await BalanceAsync(co, "1149"));
        Assert.Equal(500m, await BalanceAsync(co, "1140"));

        // Receive 10 finished housings + 200 processing charges -> Dr 1140 FG 700 / Cr 1149 500 + Cr 2150 200.
        var rec = OkBody(await co.Admin.PostAsync($"{co.Base}/job-work/{jwId}/receive", new
        {
            receiptDate = "2026-05-12", receivedQuantity = 10m, scrapQuantity = 0m, processingCharges = 200m, notes = "All 10 passed QC"
        }));
        Assert.Equal("Completed", S(rec, "status"));
        Assert.Equal(700m, D(rec, "totalReceivedCost"));
        Assert.Equal(0m, await BalanceAsync(co, "1149")); // Stock with job worker cleared!
        Assert.Equal(1200m, await BalanceAsync(co, "1140")); // 500 remaining raw + 700 FG!

        // ITC-04 report & PDF export.
        var itc04 = OkBody(await co.Admin.GetAsync($"{co.Base}/job-work/itc04?from=2026-05-01&to=2026-05-31"));
        Assert.Equal(1, itc04["totalChallans"]!.GetValue<int>());
        Assert.Equal(500m, D(itc04, "totalDispatchedValue"));
        Assert.Equal(700m, D(itc04, "totalReceivedValue"));

        var pdf = await co.Admin.GetAsync($"{co.Base}/job-work/itc04?from=2026-05-01&to=2026-05-31&format=pdf");
        pdf.EnsureOk();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await pdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));
    }

    [PgFact]
    public async Task ProjectCosting_And_MultiCompanyConsolidation_WorkEndToEnd()
    {
        var co1 = await fx.NewCompanyAsync(requireApproval: false);
        var co2 = await fx.NewCompanyAsync(requireApproval: false);

        // 1. Project linked to a Cost Centre in Company 1.
        var cc = Id(OkBody(await co1.Admin.PostAsync($"{co1.Base}/cost-centres", new { code = "PRJ-SOLAR", name = "Solar EPC Site A", isProfitCentre = true })));
        var cust = await co1.CustomerAsync("33");
        var proj = OkBody(await co1.Admin.PostAsync($"{co1.Base}/projects", new
        {
            code = "SOLAR-01", name = "1MW Rooftop Solar EPC", branchId = co1.HeadOffice, customerId = cust,
            costCentreId = cc, status = "Active", startDate = "2026-05-01", targetEndDate = "2026-09-30",
            contractValue = 500000m, budgetCost = 350000m, notes = "Turnkey EPC"
        }));
        var projId = Id(proj);

        // Add milestone & mark completed.
        var withMs = OkBody(await co1.Admin.PostAsync($"{co1.Base}/projects/{projId}/milestones", new
        {
            title = "Site survey & structural sign-off", dueDate = "2026-05-20", billingAmount = 100000m, isCompleted = true
        }));
        Assert.Single(withMs["milestones"]!.AsArray());

        // Post Revenue 200,000 and Direct Cost 120,000 tagged with costCentreId in Co1.
        var j1 = CreatedBody(await co1.Admin.PostAsync($"{co1.Base}/journals", new
        {
            branchId = co1.HeadOffice, journalDate = "2026-05-15", narration = "Project revenue & cost",
            lines = new[]
            {
                new { accountId = co1.Accounts["1121"], debit = 200000m, credit = 0m, costCentreId = (Guid?)null },
                new { accountId = co1.Accounts["4100"], debit = 0m, credit = 200000m, costCentreId = (Guid?)cc },
                new { accountId = co1.Accounts["5200"], debit = 120000m, credit = 0m, costCentreId = (Guid?)cc },
                new { accountId = co1.Accounts["1121"], debit = 0m, credit = 120000m, costCentreId = (Guid?)null },
            }
        }));
        (await co1.Admin.PostAsync($"{co1.Base}/journals/{Id(j1)}/post")).EnsureOk();

        // Check Project Profitability report.
        var prof = OkBody(await co1.Admin.GetAsync($"{co1.Base}/projects/profitability?from=2026-05-01&to=2026-05-31"));
        var prow = Assert.Single(prof["rows"]!.AsArray())!;
        Assert.Equal(200000m, D(prow, "actualRevenue"));
        Assert.Equal(120000m, D(prow, "actualCost"));
        Assert.Equal(80000m, D(prow, "grossMargin"));
        Assert.Equal(40m, D(prow, "marginPercent"));
        Assert.Equal(230000m, D(prow, "budgetVariance")); // 350,000 - 120,000
        Assert.Equal(1, prow["milestonesCompleted"]!.GetValue<int>());

        // 2. Post Revenue 100,000 and Expense 40,000 in Company 2, then run Multi-Company Consolidation (as SystemAdmin who owns both).
        var j2 = CreatedBody(await co2.Admin.PostAsync($"{co2.Base}/journals", new
        {
            branchId = co2.HeadOffice, journalDate = "2026-05-16", narration = "Sub co revenue & cost",
            lines = new[]
            {
                new { accountId = co2.Accounts["1121"], debit = 100000m, credit = 0m },
                new { accountId = co2.Accounts["4100"], debit = 0m, credit = 100000m },
                new { accountId = co2.Accounts["5200"], debit = 40000m, credit = 0m },
                new { accountId = co2.Accounts["1121"], debit = 0m, credit = 40000m },
            }
        }));
        (await co2.Admin.PostAsync($"{co2.Base}/journals/{Id(j2)}/post")).EnsureOk();

        // Run consolidated P&L with an inter-company revenue/COGS elimination of -25,000.
        var consol = OkBody(await co1.Admin.PostAsync("/api/v1/consolidation", new
        {
            companyIds = new[] { co1.Id, co2.Id },
            reportType = "ProfitAndLoss",
            from = "2026-05-01",
            to = "2026-05-31",
            eliminations = new[]
            {
                new { accountCode = "4100", amount = -25000m, description = "Inter-company sales elimination" },
                new { accountCode = "5200", amount = -25000m, description = "Inter-company purchase elimination" },
            }
        }));
        Assert.Equal(275000m, D(consol, "totalIncome"));   // 200k + 100k - 25k
        Assert.Equal(135000m, D(consol, "totalExpense"));  // 120k + 40k - 25k
        Assert.Equal(140000m, D(consol, "netProfit"));     // 80k + 60k

        // Consolidated Balance Sheet must balance (Assets == Liabilities + Equity including Current Period Profit).
        var bs = OkBody(await co1.Admin.PostAsync("/api/v1/consolidation", new
        {
            companyIds = new[] { co1.Id, co2.Id },
            reportType = "BalanceSheet",
            from = "2026-04-01",
            to = "2026-05-31"
        }));
        Assert.Equal(D(bs, "totalAssets"), D(bs, "totalLiabilitiesAndEquity"));
        Assert.Equal(140000m, D(bs, "totalAssets"));
    }
}
