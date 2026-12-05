using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class YearEndTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static async Task<JsonNode> YearAsync(CompanyCtx co, string code = "2026-27") =>
        (await co.Admin.GetAsync($"{co.Base}/financial-years")).Body!.AsArray().First(f => S(f!, "code") == code)!;

    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };

    /// <summary>Posts a journal on another branch (no approval company).</summary>
    private static async Task PostOnBranchAsync(CompanyCtx co, Guid branch, string date, params Line[] lines)
    {
        var body = new
        {
            branchId = branch, journalDate = date, narration = "Branch entry", type = "Manual",
            lines = lines.Select(l => new { accountId = co.Accounts[l.Account], debit = l.Debit, credit = l.Credit }),
        };
        var c = await co.Admin.PostAsync($"{co.Base}/journals", body);
        c.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(c.Body!)}/post")).EnsureOk();
    }

    private static decimal TbClosing(JsonNode tb, string code)
    {
        var r = tb["rows"]!.AsArray().FirstOrDefault(x => S(x!, "code") == code);
        return r is null ? 0 : D(r, "closingDebit") - D(r, "closingCredit");
    }

    [PgFact]
    public async Task Closing_needs_a_second_user_is_posted_once_per_branch_and_can_be_reversed()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var fy = await YearAsync(co);
        var fyId = Id(fy);
        await co.PostJournalAsync("2026-04-01", new Line("1121", 100000, 0), new Line("3100", 0, 100000));
        await co.PostJournalAsync("2026-06-10", new Line("1121", 50000, 0), new Line("4100", 0, 50000));
        await co.PostJournalAsync("2026-07-05", new Line("5400", 20000, 0), new Line("1121", 0, 20000));
        var (approver, _) = await co.UserAsync("Approver");

        // A journal awaiting approval in the year blocks the closing.
        var pending = await co.CreateAsync(co.Admin, "2027-02-10", [new Line("5500", 2000, 0), new Line("1121", 0, 2000)]);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(pending.Body!)}/submit")).EnsureOk();
        var preview = (await co.Admin.GetAsync($"{co.Base}/year-end/preview?financialYearId={fyId}")).Body!;
        Assert.Equal(1, preview["pendingJournals"]!.GetValue<int>());
        Assert.NotEmpty(preview["blockers"]!.AsArray());
        Assert.Equal("year_end.pending_journals", (await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId })).Code);
        (await approver.PostAsync($"{co.Base}/journals/{Id(pending.Body!)}/approve")).EnsureOk();

        preview = (await co.Admin.GetAsync($"{co.Base}/year-end/preview?financialYearId={fyId}")).Body!;
        Assert.Empty(preview["blockers"]!.AsArray());
        Assert.Equal(50000m, D(preview, "totalIncome"));
        Assert.Equal(22000m, D(preview, "totalExpenses"));
        Assert.Equal(28000m, D(preview, "netProfit"));
        Assert.Equal("3200 · Retained Earnings", S(preview, "retainedEarningsAccount"));

        // Users without year-end rights cannot request it.
        var (accountant, _) = await co.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId })).Status);

        // Requested: waits for approval; a retry with the same key returns the same closing; a second request is refused.
        var req = await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId }, Key("ye-1"));
        req.EnsureOk();
        var id = Id(req.Body!);
        Assert.Equal("PendingApproval", S(req.Body!, "status"));
        Assert.Empty(req.Body!["journals"]!.AsArray());
        var retry = await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId }, Key("ye-1"));
        Assert.Equal(id, Id(retry.Body!));
        Assert.Equal("year_end.pending", (await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId }, Key("ye-2"))).Code);

        // Maker-checker: the requester cannot approve.
        Assert.Equal(HttpStatusCode.Forbidden, (await co.Admin.PostAsync($"{co.Base}/year-end/closings/{id}/approve")).Status);
        var ok = await approver.PostAsync($"{co.Base}/year-end/closings/{id}/approve");
        ok.EnsureOk();
        Assert.Equal("Posted", S(ok.Body!, "status"));
        Assert.Equal(28000m, D(ok.Body!, "amount"));
        Assert.Single(ok.Body!["journals"]!.AsArray());
        // A repeated approval changes nothing.
        var again = await approver.PostAsync($"{co.Base}/year-end/closings/{id}/approve");
        again.EnsureOk();
        Assert.Single(again.Body!["journals"]!.AsArray());

        // Trial balance (post-closing): income and expense ledgers are zero, retained earnings holds the profit.
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(0m, TbClosing(tb, "4100"));
        Assert.Equal(0m, TbClosing(tb, "5400"));
        Assert.Equal(-28000m, TbClosing(tb, "3200"));
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        // Profit and loss and the balance sheet still show the year's profit.
        var pl = (await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(28000m, D(pl, "netProfit"));
        var bs = (await co.Admin.GetAsync($"{co.Base}/reports/balance-sheet?asOf=2027-03-31")).Body!;
        Assert.Equal(28000m, D(bs, "profitCurrentYear"));
        Assert.DoesNotContain(bs["equity"]!.AsArray(), l => S(l!, "code") == "3200");
        Assert.True(bs["isBalanced"]!.GetValue<bool>());

        // Nothing left to close.
        Assert.Equal("year_end.nothing", (await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId })).Code);

        // Reversal needs a reason; it reverses the closing journal and the ledgers carry their balances again.
        Assert.Equal(HttpStatusCode.BadRequest, (await co.Admin.PostAsync($"{co.Base}/year-end/closings/{id}/reverse", new { reason = "" })).Status);
        var rev = await co.Admin.PostAsync($"{co.Base}/year-end/closings/{id}/reverse", new { reason = "Late audit adjustment" });
        rev.EnsureOk();
        Assert.Equal("Reversed", S(rev.Body!, "status"));
        Assert.Equal(2, rev.Body!["journals"]!.AsArray().Count);
        tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(-50000m, TbClosing(tb, "4100"));
        Assert.Equal(0m, TbClosing(tb, "3200"));
        var list = (await approver.GetAsync($"{co.Base}/year-end/closings?financialYearId={fyId}")).Body!.AsArray();
        Assert.Single(list);

        // A rejected request leaves the ledger untouched.
        var req2 = await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId });
        req2.EnsureOk();
        var rej = await approver.PostAsync($"{co.Base}/year-end/closings/{Id(req2.Body!)}/reject", new { reason = "Wait for audit" });
        rej.EnsureOk();
        Assert.Equal("Rejected", S(rej.Body!, "status"));
        Assert.Equal("year_end.state", (await approver.PostAsync($"{co.Base}/year-end/closings/{Id(req2.Body!)}/approve")).Code);
    }

    [PgFact]
    public async Task Closing_per_branch_late_entries_and_year_close_checks()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var fy = await YearAsync(co);
        var fyId = Id(fy);
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        await co.PostJournalAsync("2026-05-10", new Line("1121", 40000, 0), new Line("4100", 0, 40000));
        await co.PostJournalAsync("2026-05-20", new Line("5400", 12000, 0), new Line("1121", 0, 12000));
        await PostOnBranchAsync(co, blr, "2026-08-01", new Line("5300", 9000, 0), new Line("1110", 0, 9000));

        // Closing the year is refused while profit is unclosed (all periods closed first).
        var periods = fy["periods"]!.AsArray().Select(p => Id(p!)).ToList();
        foreach (var p in periods) (await co.Admin.PostAsync($"{co.Base}/periods/{p}/close")).EnsureOk();
        Assert.Equal("fy.unclosed_profit", (await co.Admin.PostAsync($"{co.Base}/financial-years/{fyId}/close")).Code);
        // The closing posts on the last day, so the last period must be open.
        Assert.Contains(((await co.Admin.GetAsync($"{co.Base}/year-end/preview?financialYearId={fyId}")).Body!)["blockers"]!.AsArray(),
            b => b!.GetValue<string>().Contains("must be open"));
        Assert.Equal("period.closed", (await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId })).Code);
        Assert.Empty((await co.Admin.GetAsync($"{co.Base}/year-end/closings?financialYearId={fyId}")).Body!.AsArray()); // rolled back
        foreach (var p in periods) (await co.Admin.PostAsync($"{co.Base}/periods/{p}/reopen")).EnsureOk();

        // No approval required: posted at once, one journal per branch, loss on one branch and profit on the other.
        var c = await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId });
        c.EnsureOk();
        Assert.Equal("Posted", S(c.Body!, "status"));
        Assert.Equal(19000m, D(c.Body!, "amount"));
        Assert.Equal(2, c.Body!["journals"]!.AsArray().Count);

        // A late entry after the closing is picked up by a second closing.
        await co.PostJournalAsync("2027-03-15", new Line("1121", 1500, 0), new Line("4300", 0, 1500));
        var preview = (await co.Admin.GetAsync($"{co.Base}/year-end/preview?financialYearId={fyId}")).Body!;
        Assert.Equal(1500m, D(preview, "netProfit"));
        Assert.Single(preview["accounts"]!.AsArray());
        var c2 = await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId });
        c2.EnsureOk();
        Assert.Equal(1500m, D(c2.Body!, "amount"));

        // Next year's balance sheet: last year's profit sits in retained earnings.
        (await co.Admin.PostAsync($"{co.Base}/financial-years", new { startDate = "2027-04-01", endDate = "2028-03-31" })).EnsureOk();
        await co.PostJournalAsync("2027-04-10", new Line("1121", 700, 0), new Line("4100", 0, 700));
        var bs = (await co.Admin.GetAsync($"{co.Base}/reports/balance-sheet?asOf=2027-04-30")).Body!;
        Assert.Equal(0m, D(bs, "retainedProfitPriorYears"));
        Assert.Equal(700m, D(bs, "profitCurrentYear"));
        Assert.Equal(20500m, D(bs["equity"]!.AsArray().First(l => S(l!, "code") == "3200")!, "amount"));
        Assert.True(bs["isBalanced"]!.GetValue<bool>());
        // Profit and loss for last year is unchanged by the closings.
        Assert.Equal(20500m, D((await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?from=2026-04-01&to=2027-03-31")).Body!, "netProfit"));

        // Now the year can be closed, and a closed year's closing cannot be reversed.
        foreach (var p in periods) (await co.Admin.PostAsync($"{co.Base}/periods/{p}/close")).EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/financial-years/{fyId}/close")).EnsureOk();
        Assert.Equal("year_end.year_closed", (await co.Admin.PostAsync($"{co.Base}/year-end/closings/{Id(c.Body!)}/reverse", new { reason = "Too late" })).Code);
    }

    [PgFact]
    public async Task Cash_flow_statement_reconciles_to_cash_and_bank_by_both_methods()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var customer = await co.CustomerAsync();
        await co.PostJournalAsync("2026-04-01", new Line("1121", 100000, 0), new Line("3100", 0, 100000));          // capital: financing
        await co.PostJournalAsync("2026-04-05", new Line("1210", 40000, 0), new Line("1121", 0, 40000));            // equipment: investing
        await co.PostJournalAsync("2026-04-10", new Line("1130", 30000, 0, Customer: customer), new Line("4100", 0, 30000));
        await co.PostJournalAsync("2026-04-20", new Line("1121", 20000, 0), new Line("1130", 0, 20000, Customer: customer));
        await co.PostJournalAsync("2026-04-25", new Line("5400", 5000, 0), new Line("2150", 0, 5000));              // accrued rent
        await co.PostJournalAsync("2026-04-28", new Line("1110", 3000, 0), new Line("1121", 0, 3000));              // bank to cash
        await co.PostJournalAsync("2026-05-02", new Line("1121", 25000, 0), new Line("2210", 0, 25000));            // loan: financing
        await co.PostJournalAsync("2026-05-31", new Line("5600", 2000, 0), new Line("1220", 0, 2000));              // depreciation

        var r = (await co.Admin.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-01&to=2026-05-31")).Body!;
        Assert.Equal(23000m, D(r, "netProfit"));
        Assert.Equal(20000m, D(r, "operatingTotal"));   // 23,000 − 10,000 receivables + 5,000 payables + 2,000 depreciation
        Assert.Equal(-40000m, D(r, "investingTotal"));
        Assert.Equal(125000m, D(r, "financingTotal"));
        Assert.Equal(105000m, D(r, "netChange"));
        Assert.Equal(0m, D(r, "openingCash"));
        Assert.Equal(105000m, D(r, "closingCash"));
        Assert.True(r["reconciles"]!.GetValue<bool>());
        Assert.Equal(-10000m, D(r["operating"]!.AsArray().First(l => S(l!, "code") == "1130")!, "amount"));
        Assert.Equal(2000m, D(r["operating"]!.AsArray().First(l => S(l!, "code") == "1220")!, "amount"));
        Assert.True(r["financing"]!.AsArray().First(l => S(l!, "code") == "3100")!["defaultRule"]!.GetValue<bool>());
        // Direct method: the bank-to-cash transfer drops out.
        var manual = r["direct"]!.AsArray().Single()!;
        Assert.Equal(145000m, D(manual, "receipts"));
        Assert.Equal(40000m, D(manual, "payments"));
        Assert.Equal(4, manual["journals"]!.GetValue<int>());

        // A later window starts from the cash balance then.
        var w = (await co.Admin.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-15&to=2026-05-31")).Body!;
        Assert.Equal(60000m, D(w, "openingCash"));
        Assert.Equal(105000m, D(w, "closingCash"));
        Assert.True(w["reconciles"]!.GetValue<bool>());

        // A section set on a ledger overrides the default rule; income ledgers cannot carry one.
        var acc = (await co.Admin.GetAsync($"{co.Base}/accounts")).Body!.AsArray().First(a => S(a!, "code") == "2150")!;
        var put = await co.Admin.PutAsync($"{co.Base}/accounts/{co.Accounts["2150"]}", new
        {
            code = "2150", name = S(acc, "name"), type = "Liability", subtype = "None", parentId = acc["parentId"]!.GetValue<Guid>(), isGroup = false,
            isActive = true, cashFlowCategory = "Financing",
        });
        put.EnsureOk();
        r = (await co.Admin.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-01&to=2026-05-31")).Body!;
        Assert.Equal(130000m, D(r, "financingTotal"));
        Assert.Equal(15000m, D(r, "operatingTotal"));
        Assert.True(r["reconciles"]!.GetValue<bool>());
        var inc = (await co.Admin.GetAsync($"{co.Base}/accounts")).Body!.AsArray().First(a => S(a!, "code") == "4300")!;
        Assert.Equal("account.cash_flow", (await co.Admin.PutAsync($"{co.Base}/accounts/{co.Accounts["4300"]}", new
        {
            code = "4300", name = S(inc, "name"), type = "Income", subtype = "None", parentId = inc["parentId"]!.GetValue<Guid>(), isGroup = false,
            isActive = true, cashFlowCategory = "Operating",
        })).Code);

        // Seeded sections on the standard ledgers.
        var accounts = (await co.Admin.GetAsync($"{co.Base}/accounts")).Body!.AsArray();
        Assert.Equal("Investing", S(accounts.First(a => S(a!, "code") == "1210")!, "cashFlowCategory"));

        // Year-end closing journals do not affect the statement.
        var fyId = Id(await YearAsync(co));
        (await co.Admin.PostAsync($"{co.Base}/year-end/closings", new { financialYearId = fyId })).EnsureOk();
        var full = (await co.Admin.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.Equal(23000m, D(full, "netProfit"));
        Assert.True(full["reconciles"]!.GetValue<bool>());

        // CSV export, branch filter, validation and permissions.
        var csv = await co.Admin.Http.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-01&to=2026-05-31&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("Net change in cash and bank", await csv.Content.ReadAsStringAsync());
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var b = (await co.Admin.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-01&to=2026-05-31&branchId={blr}")).Body!;
        Assert.Equal(0m, D(b, "netChange"));
        Assert.True(b["reconciles"]!.GetValue<bool>());
        Assert.Equal("report.dates", (await co.Admin.GetAsync($"{co.Base}/reports/cash-flow?from=2026-05-01&to=2026-04-01")).Code);
        var (hr, _) = await co.UserAsync("HR");
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/reports/cash-flow?from=2026-04-01&to=2026-05-31")).Status);
    }
}
