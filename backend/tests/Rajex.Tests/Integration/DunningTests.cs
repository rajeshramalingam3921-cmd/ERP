using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>P2.3: dunning (payment reminders with escalating levels) and collection follow-up notes.</summary>
[Collection("api")]
public class DunningTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static int I(JsonNode n, string p) => n[p]!.GetValue<int>();

    private static async Task<Guid> PostedInvoiceAsync(CompanyCtx co, Guid customer, string date, decimal rate)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = date,
            lines = new[] { new { accountId = co.Accounts["4200"], description = "Machining", hsnCode = "998311", quantity = 1m, uom = "nos", rate, discountPercent = 0m, gstRate = 18m } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(r.Body!)}/post")).EnsureOk();
        return Id(r.Body!);
    }

    private static JsonNode Cand(JsonArray a, Guid customer) => a.First(x => x!["customerId"]!.GetValue<Guid>() == customer)!;

    [PgFact]
    public async Task Reminders_escalate_respect_interval_and_promises_and_are_issued_once()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (sales, _) = await co.UserAsync("Sales");
        var (viewer, _) = await co.UserAsync("Viewer");
        var c1 = await co.CustomerAsync(terms: 30);
        var c2 = await co.CustomerAsync(terms: 30);
        var inv1 = await PostedInvoiceAsync(co, c1, "2026-04-01", 10000m); // 11,800 due 1 May
        await PostedInvoiceAsync(co, c1, "2026-05-20", 1000m);            // due 19 Jun
        await PostedInvoiceAsync(co, c2, "2026-04-10", 5000m);            // 5,900 due 10 May

        string CandUrl(string asOf) => $"{co.Base}/dunning/candidates?asOf={asOf}&branchId={co.HeadOffice}";
        var cands = (await viewer.GetAsync(CandUrl("2026-06-01"))).Body!.AsArray();
        Assert.Equal(2, cands.Count);
        Assert.Equal(c1, cands[0]!["customerId"]!.GetValue<Guid>()); // most overdue first
        Assert.Equal(31, I(cands[0]!, "oldestDaysOverdue"));
        Assert.Equal(11800m, D(cands[0]!, "overdue"));
        Assert.Equal(1, I(cands[0]!, "nextLevel"));
        Assert.Equal("dunning.interval", (await viewer.GetAsync($"{co.Base}/dunning/candidates?asOf=2026-06-01&intervalDays=0")).Code);

        object Run(string date, params Guid[] ids) => new { branchId = co.HeadOffice, noticeDate = date, customerIds = ids };
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "dun-1" };
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/dunning/runs", Run("2026-06-01", c1, c2))).Status);
        var run = await sales.PostAsync($"{co.Base}/dunning/runs", Run("2026-06-01", c1, c2), key);
        run.EnsureOk();
        var issued = run.Body!["issued"]!.AsArray();
        Assert.True(issued.Count == 2, run.Body!.ToJsonString());
        Assert.All(issued, n => Assert.Equal(1, I(n!, "level")));
        var n1 = issued.First(n => n!["customerId"]!.GetValue<Guid>() == c1)!;
        Assert.Single(n1["lines"]!.AsArray()); // the June invoice is not yet due
        Assert.Equal(11800m, D(n1, "totalOverdue"));
        // Retrying the same run returns the same notices; a new run the same day issues nothing.
        var replay = await sales.PostAsync($"{co.Base}/dunning/runs", Run("2026-06-01", c1, c2), key);
        Assert.Equal(issued.Select(x => Id(x!)).OrderBy(x => x), replay.Body!["issued"]!.AsArray().Select(x => Id(x!)).OrderBy(x => x));
        var again = await sales.PostAsync($"{co.Base}/dunning/runs", Run("2026-06-01", c1, c2));
        Assert.Empty(again.Body!["issued"]!.AsArray());
        Assert.Equal(2, again.Body!["skipped"]!.AsArray().Count);
        var list = (await viewer.GetAsync($"{co.Base}/dunning/notices")).Body!;
        Assert.True(I(list, "total") == 2, list.ToJsonString());

        // Within the interval the customer is held back; after it, the level escalates.
        Assert.NotNull(Cand((await viewer.GetAsync(CandUrl("2026-06-05"))).Body!.AsArray(), c1)["blocked"]?.GetValue<string>());
        Assert.Equal(2, I(Cand((await viewer.GetAsync(CandUrl("2026-06-10"))).Body!.AsArray(), c1), "nextLevel"));

        // A promise to pay holds the customer back until the promised date.
        string NoteUrl(Guid c) => $"{co.Base}/dunning/customers/{c}/notes";
        Assert.Equal("collection.promise_amount", (await sales.PostAsync(NoteUrl(c2), new { noteDate = "2026-06-02", kind = "Promise", note = "Will pay", promiseDate = "2026-06-20" })).Code);
        Assert.Equal("collection.promise", (await sales.PostAsync(NoteUrl(c2), new { noteDate = "2026-06-02", kind = "Call", note = "Called", promiseDate = "2026-06-20" })).Code);
        Assert.Equal("collection.date", (await sales.PostAsync(NoteUrl(c2), new { noteDate = "2099-01-01", kind = "Call", note = "Called" })).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(NoteUrl(c2), new { noteDate = "2026-06-02", kind = "Call", note = "Called" })).Status);
        var promise = await sales.PostAsync(NoteUrl(c2), new { noteDate = "2026-06-02", kind = "Promise", note = "Accounts head promised", promiseDate = "2026-06-20", promiseAmount = 5900m });
        promise.EnsureStatus(HttpStatusCode.Created);
        Assert.Contains("Promised to pay", S(Cand((await viewer.GetAsync(CandUrl("2026-06-10"))).Body!.AsArray(), c2), "blocked"));

        var run2 = (await sales.PostAsync($"{co.Base}/dunning/runs", Run("2026-06-10", c1, c2))).Body!;
        var second = Assert.Single(run2["issued"]!.AsArray())!;
        Assert.Equal(2, I(second, "level"));
        Assert.Contains(run2["skipped"]!.AsArray(), s => s!.GetValue<string>().Contains("Promised to pay"));

        // The promise date passes with the invoice still unpaid: the promise is shown as broken.
        var view = (await viewer.GetAsync($"{co.Base}/dunning/customers/{c2}?asOf=2026-06-25")).Body!;
        Assert.Equal(5900m, D(view, "overdue"));
        Assert.True(view["notes"]![0]!["promiseBroken"]!.GetValue<bool>());
        Assert.Single(view["notices"]!.AsArray());

        // Cancel needs sales.approve and a reason; a cancelled level does not count for escalation.
        var nid = Id(second);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync($"{co.Base}/dunning/notices/{nid}/cancel", new { reason = "Sent by mistake" })).Status);
        var cancelled = await co.Admin.PostAsync($"{co.Base}/dunning/notices/{nid}/cancel", new { reason = "Sent by mistake" });
        cancelled.EnsureOk();
        Assert.Equal("Cancelled", S(cancelled.Body!, "status"));
        Assert.Equal(2, I(Cand((await viewer.GetAsync(CandUrl("2026-06-12"))).Body!.AsArray(), c1), "nextLevel"));
        Assert.Equal(11800m, D((await viewer.GetAsync($"{co.Base}/dunning/notices/{Id(n1)}")).Body!, "outstandingNow"));
        _ = inv1;

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        foreach (var sql in new[]
        {
            $"DELETE FROM collection_notes WHERE customer_id = '{c2}'",
            $"UPDATE dunning_notice_lines SET outstanding = 1 WHERE notice_id = '{Id(n1)}'",
            $"UPDATE dunning_notices SET level = 3 WHERE id = '{Id(n1)}'",
            $"DELETE FROM dunning_notices WHERE id = '{nid}'",
            $"UPDATE dunning_notices SET status = 'Issued' WHERE id = '{nid}'",
        })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            var err = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Contains("ledger_integrity", err.MessageText);
        }
    }
}
