using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Enterprise upgrade, Phase 6: module switches, system health and the business assistant.</summary>
[Collection("api")]
public class EnterpriseP6Tests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { if ((int)r.Status >= 300) Assert.Fail($"{r.Status} {r.Body}"); return r.Body!; }

    [Fact]
    public async Task Switched_off_modules_are_refused_by_the_api_and_come_back_when_switched_on()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var viewer = (await co.UserAsync("Viewer")).Api;
        var mods = Ok(await viewer.GetAsync($"{co.Base}/modules")).AsArray();
        Assert.All(mods, m => Assert.True(m!["enabled"]!.GetValue<bool>()));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{co.Base}/modules", new { disabled = new[] { "TM" } })).Status);
        Assert.Equal("modules.unknown", (await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "FI" } })).Code);

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "tm", "CRM" } }));
        Assert.Equal("TM,CRM", S(Ok(await co.Admin.GetAsync(co.Base)), "disabledModules"));
        foreach (var url in new[] { "transport/carriers", "crm/tickets", "service-contracts" })
        {
            var r = await co.Admin.GetAsync($"{co.Base}/{url}");
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("module.disabled", r.Code);
        }
        // Core and other modules are untouched; the same holds for writes.
        Ok(await co.Admin.GetAsync($"{co.Base}/items"));
        Ok(await co.Admin.GetAsync($"{co.Base}/engineering-changes"));
        Assert.Equal("module.disabled", (await co.Admin.PostAsync($"{co.Base}/transport/carriers", new { code = "X", name = "X", mode = "Road" })).Code);

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        Ok(await co.Admin.GetAsync($"{co.Base}/transport/carriers"));

        // MOD-1: nested report routes and standard-costs follow their owning module switch.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP", "QM" } }));
        foreach (var url in new[]
        {
            "standard-costs",
            "reports/production-yield?from=2026-01-01&to=2026-12-31",
            $"reports/batch-genealogy?itemId={Guid.NewGuid()}&batchNo=B1",
            "reports/rejection-rate?from=2026-01-01&to=2026-12-31",
        })
        {
            var r = await co.Admin.GetAsync($"{co.Base}/{url}");
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("module.disabled", r.Code);
        }
        // Material reservations stay available when PP is off because PM work orders also use them.
        Ok(await co.Admin.GetAsync($"{co.Base}/material-reservations"));
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
    }

    [Fact]
    public async Task System_health_reports_database_migrations_guards_and_an_honest_backup_status()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var viewer = (await co.UserAsync("Viewer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/system/health")).Status);
        var h = Ok(await co.Admin.GetAsync($"{co.Base}/system/health"));
        var db = h["database"]!;
        Assert.True(db["connected"]!.GetValue<bool>());
        Assert.Empty(db["pendingMigrations"]!.AsArray());
        Assert.True(db["appliedMigrations"]!.GetValue<int>() > 40);
        Assert.Matches(@"^\d{14}_\w+$", S(db, "lastMigration")); // the newest applied migration id, whichever it is
        Assert.True(db["integrityGuards"]!.GetValue<int>() > 20);
        Assert.NotEmpty(h["checks"]!.AsArray());
        // The test server has no backup status file mounted, so the status is unknown rather than guessed.
        Assert.Equal("Unknown", S(h["backup"]!, "status"));
        Assert.Equal("Unknown", S(h["backup"]!, "restoreDrillStatus"));
        Assert.Equal("Unknown", S(h["backup"]!, "offsiteCopyStatus"));
        Assert.DoesNotContain("Password", h.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(h["serverDetails"]!.GetValue<bool>());

        // A company administrator who is not a system administrator sees the status, not the shared server's details.
        var companyAdmin = (await co.UserAsync("Administrator")).Api;
        var limited = Ok(await companyAdmin.GetAsync($"{co.Base}/system/health"));
        Assert.False(limited["serverDetails"]!.GetValue<bool>());
        Assert.Equal("hidden", S(limited, "environment"));
        Assert.Null(limited["database"]!["size"]);
        Assert.Null(limited["database"]!["serverVersion"]);
        Assert.Null(limited["database"]!["lastMigration"]);
        Assert.True(limited["database"]!["connected"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Assistant_answers_within_permissions_and_only_drafts_a_requisition()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var a = co.Admin;
        var store = (await co.UserAsync("Storekeeper")).Api;
        var nos = Id(Ok(await a.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        Ok(await a.PostAsync($"{co.Base}/items", new { code = "BRG", name = "Bearing", unitId = nos, type = "Stock", hsnCode = "8482", gstRate = 18m,
            reorderLevel = 10m, reorderQuantity = 25m, purchaseRate = 120m }));
        var ask = $"{co.Base}/assistant/ask";

        var low = Ok(await a.PostAsync(ask, new { question = "Which items are LOW on stock?" }));
        Assert.Equal("low_stock", S(low, "intent"));
        Assert.Contains(low["rows"]!.AsArray(), r => S(r!, "label").StartsWith("BRG"));
        Assert.Equal("draft-requisition", S(low["actions"]![0]!, "id"));

        // The storekeeper sees stock but not receivables, and cannot purchase.
        var denied = Ok(await store.PostAsync(ask, new { question = "which customers are overdue" }));
        Assert.True(denied["denied"]!.GetValue<bool>());
        Assert.Empty(denied["facts"]!.AsArray());
        Assert.Empty(Ok(await store.PostAsync(ask, new { question = "low stock" }))["actions"]!.AsArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await store.PostAsync($"{co.Base}/assistant/actions/draft-requisition", new { branchId = co.HeadOffice })).Status);

        Assert.Equal("unknown", S(Ok(await a.PostAsync(ask, new { question = "write me a poem" })), "intent"));
        Assert.Equal("approvals", S(Ok(await a.PostAsync(ask, new { question = "what is waiting for my approval?" })), "intent"));
        Assert.Equal("receivables", S(Ok(await a.PostAsync(ask, new { question = "overdue receivables" })), "intent"));

        Ok(await a.PutAsync($"{co.Base}/modules", new { disabled = new[] { "CRM" } }));
        Assert.True(Ok(await a.PostAsync(ask, new { question = "AMC contracts expiring" }))["denied"]!.GetValue<bool>());
        Assert.False(Ok(await a.GetAsync($"{co.Base}/assistant/topics")).AsArray().Single(t => S(t!, "intent") == "contracts")!["available"]!.GetValue<bool>());

        var headers = new Dictionary<string, string> { ["Idempotency-Key"] = "assist-1" };
        var req = Ok(await a.SendAsync(HttpMethod.Post, $"{co.Base}/assistant/actions/draft-requisition", new { branchId = co.HeadOffice }, headers));
        Assert.Equal("Draft", S(req, "status"));
        var line = req["lines"]![0]!;
        Assert.Equal(25m, line["quantity"]!.GetValue<decimal>());
        Assert.Equal(120m, line["estimatedRate"]!.GetValue<decimal>());
        Assert.Equal(Id(req), Id(Ok(await a.SendAsync(HttpMethod.Post, $"{co.Base}/assistant/actions/draft-requisition", new { branchId = co.HeadOffice }, headers))));

        // Only the topic is audited, never the question text.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT string_agg(data::text, ' ') FROM audit_logs WHERE company_id = @c AND action = 'assistant.asked'", conn);
        cmd.Parameters.AddWithValue("c", co.Id);
        var data = (string)(await cmd.ExecuteScalarAsync())!;
        Assert.Contains("low_stock", data);
        Assert.DoesNotContain("poem", data);
    }
}
