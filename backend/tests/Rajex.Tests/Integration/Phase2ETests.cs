using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Service entry sheets (3.8), operation start/stop clocks (7.3) and KPI dashboards (1.12).</summary>
[Collection("api")]
public class Phase2ETests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }
    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = Ok(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0 : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task Service_entry_is_approved_by_someone_else_and_posts_one_receipt()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var purchaser = (await co.UserAsync("Purchaser")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var store = (await co.UserAsync("Storekeeper")).Api;
        var supplier = await co.SupplierAsync();
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var stockItem = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "BOLT", name = "Bolt", unitId = nos, type = "Stock", hsnCode = "7318", gstRate = 18m })));

        // A PO with a service line (expense account, no item) and a stock line.
        var po = Created(await purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
            lines = new object[]
            {
                new { description = "AMC visits", accountId = co.Accounts["5200"], quantity = 10m, uom = "visit", rate = 1000m, gstRate = 18m },
                new { itemId = stockItem, description = "Bolts", quantity = 5m, uom = "nos", rate = 10m, gstRate = 18m },
            },
        }));
        Ok(await purchaser.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/submit"));
        po = Ok(await approver.PostAsync($"{co.Base}/purchase-orders/{Id(po)}/approve"));
        var lines = po["lines"]!.AsArray();
        var serviceLine = Id(lines.Single(l => S(l!, "description") == "AMC visits")!);
        var stockLine = Id(lines.Single(l => S(l!, "description") == "Bolts")!);
        var e = $"{co.Base}/service-entry-sheets";

        // Only the service line is offered.
        var orders = Ok(await store.GetAsync($"{e}/orders")).AsArray();
        Assert.Single(orders);
        Assert.Equal(serviceLine, Id(orders[0]!["lines"]!.AsArray().Single()!));

        object Body(Guid line, decimal qty, string date = "2026-05-31") => new
        {
            purchaseOrderId = Id(po), entryDate = date, periodFrom = "2026-05-01", periodTo = "2026-05-31", workDone = "Four AMC visits in May",
            supplierReference = "SR-55", lines = new[] { new { purchaseOrderLineId = line, quantity = qty, remarks = (string?)null } },
        };
        Assert.Equal("service_entry.stock_line", (await store.PostAsync(e, Body(stockLine, 1m))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await approver.PostAsync(e, Body(serviceLine, 4m))).Status);   // approver does not receive
        var first = await store.PostAsync(e, Body(serviceLine, 4m), Key("ses-1"));
        var ses = Created(first);
        Assert.StartsWith("SES", S(ses, "number"));
        Assert.Equal(4000m, D(ses, "totalAmount"));
        Assert.Equal(Id(ses), Id(Ok(await store.PostAsync(e, Body(serviceLine, 4m), Key("ses-1")))));   // replay

        // Submitted quantity blocks over-entry by a second sheet.
        Ok(await store.PostAsync($"{e}/{Id(ses)}/submit"));
        var second = Created(await store.PostAsync(e, Body(serviceLine, 7m)));
        Assert.Equal("service_entry.quantity", (await store.PostAsync($"{e}/{Id(second)}/submit")).Code);
        Ok(await store.PostAsync($"{e}/{Id(second)}/cancel", new { reason = "Too many" }));

        // Maker cannot approve their own sheet; rejection needs a reason and goes back to draft.
        var both = (await co.UserAsync("Storekeeper", "Approver")).Api;
        var own = Created(await both.PostAsync(e, Body(serviceLine, 1m)));
        Ok(await both.PostAsync($"{e}/{Id(own)}/submit"));
        Assert.Equal(HttpStatusCode.Forbidden, (await both.PostAsync($"{e}/{Id(own)}/approve")).Status);
        Assert.Equal("validation", (await approver.PostAsync($"{e}/{Id(own)}/reject", new { reason = " " })).Code);
        var rejected = Ok(await approver.PostAsync($"{e}/{Id(own)}/reject", new { reason = "Visit not done" }));
        Assert.Equal("Draft", S(rejected, "status"));
        Assert.Equal("Visit not done", S(rejected, "rejectionReason"));
        Ok(await both.PostAsync($"{e}/{Id(own)}/cancel", new { reason = "Not needed" }));

        // Approval posts one goods receipt: Dr expense 4000 / Cr GRNI 4000. Approving again changes nothing.
        var approved = Ok(await approver.PostAsync($"{e}/{Id(ses)}/approve"));
        Assert.Equal("Approved", S(approved, "status"));
        var grn = Ok(await store.GetAsync($"{co.Base}/goods-receipts/{approved["goodsReceiptId"]!.GetValue<Guid>()}"));
        Assert.Equal("Posted", S(grn, "status"));
        Assert.Equal(4000m, await BalanceAsync(co, "5200"));
        Assert.Equal(-4000m, await BalanceAsync(co, "2160"));
        var replay = Ok(await approver.PostAsync($"{e}/{Id(ses)}/approve"));
        Assert.Equal(approved["goodsReceiptId"]!.GetValue<Guid>(), replay["goodsReceiptId"]!.GetValue<Guid>());
        Assert.Equal(4000m, await BalanceAsync(co, "5200"));
        Assert.Equal("Approved", S(Ok(await store.GetAsync($"{e}/{Id(ses)}")), "status"));
        Assert.Equal("service_entry.state", (await store.PostAsync($"{e}/{Id(ses)}/cancel", new { reason = "x" })).Code);

        // Received 4 of 10: 6 open.
        var open = Ok(await store.GetAsync($"{e}/orders")).AsArray().Single()!["lines"]!.AsArray().Single()!;
        Assert.Equal(4m, D(open, "received"));
        Assert.Equal(6m, D(open, "open"));

        // Sales cannot see service entries.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync(e)).Status);
    }

    /// <summary>A released order for 10 with a two-step routing (cut, assemble) at two work centres.</summary>
    private async Task<(CompanyCtx Co, Guid Order, Guid Cut, Guid Assemble, Guid CutCentre)> ReleasedOrderAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new { name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false }));
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var rm = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM", name = "Sheet", unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m })));
        var fg = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "FG", name = "Box", unitId = nos, type = "Stock", hsnCode = "8538", gstRate = 18m, salesRate = 100m })));
        var bom = Id(Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new { code = "BOM-FG", name = "Box BOM", finishedItemId = fg, outputQuantity = 1m,
            isActive = true, lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m } } })));
        var m = $"{co.Base}/manufacturing";
        var cut = Id(Ok(await co.Admin.PostAsync($"{m}/work-centres", new { code = "CUT", name = "Laser cutter", costRatePerHour = 600m, capacityHoursPerDay = 8m })));
        var asm = Id(Ok(await co.Admin.PostAsync($"{m}/work-centres", new { code = "ASM", name = "Assembly bench", costRatePerHour = 300m, capacityHoursPerDay = 8m })));
        var ops = Ok(await co.Admin.PutAsync($"{m}/boms/{bom}/routing", new { operations = new[] {
            new { sequence = 10, workCentreId = cut, description = "Cut", setupMinutes = 10m, runMinutesPerUnit = 6m },
            new { sequence = 20, workCentreId = asm, description = "Assemble", setupMinutes = 0m, runMinutesPerUnit = 12m } } }))["operations"]!.AsArray();
        var mo = Created(await co.Admin.PostAsync($"{m}/orders", new { branchId = co.HeadOffice, bomId = bom, sourceWarehouseId = wh,
            targetWarehouseId = wh, orderDate = "2026-05-10", plannedQuantity = 10m }));
        Ok(await co.Admin.PostAsync($"{m}/orders/{Id(mo)}/release"));
        Guid Op(int seq) => Id(ops.Single(o => o!["sequence"]!.GetValue<int>() == seq)!);
        return (co, Id(mo), Op(10), Op(20), cut);
    }

    [PgFact]
    public async Task Operation_clock_stops_into_one_confirmation_and_cancel_needs_a_reason()
    {
        var (co, order, cut, assemble, cutCentre) = await ReleasedOrderAsync();
        var prod = (await co.UserAsync("Production")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var c = $"{co.Base}/manufacturing/clocks";

        var choices = Ok(await prod.GetAsync($"{c}/choices"));
        var choice = choices["orders"]!.AsArray().Single(o => Id(o!) == order)!;
        Assert.Equal(2, choice["operations"]!.AsArray().Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(c, new { productionOrderId = order, routingOperationId = cut, activity = "Run" })).Status);

        var run = Created(await prod.PostAsync(c, new { productionOrderId = order, routingOperationId = cut, activity = "Run", @operator = "Ravi" }));
        Assert.Equal("Running", S(run, "status"));
        Assert.Equal("CUT", S(run, "workCentreCode"));
        Assert.Equal("clock.already_running", (await prod.PostAsync(c, new { productionOrderId = order, routingOperationId = cut, activity = "Run" })).Code);
        Assert.Equal("clock.downtime_reason", (await prod.PostAsync(c, new { productionOrderId = order, routingOperationId = cut, activity = "Downtime" })).Code);
        Assert.Equal("clock.work_centre", (await prod.PostAsync(c, new { productionOrderId = order, routingOperationId = assemble, workCentreId = cutCentre, activity = "Run" })).Code);
        var setup = Created(await prod.PostAsync(c, new { productionOrderId = order, routingOperationId = assemble, activity = "Setup" }));
        var down = Created(await prod.PostAsync(c, new { productionOrderId = order, workCentreId = cutCentre, activity = "Downtime", downtimeReason = "Breakdown" }));

        // The viewer can watch the board; the server time comes with it.
        var board = Ok(await viewer.GetAsync($"{c}?status=Running"));
        Assert.Equal(3, board["clocks"]!.AsArray().Count);
        Assert.NotNull(board["serverNow"]);

        // Stop: one confirmation with the elapsed run minutes and the quantities given; stopping again returns the same.
        var stopped = Ok(await prod.PostAsync($"{c}/{Id(run)}/stop", new { goodQuantity = 4m, scrapQuantity = 1m, reworkQuantity = 0m, shift = "A" }));
        Assert.Equal("Stopped", S(stopped, "status"));
        var confId = stopped["confirmationId"]!.GetValue<Guid>();
        var again = Ok(await prod.PostAsync($"{c}/{Id(run)}/stop", new { goodQuantity = 9m, scrapQuantity = 0m, reworkQuantity = 0m }));
        Assert.Equal(confId, again["confirmationId"]!.GetValue<Guid>());
        var confs = Ok(await prod.GetAsync($"{co.Base}/manufacturing/orders/{order}/confirmations")).AsArray();
        var conf = Assert.Single(confs)!;
        Assert.Equal(confId, Id(conf));
        Assert.Equal(4m, D(conf, "goodQuantity"));
        Assert.Equal(D(stopped, "minutes"), D(conf, "runMinutes"));
        Assert.Equal(0m, D(conf, "setupMinutes"));
        Assert.Equal("Ravi", S(conf, "operator"));

        // Cancelling needs a reason; a cancelled clock cannot be stopped; a stopped one cannot be cancelled.
        Assert.Equal("validation", (await prod.PostAsync($"{c}/{Id(down)}/cancel", new { reason = " " })).Code);
        Assert.Equal("Cancelled", S(Ok(await prod.PostAsync($"{c}/{Id(down)}/cancel", new { reason = "Started by mistake" })), "status"));
        Assert.Equal("clock.cancelled", (await prod.PostAsync($"{c}/{Id(down)}/stop", new { goodQuantity = 0m, scrapQuantity = 0m, reworkQuantity = 0m })).Code);
        Assert.Equal("clock.stopped", (await prod.PostAsync($"{c}/{Id(run)}/cancel", new { reason = "x" })).Code);
        Assert.Single(Ok(await prod.GetAsync($"{co.Base}/manufacturing/orders/{order}/confirmations")).AsArray());

        // A held order takes no new clock, and its running clock cannot be confirmed until it resumes.
        Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{order}/hold", new { reason = "Die broken" }));
        Assert.Equal("production.on_hold", (await prod.PostAsync(c, new { productionOrderId = order, routingOperationId = cut, activity = "Run" })).Code);
        Assert.Equal("production.on_hold", (await prod.PostAsync($"{c}/{Id(setup)}/stop", new { goodQuantity = 1m, scrapQuantity = 0m, reworkQuantity = 0m })).Code);
        Assert.Equal("Running", S(Ok(await viewer.GetAsync($"{c}?status=Running"))["clocks"]!.AsArray().Single()!, "status"));

        // With production switched off the clock routes are closed.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP" } }));
        Assert.NotEqual(HttpStatusCode.OK, (await prod.GetAsync(c)).Status);
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
    }

    [PgFact]
    public async Task Kpi_board_offers_only_what_the_person_may_see_and_keeps_their_choice()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var k = $"{co.Base}/kpi-board";
        var sales = (await co.UserAsync("Sales")).Api;

        // Sales sees the sales, inventory and production overviews (its role views stock), never finance or procurement.
        var catalogue = Ok(await sales.GetAsync($"{k}/catalogue")).AsArray();
        Assert.Equal(new[] { "inventory", "sales", "production", "crm" }, catalogue.Select(e => S(e!, "source")).Distinct().ToArray());
        var board = Ok(await sales.GetAsync(k));
        Assert.True(board["isDefault"]!.GetValue<bool>());
        Assert.DoesNotContain(board["tiles"]!.AsArray(), t => S(t!, "key").StartsWith("finance.") || S(t!, "key").StartsWith("procurement."));

        // HR sees only the HR overview's KPIs.
        var hr = (await co.UserAsync("HR")).Api;
        Assert.All(Ok(await hr.GetAsync($"{k}/catalogue")).AsArray(), e => Assert.Equal("hr", S(e!, "source")));
        Assert.Equal("kpi_board.unknown", (await hr.PutAsync(k, new { keys = new[] { "sales.orders" } })).Code);

        // A role that may open no overview gets an empty catalogue and an empty board, not an error.
        Ok(await co.Admin.PostAsync($"{co.Base}/roles", new { name = "Bare", permissions = new[] { "company.view" } }));
        await co.LoadAsync();
        var bare = (await co.UserAsync("Bare")).Api;
        Assert.Empty(Ok(await bare.GetAsync($"{k}/catalogue")).AsArray());
        Assert.Empty(Ok(await bare.GetAsync(k))["tiles"]!.AsArray());

        // Saving: unknown or not-allowed keys are refused; the order is kept.
        Assert.Equal("kpi_board.unknown", (await sales.PutAsync(k, new { keys = new[] { "finance.assets" } })).Code);
        Assert.Equal("kpi_board.duplicate", (await sales.PutAsync(k, new { keys = new[] { "sales.orders", "sales.orders" } })).Code);
        var saved = Ok(await sales.PutAsync(k, new { keys = new[] { "sales.invoices", "sales.orders" } }));
        Assert.False(saved["isDefault"]!.GetValue<bool>());
        Assert.Equal(new[] { "sales.invoices", "sales.orders" }, saved["tiles"]!.AsArray().Select(t => S(t!, "key")).ToArray());
        Assert.Equal("Invoice value", S(saved["tiles"]![0]!["kpi"]!, "label"));
        Assert.Equal("overview.month", (await sales.GetAsync($"{k}?month=2026-13")).Code);
        Ok(await sales.GetAsync($"{k}?month=2026-06"));

        // The admin's board is separate and covers every overview, production included while it is on.
        var admin = Ok(await co.Admin.GetAsync($"{k}/catalogue")).AsArray().Select(e => S(e!, "source")).Distinct().ToList();
        Assert.Equal(new[] { "finance", "procurement", "inventory", "sales", "production", "hr", "crm" }, admin);
        Assert.True(Ok(await co.Admin.GetAsync(k))["isDefault"]!.GetValue<bool>());
        Ok(await co.Admin.PutAsync(k, new { keys = new[] { "production.planned", "finance.assets" } }));
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP" } }));
        Assert.DoesNotContain("production", Ok(await co.Admin.GetAsync($"{k}/catalogue")).AsArray().Select(e => S(e!, "source")));
        Assert.Equal(new[] { "finance.assets" }, Ok(await co.Admin.GetAsync(k))["tiles"]!.AsArray().Select(t => S(t!, "key")).ToArray());
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));

        // An empty list goes back to the default.
        Assert.True(Ok(await sales.PutAsync(k, new { keys = Array.Empty<string>() }))["isDefault"]!.GetValue<bool>());
    }
}
