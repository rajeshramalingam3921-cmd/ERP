using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P2.12: supplier statement reconciliation — bill-number and amount matching, explained difference, manual match, frozen once complete.</summary>
[Collection("api")]
public class VendorReconciliationTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private static async Task BillAsync(CompanyCtx co, Guid supplier, string number, string date, decimal amount)
    {
        var d = await co.Admin.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = number, invoiceDate = date, postingDate = date,
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Work", quantity = 1, rate = amount, gstRate = 18 } },
        });
        d.EnsureStatus(HttpStatusCode.Created);
        OkBody(await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(d.Body!)}/post"));
    }

    [PgFact]
    public async Task Statement_is_matched_and_the_difference_fully_explained()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = OkBody(await co.Admin.GetAsync(co.Base));
        OkBody(await co.Admin.PutAsync(co.Base, new { name = company["name"]!.GetValue<string>(), stateCode = "33", requireJournalApproval = false }));
        var s = await co.SupplierAsync();
        await BillAsync(co, s, "INV/0001", "2026-04-15", 1000);   // before the period: opening 1180
        await BillAsync(co, s, "INV/0002", "2026-05-05", 1000);   // 1180
        await BillAsync(co, s, "INV/0003", "2026-05-10", 2000);   // 2360
        await co.PostJournalAsync("2026-05-20", new("2110", 1180, 0, Supplier: s), new("1121", 0, 1180));   // payment
        await co.PostJournalAsync("2026-05-28", new("2110", 100, 0, Supplier: s), new("5200", 0, 100));     // our adjustment, not on their statement

        object Body(decimal balance) => new
        {
            supplierId = s, fromDate = "2026-05-01", toDate = "2026-05-31", statementBalance = balance,
            lines = new object[]
            {
                new { date = "2026-05-05", reference = "INV-0002", description = "Invoice", debit = 1180m, credit = 0m },
                new { date = "2026-05-10", reference = "inv 3", description = "Invoice", debit = 2400m, credit = 0m },
                new { date = "2026-05-21", reference = "RCPT 88", description = "Payment received", debit = 0m, credit = 1180m },
                new { date = "2026-05-25", reference = "INV-0004", description = "Invoice", debit = 500m, credit = 0m },
            },
        };
        Assert.Equal("vendor_recon.line", (await co.Admin.PostAsync($"{co.Base}/vendor-reconciliations", new
        {
            supplierId = s, fromDate = "2026-05-01", toDate = "2026-05-31", statementBalance = 0m,
            lines = new[] { new { date = "2026-05-05", reference = "x", description = "x", debit = 10m, credit = 10m } },
        })).Code);
        var created = await co.Admin.PostAsync($"{co.Base}/vendor-reconciliations", Body(4080m), new Dictionary<string, string> { ["Idempotency-Key"] = "vr-1" });
        created.EnsureStatus(HttpStatusCode.Created);
        var r = created.Body!;
        Assert.StartsWith("VR", r["number"]!.GetValue<string>());
        Assert.Equal(1180m, D(r, "ledgerOpening"));
        Assert.Equal(3440m, D(r, "ledgerClosing"));
        Assert.Equal(640m, D(r, "difference"));
        var lines = r["lines"]!.AsArray();
        Assert.Equal("Matched", lines[0]!["match"]!.GetValue<string>());          // by bill number
        Assert.Equal("AmountDifference", lines[1]!["match"]!.GetValue<string>()); // by bill number, 40 more on their side
        Assert.Equal(40m, D(lines[1]!, "difference"));
        Assert.Equal("Matched", lines[2]!["match"]!.GetValue<string>());          // payment by amount within a week
        Assert.Equal("OnlyInStatement", lines[3]!["match"]!.GetValue<string>());
        Assert.Equal(500m, D(r, "onlyInStatement"));
        Assert.Equal(-100m, D(r, "onlyInLedger"));
        Assert.Equal(40m, D(r, "amountDifferences"));
        Assert.Equal(0m, D(r, "unexplained"));
        var adjustment = Assert.Single(r["unmatchedLedger"]!.AsArray())!;
        Assert.Equal(100m, D(adjustment, "debit"));

        // A different opening on their side shows as unexplained.
        var url = $"{co.Base}/vendor-reconciliations/{Id(r)}";
        Assert.Equal(250m, D(OkBody(await co.Admin.PutAsync(url, Body(4330m))), "unexplained"));
        r = OkBody(await co.Admin.PutAsync(url, Body(4080m)));
        lines = r["lines"]!.AsArray();

        // Manual matching: sides must agree; a pinned line keeps its entry.
        var bill4 = Id(lines[3]!);
        Assert.Equal("vendor_recon.side", (await co.Admin.PutAsync($"{url}/lines/{bill4}/match", new { journalLineId = adjustment["journalLineId"]!.GetValue<Guid>() })).Code);
        var payment = Id(lines[2]!);
        var cleared = OkBody(await co.Admin.PutAsync($"{url}/lines/{payment}/match", new { journalLineId = (Guid?)null }));
        Assert.Equal("OnlyInStatement", cleared["lines"]![2]!["match"]!.GetValue<string>());
        var payEntry = cleared["unmatchedLedger"]!.AsArray().Single(e => D(e!, "debit") == 1180m)!["journalLineId"]!.GetValue<Guid>();
        var pinned = OkBody(await co.Admin.PutAsync($"{url}/lines/{payment}/match", new { journalLineId = payEntry }));
        Assert.True(pinned["lines"]![2]!["manualMatch"]!.GetValue<bool>());
        Assert.Equal(0m, D(pinned, "unexplained"));

        // Permissions: viewers can read; only those who post bills can reconcile.
        var viewer = (await co.UserAsync("Viewer")).Api;
        OkBody(await viewer.GetAsync(url));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{url}/complete")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync($"{co.Base}/vendor-reconciliations")).Status);

        Assert.Equal("Completed", OkBody(await co.Admin.PostAsync($"{url}/complete"))["status"]!.GetValue<string>());
        Assert.Equal("vendor_recon.state", (await co.Admin.PutAsync(url, Body(1m))).Code);
        Assert.Equal("vendor_recon.state", (await co.Admin.PostAsync($"{url}/cancel")).Code);
        Assert.Single(OkBody(await co.Admin.GetAsync($"{co.Base}/vendor-reconciliations?supplierId={s}")).AsArray());
    }
}
