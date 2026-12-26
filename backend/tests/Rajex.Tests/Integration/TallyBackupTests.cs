using System.Net;
using System.Text.Json.Nodes;
using Rajex.Tests.Unit;

namespace Rajex.Tests.Integration;

/// <summary>Taking over the books from a Tally backup: what the ERP shows afterwards is what Tally showed, or nothing was entered.</summary>
[Collection("api")]
public class TallyBackupTests(ApiFixture fx)
{
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();

    private static async Task<ApiResult> UploadAsync(Api api, CompanyCtx co, string to, byte[] file)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(file), "file", "TDBK1800_100005.001" } };
        var res = await api.Http.PostAsync($"{co.Base}/tally-xml/backup/{to}", form);
        var text = await res.Content.ReadAsStringAsync();
        return new ApiResult(res.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), res);
    }

    private static async Task<JsonNode> ImportAsync(CompanyCtx co, byte[] file)
    {
        (await UploadAsync(co.Admin, co, "import", file)).EnsureStatus(HttpStatusCode.Accepted);
        for (var i = 0; i < 600; i++, await Task.Delay(100))
            if (Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/import")) is var now && S(now, "state") != "Running") return now;
        throw new TimeoutException("The import did not end.");
    }

    private static async Task<Dictionary<string, decimal>> BalancesAsync(CompanyCtx co) =>
        Ok(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2026-05-31"))["rows"]!.AsArray()
            .ToDictionary(r => S(r!, "name"), r => D(r!, "closingDebit") - D(r!, "closingCredit")).Where(b => b.Value != 0).ToDictionary();

    [PgFact]
    public async Task Shows_what_a_backup_holds_and_takes_over_the_books()
    {
        var co = await fx.NewCompanyAsync();
        var file = new TallySample().Build();

        var p = Ok(await UploadAsync(co.Admin, co, "preview", file));
        Assert.Equal(("Sample Traders", "2026-04-01", "2026-05-03"), (S(p, "companyName"), S(p, "from"), S(p, "to")));
        Assert.Null(p["blocked"]);
        Assert.Equal((-180m, 900m), (D(p, "openingDifference"), D(p, "openingStock")));
        Assert.Equal(["Cash 1999.50", "HDFC Bank 18820"], p["cashAndBank"]!.AsArray().Select(b => $"{S(b!, "name")} {D(b!, "balance"):0.##}".Replace("1999.5", "1999.50")));
        Assert.Equal(-24000m, D(p["groups"]!.AsArray().Single(g => S(g!, "name") == "Capital Account")!, "balance"));
        Assert.Equal(1, p["partiesWithOtherBills"]!.GetValue<int>());
        Assert.Empty(await BalancesAsync(co));                                      // looking changes nothing

        var done = await ImportAsync(co, file);
        Assert.Equal("Done", S(done, "state"));
        Assert.Equal((6, 10), (done["result"]!["vouchers"]!.GetValue<int>(), done["result"]!["balancesCompared"]!.GetValue<int>()));
        Assert.Equal(new Dictionary<string, decimal>
        {
            ["Cash"] = 1999.50m, ["HDFC Bank"] = 18820m, ["Owner's capital"] = -24000m, ["Output tax"] = -150m, ["Sales of rice"] = -3000m, ["Purchase of rice"] = 1000m, ["Shop rent"] = 3000.50m,
            ["Trade Receivables (Sundry Debtors)"] = 3150m, ["Trade Payables (Sundry Creditors)"] = -1000m, ["Opening Balance Adjustment"] = 180m,
        }, await BalancesAsync(co));

        // The vouchers in order of their dates, after the opening entry, with Tally's type, number and narration.
        var journals = Ok(await co.Admin.GetAsync($"{co.Base}/journals?pageSize=50"))["items"]!.AsArray().OrderBy(j => S(j!, "number")).ToList();
        Assert.Equal(["Opening balances from Tally: Sample Traders", "GST sales S/1: Rice for the feast", "Receipt 1", "Payment 1: April", "Payment 2", "GST sales S/2", "Journal 2: Purchase on credit"],
            journals.Select(j => S(j!, "narration")));
        Assert.All(journals, j => Assert.Equal("Posted", S(j!, "status")));
        Assert.EndsWith("/000007", S(journals[^1]!, "number"));

        var customer = Ok(await co.Admin.GetAsync($"{co.Base}/customers"))["items"]!.AsArray().Single()!;
        Assert.Equal(("C24", "33AABCA1234B1Z5", 45), (S(customer, "code"), S(customer, "gstin"), customer["paymentTermsDays"]!.GetValue<int>()));

        // The import is in the audit log under the user who started it.
        var audit = Ok(await co.Admin.GetAsync($"{co.Base}/audit-logs"))["items"]!.AsArray().Single(a => S(a!, "action") == "tally.backup_imported")!;
        Assert.NotNull(audit["userId"]);

        // Numbers go on after it; a voucher can be reversed, since there is no document to cancel; a second import is refused.
        var reversal = await co.Admin.PostAsync($"{co.Base}/journals/{journals[^1]!["id"]}/reverse", new { reversalDate = "2026-05-04", reason = "Entered twice in Tally" });
        Assert.EndsWith("/000008", S(Ok(reversal), "number"));
        Assert.Contains("already has entries", S(Ok(await UploadAsync(co.Admin, co, "preview", file)), "blocked"));
        var again = await ImportAsync(co, file);
        Assert.Equal("Failed", S(again, "state"));
        Assert.Contains("already has entries", S(again, "error"));
    }

    [PgFact]
    public async Task Enters_nothing_when_the_import_cannot_be_finished()
    {
        var co = await fx.NewCompanyAsync();
        var late = new TallySample();
        late.Vouchers.Add(new(11, TallySample.JournalType, "3", new(2027, 4, 1), null, (TallySample.Rent, -10), (TallySample.Cash, 10)));
        Assert.Contains("No accounting period exists for 2027-04-01", S(Ok(await UploadAsync(co.Admin, co, "preview", late.Build())), "blocked"));
        Assert.Equal("Failed", S(await ImportAsync(co, late.Build()), "state"));

        // An item code in use for something else is found only after accounts and parties were entered.
        var units = Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray();
        (await co.Admin.PostAsync($"{co.Base}/items", new { code = "I33", name = "Something else", unitId = units[0]!["id"]!.GetValue<Guid>(), type = "Service", gstRate = 0 })).EnsureStatus(HttpStatusCode.Created);
        var failed = await ImportAsync(co, new TallySample().Build());
        Assert.Equal(("Failed", "An item with SKU I33 already exists."), (S(failed, "state"), S(failed, "error")));
        Assert.Empty(Ok(await co.Admin.GetAsync($"{co.Base}/customers"))["items"]!.AsArray());
        Assert.Empty(await BalancesAsync(co));
    }

    [PgFact]
    public async Task Uses_records_brought_over_earlier_and_needs_every_permission()
    {
        var co = await fx.NewCompanyAsync();
        (await co.Admin.PostAsync($"{co.Base}/customers", new { code = "C24", name = "Anbu Stores", paymentTermsDays = 10 })).EnsureStatus(HttpStatusCode.Created);
        var file = new TallySample().Build();

        var (accountant, _) = await co.UserAsync("Accountant");
        foreach (var to in new[] { "preview", "import" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(accountant, co, to, file)).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await UploadAsync(new Api(fx.Factory.CreateClient()), co, to, file)).Status);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync($"{co.Base}/tally-xml/backup/import")).Status);
        Assert.Equal("tally_backup.not_a_backup", (await UploadAsync(co.Admin, co, "preview", [1, 2, 3])).Code);
        Assert.Equal("None", S(Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/import")), "state"));

        Assert.Equal("Done", S(await ImportAsync(co, file), "state"));
        Assert.Equal(10, Ok(await co.Admin.GetAsync($"{co.Base}/customers"))["items"]!.AsArray().Single()!["paymentTermsDays"]!.GetValue<int>());
    }
}
