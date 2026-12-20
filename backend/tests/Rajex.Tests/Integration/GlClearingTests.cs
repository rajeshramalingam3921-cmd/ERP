using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>P2.14: open-item clearing of balance-sheet ledgers.</summary>
[Collection("api")]
public class GlClearingTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task PostRefAsync(CompanyCtx co, string date, string reference, params (string Acc, decimal Dr, decimal Cr)[] lines)
    {
        var j = CreatedBody(await co.Admin.PostAsync($"{co.Base}/journals", new
        {
            branchId = co.HeadOffice, journalDate = date, narration = $"Entry {reference}", reference, type = "Manual",
            lines = lines.Select(l => new { accountId = co.Accounts[l.Acc], debit = l.Dr, credit = l.Cr }),
        }));
        OkBody(await co.Admin.PostAsync($"{co.Base}/journals/{Id(j)}/post"));
    }

    [PgFact]
    public async Task Open_items_clear_to_zero_and_explain_the_balance()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var adv = co.Accounts["1150"];
        // Advance of 10,000 settled by two bills (6,000 + 4,000) under one reference; an unrelated 2,500 pair; a 700 advance still open.
        await PostRefAsync(co, "2026-04-05", "ADV-17", ("1150", 10000m, 0m), ("1110", 0m, 10000m));
        await PostRefAsync(co, "2026-04-20", "adv 17", ("5600", 6000m, 0m), ("1150", 0m, 6000m));
        await PostRefAsync(co, "2026-05-02", "ADV/17", ("5600", 4000m, 0m), ("1150", 0m, 4000m));
        await PostRefAsync(co, "2026-05-10", "D1", ("1150", 2500m, 0m), ("1110", 0m, 2500m));
        await PostRefAsync(co, "2026-05-15", "C1", ("1110", 2500m, 0m), ("1150", 0m, 2500m));
        await PostRefAsync(co, "2026-06-01", "ADV-18", ("1150", 700m, 0m), ("1110", 0m, 700m));

        var url = $"{co.Base}/gl-clearings";
        var open = OkBody(await co.Admin.GetAsync($"{url}/open-items?accountId={adv}&asOf=2026-06-30"));
        Assert.Equal(700m, D(open, "balance"));
        Assert.Equal(6, open["items"]!.AsArray().Count);
        Assert.Equal(700m, D(open, "openDebit") - D(open, "openCredit"));

        // Payables, bank and P&L ledgers are refused.
        Assert.Equal("gl_clearing.account_subledger", (await co.Admin.GetAsync($"{url}/open-items?accountId={co.Accounts["1121"]}&asOf=2026-06-30")).Code);
        Assert.Equal("gl_clearing.account_pnl", (await co.Admin.GetAsync($"{url}/open-items?accountId={co.Accounts["5600"]}&asOf=2026-06-30")).Code);

        var sug = OkBody(await co.Admin.GetAsync($"{url}/suggestions?accountId={adv}&asOf=2026-06-30")).AsArray();
        var byRef = sug.Single(s => S(s!, "basis") == "Reference")!;
        Assert.Equal(10000m, D(byRef, "amount"));
        Assert.Equal(3, byRef["journalLineIds"]!.AsArray().Count);
        var byAmt = sug.Single(s => S(s!, "basis") == "Amount")!;
        Assert.Equal(2500m, D(byAmt, "amount"));

        var viewer = (await co.UserAsync("Viewer")).Api;
        var ids = byRef["journalLineIds"]!.AsArray().Select(x => x!.GetValue<Guid>()).ToArray();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids })).Status);
        Assert.Equal("gl_clearing.unbalanced", (await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids.Take(2) })).Code);
        Assert.Equal("gl_clearing.date", (await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-04-30", journalLineIds = ids })).Code);
        Assert.Equal("gl_clearing.lines", (await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids.Take(1) })).Code);
        // A line from another account is refused.
        var cashLine = OkBody(await co.Admin.GetAsync($"{url}/open-items?accountId={co.Accounts["1110"]}&asOf=2026-06-30"))["items"]![0]!["journalLineId"]!.GetValue<Guid>();
        Assert.Equal("gl_clearing.line", (await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids.Append(cashLine) })).Code);

        var key = new Dictionary<string, string> { ["Idempotency-Key"] = $"glc-{Guid.NewGuid():N}" };
        var c1 = CreatedBody(await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids, notes = "Advance ADV-17 settled" }, key));
        Assert.Equal(10000m, D(c1, "amount"));
        Assert.StartsWith("GLC", S(c1, "number"));
        // A retry with the same key returns the same clearing; clearing the items again is refused.
        var replay = await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids }, key);
        Assert.Equal(Id(c1), Id(replay.Body!));
        Assert.Equal("gl_clearing.taken", (await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = ids })).Code);

        var pair = byAmt["journalLineIds"]!.AsArray().Select(x => x!.GetValue<Guid>()).ToArray();
        CreatedBody(await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-05-31", journalLineIds = pair }));

        open = OkBody(await co.Admin.GetAsync($"{url}/open-items?accountId={adv}&asOf=2026-06-30"));
        var item = open["items"]!.AsArray().Single()!;
        Assert.Equal(700m, D(item, "debit"));
        Assert.Equal(29, item["ageDays"]!.GetValue<int>());
        Assert.Equal(700m, D(open, "balance"));
        Assert.Equal(2, open["clearedCount"]!.GetValue<int>());
        // As of a date before the clearing, the items are still open.
        Assert.Equal(5, OkBody(await co.Admin.GetAsync($"{url}/open-items?accountId={adv}&asOf=2026-05-20"))["items"]!.AsArray().Count);
        Assert.Contains("ADV-18", await co.Admin.Http.GetStringAsync($"{url}/open-items?accountId={adv}&asOf=2026-06-30&format=csv"));

        // The database keeps a clearing frozen.
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE gl_clearings SET amount = 1 WHERE id = {0}", Id(c1)));
            Assert.Contains("ledger_integrity", ex.MessageText);
            ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE gl_clearing_lines SET active = false WHERE clearing_id = {0}", Id(c1)));
            Assert.Contains("ledger_integrity", ex.MessageText);
            ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM gl_clearings WHERE id = {0}", Id(c1)));
            Assert.Contains("ledger_integrity", ex.MessageText);
        }

        // Undoing the clearing (with a reason) opens its items again; it stays on record.
        Assert.Equal("validation", (await co.Admin.PostAsync($"{url}/{Id(c1)}/reverse", new { reason = "  " })).Code);
        var rev = OkBody(await co.Admin.PostAsync($"{url}/{Id(c1)}/reverse", new { reason = "Wrong bills" }));
        Assert.Equal("Reversed", S(rev, "status"));
        Assert.Equal(4, OkBody(await co.Admin.GetAsync($"{url}/open-items?accountId={adv}&asOf=2026-06-30"))["items"]!.AsArray().Count);
        CreatedBody(await co.Admin.PostAsync(url, new { accountId = adv, clearingDate = "2026-06-30", journalLineIds = ids }));
        Assert.Equal(3, OkBody(await viewer.GetAsync($"{url}?accountId={adv}")).AsArray().Count);
        var audit = OkBody(await co.Admin.GetAsync($"{co.Base}/audit-logs?entityId={Id(c1)}"));
        Assert.Contains("gl_clearing.reversed", audit.ToJsonString());
    }
}
