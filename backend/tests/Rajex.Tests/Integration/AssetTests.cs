using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

// Depreciation rates, lives and tax rates below are arbitrary test configuration, not statutory values.
[Collection("api")]
public class AssetTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private sealed record Ctx(CompanyCtx Co, Api Manager, Api Approver, Guid Plant, Guid Computers);

    private async Task<Ctx> SetupAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (mgr, _) = await co.UserAsync("Asset manager");
        var (appr, _) = await co.UserAsync("Asset approver");
        var plant = await CategoryAsync(co, mgr, "PLANT", new { defaultMethod = "StraightLine", defaultUsefulLifeMonths = 60 });
        var comp = await CategoryAsync(co, mgr, "COMP", new
        {
            defaultMethod = "WrittenDownValue", defaultWdvRate = 40m, taxHalfRateDaysThreshold = 180, taxOpeningWdv = 50000m, taxOpeningYearStart = "2026-04-01",
            taxRates = new[] { new { effectiveFrom = "2026-04-01", rate = 40m } },
        });
        return new(co, mgr, appr, plant, comp);
    }

    private static async Task<Guid> CategoryAsync(CompanyCtx co, Api api, string code, object method)
    {
        var body = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new
        {
            code, name = code, assetAccountId = co.Accounts["1210"], accumulatedDepreciationAccountId = co.Accounts["1220"],
            depreciationExpenseAccountId = co.Accounts["5600"], disposalGainAccountId = co.Accounts["4300"], disposalLossAccountId = co.Accounts["5800"],
            defaultResidualPercent = 0m, taxOpeningWdv = 0m,
        }))!.AsObject();
        foreach (var (k, v) in JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(method))!.AsObject().ToList()) body[k] = v?.DeepClone();
        var r = await api.PostAsync($"{co.Base}/asset-categories", body);
        r.EnsureOk();
        return Id(r.Body!);
    }

    private static async Task<Guid> AssetAsync(Ctx c, string code, Guid category, Guid? branch = null)
    {
        var r = await c.Manager.PostAsync($"{c.Co.Base}/assets", new { branchId = branch ?? c.Co.HeadOffice, categoryId = category, code, name = $"Asset {code}" });
        r.EnsureStatus(HttpStatusCode.Created);
        return Id(r.Body!);
    }

    private static async Task<JsonNode> RequestAsync(Ctx c, Guid asset, object body, string? key = null)
    {
        var r = await c.Manager.PostAsync($"{c.Co.Base}/assets/{asset}/transactions", body,
            key is null ? null : new Dictionary<string, string> { ["Idempotency-Key"] = key });
        r.EnsureStatus(HttpStatusCode.Created);
        return r.Body!;
    }

    private static async Task<JsonNode> PostedAsync(Ctx c, Guid asset, object body)
    {
        var t = await RequestAsync(c, asset, body);
        var r = await c.Approver.PostAsync($"{c.Co.Base}/asset-transactions/{Id(t)}/approve", new { });
        r.EnsureOk();
        return r.Body!;
    }

    private static Task<JsonNode> CapitaliseAsync(Ctx c, Guid asset, decimal cost, string date, decimal opening = 0, string? openingTo = null) =>
        PostedAsync(c, asset, new
        {
            type = "Capitalisation", date, amount = cost, creditAccountId = c.Co.Accounts[opening > 0 ? "3300" : "1121"], openingAccumulated = opening,
            openingDepreciatedTo = openingTo,
        });

    private static async Task<JsonNode> RunAsync(Ctx c, string month)
    {
        var r = await c.Manager.PostAsync($"{c.Co.Base}/depreciation-runs", new { month });
        r.EnsureStatus(HttpStatusCode.Created);
        var p = await c.Approver.PostAsync($"{c.Co.Base}/depreciation-runs/{Id(r.Body!)}/post");
        p.EnsureOk();
        return p.Body!;
    }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31")).Body!;
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    private static async Task<JsonNode> AssetGetAsync(Ctx c, Guid id) => (await c.Manager.GetAsync($"{c.Co.Base}/assets/{id}")).Body!;

    [PgFact]
    public async Task Asset_is_capitalised_depreciated_impaired_and_sold_with_journals_and_reports()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var a = await AssetAsync(c, "PL-1", c.Plant);
        Assert.Equal("Draft", S(await AssetGetAsync(c, a), "status"));

        // Preview of a draft: 120000 over 60 months = 2000 a month.
        var preview = (await c.Manager.GetAsync($"{co.Base}/assets/{a}/schedule?months=3&cost=120000&date=2026-04-01")).Body!.AsArray();
        Assert.Equal(3, preview.Count);
        Assert.All(preview, m => Assert.Equal(2000m, D(m!, "amount")));

        var cap = await CapitaliseAsync(c, a, 120000m, "2026-04-01");
        Assert.Equal("Posted", S(cap, "status"));
        Assert.Single(cap["journalIds"]!.AsArray());
        Assert.Equal(120000m, await BalanceAsync(co, "1210"));
        Assert.Equal(-120000m, await BalanceAsync(co, "1121"));

        // June run catches up April to June.
        var run = await c.Manager.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-06-01" }, new Dictionary<string, string> { ["Idempotency-Key"] = "dep-jun" });
        run.EnsureStatus(HttpStatusCode.Created);
        var line = Assert.Single(run.Body!["lines"]!.AsArray())!;
        Assert.Equal(3, line["months"]!.GetValue<int>());
        Assert.Equal(6000m, D(line, "amount"));
        var replay = await c.Manager.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-06-01" }, new Dictionary<string, string> { ["Idempotency-Key"] = "dep-jun" });
        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(Id(run.Body!), Id(replay.Body!));
        // Manager cannot post; posting twice does not double the entries.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Manager.PostAsync($"{co.Base}/depreciation-runs/{Id(run.Body!)}/post")).Status);
        (await c.Approver.PostAsync($"{co.Base}/depreciation-runs/{Id(run.Body!)}/post")).EnsureOk();
        var again = await c.Approver.PostAsync($"{co.Base}/depreciation-runs/{Id(run.Body!)}/post");
        again.EnsureOk();
        Assert.Equal("Posted", S(again.Body!, "status"));
        Assert.Equal(-6000m, await BalanceAsync(co, "1220"));
        Assert.Equal(6000m, await BalanceAsync(co, "5600"));
        Assert.Equal("2026-06-01", S(await AssetGetAsync(c, a), "depreciatedTo"));
        var earlier = await c.Manager.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-05-01" });
        Assert.Equal("depreciation.month", earlier.Code);

        // An impairment dated two months ahead waits for July's depreciation.
        var early = await RequestAsync(c, a, new { type = "Impairment", date = "2026-08-05", amount = 10000m, expenseAccountId = co.Accounts["5800"] });
        Assert.Equal("asset_tx.depreciation_due", (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(early)}/approve", new { })).Code);
        (await c.Manager.PostAsync($"{co.Base}/asset-transactions/{Id(early)}/cancel", new { })).EnsureOk();

        await PostedAsync(c, a, new { type = "Impairment", date = "2026-07-10", amount = 10000m, expenseAccountId = co.Accounts["5800"] });
        Assert.Equal(104000m, D(await AssetGetAsync(c, a), "netBookValue"));
        // July: 104000 over the remaining 57 months.
        Assert.Equal(1824.56m, D(await RunAsync(c, "2026-07-01"), "total"));

        // Sold on 15 August for 100000: 15/31 of a month's depreciation, then a loss of 1292.59.
        var sale = await PostedAsync(c, a, new { type = "Disposal", date = "2026-08-15", amount = 100000m, proceedsAccountId = co.Accounts["1121"] });
        Assert.Equal(882.85m, D(sale, "depreciationCharged"));
        Assert.Equal(-1292.59m, D(sale, "gainLoss"));
        var sold = await AssetGetAsync(c, a);
        Assert.Equal("Disposed", S(sold, "status"));
        Assert.Equal(0m, await BalanceAsync(co, "1210"));
        Assert.Equal(0m, await BalanceAsync(co, "1220"));
        Assert.Equal(8707.41m, await BalanceAsync(co, "5600"));
        Assert.Equal(11292.59m, await BalanceAsync(co, "5800"));
        Assert.Equal(-20000m, await BalanceAsync(co, "1121"));
        // A disposed asset takes no further transactions.
        Assert.Equal("asset_tx.state", (await c.Manager.PostAsync($"{co.Base}/assets/{a}/transactions",
            new { type = "Impairment", date = "2026-09-01", amount = 1m, expenseAccountId = co.Accounts["5800"] })).Code);

        // Register as at the end of July, and after the sale.
        var july = (await c.Manager.GetAsync($"{co.Base}/reports/asset-register?asOf=2026-07-31")).Body!;
        var row = Assert.Single(july["rows"]!.AsArray())!;
        Assert.Equal(120000m, D(row, "cost"));
        Assert.Equal(7824.56m, D(row, "accumulatedDepreciation"));
        Assert.Equal(10000m, D(row, "impairment"));
        Assert.Equal(102175.44m, D(row, "netBookValue"));
        Assert.Equal("In use", S(row, "status"));
        var after = Assert.Single((await c.Manager.GetAsync($"{co.Base}/reports/asset-register?asOf=2026-08-31")).Body!["rows"]!.AsArray())!;
        Assert.Equal(0m, D(after, "cost"));
        Assert.Equal(0m, D(after, "netBookValue"));
        Assert.Equal("Disposed", S(after, "status"));

        // Movement for the year.
        var mv = (await c.Manager.GetAsync($"{co.Base}/reports/asset-depreciation?from=2026-04-01&to=2027-03-31")).Body!["totals"]!;
        Assert.Equal(0m, D(mv, "openingCost"));
        Assert.Equal(120000m, D(mv, "additions"));
        Assert.Equal(8707.41m, D(mv, "depreciation"));
        Assert.Equal(10000m, D(mv, "impairment"));
        Assert.Equal(120000m, D(mv, "disposalCost"));
        Assert.Equal(18707.41m, D(mv, "disposalAccumulated"));
        Assert.Equal(0m, D(mv, "closingCost"));
        Assert.Equal(0m, D(mv, "closingAccumulated"));

        var history = (await c.Manager.GetAsync($"{co.Base}/assets/{a}/history")).Body!.AsArray();
        Assert.Equal(["Capitalisation", "Depreciation", "Impairment", "Depreciation", "Depreciation", "Disposal"], history.Select(h => S(h!, "kind")).ToArray());
    }

    [PgFact]
    public async Task Written_down_value_brought_in_assets_and_the_tax_block_schedule()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var c1 = await AssetAsync(c, "PC-1", c.Computers);
        var c2 = await AssetAsync(c, "PC-2", c.Computers);
        var c3 = await AssetAsync(c, "PC-3", c.Computers);
        await CapitaliseAsync(c, c1, 60000m, "2026-04-01");
        await CapitaliseAsync(c, c2, 30000m, "2026-12-01");
        // Brought in part-depreciated: 50000 cost, 20000 depreciation up to April.
        var brought = await CapitaliseAsync(c, c3, 50000m, "2026-04-01", opening: 20000m, openingTo: "2026-04-01");
        Assert.Equal(20000m, D(brought, "openingAccumulated"));
        Assert.Equal(-30000m, await BalanceAsync(co, "3300"));
        Assert.Equal(-20000m, await BalanceAsync(co, "1220"));

        var run = await RunAsync(c, "2026-06-01");
        var lines = run["lines"]!.AsArray();
        Assert.Equal(2, lines.Count); // PC-2 is not in use until December
        Assert.Equal(5802.22m, D(lines.Single(l => S(l!, "assetCode") == "PC-1")!, "amount"));
        var l3 = lines.Single(l => S(l!, "assetCode") == "PC-3")!;
        Assert.Equal(2, l3["months"]!.GetValue<int>());
        Assert.Equal(1966.67m, D(l3, "amount"));
        Assert.Equal(7768.89m, D(run, "total"));

        // Tax: opening 50000 + additions 90000 (PC-3 is inside the opening value); PC-2 used under 180 days gets half the rate.
        var tax = (await c.Manager.GetAsync($"{co.Base}/reports/tax-depreciation?yearStart=2026-04-01")).Body!;
        var block = tax["rows"]!.AsArray().Single(r => S(r!, "code") == "COMP")!;
        Assert.Equal(50000m, D(block, "opening"));
        Assert.Equal(90000m, D(block, "additions"));
        Assert.Equal(30000m, D(block, "additionsHalfRate"));
        Assert.Equal(140000m, D(block, "base"));
        Assert.Equal(50000m, D(block, "depreciation"));
        Assert.Equal(90000m, D(block, "closing"));
        // The next year rolls forward from that closing value.
        var next = (await c.Manager.GetAsync($"{co.Base}/reports/tax-depreciation?yearStart=2027-04-01")).Body!["rows"]!.AsArray().Single(r => S(r!, "code") == "COMP")!;
        Assert.Equal(90000m, D(next, "opening"));
        Assert.Equal(36000m, D(next, "depreciation"));
        // Tax depreciation posts nothing: the books still show only the run.
        Assert.Equal(7768.89m, await BalanceAsync(co, "5600"));
    }

    [PgFact]
    public async Task Transactions_need_a_second_person_and_one_request_at_a_time()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var a = await AssetAsync(c, "PL-1", c.Plant);
        var body = new { type = "Capitalisation", date = "2026-04-01", amount = 120000m, creditAccountId = co.Accounts["1121"] };
        var t = await RequestAsync(c, a, body, key: "cap-1");
        Assert.Equal(Id(t), Id((await c.Manager.PostAsync($"{co.Base}/assets/{a}/transactions", body, new Dictionary<string, string> { ["Idempotency-Key"] = "cap-1" })).Body!));
        Assert.Equal("asset.pending", (await c.Manager.PostAsync($"{co.Base}/assets/{a}/transactions", body)).Code);
        Assert.Equal(Id(t), (await AssetGetAsync(c, a))["pendingTransactionId"]!.GetValue<Guid>());
        // The requester cannot approve; nor can an administrator approve their own request.
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Manager.PostAsync($"{co.Base}/asset-transactions/{Id(t)}/approve", new { })).Status);
        (await c.Manager.PostAsync($"{co.Base}/asset-transactions/{Id(t)}/cancel", new { })).EnsureOk();
        var own = await co.Admin.PostAsync($"{co.Base}/assets/{a}/transactions", body);
        own.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("asset_tx.self_approval", (await co.Admin.PostAsync($"{co.Base}/asset-transactions/{Id(own.Body!)}/approve", new { })).Code);
        // Rejection needs a reason.
        Assert.Equal("asset_tx.reason", (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(own.Body!)}/reject", new { })).Code);
        (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(own.Body!)}/reject", new { note = "Wrong cost" })).EnsureOk();
        Assert.Equal(0m, await BalanceAsync(co, "1210"));

        // Approving twice posts once.
        var t2 = await RequestAsync(c, a, body);
        (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(t2)}/approve", new { })).EnsureOk();
        (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(t2)}/approve", new { })).EnsureOk();
        Assert.Equal(120000m, await BalanceAsync(co, "1210"));

        // Once capitalised, the category and branch cannot be edited; the name can.
        (await c.Manager.PutAsync($"{co.Base}/assets/{a}", new { branchId = co.HeadOffice, categoryId = c.Plant, code = "PL-1", name = "Lathe" })).EnsureOk();
        Assert.Equal("asset.capitalised", (await c.Manager.PutAsync($"{co.Base}/assets/{a}", new { branchId = co.HeadOffice, categoryId = c.Computers, code = "PL-1", name = "Lathe" })).Code);
        // The category's ledgers are fixed once it has capitalised assets.
        var cat = (await c.Manager.GetAsync($"{co.Base}/asset-categories")).Body!.AsArray().Single(x => S(x!, "code") == "PLANT")!.DeepClone().AsObject();
        cat["assetAccountId"] = co.Accounts["1150"];
        Assert.Equal("asset_category.in_use", (await c.Manager.PutAsync($"{co.Base}/asset-categories/{c.Plant}", cat)).Code);

        // A pending transaction dated in the run's month blocks the run; a draft run blocks approvals.
        var imp = await RequestAsync(c, a, new { type = "Impairment", date = "2026-04-20", amount = 1000m, expenseAccountId = co.Accounts["5800"] });
        Assert.Equal("depreciation.pending", (await c.Manager.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-04-01" })).Code);
        (await c.Manager.PostAsync($"{co.Base}/asset-transactions/{Id(imp)}/cancel", new { })).EnsureOk();
        var draft = await c.Manager.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-04-01" });
        draft.EnsureStatus(HttpStatusCode.Created);
        var imp2 = await RequestAsync(c, a, new { type = "Impairment", date = "2026-04-20", amount = 1000m, expenseAccountId = co.Accounts["5800"] });
        Assert.Equal("asset_tx.run_draft", (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(imp2)}/approve", new { })).Code);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Manager.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-05-01" })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Manager.DeleteAsync($"{co.Base}/depreciation-runs/{Id(draft.Body!)}")).Status);
        (await c.Approver.PostAsync($"{co.Base}/asset-transactions/{Id(imp2)}/approve", new { })).EnsureOk();
    }

    [PgFact]
    public async Task Inter_branch_transfer_moves_cost_and_depreciation_and_runs_can_be_reversed()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var emp = await co.Admin.PostAsync($"{co.Base}/employees", new { branchId = blr, code = "E1", name = "Custodian", employmentType = "Permanent", dateOfJoining = "2026-04-01" });
        emp.EnsureStatus(HttpStatusCode.Created);
        var a = await AssetAsync(c, "PL-1", c.Plant);
        await CapitaliseAsync(c, a, 120000m, "2026-04-01");
        var april = await RunAsync(c, "2026-04-01");

        // Reverse April's run and post it again.
        Assert.Equal("validation", (await c.Approver.PostAsync($"{co.Base}/depreciation-runs/{Id(april)}/reverse", new { reason = " " })).Code);
        var rev = await c.Approver.PostAsync($"{co.Base}/depreciation-runs/{Id(april)}/reverse", new { reason = "Wrong life" });
        rev.EnsureOk();
        Assert.Equal("Reversed", S(rev.Body!, "status"));
        Assert.Equal(0m, await BalanceAsync(co, "5600"));
        Assert.Null((await AssetGetAsync(c, a))["depreciatedTo"]?.GetValue<string>());
        await RunAsync(c, "2026-04-01");
        Assert.Equal(2000m, await BalanceAsync(co, "5600"));

        // Without a clearing ledger the move between branches is refused.
        Assert.Equal("asset_tx.clearing_account", (await c.Manager.PostAsync($"{co.Base}/assets/{a}/transactions", new { type = "Transfer", date = "2026-05-02", toBranchId = blr })).Code);
        var tr = await PostedAsync(c, a, new
        {
            type = "Transfer", date = "2026-05-02", toBranchId = blr, clearingAccountId = co.Accounts["2150"], toLocation = "Plant floor", toCustodianId = Id(emp.Body!),
        });
        Assert.Equal(2, tr["journalIds"]!.AsArray().Count);
        var moved = await AssetGetAsync(c, a);
        Assert.Equal(blr, moved["branchId"]!.GetValue<Guid>());
        Assert.Equal("Plant floor", S(moved, "location"));
        Assert.Equal("Custodian", S(moved, "custodianName"));
        Assert.Equal(120000m, await BalanceAsync(co, "1210"));
        Assert.Equal(0m, await BalanceAsync(co, "2150"));
        var blrTb = (await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31&branchId={blr}")).Body!;
        var blrRows = blrTb["rows"]!.AsArray();
        Assert.Equal(120000m, D(blrRows.Single(r => S(r!, "code") == "1210")!, "closingDebit"));
        Assert.Equal(2000m, D(blrRows.Single(r => S(r!, "code") == "1220")!, "closingCredit"));

        // The April run can no longer be reversed (it is not the latest after May's, and the asset has moved since).
        var may = await RunAsync(c, "2026-05-01");
        var aprRuns = (await c.Manager.GetAsync($"{co.Base}/depreciation-runs")).Body!.AsArray().Where(r => S(r!, "month") == "2026-04-01" && S(r!, "status") == "Posted").ToList();
        Assert.Equal("depreciation.not_latest", (await c.Approver.PostAsync($"{co.Base}/depreciation-runs/{Id(Assert.Single(aprRuns)!)}/reverse", new { reason = "x" })).Code);
        Assert.Equal(2000m, D(may, "total"));
    }

    [PgFact]
    public async Task Branch_users_see_only_their_assets_and_book_entries_are_append_only()
    {
        var c = await SetupAsync();
        var co = c.Co;
        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var ho = await AssetAsync(c, "HO-1", c.Plant);
        var b1 = await AssetAsync(c, "BLR-1", c.Plant, blr);
        await CapitaliseAsync(c, ho, 1000m, "2026-04-01");

        var email = $"a{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch assets", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Asset manager"], branchId = (Guid?)blr } } })).EnsureOk();
        var branchUser = await fx.LoginAsync(email, ApiFixture.UserPassword);
        var items = (await branchUser.GetAsync($"{co.Base}/assets")).Body!["items"]!.AsArray();
        Assert.Equal(b1, Id(Assert.Single(items)!));
        Assert.Equal(HttpStatusCode.NotFound, (await branchUser.GetAsync($"{co.Base}/assets/{ho}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await branchUser.PostAsync($"{co.Base}/assets", new { branchId = co.HeadOffice, categoryId = c.Plant, code = "X", name = "X" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await branchUser.PostAsync($"{co.Base}/depreciation-runs", new { month = "2026-04-01" })).Status);
        Assert.Empty((await branchUser.GetAsync($"{co.Base}/reports/asset-register?asOf=2026-12-31")).Body!["rows"]!.AsArray());
        // Users without asset permissions are refused.
        var (hr, _) = await co.UserAsync("HR");
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/assets")).Status);

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"UPDATE asset_book_entries SET cost_change = 1 WHERE asset_id = '{ho}'",
            $"DELETE FROM asset_book_entries WHERE asset_id = '{ho}'",
        })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync());
            Assert.Contains("append-only", ex.MessageText);
        }
    }
}
