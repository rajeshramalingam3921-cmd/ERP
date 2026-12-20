using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>P2.4: amendments of approved purchase orders, with versions, maker-checker approval and database enforcement.</summary>
[Collection("api")]
public class PoAmendmentTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    [PgFact]
    public async Task Approved_order_is_amended_only_through_an_approved_amendment_and_never_below_receipts()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (purchaser, _) = await co.UserAsync("Purchaser");
        var (approver, _) = await co.UserAsync("Approver");
        var (store, _) = await co.UserAsync("Storekeeper");
        var (viewer, _) = await co.UserAsync("Viewer");
        var supplier = await co.SupplierAsync();

        var r = await purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01", expectedDate = "2026-05-15",
            lines = new[]
            {
                new { description = "Castings", accountId = co.Accounts["5200"], quantity = 10m, uom = "nos", rate = 100m, gstRate = 18m },
                new { description = "Machining", accountId = co.Accounts["5200"], quantity = 5m, uom = "nos", rate = 200m, gstRate = 18m },
            },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var poId = Id(r.Body!);
        (await purchaser.PostAsync($"{co.Base}/purchase-orders/{poId}/submit")).EnsureOk();
        var po = (await approver.PostAsync($"{co.Base}/purchase-orders/{poId}/approve")).Body!;
        Assert.Equal(2360m, D(po, "totalAmount"));
        var l1 = Id(po["lines"]![0]!);
        var l2 = Id(po["lines"]![1]!);

        // Receive 4 of line 1.
        var grn = await store.PostAsync($"{co.Base}/goods-receipts", new { purchaseOrderId = poId, receiptDate = "2026-05-05", supplierDeliveryNote = "DC-1",
            lines = new[] { new { purchaseOrderLineId = l1, quantity = 4m } } });
        grn.EnsureStatus(HttpStatusCode.Created);
        (await store.PostAsync($"{co.Base}/goods-receipts/{Id(grn.Body!)}/post")).EnsureOk();

        string Url(string s = "") => $"{co.Base}/purchase-orders/{poId}/amendments{s}";
        object Body(object[]? lines = null, object[]? newLines = null, string reason = "Supplier revised quote", string? expected = "2026-05-25") =>
            new { reason, expectedDate = expected, terms = "Delivery at works", lines, newLines };

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(Url(), Body([new { lineId = l2, quantity = 6m, rate = 200m }]))).Status);
        Assert.Equal("po_amend.below_received", (await purchaser.PostAsync(Url(), Body([new { lineId = l1, quantity = 3m, rate = 100m }]))).Code);
        Assert.Equal("po_amend.rate_received", (await purchaser.PostAsync(Url(), Body([new { lineId = l1, quantity = 10m, rate = 90m }]))).Code);
        Assert.Equal("po_amend.expected_date", (await purchaser.PostAsync(Url(), Body([new { lineId = l2, quantity = 6m, rate = 200m }], expected: "2026-04-01"))).Code);

        // Lower line 1 to what was received + 2, re-rate line 2 and add a line.
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = "poa-1" };
        var req = await purchaser.PostAsync(Url(), Body([new { lineId = l1, quantity = 6m, rate = 100m }, new { lineId = l2, quantity = 5m, rate = 180m }],
            [new { description = "Fixtures", accountId = co.Accounts["5200"], quantity = 2m, uom = "nos", rate = 500m, gstRate = 18m }]), key);
        req.EnsureStatus(HttpStatusCode.Created);
        var a = req.Body!;
        Assert.Equal("PendingApproval", S(a, "status"));
        Assert.Equal(1, a["amendmentNo"]!.GetValue<int>());
        Assert.Equal(2360m, D(a, "oldTotal"));
        Assert.Equal((600m + 900m + 1000m) * 1.18m, D(a, "newTotal"));
        var replay = await purchaser.PostAsync(Url(), Body([new { lineId = l1, quantity = 6m, rate = 100m }]), key);
        replay.EnsureOk();
        Assert.Equal(Id(a), Id(replay.Body!));
        Assert.Equal("po_amend.pending", (await purchaser.PostAsync(Url(), Body([new { lineId = l2, quantity = 7m, rate = 200m }]))).Code);
        var pendingPo = (await viewer.GetAsync($"{co.Base}/purchase-orders/{poId}")).Body!;
        Assert.True(pendingPo["amendmentPending"]!.GetValue<bool>());
        Assert.Equal(2360m, D(pendingPo, "totalAmount")); // unchanged until approved
        Assert.Equal("purchase_order.amendment_pending", (await approver.PostAsync($"{co.Base}/purchase-orders/{poId}/cancel")).Code);

        // The database refuses a change outside an approved amendment.
        await using (var conn = new NpgsqlConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            foreach (var sql in new[]
            {
                $"UPDATE purchase_order_lines SET quantity = 99 WHERE id = '{l2}'",
                $"UPDATE purchase_orders SET total_amount = 1 WHERE id = '{poId}'",
                $"UPDATE purchase_orders SET amendment_no = 5 WHERE id = '{poId}'",
                $"DELETE FROM purchase_order_amendments WHERE id = '{Id(a)}'",
            })
            {
                await using var cmd = new NpgsqlCommand(sql, conn);
                var err = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
                Assert.Contains("ledger_integrity", err.MessageText);
            }
        }

        // Maker cannot approve; the approver applies it.
        Assert.Equal(HttpStatusCode.Forbidden, (await purchaser.PostAsync(Url($"/{Id(a)}/approve"))).Status);
        var applied = await approver.PostAsync(Url($"/{Id(a)}/approve"));
        applied.EnsureOk();
        Assert.Equal("Applied", S(applied.Body!, "status"));
        var after = (await viewer.GetAsync($"{co.Base}/purchase-orders/{poId}")).Body!;
        Assert.Equal(1, after["amendmentNo"]!.GetValue<int>());
        Assert.False(after["amendmentPending"]!.GetValue<bool>());
        Assert.Equal(2950m, D(after, "totalAmount"));
        Assert.Equal("2026-05-25", S(after, "expectedDate"));
        Assert.Equal("Delivery at works", S(after, "terms"));
        var lines = after["lines"]!.AsArray();
        Assert.Equal(3, lines.Count);
        Assert.Equal(6m, D(lines[0]!, "quantity"));
        Assert.Equal(180m, D(lines[1]!, "rate"));
        Assert.Equal("Fixtures", S(lines[2]!, "description"));
        Assert.Equal(4m, D(lines[0]!, "receivedQuantity"));

        // Decided amendments are final; the next one is number 2 and can be rejected or withdrawn.
        await using (var conn = new NpgsqlConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"UPDATE purchase_order_amendments SET reason = 'x' WHERE id = '{Id(a)}'", conn);
            Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync())).MessageText);
        }
        var a2 = (await purchaser.PostAsync(Url(), Body(null, null, "Push delivery", "2026-06-10"))).Body!;
        Assert.Equal(2, a2["amendmentNo"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Forbidden, (await purchaser.PostAsync(Url($"/{Id(a2)}/reject"), new { reason = "no" })).Status);
        var rej = await approver.PostAsync(Url($"/{Id(a2)}/reject"), new { reason = "Keep the original date" });
        rej.EnsureOk();
        Assert.Equal("Rejected", S(rej.Body!, "status"));
        var a3 = (await purchaser.PostAsync(Url(), Body(null, null, "Push delivery again", "2026-06-12"))).Body!;
        Assert.Equal(2, a3["amendmentNo"]!.GetValue<int>());
        Assert.Equal("Withdrawn", S((await purchaser.PostAsync(Url($"/{Id(a3)}/withdraw"))).Body!, "status"));
        Assert.Equal("po_amend.no_change", (await purchaser.PostAsync(Url(), Body(null, null, "Nothing", "2026-05-25"))).Code);

        var history = (await viewer.GetAsync(Url())).Body!.AsArray();
        Assert.Equal(["Withdrawn", "Rejected", "Applied"], history.Select(h => S(h!, "status")).ToArray());
        var hl = history[2]!["lines"]!.AsArray();
        Assert.Equal(3, hl.Count);
        Assert.True(hl[2]!["isNew"]!.GetValue<bool>());
        Assert.Equal(10m, D(hl[0]!, "oldQuantity"));
        Assert.Equal(6m, D(hl[0]!, "newQuantity"));
    }

    [PgFact]
    public async Task Without_purchase_approval_the_amendment_applies_at_once_and_only_approved_orders_can_be_amended()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!.AsObject();
        company["requirePurchaseApproval"] = false;
        (await co.Admin.PutAsync(co.Base, company)).EnsureOk();
        var supplier = await co.SupplierAsync();
        var r = await co.Admin.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new[] { new { description = "Bolts", accountId = co.Accounts["5200"], quantity = 100m, uom = "nos", rate = 2m, gstRate = 18m } },
        });
        var poId = Id(r.Body!);
        var line = Id(r.Body!["lines"]![0]!);
        var body = new { reason = "More needed", lines = new[] { new { lineId = line, quantity = 150m, rate = 2m } } };
        Assert.Equal("po_amend.state", (await co.Admin.PostAsync($"{co.Base}/purchase-orders/{poId}/amendments", body)).Code);
        (await co.Admin.PostAsync($"{co.Base}/purchase-orders/{poId}/submit")).EnsureOk();
        var a = await co.Admin.PostAsync($"{co.Base}/purchase-orders/{poId}/amendments", body);
        a.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Applied", S(a.Body!, "status"));
        Assert.Equal(354m, D((await co.Admin.GetAsync($"{co.Base}/purchase-orders/{poId}")).Body!, "totalAmount"));
    }
}
