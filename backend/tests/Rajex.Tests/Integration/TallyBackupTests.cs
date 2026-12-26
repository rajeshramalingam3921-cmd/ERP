using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;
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

    // ── Undoing an import ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every row of the company in every table as a fingerprint, without the audit log, which keeps what happened, and the number series.</summary>
    private async Task<Dictionary<string, string>> ContentAsync(CompanyCtx co)
    {
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var rows = await db.Database.SqlQueryRaw<string>("""
            SELECT c.table_name || ' ' || (xpath('/row/h/text()', query_to_xml(format(
                'SELECT count(*) || '' '' || md5(coalesce(string_agg(x::text, '''' ORDER BY x::text), '''')) AS h FROM %I x WHERE company_id = %L', c.table_name, {0}), false, true, '')))[1]::text AS "Value"
            FROM information_schema.columns c JOIN information_schema.tables t USING (table_schema, table_name)
            WHERE c.table_schema = 'public' AND t.table_type = 'BASE TABLE' AND c.column_name = 'company_id' AND c.table_name NOT IN ('audit_logs', 'document_sequences', 'notifications')
            """, co.Id).ToListAsync();
        return rows.ToDictionary(r => r[..r.IndexOf(' ')], r => r[(r.IndexOf(' ') + 1)..]);
    }

    private static Task<ApiResult> UndoAsync(Api api, CompanyCtx co, string code) => api.PostAsync($"{co.Base}/tally-xml/backup/undo", new { confirm = code });
    private static async Task<string> CodeAsync(CompanyCtx co) => S(Ok(await co.Admin.GetAsync(co.Base)), "code");

    [PgFact]
    public async Task Undoes_an_import_as_if_it_had_not_been_made()
    {
        var co = await fx.NewCompanyAsync();
        var code = await CodeAsync(co);
        // Brought over by hand before: the import uses it, so undoing the import leaves it.
        (await co.Admin.PostAsync($"{co.Base}/customers", new { code = "C24", name = "Anbu Stores", paymentTermsDays = 10 })).EnsureStatus(HttpStatusCode.Created);
        var before = await ContentAsync(co);
        Assert.Equal(HttpStatusCode.NoContent, (await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/undo")).Status);
        Assert.Equal("tally_backup.nothing_to_undo", (await UndoAsync(co.Admin, co, code)).Code);

        var file = new TallySample().Build();
        Assert.Equal("Done", S(await ImportAsync(co, file), "state"));
        Assert.NotEqual(before["journals"], (await ContentAsync(co))["journals"]);

        // A voucher reversed and a supplier corrected since then belong to the import and go with it.
        var journals = Ok(await co.Admin.GetAsync($"{co.Base}/journals?pageSize=50"))["items"]!.AsArray();
        Ok(await co.Admin.PostAsync($"{co.Base}/journals/{journals[0]!["id"]}/reverse", new { reversalDate = "2026-05-04", reason = "Entered twice in Tally" }));
        var supplier = Ok(await co.Admin.GetAsync($"{co.Base}/suppliers"))["items"]!.AsArray().Single()!;
        (await co.Admin.PutAsync($"{co.Base}/suppliers/{supplier["id"]}", new { code = S(supplier, "code"), name = "Bharat Rice Mill", paymentTermsDays = 7 })).EnsureOk();

        var p = Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/undo"));
        Assert.Null(p["blocked"]);
        Assert.Equal((8, 0, 1, 1), (p["journals"]!.GetValue<int>(), p["customers"]!.GetValue<int>(), p["suppliers"]!.GetValue<int>(), p["changed"]!.GetValue<int>()));

        var (accountant, _) = await co.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.GetAsync($"{co.Base}/tally-xml/backup/undo")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await UndoAsync(accountant, co, code)).Status);
        Assert.Equal("tally_backup.confirm", (await UndoAsync(co.Admin, co, "yes")).Code);
        Assert.NotEmpty(await BalancesAsync(co));

        var r = Ok(await UndoAsync(co.Admin, co, $" {code.ToLowerInvariant()} "));
        Assert.Equal((8, 0, 1), (r["journals"]!.GetValue<int>(), r["customers"]!.GetValue<int>(), r["suppliers"]!.GetValue<int>()));
        var after = await ContentAsync(co);
        before.Remove("user_company_roles"); after.Remove("user_company_roles");       // the accountant of this test
        Assert.Equal(before, after);
        Assert.Equal("None", S(Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/import")), "state"));
        Assert.Equal("tally_backup.nothing_to_undo", (await UndoAsync(co.Admin, co, code)).Code);
        Assert.Contains(Ok(await co.Admin.GetAsync($"{co.Base}/audit-logs"))["items"]!.AsArray(), a => S(a!, "action") == "tally.import_undone" && a!["userId"] is not null);

        // The company can take a backup again, with the same numbers.
        Assert.Equal("Done", S(await ImportAsync(co, file), "state"));
        Assert.EndsWith("/000007", Ok(await co.Admin.GetAsync($"{co.Base}/journals?pageSize=50"))["items"]!.AsArray().Max(j => S(j!, "number")));
        Assert.Equal(7, Ok(await UndoAsync(co.Admin, co, code))["journals"]!.GetValue<int>());
    }

    [PgFact]
    public async Task Does_not_undo_an_import_once_other_work_builds_on_it()
    {
        var co = await fx.NewCompanyAsync();
        var code = await CodeAsync(co);
        Assert.Equal("Done", S(await ImportAsync(co, new TallySample().Build()), "state"));
        var imported = await ContentAsync(co);

        // An account of the user's own under an imported group.
        var group = Ok(await co.Admin.GetAsync($"{co.Base}/accounts")).AsArray().First(a => a!["isGroup"]!.GetValue<bool>() && S(a, "code").StartsWith('G'))!;
        var own = Ok(await co.Admin.PostAsync($"{co.Base}/accounts", new { code = "X1", name = "Own", type = S(group, "type"), subtype = "None", parentId = group["id"]!.GetValue<Guid>(), isGroup = false }));
        var used = await UndoAsync(co.Admin, co, code);
        Assert.Equal(("tally_backup.in_use", true), (used.Code, S(used.Body!, "title").EndsWith(": ACCOUNTS.")));
        Assert.EndsWith(": ACCOUNTS.", S(Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/undo")), "blocked"));
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM accounts WHERE id = {own["id"]!.GetValue<Guid>()}");
        }

        // A closed month.
        var april = Ok(await co.Admin.GetAsync($"{co.Base}/financial-years")).AsArray().SelectMany(y => y!["periods"]!.AsArray()).Single(x => S(x!, "startDate") == "2026-04-01")!["id"];
        Ok(await co.Admin.PostAsync($"{co.Base}/periods/{april}/close"));
        Assert.Contains("is closed", S(Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/undo")), "blocked"));
        Assert.Equal("period.closed", (await UndoAsync(co.Admin, co, code)).Code);
        Ok(await co.Admin.PostAsync($"{co.Base}/periods/{april}/reopen", new { reason = "Test" }));

        // An entry of the user's own.
        await co.PostJournalAsync("2026-05-05", [new("1110", 5, 0), new("3100", 0, 5)]);
        Assert.Contains("other entries since the import", S(Ok(await co.Admin.GetAsync($"{co.Base}/tally-xml/backup/undo")), "blocked"));
        Assert.Equal("tally_backup.other_entries", (await UndoAsync(co.Admin, co, code)).Code);

        var now = await ContentAsync(co);
        foreach (var table in new[] { "accounts", "customers", "suppliers", "items", "units" }) Assert.Equal(imported[table], now[table]);
        Assert.StartsWith("8 ", now["journals"]);
    }

    [PgFact]
    public async Task The_database_lets_only_imported_journals_of_the_named_company_go()
    {
        var co = await fx.NewCompanyAsync();
        Assert.Equal("Done", S(await ImportAsync(co, new TallySample().Build()), "state"));
        await co.PostJournalAsync("2026-05-05", [new("1110", 5, 0), new("3100", 0, 5)]);

        async Task<int> DeleteAsync(string named, string table, string source)
        {
            using var scope = fx.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('rajex.undo_tally_import', {named}, true)");
            return table == "lines"
                ? await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM journal_lines l USING journals j WHERE j.id = l.journal_id AND j.company_id = {co.Id} AND j.source_type = {source}")
                : await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM journals WHERE company_id = {co.Id} AND source_type = {source}");
        }
        foreach (var table in new[] { "lines", "journals" })
        {
            foreach (var (named, source) in new[] { ("", "TallyImport"), (Guid.NewGuid().ToString(), "TallyImport"), (co.Id.ToString(), "ManualJournal") })
                Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => DeleteAsync(named, table, source))).MessageText);
        }
        Assert.True(await DeleteAsync(co.Id.ToString(), "lines", "TallyImport") > 0);      // rolled back with the scope
    }
}
