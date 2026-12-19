using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>Enterprise upgrade, Phase 3: procurement and finance extensions.</summary>
[Collection("api")]
public class EnterpriseP3Tests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();

    private static async Task<JsonNode> ApprovedPoAsync(CompanyCtx co, Api buyer, Guid supplier, string orderDate, string? expectedDate, decimal qty, decimal rate)
    {
        var r = await buyer.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate, expectedDate,
            lines = new[] { new { description = "Bearing", accountId = co.Accounts["5200"], quantity = qty, uom = "nos", rate, gstRate = 18m } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        var id = Id(r.Body!);
        var sub = await buyer.PostAsync($"{co.Base}/purchase-orders/{id}/submit");
        sub.EnsureOk();
        if (sub.Body!["status"]!.GetValue<string>() == "PendingApproval") (await co.Admin.PostAsync($"{co.Base}/purchase-orders/{id}/approve")).EnsureOk();
        return (await co.Admin.GetAsync($"{co.Base}/purchase-orders/{id}")).Body!;
    }

    private static async Task PostedGrnAsync(CompanyCtx co, JsonNode po, string date, decimal qty)
    {
        var r = await co.Admin.PostAsync($"{co.Base}/goods-receipts", new
        {
            purchaseOrderId = Id(po), receiptDate = date,
            lines = new[] { new { purchaseOrderLineId = Id(po["lines"]![0]!), quantity = qty } },
        });
        r.EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/goods-receipts/{Id(r.Body!)}/post")).EnsureOk();
    }

    [PgFact]
    public async Task Supplier_scorecard_rates_delivery_and_lead_time_from_posted_documents()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var punctual = await co.SupplierAsync(code: "PUNCT");
        var late = await co.SupplierAsync(code: "LATE");
        var idle = await co.SupplierAsync(code: "IDLE");
        var buyer = (await co.UserAsync("Purchaser")).Api;

        // Punctual: ordered 1 May, due 10 May, received 9 May.
        await PostedGrnAsync(co, await ApprovedPoAsync(co, buyer, punctual, "2026-05-01", "2026-05-10", 10, 100), "2026-05-09", 10);
        // Late: one receipt on time (8 May), one five days late (15 May).
        await PostedGrnAsync(co, await ApprovedPoAsync(co, buyer, late, "2026-05-01", "2026-05-10", 5, 200), "2026-05-08", 5);
        await PostedGrnAsync(co, await ApprovedPoAsync(co, buyer, late, "2026-05-03", "2026-05-10", 4, 50), "2026-05-15", 4);
        // Idle: ordered but nothing received yet, so not rated.
        await ApprovedPoAsync(co, buyer, idle, "2026-05-05", "2026-05-20", 1, 1000);

        var r = await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-01&to=2026-05-31");
        r.EnsureOk();
        var rows = r.Body!["rows"]!.AsArray().ToDictionary(x => x!["code"]!.GetValue<string>(), x => x!);
        Assert.Contains("50% on-time delivery", r.Body!["method"]!.GetValue<string>());

        var p = rows["PUNCT"];
        Assert.Equal(1, p["receipts"]!.GetValue<int>());
        Assert.Equal(100m, p["onTimePercent"]!.GetValue<decimal>());
        Assert.Equal(8m, p["averageLeadDays"]!.GetValue<decimal>());
        Assert.Equal(100m, p["score"]!.GetValue<decimal>());
        Assert.Equal("A", p["grade"]!.GetValue<string>());

        var l = rows["LATE"];
        Assert.Equal(2, l["orders"]!.GetValue<int>());
        Assert.Equal(1200m, l["orderedValue"]!.GetValue<decimal>());
        Assert.Equal(1, l["onTimeReceipts"]!.GetValue<int>());
        Assert.Equal(50m, l["onTimePercent"]!.GetValue<decimal>());
        Assert.Equal(9.5m, l["averageLeadDays"]!.GetValue<decimal>()); // (7 + 12) / 2
        Assert.Equal(1200m, l["receivedValue"]!.GetValue<decimal>());
        Assert.Equal(75m, l["score"]!.GetValue<decimal>());           // 0.5×50 + 0.3×100 + 0.2×100
        Assert.Equal("B", l["grade"]!.GetValue<string>());

        var i = rows["IDLE"];
        Assert.Equal(1, i["orders"]!.GetValue<int>());
        Assert.Null(i["score"]);
        Assert.Equal("Not rated", i["grade"]!.GetValue<string>());

        // Highest score first; a period with no activity is empty; a reversed range is refused.
        Assert.Equal("PUNCT", r.Body!["rows"]![0]!["code"]!.GetValue<string>());
        var empty = await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-07-01&to=2026-07-31");
        Assert.Empty(empty.Body!["rows"]!.AsArray());
        Assert.Equal((HttpStatusCode)422, (await co.Admin.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-31&to=2026-05-01")).Status);

        // Spreadsheet export and the purchase.view permission.
        var csv = await co.Admin.Http.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-01&to=2026-05-31&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("PUNCT", await csv.Content.ReadAsStringAsync());
        var hr = (await co.UserAsync("HR")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/reports/purchasing/supplier-scorecard?from=2026-05-01&to=2026-05-31")).Status);
    }

    [PgFact]
    public async Task Purchase_contract_releases_quantity_at_the_agreed_rate_and_guards_its_terms()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var buyer = (await co.UserAsync("Purchaser")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var supplier = await co.SupplierAsync(code: "STEEL");
        var other = await co.SupplierAsync(code: "OTHER");

        // Annual rate contract: 100 sheets at 450, 1 Apr 2026 – 31 Mar 2027. Maker-checker on approval.
        var created = await buyer.PostAsync($"{co.Base}/purchase-contracts", new
        {
            branchId = co.HeadOffice, supplierId = supplier, contractDate = "2026-04-01", validFrom = "2026-04-01", validTo = "2027-03-31",
            supplierReference = "RC-2026", lines = new[] { new { description = "MS sheet 2mm", accountId = co.Accounts["5200"], uom = "nos", quantity = 100m, rate = 450m, gstRate = 18m } },
        });
        created.EnsureStatus(HttpStatusCode.Created);
        var contractId = Id(created.Body!);
        Assert.StartsWith("PC/", created.Body!["number"]!.GetValue<string>());
        Assert.Equal(45000m, created.Body!["totalValue"]!.GetValue<decimal>());
        var contractLine = Id(created.Body!["lines"]![0]!);

        // The contract follows the same GST rules as the orders that release it: an unregistered supplier cannot charge GST.
        var unregistered = await co.SupplierAsync(code: "UNREG", registered: false);
        Assert.Equal("gst.supplier_not_registered", (await buyer.PostAsync($"{co.Base}/purchase-contracts", new
        {
            branchId = co.HeadOffice, supplierId = unregistered, contractDate = "2026-04-01", validFrom = "2026-04-01", validTo = "2027-03-31",
            lines = new[] { new { description = "MS sheet 2mm", accountId = co.Accounts["5200"], uom = "nos", quantity = 10m, rate = 450m, gstRate = 18m } },
        })).Code);

        // An order cannot use a contract that is not active yet.
        async Task<ApiResult> OrderAsync(Guid sup, string date, decimal qty, decimal rate) => await buyer.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = sup, orderDate = date,
            lines = new[] { new { contractLineId = (Guid?)contractLine, description = "MS sheet 2mm", accountId = co.Accounts["5200"], quantity = qty, uom = "nos", rate, gstRate = 18m } },
        });
        Assert.Equal("purchase_order.contract", (await OrderAsync(supplier, "2026-05-01", 10, 450)).Code);

        var submitted = await buyer.PostAsync($"{co.Base}/purchase-contracts/{contractId}/submit");
        submitted.EnsureOk();
        Assert.Equal("PendingApproval", submitted.Body!["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await buyer.PostAsync($"{co.Base}/purchase-contracts/{contractId}/approve")).Status);
        var approved = await approver.PostAsync($"{co.Base}/purchase-contracts/{contractId}/approve");
        approved.EnsureOk();
        Assert.Equal("Active", approved.Body!["status"]!.GetValue<string>());

        // Releases must match the contract: supplier, validity and rate.
        Assert.Equal("purchase_order.contract_rate", (await OrderAsync(supplier, "2026-05-01", 10, 460)).Code);
        Assert.Equal("purchase_order.contract_supplier", (await OrderAsync(other, "2026-05-01", 10, 450)).Code);
        Assert.Equal("purchase_order.contract_validity", (await OrderAsync(supplier, "2027-04-02", 10, 450)).Code);

        async Task<JsonNode> ApproveOrderAsync(ApiResult r)
        {
            r.EnsureStatus(HttpStatusCode.Created);
            var id = Id(r.Body!);
            (await buyer.PostAsync($"{co.Base}/purchase-orders/{id}/submit")).EnsureOk();
            var ap = await approver.PostAsync($"{co.Base}/purchase-orders/{id}/approve");
            ap.EnsureOk();
            return ap.Body!;
        }
        var first = await ApproveOrderAsync(await OrderAsync(supplier, "2026-05-01", 60, 450));
        Assert.Equal(contractLine, first["lines"]![0]!["contractLineId"]!.GetValue<Guid>());
        var c1 = (await buyer.GetAsync($"{co.Base}/purchase-contracts/{contractId}")).Body!;
        Assert.Equal(60m, c1["lines"]![0]!["releasedQuantity"]!.GetValue<decimal>());
        Assert.Equal(40m, c1["lines"]![0]!["remainingQuantity"]!.GetValue<decimal>());
        Assert.Equal(27000m, c1["releasedValue"]!.GetValue<decimal>());
        Assert.Single(c1["releases"]!.AsArray());

        // A second order for more than the remaining 40 is refused at approval.
        var over = await OrderAsync(supplier, "2026-06-01", 50, 450);
        over.EnsureStatus(HttpStatusCode.Created);
        (await buyer.PostAsync($"{co.Base}/purchase-orders/{Id(over.Body!)}/submit")).EnsureOk();
        Assert.Equal("purchase_order.contract_qty", (await approver.PostAsync($"{co.Base}/purchase-orders/{Id(over.Body!)}/approve")).Code);
        // While it waits, the contract cannot be closed.
        Assert.Equal("purchase_contract.pending_orders", (await approver.PostAsync($"{co.Base}/purchase-contracts/{contractId}/close")).Code);
        (await approver.PostAsync($"{co.Base}/purchase-orders/{Id(over.Body!)}/reject", new { reason = "Over contract" })).EnsureOk();
        (await buyer.PostAsync($"{co.Base}/purchase-orders/{Id(over.Body!)}/cancel")).EnsureOk();

        // Cancelling the approved order (nothing received) gives the quantity back to the contract.
        (await approver.PostAsync($"{co.Base}/purchase-orders/{Id(first)}/cancel")).EnsureOk();
        var c2 = (await buyer.GetAsync($"{co.Base}/purchase-contracts/{contractId}")).Body!;
        Assert.Equal(0m, c2["lines"]![0]!["releasedQuantity"]!.GetValue<decimal>());

        // The database keeps the agreed terms fixed once the contract is active.
        await using (var conn = new NpgsqlConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            async Task<string?> Try(string sql)
            {
                try { await new NpgsqlCommand(sql, conn) { Parameters = { new("id", contractId) } }.ExecuteNonQueryAsync(); return null; }
                catch (PostgresException e) { return e.MessageText; }
            }
            Assert.Contains("ledger_integrity", await Try("UPDATE purchase_contract_lines SET rate = 1 WHERE contract_id = @id"));
            Assert.Contains("ledger_integrity", await Try("UPDATE purchase_contracts SET valid_to = '2030-01-01' WHERE id = @id"));
            Assert.Contains("ledger_integrity", await Try("DELETE FROM purchase_contracts WHERE id = @id"));
            Assert.Contains("ck_purchase_contract_lines", await Try("UPDATE purchase_contract_lines SET released_quantity = 101 WHERE contract_id = @id") ?? "");
        }

        // Released once → cannot be cancelled after a release that still stands; close ends further releases.
        await ApproveOrderAsync(await OrderAsync(supplier, "2026-07-01", 10, 450));
        Assert.Equal("purchase_contract.released", (await approver.PostAsync($"{co.Base}/purchase-contracts/{contractId}/cancel")).Code);
        var closed = await approver.PostAsync($"{co.Base}/purchase-contracts/{contractId}/close");
        closed.EnsureOk();
        Assert.Equal("Closed", closed.Body!["status"]!.GetValue<string>());
        Assert.Equal("purchase_order.contract", (await OrderAsync(supplier, "2026-08-01", 5, 450)).Code);

        // Listing needs purchase.view.
        Assert.Single((await buyer.GetAsync($"{co.Base}/purchase-contracts?supplierId={supplier}")).Body!["items"]!.AsArray());
        var hr = (await co.UserAsync("HR")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/purchase-contracts")).Status);
    }
}
