using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>P2.18: a completed work order's outside cost and labour go to the ledger through a draft journal that a person approves.</summary>
[Collection("api")]
public class MaintenanceCostTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0m : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task Outside_cost_and_labour_are_booked_by_an_approved_journal_once_per_work_order()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var accountant = (await co.UserAsync("Accountant")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var p = $"{co.Base}/maintenance";
        var press = Id(OkBody(await mnt.PostAsync($"{p}/equipment", new { code = "PRESS", name = "Power press", branchId = co.HeadOffice, criticality = "High" })));
        var wo = Id(CreatedBody(await mnt.PostAsync($"{p}/work-orders", new { equipmentId = press, type = "Corrective", priority = "High", description = "Hydraulic leak", plannedDate = "2026-06-10" })));
        object Body(decimal? rate = 250m, bool outside = true, Guid? expense = null, Guid? outsideCredit = null, string date = "2026-06-12") => new
        {
            journalDate = date, expenseAccountId = expense ?? co.Accounts["5200"], costCentreId = (Guid?)null, includeOutsideCost = outside,
            outsideCreditAccountId = outsideCredit ?? co.Accounts["2150"], labourRate = rate, labourCreditAccountId = co.Accounts["2150"],
        };
        var url = $"{p}/work-orders/{wo}/cost-journal";

        // Only a completed work order.
        Assert.Equal("maintenance_cost.state", (await accountant.PostAsync(url, Body())).Code);
        OkBody(await mnt.PostAsync($"{p}/work-orders/{wo}/start"));
        OkBody(await mnt.PostAsync($"{p}/work-orders/{wo}/complete", new { completedDate = "2026-06-11", downtimeMinutes = 90m, labourHours = 3.5m, partsCost = 1200m, workDone = "Seal replaced" }));

        // Permissions and validation.
        Assert.Equal(HttpStatusCode.Forbidden, (await mnt.PostAsync(url, Body())).Status); // no journal.create
        Assert.Equal("maintenance_cost.date", (await accountant.PostAsync(url, Body(date: "2026-06-10"))).Code);
        Assert.Equal("maintenance_cost.expense_account", (await accountant.PostAsync(url, Body(expense: co.Accounts["2150"]))).Code);
        Assert.Equal("maintenance_cost.credit_account", (await accountant.PostAsync(url, Body(outsideCredit: co.Accounts["2110"]))).Code); // payables control
        Assert.Equal("maintenance_cost.credit_account", (await accountant.PostAsync(url, Body(outsideCredit: co.Accounts["1121"]))).Code); // bank
        Assert.Equal("maintenance_cost.nothing", (await accountant.PostAsync(url, Body(rate: 0m, outside: false))).Code);

        // Listed as open for the accountant.
        var list = OkBody(await accountant.GetAsync($"{p}/costs?from=2026-06-01&to=2026-06-30&openOnly=true"));
        var row = list["rows"]!.AsArray().Single()!;
        Assert.Equal((1200m, 3.5m), (D(row, "outsideCost"), D(row, "labourHours")));
        Assert.True(row["open"]!.GetValue<bool>());

        // 1200 outside + 3.5 h × 250 = 875 labour → a draft journal of 2075; retry with the same key returns it.
        var key = Guid.NewGuid().ToString();
        var first = await accountant.PostAsync(url, Body(), new Dictionary<string, string> { ["Idempotency-Key"] = key });
        first.EnsureStatus(HttpStatusCode.Created);
        var jid = first.Body!["journalId"]!.GetValue<Guid>();
        Assert.Equal(2075m, D(first.Body!, "amount"));
        Assert.Equal("Draft", S(first.Body!, "status"));
        var replay = await accountant.PostAsync(url, Body(), new Dictionary<string, string> { ["Idempotency-Key"] = key });
        replay.EnsureOk();
        Assert.Equal(jid, replay.Body!["journalId"]!.GetValue<Guid>());
        Assert.Equal("maintenance_cost.exists", (await accountant.PostAsync(url, Body())).Code);
        var j = OkBody(await accountant.GetAsync($"{co.Base}/journals/{jid}"));
        Assert.Equal(4, j["lines"]!.AsArray().Count);
        Assert.Contains("work order", S(j, "narration"));

        // Nothing reaches the ledger until a second person approves.
        Assert.Equal(0m, await BalanceAsync(co, "5200"));
        Assert.Equal("PendingApproval", S(OkBody(await accountant.PostAsync($"{co.Base}/journals/{jid}/submit")), "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PostAsync($"{co.Base}/journals/{jid}/approve")).Status);
        Assert.Equal("Posted", S(OkBody(await approver.PostAsync($"{co.Base}/journals/{jid}/approve")), "status"));
        Assert.Equal(2075m, await BalanceAsync(co, "5200"));
        Assert.Equal(-2075m, await BalanceAsync(co, "2150"));
        var settled = OkBody(await accountant.GetAsync($"{p}/costs?from=2026-06-01&to=2026-06-30"))["rows"]!.AsArray().Single()!;
        Assert.Equal("Posted", S(settled, "journalStatus"));
        Assert.False(settled["open"]!.GetValue<bool>());
        Assert.Empty(OkBody(await accountant.GetAsync($"{p}/costs?from=2026-06-01&to=2026-06-30&openOnly=true"))["rows"]!.AsArray());

        // Once the journal is reversed, the order can be booked again (labour only this time).
        OkBody(await approver.PostAsync($"{co.Base}/journals/{jid}/reverse", new { reversalDate = "2026-06-13", reason = "Outside cost came on a supplier invoice" }));
        var again = await accountant.PostAsync(url, Body(outside: false, date: "2026-06-13"));
        again.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(875m, D(again.Body!, "amount"));

        // The completed work order itself stays frozen apart from the journal link.
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE maintenance_work_orders SET parts_cost = 1 WHERE id = {0}", wo));
        Assert.Contains("ledger_integrity", ex.MessageText);
        ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM maintenance_work_orders WHERE id = {0}", wo));
        Assert.Contains("ledger_integrity", ex.MessageText);
    }
}
