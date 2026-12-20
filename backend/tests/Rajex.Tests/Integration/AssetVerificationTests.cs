using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.10: physical verification of fixed assets (count sheet, results, completion, frozen afterwards).</summary>
[Collection("api")]
public class AssetVerificationTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }

    [PgFact]
    public async Task Count_sheet_snapshots_assets_records_results_and_freezes_on_completion()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (mgr, _) = await co.UserAsync("Asset manager");
        var (appr, _) = await co.UserAsync("Asset approver");
        var cat = OkBody(await mgr.PostAsync($"{co.Base}/asset-categories", new
        {
            code = "PLANT", name = "Plant", assetAccountId = co.Accounts["1210"], accumulatedDepreciationAccountId = co.Accounts["1220"],
            depreciationExpenseAccountId = co.Accounts["5600"], disposalGainAccountId = co.Accounts["4300"], disposalLossAccountId = co.Accounts["5800"],
            defaultMethod = "StraightLine", defaultUsefulLifeMonths = 60, defaultResidualPercent = 0m, taxOpeningWdv = 0m,
        }));
        async Task<Guid> Asset(string code, string location, decimal cost, bool capitalise = true)
        {
            var r = await mgr.PostAsync($"{co.Base}/assets", new { branchId = co.HeadOffice, categoryId = Id(cat), code, name = $"Asset {code}", location });
            r.EnsureStatus(HttpStatusCode.Created);
            if (capitalise)
            {
                var t = await mgr.PostAsync($"{co.Base}/assets/{Id(r.Body!)}/transactions", new { type = "Capitalisation", date = "2026-04-10", amount = cost, creditAccountId = co.Accounts["1121"] });
                t.EnsureStatus(HttpStatusCode.Created);
                OkBody(await appr.PostAsync($"{co.Base}/asset-transactions/{Id(t.Body!)}/approve", new { }));
            }
            return Id(r.Body!);
        }
        var lathe = await Asset("LATHE", "Shop floor", 100000);
        var press = await Asset("PRESS", "Shop floor", 50000);
        var laptop = await Asset("LAPTOP", "Office", 8000);
        await Asset("DRAFT", "Shop floor", 0, capitalise: false);   // not capitalised: not on the sheet

        Assert.Equal("asset_verification.empty", (await mgr.PostAsync($"{co.Base}/asset-verifications",
            new { branchId = co.HeadOffice, verificationDate = "2026-09-30", location = "Warehouse 9" })).Code);
        var created = await mgr.PostAsync($"{co.Base}/asset-verifications", new { branchId = co.HeadOffice, verificationDate = "2026-09-30", location = "shop floor" },
            new Dictionary<string, string> { ["Idempotency-Key"] = "av-1" });
        created.EnsureStatus(HttpStatusCode.Created);
        var v = created.Body!;
        Assert.StartsWith("AV", v["number"]!.GetValue<string>());
        var lines = v["lines"]!.AsArray();
        Assert.Equal(new[] { "LATHE", "PRESS" }, lines.Select(l => l!["assetCode"]!.GetValue<string>()).ToArray());
        Assert.Equal(100000m, lines[0]!["netBookValue"]!.GetValue<decimal>());
        // Replay returns the same sheet; a second open sheet for the branch is refused.
        Assert.Equal(Id(v), Id((await mgr.PostAsync($"{co.Base}/asset-verifications", new { branchId = co.HeadOffice, verificationDate = "2026-09-30", location = "shop floor" },
            new Dictionary<string, string> { ["Idempotency-Key"] = "av-1" })).Body!));
        Assert.Equal("asset_verification.open", (await mgr.PostAsync($"{co.Base}/asset-verifications", new { branchId = co.HeadOffice, verificationDate = "2026-09-30" })).Code);

        var url = $"{co.Base}/asset-verifications/{Id(v)}";
        Assert.Equal("asset_verification.condition", (await mgr.PutAsync($"{url}/results", new { lines = new[] { new { lineId = Id(lines[0]!), result = "Found" } } })).Code);
        OkBody(await mgr.PutAsync($"{url}/results", new { lines = new object[] { new { lineId = Id(lines[0]!), result = "Found", condition = "Damaged", foundLocation = "Tool room", remarks = "Bed cracked" } } }));
        Assert.Equal("asset_verification.pending", (await mgr.PostAsync($"{url}/complete")).Code);
        var after = OkBody(await mgr.PutAsync($"{url}/results", new { lines = new object[] { new { lineId = Id(lines[1]!), result = "NotFound", remarks = "Not traced" } } }));
        var s = after["summary"]!;
        Assert.Equal(0, s["pending"]!.GetValue<int>());
        Assert.Equal(1, s["notFound"]!.GetValue<int>());
        Assert.Equal(1, s["notGood"]!.GetValue<int>());
        Assert.Equal(1, s["locationMismatch"]!.GetValue<int>());
        Assert.Equal(50000m, s["notFoundNetBookValue"]!.GetValue<decimal>());

        Assert.Equal(HttpStatusCode.Forbidden, (await appr.PostAsync($"{url}/complete")).Status);   // assets.manage only
        var done = OkBody(await mgr.PostAsync($"{url}/complete"));
        Assert.Equal("Completed", done["status"]!.GetValue<string>());
        Assert.Equal("Completed", OkBody(await mgr.PostAsync($"{url}/complete"))["status"]!.GetValue<string>());  // repeat is harmless
        Assert.Equal("asset_verification.state", (await mgr.PutAsync($"{url}/results", new { lines = new object[] { new { lineId = Id(lines[1]!), result = "Found", condition = "Good" } } })).Code);
        Assert.Equal("asset_verification.state", (await mgr.PostAsync($"{url}/cancel", new { reason = "x" })).Code);

        // Nothing posted: the missing press is still on the books until a disposal or impairment is approved.
        var pressView = OkBody(await mgr.GetAsync($"{co.Base}/assets/{press}"));
        Assert.Equal("Capitalised", pressView["status"]!.GetValue<string>());
        Assert.Equal(50000m, pressView["cost"]!.GetValue<decimal>());

        // A new whole-branch sheet can start now; cancelling it needs a reason.
        var all = await mgr.PostAsync($"{co.Base}/asset-verifications", new { branchId = co.HeadOffice, verificationDate = "2026-10-31" });
        all.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(3, all.Body!["lines"]!.AsArray().Count);
        Assert.Contains(all.Body!["lines"]!.AsArray(), l => Id(l!) != Guid.Empty && l!["assetId"]!.GetValue<Guid>() == laptop);
        Assert.Equal(HttpStatusCode.BadRequest, (await mgr.PostAsync($"{co.Base}/asset-verifications/{Id(all.Body!)}/cancel", new { reason = "" })).Status);
        OkBody(await mgr.PostAsync($"{co.Base}/asset-verifications/{Id(all.Body!)}/cancel", new { reason = "Restart after audit" }));

        var list = OkBody(await appr.GetAsync($"{co.Base}/asset-verifications")).AsArray();
        Assert.Equal(2, list.Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync($"{co.Base}/asset-verifications")).Status);
        Assert.NotEqual(Guid.Empty, lathe);
    }
}
