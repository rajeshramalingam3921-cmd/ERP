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

    private static async Task<ApiResult> JournalAsync(CompanyCtx co, string date, Guid? cc, Guid? order, decimal amount, string expense = "5800", bool post = true, bool orderOnBank = false)
    {
        var isIncome = expense == "4100";
        var r = await co.Admin.PostAsync($"{co.Base}/journals", new
        {
            branchId = co.HeadOffice, journalDate = date, narration = "Controlling test", type = "Manual",
            lines = new object[]
            {
                new { accountId = co.Accounts[expense], debit = isIncome ? 0m : amount, credit = isIncome ? amount : 0m, costCentreId = cc, internalOrderId = order },
                new { accountId = co.Accounts["1121"], debit = isIncome ? amount : 0m, credit = isIncome ? 0m : amount, costCentreId = (Guid?)null, internalOrderId = orderOnBank ? order : null },
            },
        });
        if (!post || r.Status != HttpStatusCode.Created) return r;
        return await co.Admin.PostAsync($"{co.Base}/journals/{Id(r.Body!)}/post");
    }

    [PgFact]
    public async Task Profit_centre_pnl_derives_from_cost_centres_and_reconciles_to_the_ledger()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        async Task<Guid> Pc(string code) { var r = await co.Admin.PostAsync($"{co.Base}/profit-centres", new { code, name = $"Region {code}" }); r.EnsureOk(); return Id(r.Body!); }
        async Task<Guid> Cc(string code, Guid? pc) { var r = await co.Admin.PostAsync($"{co.Base}/cost-centres", new { code, name = $"Centre {code}", profitCentreId = pc }); r.EnsureOk(); return Id(r.Body!); }
        var north = await Pc("north"); var south = await Pc("SOUTH");
        var cc1 = await Cc("CC1", north); var cc2 = await Cc("CC2", south); var cc3 = await Cc("CC3", null);
        Assert.Equal("NORTH", (await co.Admin.GetAsync($"{co.Base}/profit-centres")).Body!.AsArray()[0]!["code"]!.GetValue<string>());
        Assert.Equal("profit_centre.duplicate_code", (await co.Admin.PostAsync($"{co.Base}/profit-centres", new { code = "NORTH", name = "Again" })).Code);

        (await JournalAsync(co, "2026-06-01", cc1, null, 1000m, "4100")).EnsureOk();
        (await JournalAsync(co, "2026-06-02", cc1, null, 300m)).EnsureOk();
        var southCost = await JournalAsync(co, "2026-06-03", cc2, null, 200m);
        southCost.EnsureOk();
        (await JournalAsync(co, "2026-06-04", cc3, null, 100m)).EnsureOk();
        (await JournalAsync(co, "2026-06-05", null, null, 50m)).EnsureOk();

        var r = (await co.Admin.GetAsync($"{co.Base}/reports/profit-centres?from=2026-06-01&to=2026-06-30")).Body!;
        var rows = r["profitCentres"]!.AsArray();
        JsonNode Row(string code) => rows.First(x => x!["code"]!.GetValue<string>() == code)!;
        Assert.Equal(700m, Row("NORTH")["netProfit"]!.GetValue<decimal>());
        Assert.Equal(70m, Row("NORTH")["marginPercent"]!.GetValue<decimal>());
        Assert.Equal("CC1", Row("NORTH")["costCentres"]![0]!.GetValue<string>());
        Assert.Equal(200m, Row("SOUTH")["expense"]!.GetValue<decimal>());
        Assert.Equal(150m, Row("UNASSIGNED")["expense"]!.GetValue<decimal>());
        Assert.Equal(1000m, r["totalIncome"]!.GetValue<decimal>());
        Assert.Equal(650m, r["totalExpense"]!.GetValue<decimal>());
        // Reconciles to the profit and loss statement for the same period.
        var pnl = (await co.Admin.GetAsync($"{co.Base}/reports/profit-and-loss?from=2026-06-01&to=2026-06-30")).Body!;
        Assert.Equal(pnl["netProfit"]!.GetValue<decimal>(), r["netProfit"]!.GetValue<decimal>());

        // A reversal nets out: the original stays in the ledger (status Reversed) and its reversal offsets it.
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(southCost.Body!)}/reverse", new { reversalDate = "2026-06-10", reason = "Wrong centre" })).EnsureOk();
        rows = (await co.Admin.GetAsync($"{co.Base}/reports/profit-centres?from=2026-06-01&to=2026-06-30")).Body!["profitCentres"]!.AsArray();
        Assert.DoesNotContain(rows, x => x!["code"]!.GetValue<string>() == "SOUTH");
        var ccReport = (await co.Admin.GetAsync($"{co.Base}/reports/cost-centres/profit-and-loss?from=2026-06-01&to=2026-06-30")).Body!;
        Assert.Equal(450m, ccReport["totalExpense"]!.GetValue<decimal>());

        // A profit centre with active cost centres cannot be deactivated; an unknown profit centre cannot be assigned.
        Assert.Equal("profit_centre.in_use", (await co.Admin.PutAsync($"{co.Base}/profit-centres/{north}", new { code = "NORTH", name = "Region north", isActive = false })).Code);
        Assert.Equal("costcentre.profit_centre", (await co.Admin.PutAsync($"{co.Base}/cost-centres/{cc3}", new { code = "CC3", name = "Centre", profitCentreId = Guid.NewGuid() })).Code);
        Assert.Equal("report.dates", (await co.Admin.GetAsync($"{co.Base}/reports/profit-centres?from=2026-06-30&to=2026-06-01")).Code);
        var csv = await co.Admin.Http.GetAsync($"{co.Base}/reports/profit-centres?from=2026-06-01&to=2026-06-30&format=csv");
        Assert.Contains("NORTH", await csv.Content.ReadAsStringAsync());
    }

    [PgFact]
    public async Task Internal_order_collects_postings_only_while_released_and_tracks_its_budget()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var created = await co.Admin.PostAsync($"{co.Base}/internal-orders", new { code = "evt-26", name = "Dealer meet 2026", orderType = "Event", budget = 500m, startDate = "2026-06-01", endDate = "2026-06-30" });
        created.EnsureOk();
        var order = Id(created.Body!);
        Assert.Equal("EVT-26", created.Body!["code"]!.GetValue<string>());
        Assert.Equal("Created", created.Body!["status"]!.GetValue<string>());

        // Not released yet: postings are refused when saving the draft.
        Assert.Equal("journal.internal_order_status", (await JournalAsync(co, "2026-06-05", null, order, 100m)).Code);
        (await co.Admin.PostAsync($"{co.Base}/internal-orders/{order}/release")).EnsureOk();
        Assert.Equal("journal.internal_order_account", (await JournalAsync(co, "2026-06-05", null, order, 100m, orderOnBank: true)).Code);

        var hall = await JournalAsync(co, "2026-06-05", null, order, 400m);
        hall.EnsureOk();
        (await JournalAsync(co, "2026-06-06", null, order, 50m, "4100")).EnsureOk();
        var draft = await JournalAsync(co, "2026-06-07", null, order, 10m, post: false);
        draft.EnsureStatus(HttpStatusCode.Created);

        var detail = (await co.Admin.GetAsync($"{co.Base}/internal-orders/{order}")).Body!;
        Assert.Equal(400m, detail["order"]!["actualCost"]!.GetValue<decimal>());
        Assert.Equal(50m, detail["order"]!["actualRevenue"]!.GetValue<decimal>());
        Assert.Equal(350m, detail["order"]!["netCost"]!.GetValue<decimal>());
        Assert.Equal(150m, detail["order"]!["remaining"]!.GetValue<decimal>());
        Assert.Equal(70m, detail["order"]!["utilisationPercent"]!.GetValue<decimal>());
        Assert.Equal(2, detail["postings"]!.AsArray().Count);

        // Technically complete: no new postings, but a reversal of an earlier posting is accepted. The draft blocks closing.
        (await co.Admin.PostAsync($"{co.Base}/internal-orders/{order}/complete")).EnsureOk();
        Assert.Equal("journal.internal_order_status", (await co.Admin.PostAsync($"{co.Base}/journals/{Id(draft.Body!)}/post")).Code);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(hall.Body!)}/reverse", new { reversalDate = "2026-06-20", reason = "Cancelled booking" })).EnsureOk();
        Assert.Equal(-50m, (await co.Admin.GetAsync($"{co.Base}/internal-orders/{order}")).Body!["order"]!["netCost"]!.GetValue<decimal>());
        Assert.Equal("internal_order.pending_journals", (await co.Admin.PostAsync($"{co.Base}/internal-orders/{order}/close")).Code);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(draft.Body!)}/cancel")).EnsureOk();
        var closed = await co.Admin.PostAsync($"{co.Base}/internal-orders/{order}/close");
        closed.EnsureOk();
        Assert.Equal("Closed", closed.Body!["status"]!.GetValue<string>());
        Assert.Equal("internal_order.status", (await co.Admin.PostAsync($"{co.Base}/internal-orders/{order}/reopen")).Code);
        Assert.Equal("internal_order.closed", (await co.Admin.PutAsync($"{co.Base}/internal-orders/{order}", new { code = "EVT-26", name = "x", orderType = "Event", budget = 1m })).Code);
        Assert.Equal("internal_order.budget", (await co.Admin.PostAsync($"{co.Base}/internal-orders", new { code = "X1", name = "Bad", orderType = "Other", budget = -1m })).Code);

        var hr = (await co.UserAsync("HR")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsync($"{co.Base}/internal-orders", new { code = "X2", name = "No", orderType = "Other", budget = 1m })).Status);
    }

    [PgFact]
    public async Task Sales_contract_releases_quantity_at_the_agreed_price_on_order_approval()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new { name = company["name"]!.GetValue<string>(), stateCode = "33", requireJournalApproval = false, requireSalesOrderApproval = true })).EnsureOk();
        var sales = (await co.UserAsync("Sales")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var customer = await co.CustomerAsync();
        var other = await co.CustomerAsync();

        // 200 kg at 120 less 5%, 18% GST, valid for the year.
        var created = await sales.PostAsync($"{co.Base}/sales-contracts", new
        {
            branchId = co.HeadOffice, customerId = customer, contractDate = "2026-04-01", validFrom = "2026-04-01", validTo = "2027-03-31", customerReference = "BPA-7",
            lines = new[] { new { accountId = co.Accounts["4100"], description = "Copper wire", hsnCode = "7408", quantity = 200m, uom = "kg", rate = 120m, discountPercent = 5m, gstRate = 18m } },
        });
        created.EnsureStatus(HttpStatusCode.Created);
        var contractId = Id(created.Body!);
        Assert.StartsWith("SC/", created.Body!["number"]!.GetValue<string>());
        Assert.Equal(22800m, created.Body!["taxableAmount"]!.GetValue<decimal>());
        var contractLine = Id(created.Body!["lines"]![0]!["line"]!);

        object Order(Guid cust, string date, decimal qty, decimal rate = 120m, decimal disc = 5m) => new
        {
            branchId = co.HeadOffice, customerId = cust, orderDate = date,
            lines = new[] { new { contractLineId = (Guid?)contractLine, accountId = co.Accounts["4100"], description = "Copper wire", hsnCode = "7408", quantity = qty, uom = "kg", rate, discountPercent = disc, gstRate = 18m } },
        };
        Assert.Equal("sales_order.contract", (await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-05-01", 10))).Code);

        Assert.Equal("PendingApproval", (await sales.PostAsync($"{co.Base}/sales-contracts/{contractId}/submit")).Body!["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync($"{co.Base}/sales-contracts/{contractId}/approve")).Status);
        Assert.Equal("Active", (await approver.PostAsync($"{co.Base}/sales-contracts/{contractId}/approve")).Body!["status"]!.GetValue<string>());

        Assert.Equal("sales_order.contract_customer", (await sales.PostAsync($"{co.Base}/sales-orders", Order(other, "2026-05-01", 10))).Code);
        Assert.Equal("sales_order.contract_validity", (await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2027-05-01", 10))).Code);
        Assert.Equal("sales_order.contract_rate", (await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-05-01", 10, rate: 125m))).Code);
        Assert.Equal("sales_order.contract_rate", (await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-05-01", 10, disc: 10m))).Code);
        Assert.Equal("sales_order.contract_qty", (await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-05-01", 250))).Code);

        // Two orders of 120 each: both are valid drafts, but only the first approval fits the 200 kg.
        var a = await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-05-01", 120));
        var b = await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-05-02", 120));
        a.EnsureStatus(HttpStatusCode.Created); b.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(contractLine, a.Body!["lines"]![0]!["contractLineId"]!.GetValue<Guid>());
        foreach (var o in new[] { a, b }) (await sales.PostAsync($"{co.Base}/sales-orders/{Id(o.Body!)}/submit")).EnsureOk();
        Assert.Equal("sales_contract.pending_orders", (await approver.PostAsync($"{co.Base}/sales-contracts/{contractId}/close")).Code);
        (await approver.PostAsync($"{co.Base}/sales-orders/{Id(a.Body!)}/approve")).EnsureOk();
        Assert.Equal("sales_order.contract_qty", (await approver.PostAsync($"{co.Base}/sales-orders/{Id(b.Body!)}/approve")).Code);

        var view = (await sales.GetAsync($"{co.Base}/sales-contracts/{contractId}")).Body!;
        Assert.Equal(120m, view["lines"]![0]!["releasedQuantity"]!.GetValue<decimal>());
        Assert.Equal(80m, view["lines"]![0]!["remainingQuantity"]!.GetValue<decimal>());
        Assert.Equal(13680m, view["releasedValue"]!.GetValue<decimal>());
        Assert.Equal(2, view["releases"]!.AsArray().Count);
        Assert.Equal("sales_contract.released", (await approver.PostAsync($"{co.Base}/sales-contracts/{contractId}/cancel")).Code);

        // Cancelling the unstarted approved order gives the quantity back.
        (await approver.PostAsync($"{co.Base}/sales-orders/{Id(a.Body!)}/cancel")).EnsureOk();
        Assert.Equal(0m, (await sales.GetAsync($"{co.Base}/sales-contracts/{contractId}")).Body!["lines"]![0]!["releasedQuantity"]!.GetValue<decimal>());
        (await approver.PostAsync($"{co.Base}/sales-orders/{Id(b.Body!)}/approve")).EnsureOk();

        // The database keeps contract terms and the order line's contract link fixed.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
            await new NpgsqlCommand($"UPDATE sales_contract_lines SET rate = 1 WHERE id = '{contractLine}'", conn).ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", ex.MessageText);
        ex = await Assert.ThrowsAsync<PostgresException>(async () =>
            await new NpgsqlCommand($"UPDATE sales_order_lines SET contract_line_id = NULL WHERE sales_order_id = '{Id(b.Body!)}'", conn).ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", ex.MessageText);

        (await approver.PostAsync($"{co.Base}/sales-contracts/{contractId}/close")).EnsureOk();
        Assert.Equal("sales_order.contract", (await sales.PostAsync($"{co.Base}/sales-orders", Order(customer, "2026-06-01", 10))).Code);
    }

    [Fact]
    public async Task Cycle_count_ranks_items_by_issue_value_and_posts_variances_through_a_count_adjustment()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new { name = company["name"]!.GetValue<string>(), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false })).EnsureOk();
        var store = (await co.UserAsync("Storekeeper")).Api;
        var sales = (await co.UserAsync("Sales")).Api;
        var main = Id((await co.Admin.GetAsync($"{co.Base}/warehouses")).Body!.AsArray().Single(w => w!["code"]!.GetValue<string>() == "MAIN")!);
        var nos = Id((await co.Admin.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => u!["code"]!.GetValue<string>() == "NOS")!);
        async Task<Guid> Item(string code, bool batch = false)
        {
            var r = await store.PostAsync($"{co.Base}/items", new { code, name = $"Item {code}", unitId = nos, type = "Stock", hsnCode = "9401", gstRate = 18m,
                salesRate = 50m, trackBatch = batch, incomeAccountId = co.Accounts["4100"] });
            r.EnsureStatus(HttpStatusCode.Created);
            return Id(r.Body!);
        }
        var fast = await Item("FAST"); var mid = await Item("MID"); var slow = await Item("SLOW"); var idle = await Item("IDLE"); var batched = await Item("LOT", batch: true);
        var opening = await store.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = main, kind = "Opening", adjustmentDate = "2026-04-01", reason = "opening",
            lines = new object[]
            {
                new { itemId = fast, quantity = 100m, unitCost = 10m }, new { itemId = mid, quantity = 100m, unitCost = 10m },
                new { itemId = slow, quantity = 100m, unitCost = 10m }, new { itemId = idle, quantity = 100m, unitCost = 10m },
                new { itemId = batched, quantity = 10m, unitCost = 10m, batchNo = "B1" },
            } });
        opening.EnsureStatus(HttpStatusCode.Created);
        (await store.PostAsync($"{co.Base}/stock-adjustments/{Id(opening.Body!)}/submit")).EnsureOk();
        // Issues from MAIN by transfer: FAST 800, MID 150, SLOW 50 of 1,000 → A, B, C. IDLE has no issues → C.
        var shop = await store.PostAsync($"{co.Base}/warehouses", new { branchId = co.HeadOffice, code = "SHOP", name = "Shop" });
        shop.EnsureStatus(HttpStatusCode.Created);
        var t = await store.PostAsync($"{co.Base}/stock-transfers", new { fromWarehouseId = main, toWarehouseId = Id(shop.Body!), transferDate = "2026-05-01",
            lines = new object[] { new { itemId = fast, quantity = 80m }, new { itemId = mid, quantity = 15m }, new { itemId = slow, quantity = 5m } } });
        t.EnsureStatus(HttpStatusCode.Created);
        (await store.PostAsync($"{co.Base}/stock-transfers/{Id(t.Body!)}/post")).EnsureOk();

        var dueR = await store.GetAsync($"{co.Base}/cycle-counts/due?warehouseId={main}&asOf=2026-05-10");
        dueR.EnsureOk();
        var due = dueR.Body!;
        Assert.Equal(1, due["skippedTrackedItems"]!.GetValue<int>());
        var rows = due["items"]!.AsArray().ToDictionary(r => r!["itemCode"]!.GetValue<string>(), r => r!);
        Assert.Equal(["FAST", "IDLE", "MID", "SLOW"], rows.Keys.Order().ToArray());
        Assert.Equal("A", rows["FAST"]["abcClass"]!.GetValue<string>());
        Assert.Equal("B", rows["MID"]["abcClass"]!.GetValue<string>());
        Assert.Equal("C", rows["SLOW"]["abcClass"]!.GetValue<string>());
        Assert.Equal("C", rows["IDLE"]["abcClass"]!.GetValue<string>());
        Assert.Equal(800m, rows["FAST"]["issueValue12M"]!.GetValue<decimal>());
        Assert.All(rows.Values, r => Assert.True(r["isDue"]!.GetValue<bool>()));

        Assert.Equal("cycle_count.plan_order", (await store.PutAsync($"{co.Base}/cycle-counts/plans/{main}", new { daysA = 90, daysB = 30, daysC = 180 })).Code);
        (await store.PutAsync($"{co.Base}/cycle-counts/plans/{main}", new { daysA = 30, daysB = 60, daysC = 90 })).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.PostAsync($"{co.Base}/cycle-counts", new { warehouseId = main, countDate = "2026-05-10", blind = true })).Status);
        Assert.Equal("cycle_count.item", (await store.PostAsync($"{co.Base}/cycle-counts",
            new { warehouseId = main, countDate = "2026-05-10", itemIds = new[] { batched } })).Code);

        var created = await store.SendAsync(HttpMethod.Post, $"{co.Base}/cycle-counts", new { warehouseId = main, countDate = "2026-05-10", blind = true },
            new Dictionary<string, string> { ["Idempotency-Key"] = "cc-test-1" });
        created.EnsureStatus(HttpStatusCode.Created);
        var sheet = created.Body!;
        var replay = await store.SendAsync(HttpMethod.Post, $"{co.Base}/cycle-counts", new { warehouseId = main, countDate = "2026-05-10", blind = true },
            new Dictionary<string, string> { ["Idempotency-Key"] = "cc-test-1" });
        Assert.Equal(Id(sheet), Id(replay.Body!));
        var lines = sheet["lines"]!.AsArray();
        Assert.Equal(4, lines.Count);
        Assert.Equal("FAST", lines[0]!["itemCode"]!.GetValue<string>()); // class A first
        Assert.All(lines, l => Assert.Null(l!["bookQuantity"])); // blind count
        Assert.Equal("cycle_count.open_sheet", (await store.PostAsync($"{co.Base}/cycle-counts",
            new { warehouseId = main, countDate = "2026-05-10", itemIds = new[] { fast } })).Code);
        Assert.Equal("cycle_count.uncounted", (await store.PostAsync($"{co.Base}/cycle-counts/{Id(sheet)}/submit")).Code);

        Guid Line(string code) => Id(lines.Single(l => l!["itemCode"]!.GetValue<string>() == code)!);
        var counted = new Dictionary<string, decimal> { ["FAST"] = 20m, ["MID"] = 83m, ["SLOW"] = 96m, ["IDLE"] = 100m };
        (await store.PutAsync($"{co.Base}/cycle-counts/{Id(sheet)}/counts", new
        {
            lines = counted.Select(kv => new { lineId = Line(kv.Key), countedQuantity = kv.Value, note = kv.Key == "MID" ? "two damaged" : null }).ToArray(),
        })).EnsureOk();

        var subR = await store.PostAsync($"{co.Base}/cycle-counts/{Id(sheet)}/submit");
        subR.EnsureOk();
        var submitted = subR.Body!;
        Assert.Equal("Submitted", submitted["status"]!.GetValue<string>());
        Assert.Equal("Posted", submitted["adjustmentStatus"]!.GetValue<string>());
        Assert.Equal(-10m, submitted["adjustmentValue"]!.GetValue<decimal>()); // MID -2 × 10, SLOW +1 × 10
        Assert.Equal(2, submitted["varianceLines"]!.GetValue<int>());
        var midLine = submitted["lines"]!.AsArray().Single(l => l!["itemCode"]!.GetValue<string>() == "MID")!;
        Assert.Equal(85m, midLine["bookQuantity"]!.GetValue<decimal>());
        Assert.Equal(-2m, midLine["difference"]!.GetValue<decimal>());
        // retry finds the same adjustment
        var again = (await store.PostAsync($"{co.Base}/cycle-counts/{Id(sheet)}/submit")).Body!;
        Assert.Equal(submitted["adjustmentId"]!.GetValue<Guid>(), again["adjustmentId"]!.GetValue<Guid>());
        var adjustments = (await store.GetAsync($"{co.Base}/stock-adjustments?kind=Count")).Body!["items"]!.AsArray();
        Assert.Single(adjustments);

        var after = (await store.GetAsync($"{co.Base}/cycle-counts/due?warehouseId={main}&asOf=2026-05-10")).Body!["items"]!.AsArray()
            .ToDictionary(r => r!["itemCode"]!.GetValue<string>(), r => r!);
        Assert.False(after["FAST"]["isDue"]!.GetValue<bool>());
        Assert.Equal("2026-06-09", after["FAST"]["nextDue"]!.GetValue<string>());
        Assert.Equal("2026-08-08", after["SLOW"]["nextDue"]!.GetValue<string>());
        Assert.Equal(83m, after["MID"]["onHand"]!.GetValue<decimal>());

        Assert.Equal("cycle_count.state", (await store.PostAsync($"{co.Base}/cycle-counts/{Id(sheet)}/cancel")).Code);
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("UPDATE cycle_count_lines SET counted_quantity = 1 WHERE count_id = @id", conn);
        cmd.Parameters.AddWithValue("id", Id(sheet));
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", ex.MessageText);
    }
}
