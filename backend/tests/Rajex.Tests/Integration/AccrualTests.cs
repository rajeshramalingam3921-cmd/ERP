using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.9: accrual journals that reverse on a set date through an accountant-run "due reversals" action.</summary>
[Collection("api")]
public class AccrualTests(ApiFixture fx)
{
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private static object Accrual(CompanyCtx co, string date, string? reverseOn, decimal amount, string type = "Manual") => new
    {
        branchId = co.HeadOffice, journalDate = date, narration = $"Rent accrual {date}", type, autoReverseOn = reverseOn,
        lines = new[] { new { accountId = co.Accounts["5400"], debit = amount, credit = 0m }, new { accountId = co.Accounts["2150"], debit = 0m, credit = amount } },
    };

    private static async Task<JsonNode> PostAsync(CompanyCtx co, object body)
    {
        var c = await co.Admin.PostAsync($"{co.Base}/journals", body);
        c.EnsureStatus(HttpStatusCode.Created);
        return OkBody(await co.Admin.PostAsync($"{co.Base}/journals/{c.Body!["id"]}/post"));
    }

    [PgFact]
    public async Task Due_accruals_reverse_on_their_own_date_and_a_closed_period_fails_only_that_one()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        Assert.Equal("journal.auto_reverse_date", (await co.Admin.PostAsync($"{co.Base}/journals", Accrual(co, "2026-05-31", "2026-05-31", 1))).Code);
        Assert.Equal("journal.auto_reverse_type", (await co.Admin.PostAsync($"{co.Base}/journals", Accrual(co, "2026-04-01", "2026-05-01", 1, "Opening"))).Code);

        var may = await PostAsync(co, Accrual(co, "2026-05-31", "2026-06-01", 10000));
        Assert.Equal("2026-06-01", may["autoReverseOn"]!.GetValue<string>());
        var june = await PostAsync(co, Accrual(co, "2026-06-30", "2026-07-01", 12000));
        await co.PostJournalAsync("2026-06-15", new("5800", 50, 0), new("1110", 0, 50));   // an ordinary journal is never listed

        var pending = OkBody(await co.Admin.GetAsync($"{co.Base}/journals/auto-reversals?asOf=2026-06-15")).AsArray();
        Assert.Equal(2, pending.Count);
        Assert.True(pending[0]!["due"]!.GetValue<bool>());
        Assert.False(pending[1]!["due"]!.GetValue<bool>());

        // July is closed: the June accrual cannot reverse yet, the May one still does.
        var fy = OkBody(await co.Admin.GetAsync($"{co.Base}/financial-years")).AsArray()[0]!;
        var july = fy["periods"]!.AsArray().First(p => p!["name"]!.GetValue<string>() == "Jul 2026")!["id"]!.GetValue<Guid>();
        OkBody(await co.Admin.PostAsync($"{co.Base}/periods/{july}/close"));
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Viewer")).Api.PostAsync($"{co.Base}/journals/auto-reversals/run", new { asOf = "2026-07-05" })).Status);
        Assert.Equal("journal.auto_reverse_future", (await co.Admin.PostAsync($"{co.Base}/journals/auto-reversals/run", new { asOf = "2099-01-01" })).Code);
        var run = OkBody(await co.Admin.PostAsync($"{co.Base}/journals/auto-reversals/run", new { asOf = "2026-07-05" }));
        var done = Assert.Single(run["reversed"]!.AsArray())!;
        Assert.Equal(may["id"]!.GetValue<Guid>(), done["journalId"]!.GetValue<Guid>());
        Assert.Equal("2026-06-01", done["reversalDate"]!.GetValue<string>());
        var failed = Assert.Single(run["failed"]!.AsArray())!;
        Assert.Equal(june["id"]!.GetValue<Guid>(), failed["journalId"]!.GetValue<Guid>());
        Assert.Equal("period.closed", failed["code"]!.GetValue<string>());
        var reversal = OkBody(await co.Admin.GetAsync($"{co.Base}/journals/{done["reversalId"]}"));
        Assert.Equal("Reversal", reversal["type"]!.GetValue<string>());
        Assert.Equal(10000m, reversal["lines"]!.AsArray().Single(l => l!["accountCode"]!.GetValue<string>() == "2150")!["debit"]!.GetValue<decimal>());
        Assert.Equal("Reversed", OkBody(await co.Admin.GetAsync($"{co.Base}/journals/{may["id"]}"))["status"]!.GetValue<string>());

        // Reopen and run again: only the June accrual is left; a further run does nothing.
        OkBody(await co.Admin.PostAsync($"{co.Base}/periods/{july}/reopen"));
        run = OkBody(await co.Admin.PostAsync($"{co.Base}/journals/auto-reversals/run", new { asOf = "2026-07-05" }));
        Assert.Equal("2026-07-01", Assert.Single(run["reversed"]!.AsArray())!["reversalDate"]!.GetValue<string>());
        run = OkBody(await co.Admin.PostAsync($"{co.Base}/journals/auto-reversals/run", new { asOf = "2026-07-05" }));
        Assert.Empty(run["reversed"]!.AsArray());
        Assert.Empty(run["failed"]!.AsArray());
        Assert.Empty(OkBody(await co.Admin.GetAsync($"{co.Base}/journals/auto-reversals?asOf=2026-12-31")).AsArray());

        // The accrued liability is back to zero.
        var tb = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => r!["code"]!.GetValue<string>() == "2150");
        Assert.True(row is null || (row["closingDebit"]!.GetValue<decimal>() == 0 && row["closingCredit"]!.GetValue<decimal>() == 0));
    }
}
