using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>
/// Approval chains decide on real documents. The companies below ask for no approval of their own, so whatever waits here waits for its chain.
/// </summary>
[Collection("api")]
public class ApprovalChainTests(ApiFixture fx)
{
    private const string Head = "Department head", Director = "Director";

    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static bool B(JsonNode n, string p) => n[p]!.GetValue<bool>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    /// <summary>The refusal and its reason, as the person reads it.</summary>
    private static void Refused(ApiResult r, string text)
    {
        Assert.Equal(HttpStatusCode.Forbidden, r.Status);
        Assert.Equal(text, S(r.Body!, "title"));
    }

    /// <summary>A company without approval settings; the department head may open documents but holds no approval permission, the director has both.</summary>
    private async Task<CompanyCtx> CompanyAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var name = S(Ok(await co.Admin.GetAsync(co.Base)), "name");
        Ok(await co.Admin.PutAsync(co.Base, new { name, stateCode = "33", requireJournalApproval = false, requirePurchaseApproval = false, requirePaymentApproval = false,
            requireSalesOrderApproval = false, requireStockAdjustmentApproval = false, inventoryValuationMethod = "WeightedAverage" }));
        string[] view = ["company.view", "journal.view", "purchase.view", "sales.view", "inventory.view"];
        await RoleAsync(co, Head, null, view);
        await RoleAsync(co, Director, null, [.. view, "journal.approve", "purchase.approve", "sales.approve", "inventory.approve"]);
        return co;
    }

    private static async Task RoleAsync(CompanyCtx co, string name, decimal? approvalLimit, params string[] permissions)
    {
        var body = new { name, approvalLimit, permissions };
        Ok(co.Roles.TryGetValue(name, out var id) ? await co.Admin.PutAsync($"{co.Base}/roles/{id}", body) : await co.Admin.PostAsync($"{co.Base}/roles", body));
        await co.LoadAsync();
    }

    private static object ChainBody(CompanyCtx co, string type, decimal min, decimal? max, bool active, params string[] roles) => new
    {
        documentType = type, name = $"{type} from {min:0}", minAmount = min, maxAmount = max, isActive = active,
        steps = roles.Select((r, i) => new { stepOrder = i + 1, roleId = co.Roles[r], label = $"{r} check" }),
    };

    private static async Task<Guid> ChainAsync(CompanyCtx co, string type, decimal min, params string[] roles) =>
        Id(Ok(await co.Admin.PostAsync($"{co.Base}/workflows", ChainBody(co, type, min, null, true, roles))));

    private static async Task<JsonNode> StatusAsync(CompanyCtx co, Api api, string type, Guid id) => Ok(await api.GetAsync($"{co.Base}/workflows/document/{type}/{id}"));
    private static string[] Steps(JsonNode status, string list = "steps") => status[list]!.AsArray().Select(s => $"{S(s!, "label")}: {S(s!, "status")}").ToArray();

    private static async Task<List<JsonNode>> InboxAsync(CompanyCtx co, Api api, string? kind = null) =>
        Ok(await api.GetAsync($"{co.Base}/approvals{(kind is null ? "" : $"?kind={kind}")}"))["items"]!.AsArray().Select(i => i!).ToList();

    /// <summary>A purchase order over ten times the rate, created and sent for approval.</summary>
    private static async Task<Guid> OrderAsync(CompanyCtx co, Api maker, decimal rate, string expected = "PendingApproval")
    {
        var id = await DraftOrderAsync(co, maker, rate);
        Assert.Equal(expected, S(Ok(await maker.PostAsync($"{co.Base}/purchase-orders/{id}/submit")), "status"));
        return id;
    }

    private static async Task<Guid> DraftOrderAsync(CompanyCtx co, Api maker, decimal rate, Guid? branch = null) =>
        Id(Created(await maker.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = branch ?? co.HeadOffice, supplierId = await co.SupplierAsync(), orderDate = "2026-05-01",
            lines = new[] { new { description = "Castings", accountId = co.Accounts["5200"], quantity = 10m, uom = "nos", rate, gstRate = 0m } },
        })));

    private static Task<ApiResult> ApproveAsync(CompanyCtx co, Api api, Guid order) => api.PostAsync($"{co.Base}/purchase-orders/{order}/approve");
    private static async Task<string> OrderStatusAsync(CompanyCtx co, Guid order) => S(Ok(await co.Admin.GetAsync($"{co.Base}/purchase-orders/{order}")), "status");

    private async Task<T> SqlAsync<T>(string sql, params (string Name, object Value)[] args)
    {
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private Task<long> RecordsAsync(Guid document) => SqlAsync<long>("SELECT count(*) FROM document_approval_records WHERE entity_id = @id", ("id", document));
    private Task<long> AuditAsync(Guid document, string action) =>
        SqlAsync<long>("SELECT count(*) FROM audit_logs WHERE entity_id = @id AND action = @action", ("id", document.ToString()), ("action", action));

    [PgFact]
    public async Task An_order_waits_for_every_step_in_order_and_takes_effect_with_the_last()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var (head, headId) = await co.UserAsync(Head);
        var (director, directorId) = await co.UserAsync(Director);
        var viewer = (await co.UserAsync("Viewer")).Api;
        await ChainAsync(co, "PurchaseOrder", 10000m, Head, Director);

        // Below the chain nothing changes. The lowest amount itself belongs to the chain.
        var small = await OrderAsync(co, maker, 999.99m, "Approved");
        Assert.Null((await StatusAsync(co, viewer, "PurchaseOrder", small))["workflowId"]);
        var po = await DraftOrderAsync(co, maker, 1000m);
        var draft = await StatusAsync(co, maker, "PurchaseOrder", po);
        Assert.Equal("PurchaseOrder from 10000", S(draft, "workflowName"));
        Assert.Equal(["Department head check: Pending", "Director check: Pending"], Steps(draft));
        Assert.Null(draft["nextPendingStepOrder"]);          // nothing to decide before it is sent
        Assert.Equal("PendingApproval", S(Ok(await maker.PostAsync($"{co.Base}/purchase-orders/{po}/submit")), "status"));

        // Nobody goes first but the first role: not the director, and not the administrator, who holds every permission.
        const string first = "Step 1 (Department head check) is decided by the role 'Department head'.";
        Refused(await ApproveAsync(co, director, po), first);
        Refused(await ApproveAsync(co, co.Admin, po), first);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(co, viewer, po)).Status);
        Assert.Empty(await InboxAsync(co, director));
        Assert.Empty(await InboxAsync(co, viewer));
        Assert.False(B(await StatusAsync(co, director, "PurchaseOrder", po), "yourTurn"));
        Assert.True(B(await StatusAsync(co, head, "PurchaseOrder", po), "yourTurn"));

        // The department head has no approval permission: the chain is what makes the order theirs to decide.
        var waiting = Assert.Single(await InboxAsync(co, head));
        Assert.Equal(("purchase-orders", po, 10000m), (S(waiting, "kind"), Id(waiting), D(waiting, "amount")));
        var step = waiting["step"]!;
        Assert.Equal((1, 2, "Department head check", Head, true), (step["number"]!.GetValue<int>(), step["of"]!.GetValue<int>(), S(step, "label"), S(step, "roleName"), B(step, "yourTurn")));
        var one = Ok(await head.PostAsync($"{co.Base}/approvals/purchase-orders/{po}/approve", new { note = "Budget is fine" }));
        Assert.Equal("PendingApproval", S(one["item"]!, "status"));
        Assert.Equal(2, one["item"]!["step"]!["number"]!.GetValue<int>());
        Assert.False(B(one["item"]!["step"]!, "yourTurn"));
        Assert.Contains(one["fields"]!.AsArray(), f => S(f!, "label") == "Approval step" && S(f!, "value") == "2 of 2: Director check (Director)");

        // Still waiting: nothing took effect, and the same person cannot go on.
        var open = Ok(await viewer.GetAsync($"{co.Base}/purchase-orders/{po}"));
        Assert.Equal("PendingApproval", S(open, "status"));
        Assert.Null(open["approvedBy"]);
        Assert.Equal(0, await AuditAsync(po, "purchase_order.approved"));
        Refused(await ApproveAsync(co, head, po), "You already approved step 1 (Department head check); another person must decide step 2 (Director check).");
        Assert.Empty(await InboxAsync(co, head));

        Assert.Equal(po, Id(Assert.Single(await InboxAsync(co, director, "purchase-orders"))));
        var done = Ok(await ApproveAsync(co, director, po));
        Assert.Equal(("Approved", directorId), (S(done, "status"), done["approvedBy"]!.GetValue<Guid>()));
        Ok(await ApproveAsync(co, director, po));            // a repeated approval changes nothing
        Assert.Equal(1, await AuditAsync(po, "purchase_order.approved"));
        Assert.Equal(2, await AuditAsync(po, "workflow.step_approved"));
        Assert.Equal(2, await RecordsAsync(po));

        // Everyone who may open the order sees who decided what.
        var status = await StatusAsync(co, viewer, "PurchaseOrder", po);
        Assert.Equal(["Department head check: Approved", "Director check: Approved"], Steps(status));
        Assert.True(B(status, "allStepsApproved"));
        Assert.Equal((headId, "Test Department head", "Budget is fine"),
            (status["steps"]![0]!["decidedBy"]!.GetValue<Guid>(), S(status["steps"]![0]!, "decidedByName"), S(status["steps"]![0]!, "comment")));
        Assert.Empty(status["earlier"]!.AsArray());

        // The decisions are append-only, also for someone with access to the database.
        foreach (var sql in new[] { "DELETE FROM document_approval_records WHERE entity_id = @id", "UPDATE document_approval_records SET label = 'x' WHERE entity_id = @id" })
            Assert.Contains("ledger_integrity", (await Assert.ThrowsAsync<PostgresException>(() => SqlAsync<object>(sql, ("id", po)))).MessageText);

        var outsider = (await (await fx.NewCompanyAsync()).UserAsync("Approver")).Api;
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{co.Base}/workflows/document/PurchaseOrder/{po}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{co.Base}/workflows/document/PurchaseOrder/{Guid.NewGuid()}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{co.Base}/workflows/document/Invoice/{po}")).Status);
    }

    [PgFact]
    public async Task Nobody_decides_two_steps_or_a_document_of_their_own()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser", Head, Director)).Api;
        var both = (await co.UserAsync(Head, Director)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);

        // The preparer holds both roles and may decide neither step.
        var po = await OrderAsync(co, maker, 50m);
        Assert.StartsWith("Maker-checker", S((await ApproveAsync(co, maker, po)).Body!, "title"));
        Assert.StartsWith("Maker-checker", S((await maker.PostAsync($"{co.Base}/purchase-orders/{po}/reject", new { reason = "x" })).Body!, "title"));
        Assert.Empty(await InboxAsync(co, maker));
        Assert.False(B(await StatusAsync(co, maker, "PurchaseOrder", po), "yourTurn"));

        // Someone else with both roles decides one step only.
        Ok(await ApproveAsync(co, both, po));
        Refused(await ApproveAsync(co, both, po), "You already approved step 1 (Department head check); another person must decide step 2 (Director check).");
        Refused(await both.PostAsync($"{co.Base}/purchase-orders/{po}/reject", new { reason = "x" }),
            "You already approved step 1 (Department head check); another person must decide step 2 (Director check).");
        Assert.Empty(await InboxAsync(co, both));
        Assert.Equal("Approved", S(Ok(await ApproveAsync(co, director, po)), "status"));
    }

    [PgFact]
    public async Task A_rejection_returns_it_and_the_chain_starts_again()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);
        var po = await OrderAsync(co, maker, 50m);
        Ok(await head.PostAsync($"{co.Base}/approvals/purchase-orders/{po}/approve", new { note = "First look" }));

        Assert.Equal(HttpStatusCode.BadRequest, (await director.PostAsync($"{co.Base}/purchase-orders/{po}/reject", new { reason = "" })).Status);
        var back = Ok(await director.PostAsync($"{co.Base}/purchase-orders/{po}/reject", new { reason = "Ask for a better price" }));
        Assert.Equal(("Draft", "Ask for a better price"), (S(back, "status"), S(back, "rejectionReason")));
        var draft = await StatusAsync(co, maker, "PurchaseOrder", po);
        Assert.Equal(["Department head check: Pending", "Director check: Pending"], Steps(draft));
        Assert.Equal(["Director check: Rejected", "Department head check: Approved"], Steps(draft, "earlier"));

        // The first approval was given for what was sent then: it does not carry over.
        Ok(await maker.PostAsync($"{co.Base}/purchase-orders/{po}/submit"));
        Refused(await ApproveAsync(co, director, po), "Step 1 (Department head check) is decided by the role 'Department head'.");
        var again = await StatusAsync(co, head, "PurchaseOrder", po);
        Assert.Equal((1, true), (again["nextPendingStepOrder"]!.GetValue<int>(), B(again, "yourTurn")));
        Ok(await ApproveAsync(co, head, po));
        Assert.Equal("Approved", S(Ok(await ApproveAsync(co, director, po)), "status"));
        var done = await StatusAsync(co, maker, "PurchaseOrder", po);
        Assert.Equal(["Department head check: Approved", "Director check: Approved"], Steps(done));
        Assert.Equal(2, done["earlier"]!.AsArray().Count);
    }

    [PgFact]
    public async Task A_journal_under_a_chain_is_posted_once_with_the_last_step()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Accountant")).Api;
        var head = (await co.UserAsync(Head)).Api;
        await RoleAsync(co, "Manager", 50000m, "company.view", "journal.view", "journal.approve");
        var manager = (await co.UserAsync("Manager")).Api;

        // A last step that could not approve the amounts of the chain is refused; the chain ends where the manager's limit ends.
        var open = await co.Admin.PostAsync($"{co.Base}/workflows", ChainBody(co, "Journal", 1000m, null, true, Head, "Manager"));
        Assert.Equal("workflow.role_rights", open.Code);
        Assert.Equal("The role 'Manager' decides the last step, but its approval limit 50000.00 is lower than the amounts of this chain.", S(open.Body!, "title"));
        Ok(await co.Admin.PostAsync($"{co.Base}/workflows", ChainBody(co, "Journal", 1000m, 50000m, true, Head, "Manager")));

        async Task<Guid> JournalAsync(decimal amount) => Id(Created(await co.CreateAsync(maker, "2026-05-10", [new("1110", amount, 0), new("3100", 0, amount)])));
        async Task<decimal> CashAsync() => Ok(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"))["rows"]!.AsArray()
            .Where(r => S(r!, "code") == "1110").Sum(r => D(r!, "periodDebit"));

        // Posting around the chain is refused; outside its amounts the maker posts as before.
        var j = await JournalAsync(20000m);
        var direct = await maker.PostAsync($"{co.Base}/journals/{j}/post");
        Assert.Equal("journal.approval_required", direct.Code);
        Assert.Equal("An approval chain applies to this journal: submit it for approval instead.", S(direct.Body!, "title"));
        Assert.Equal("Posted", S(Ok(await maker.PostAsync($"{co.Base}/journals/{await JournalAsync(999m)}/post")), "status"));
        Assert.Equal("Posted", S(Ok(await maker.PostAsync($"{co.Base}/journals/{await JournalAsync(50000.01m)}/post")), "status"));
        const decimal before = 999m + 50000.01m;

        Ok(await maker.PostAsync($"{co.Base}/journals/{j}/submit"));
        Assert.Equal("PendingApproval", S(Ok(await head.PostAsync($"{co.Base}/journals/{j}/approve")), "status"));
        Assert.Equal(before, await CashAsync());

        // The manager's limit was lowered meanwhile: the last step fails as a whole, and the set-up page says why documents wait.
        await RoleAsync(co, "Manager", 5000m, "company.view", "journal.view", "journal.approve");
        var over = await manager.PostAsync($"{co.Base}/journals/{j}/approve");
        Refused(over, "Journal value 20000.00 exceeds your approval limit.");
        Assert.Equal(1, await RecordsAsync(j));
        var listed = Ok(await co.Admin.GetAsync($"{co.Base}/workflows?documentType=Journal")).AsArray().Single()!;
        Assert.Contains("The role 'Manager' decides the last step, but its approval limit 5000.00 is lower than the amounts of this chain.", listed["warnings"]!.AsArray().Select(w => w!.GetValue<string>()));

        await RoleAsync(co, "Manager", null, "company.view", "journal.view", "journal.approve");
        Assert.Equal("Posted", S(Ok(await manager.PostAsync($"{co.Base}/journals/{j}/approve")), "status"));
        Ok(await manager.PostAsync($"{co.Base}/journals/{j}/approve"));
        Assert.Equal(before + 20000m, await CashAsync());
    }

    [PgFact]
    public async Task A_supplier_bill_under_a_chain_is_not_posted_before_the_last_step()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Accountant")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await ChainAsync(co, "SupplierInvoice", 5000m, Head, Director);
        var supplier = await co.SupplierAsync();

        async Task<JsonNode> PostAsync(string number, decimal rate)
        {
            var bill = Created(await maker.PostAsync($"{co.Base}/supplier-invoices", new { branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = number,
                invoiceDate = "2026-05-20", postingDate = "2026-05-20", lines = new[] { new { accountId = co.Accounts["5400"], description = "Repairs", quantity = 1m, rate, gstRate = 0m } } }));
            return Ok(await maker.PostAsync($"{co.Base}/supplier-invoices/{Id(bill)}/post"));
        }

        Assert.Equal("Posted", S(await PostAsync("B-1", 4999m), "status"));
        var waiting = await PostAsync("B-2", 5000m);         // nothing is wrong with the bill: it waits only for the chain
        Assert.Equal("PendingApproval", S(waiting, "status"));
        Assert.Null(waiting["journalId"]);
        var id = Id(waiting);
        Assert.Equal("supplier-invoices", S(Assert.Single(await InboxAsync(co, head)), "kind"));
        Assert.Equal("PendingApproval", S(Ok(await head.PostAsync($"{co.Base}/supplier-invoices/{id}/approve")), "status"));
        Assert.Equal(1, await AuditAsync(id, "supplier_invoice.submitted"));

        // Through the chain's own address, with a comment.
        var status = Ok(await director.PostAsync($"{co.Base}/workflows/document/SupplierInvoice/{id}/decide", new { decision = "Approved", comment = "Pay on time" }));
        Assert.True(B(status, "allStepsApproved"));
        Assert.Equal("Pay on time", S(status["steps"]![1]!, "comment"));
        var posted = Ok(await maker.GetAsync($"{co.Base}/supplier-invoices/{id}"));
        Assert.Equal("Posted", S(posted, "status"));
        Assert.NotNull(posted["journalId"]);

        // Rejecting there needs a reason, like everywhere.
        var other = Id(await PostAsync("B-3", 6000m));
        var bare = await head.PostAsync($"{co.Base}/workflows/document/SupplierInvoice/{other}/decide", new { decision = "Rejected" });
        Assert.True((int)bare.Status is 400 or 422, bare.Body?.ToJsonString());
        var rejected = Ok(await head.PostAsync($"{co.Base}/workflows/document/SupplierInvoice/{other}/decide", new { decision = "Rejected", comment = "Wrong supplier" }));
        Assert.Equal(["Department head check: Rejected"], Steps(rejected, "earlier"));
        Assert.Equal("Draft", S(Ok(await maker.GetAsync($"{co.Base}/supplier-invoices/{other}")), "status"));
    }

    [PgFact]
    public async Task A_sales_order_follows_its_chain()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Sales")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await ChainAsync(co, "SalesOrder", 1000m, Head, Director);
        var customer = await co.CustomerAsync();

        async Task<JsonNode> SubmitAsync(decimal rate)
        {
            var o = Created(await maker.PostAsync($"{co.Base}/sales-orders", new { branchId = co.HeadOffice, customerId = customer, orderDate = "2026-05-01",
                lines = new[] { new { accountId = co.Accounts["4100"], description = "Widget", hsnCode = "8471", quantity = 1m, uom = "nos", rate, discountPercent = 0m, gstRate = 0m } } }));
            return Ok(await maker.PostAsync($"{co.Base}/sales-orders/{Id(o)}/submit"));
        }

        Assert.Equal("Approved", S(await SubmitAsync(999m), "status"));
        var so = await SubmitAsync(1000m);
        Assert.Equal("PendingApproval", S(so, "status"));
        Refused(await director.PostAsync($"{co.Base}/sales-orders/{Id(so)}/approve"), "Step 1 (Department head check) is decided by the role 'Department head'.");
        Assert.Equal("PendingApproval", S(Ok(await head.PostAsync($"{co.Base}/sales-orders/{Id(so)}/approve")), "status"));
        Assert.Equal("Approved", S(Ok(await director.PostAsync($"{co.Base}/sales-orders/{Id(so)}/approve")), "status"));

        var other = await SubmitAsync(2000m);
        var back = Ok(await head.PostAsync($"{co.Base}/approvals/sales-orders/{Id(other)}/reject", new { reason = "Check the credit first" }));
        Assert.Equal("Draft", S(back["item"]!, "status"));
        Assert.Equal("Check the credit first", S(Ok(await maker.GetAsync($"{co.Base}/sales-orders/{Id(other)}")), "rejectionReason"));
    }

    [PgFact]
    public async Task A_production_order_is_released_only_when_its_planned_cost_is_approved()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Storekeeper")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var (director, directorId) = await co.UserAsync(Director);
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        async Task<Guid> ItemAsync(string code, string name) =>
            Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code, name, unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m })));
        var (rm, screw, fg) = (await ItemAsync("RM", "Sheet"), await ItemAsync("SCREW", "Screw"), await ItemAsync("FG", "Box"));
        var stock = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind = "Opening", adjustmentDate = "2026-05-01", reason = "opening",
            lines = new[] { new { itemId = rm, quantity = 100m, unitCost = 10m } } }));
        Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(stock)}/submit"));
        var bom = Ok(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new { code = "BOM-FG", name = "Box BOM", finishedItemId = fg, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = rm, quantity = 2m, scrapPercent = 0m }, new { componentItemId = screw, quantity = 4m, scrapPercent = 0m } } }));
        var m = $"{co.Base}/manufacturing/orders";
        async Task<Guid> DraftAsync(decimal quantity) => Id(Created(await maker.PostAsync(m, new { branchId = co.HeadOffice, bomId = Id(bom), sourceWarehouseId = wh, targetWarehouseId = wh,
            orderDate = "2026-05-10", plannedDate = "2026-05-15", plannedQuantity = quantity, overheadCost = 50m, overheadAccountId = co.Accounts["5400"] })));
        await ChainAsync(co, "ProductionOrder", 250m, Head, Director);

        // 9 boxes: 18 sheets at 10.00 and 50.00 overhead are below the chain. Screws were never bought, so nobody knows their cost.
        Assert.Equal("Released", S(Ok(await maker.PostAsync($"{m}/{await DraftAsync(9m)}/release")), "status"));

        var mo = await DraftAsync(10m);
        Assert.Equal(["Department head check: Pending", "Director check: Pending"], Steps(await StatusAsync(co, maker, "ProductionOrder", mo)));
        var sent = Ok(await maker.PostAsync($"{m}/{mo}/release"));
        Assert.Equal(("PendingApproval", 250m), (S(sent, "status"), D(sent, "plannedCost")));
        Assert.Null(sent["number"]);
        Ok(await maker.PostAsync($"{m}/{mo}/release"));       // pressing it again sends nothing twice
        Assert.Equal(1, await AuditAsync(mo, "production_order.submitted"));
        Assert.Equal("production.state", (await maker.PostAsync($"{m}/{mo}/issue", new { issueDate = "2026-05-12" })).Code);
        Assert.Equal("production.state", (await maker.PostAsync($"{m}/{mo}/reschedule", new { plannedDate = "2026-05-20", reason = "later" })).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await maker.PostAsync($"{m}/{mo}/approve")).Status);

        var item = Assert.Single(await InboxAsync(co, head));
        Assert.Equal(("production-orders", "FG · Box", 250m), (S(item, "kind"), S(item, "title"), D(item, "amount")));
        var detail = Ok(await head.GetAsync($"{co.Base}/approvals/production-orders/{mo}"));
        string Field(string label) => S(detail["fields"]!.AsArray().Single(f => S(f!, "label") == label)!, "value");
        Assert.Equal(("₹250.00", "SCREW", "10 NOS", "1 of 2: Department head check (Department head)"), (Field("Planned cost"), Field("Cost not known"), Field("Quantity"), Field("Approval step")));
        Assert.Equal(("RM · Sheet", "20 NOS × ₹10.00", 200m), (S(detail["lines"]![0]!, "description"), S(detail["lines"]![0]!, "detail"), D(detail["lines"]![0]!, "amount")));
        Assert.Null(detail["lines"]![1]!["amount"]);

        Assert.Equal("PendingApproval", S(Ok(await head.PostAsync($"{m}/{mo}/approve")), "status"));
        var released = Ok(await director.PostAsync($"{co.Base}/approvals/production-orders/{mo}/approve"));
        Assert.Equal("Released", S(released["item"]!, "status"));
        var order = Ok(await maker.GetAsync($"{m}/{mo}"));
        Assert.NotNull(order["number"]);
        Assert.Equal(directorId, order["approvedBy"]!.GetValue<Guid>());
        Ok(await director.PostAsync($"{m}/{mo}/approve"));
        Assert.Equal(1, await AuditAsync(mo, "production_order.released"));

        // Rejected: back to the preparer with the reason, who sends it again or cancels it.
        var second = await DraftAsync(20m);
        Ok(await maker.PostAsync($"{m}/{second}/release"));
        Assert.Equal(HttpStatusCode.BadRequest, (await head.PostAsync($"{m}/{second}/reject", new { reason = "" })).Status);
        var back = Ok(await head.PostAsync($"{m}/{second}/reject", new { reason = "Too many" }));
        Assert.Equal(("Draft", "Too many"), (S(back, "status"), S(back, "rejectionReason")));
        var resent = Ok(await maker.PostAsync($"{m}/{second}/release"));
        Assert.Equal("PendingApproval", S(resent, "status"));
        Assert.Null(resent["rejectionReason"]);
        Assert.Equal("Cancelled", S(Ok(await maker.PostAsync($"{m}/{second}/cancel", new { reason = "Not needed" })), "status"));
        Assert.Empty(await InboxAsync(co, head));

        // Without the production module nothing of it can be read or decided anywhere.
        var third = await DraftAsync(20m);
        Ok(await maker.PostAsync($"{m}/{third}/release"));
        Assert.Single(await InboxAsync(co, head));
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PP" } }));
        Assert.Empty(await InboxAsync(co, head));
        foreach (var r in new[]
        {
            await head.GetAsync($"{co.Base}/approvals/production-orders/{third}"), await head.PostAsync($"{co.Base}/approvals/production-orders/{third}/approve"),
            await head.GetAsync($"{co.Base}/workflows/document/ProductionOrder/{third}"), await head.PostAsync($"{co.Base}/workflows/document/ProductionOrder/{third}/decide", new { decision = "Approved" }),
            await head.PostAsync($"{m}/{third}/approve"),
        })
            Refused(r, "The Production (BOMs, MRP, shop floor) module is switched off for this company.");
        Assert.Equal(0, await RecordsAsync(third));
    }

    [PgFact]
    public async Task A_stock_adjustment_is_decided_by_what_the_stock_is_worth_also_when_it_goes_out()
    {
        var co = await CompanyAsync();
        await RoleAsync(co, "Junior", 1000m, "company.view", "inventory.view", "inventory.approve");
        var maker = (await co.UserAsync("Storekeeper")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        var (junior, juniorId) = await co.UserAsync("Junior");
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        async Task<Guid> ItemAsync(string code, bool batch) =>
            Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code, name = code, unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m, trackBatch = batch })));
        var (sheet, paint) = (await ItemAsync("SHEET", false), await ItemAsync("PAINT", true));
        async Task<(Guid Id, string Status)> SendAsync(string kind, params object[] lines)
        {
            var id = Id(Created(await maker.PostAsync($"{co.Base}/stock-adjustments", new { warehouseId = wh, kind, adjustmentDate = "2026-05-10", reason = $"{kind} for a test", lines })));
            return (id, S(Ok(await maker.PostAsync($"{co.Base}/stock-adjustments/{id}/submit")), "status"));
        }
        // 100 sheets at 40.00 and 60.00 on average, 50 tins in two batches at 10.00.
        Assert.Equal("Posted", (await SendAsync("Opening", new { itemId = sheet, quantity = 50m, unitCost = 40m }, new { itemId = paint, quantity = 20m, unitCost = 10m, batchNo = "B1" })).Status);
        Assert.Equal("Posted", (await SendAsync("Opening", new { itemId = sheet, quantity = 50m, unitCost = 60m }, new { itemId = paint, quantity = 30m, unitCost = 10m, batchNo = "B2" })).Status);
        await ChainAsync(co, "StockAdjustment", 1000m, Head, Director);

        // An issue names no price: what goes out is worth its average cost.
        Assert.Equal("Posted", (await SendAsync("Issue", new { itemId = sheet, quantity = 19m })).Status);
        var issue = await SendAsync("Issue", new { itemId = sheet, quantity = 20m });
        Assert.Equal("PendingApproval", issue.Status);
        var waiting = Assert.Single(await InboxAsync(co, head, "stock-adjustments"));
        Assert.Equal((issue.Id, 1000m), (Id(waiting), D(waiting, "amount")));
        var detail = Ok(await director.GetAsync($"{co.Base}/approvals/stock-adjustments/{issue.Id}"));
        Assert.Contains(detail["fields"]!.AsArray(), f => S(f!, "label") == "Estimated value" && S(f!, "value").EndsWith("1,000.00"));
        Assert.Equal(1000m, D(detail["lines"]![0]!, "amount"));

        // A count is worth its difference from the books, whichever way it goes, and not all that was counted: 81 sheets and 20 tins of B1 are in the books.
        var small = await SendAsync("Count", new { itemId = sheet, quantity = 80m }, new { itemId = paint, quantity = 21m, batchNo = "B1" });
        Assert.Equal("Posted", small.Status);        // 50.00 missing and 10.00 found
        var count = await SendAsync("Count", new { itemId = sheet, quantity = 65m, unitCost = 1m }, new { itemId = paint, quantity = 46m, unitCost = 11m, batchNo = "B1" });
        Assert.Equal("PendingApproval", count.Status);       // 15 sheets missing at 50.00, 25 tins found at 11.00: 750.00 and 275.00
        Assert.Equal(1025m, D(Ok(await head.GetAsync($"{co.Base}/approvals/stock-adjustments/{count.Id}"))["item"]!, "amount"));

        // Both people of the chain decide, and what is posted is what they read.
        Ok(await head.PostAsync($"{co.Base}/stock-adjustments/{issue.Id}/approve"));
        Assert.Equal(-1000m, D(Ok(await director.PostAsync($"{co.Base}/stock-adjustments/{issue.Id}/approve")), "totalValue"));

        // The books have changed while the count waited: of 60 sheets 65 were counted, 5 more at 1.00. That and the tins are worth less than the chain asks for.
        Assert.Equal(280m, D(Ok(await director.GetAsync($"{co.Base}/approvals/stock-adjustments/{count.Id}"))["item"]!, "amount"));
        Refused(await head.PostAsync($"{co.Base}/stock-adjustments/{count.Id}/approve"), "Missing permission 'inventory.approve'.");
        var posted = Ok(await director.PostAsync($"{co.Base}/stock-adjustments/{count.Id}/approve"));
        Assert.Equal([5m, 275m], posted["lines"]!.AsArray().Select(l => D(l!, "postedValue")));

        // Without a chain, whoever may not approve so much is not asked either. A sheet is worth 3,005.00 / 65 now.
        await SqlAsync<long>("WITH off AS (UPDATE approval_workflows SET is_active = false WHERE company_id = @co RETURNING 1) SELECT count(*) FROM off", ("co", co.Id));
        var name = S(Ok(await co.Admin.GetAsync(co.Base)), "name");
        Ok(await co.Admin.PutAsync(co.Base, new { name, stateCode = "33", requireJournalApproval = false, requirePurchaseApproval = false, requirePaymentApproval = false,
            requireSalesOrderApproval = false, requireStockAdjustmentApproval = true, inventoryValuationMethod = "WeightedAverage" }));
        var (within, above) = (await SendAsync("Issue", new { itemId = sheet, quantity = 1m }), await SendAsync("Issue", new { itemId = sheet, quantity = 22m }));
        await fx.NotifyAsync();
        Task<long> Told(Guid id) => SqlAsync<long>("SELECT count(*) FROM notifications WHERE entity_id = @id AND user_id = @user AND event = 'stock_adjustment.submitted'", ("id", id), ("user", juniorId));
        Assert.Equal((1L, 0L), (await Told(within.Id), await Told(above.Id)));
        Assert.Contains("46.23", await SqlAsync<string>("SELECT body FROM notifications WHERE entity_id = @id AND user_id = @user", ("id", within.Id), ("user", juniorId)));
        Assert.Equal(HttpStatusCode.Forbidden, (await junior.PostAsync($"{co.Base}/stock-adjustments/{above.Id}/approve")).Status);
        Ok(await junior.PostAsync($"{co.Base}/stock-adjustments/{within.Id}/approve"));
    }

    [PgFact]
    public async Task An_amendment_takes_the_chain_of_the_larger_value()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await ChainAsync(co, "PurchaseOrder", 10000m, Head, Director);
        var po = await OrderAsync(co, maker, 500m, "Approved");
        var line = Id(Ok(await maker.GetAsync($"{co.Base}/purchase-orders/{po}"))["lines"]![0]!);
        string Url(string s = "") => $"{co.Base}/purchase-orders/{po}/amendments{s}";
        async Task<JsonNode> AmendAsync(decimal rate) => Created(await maker.PostAsync(Url(), new { reason = "New price", lines = new[] { new { lineId = line, quantity = 10m, rate } } }));

        Assert.Equal("Applied", S(await AmendAsync(900m), "status"));         // 5,000 → 9,000: no chain, applied as before

        // 9,000 → 15,000 passes the chain's minimum.
        var up = await AmendAsync(1500m);
        Assert.Equal("PendingApproval", S(up, "status"));
        var item = Assert.Single(await InboxAsync(co, head));
        Assert.Equal(("po-amendments", 15000m, Id(up)), (S(item, "kind"), D(item, "amount"), Id(item)));
        var detail = Ok(await head.PostAsync($"{co.Base}/approvals/po-amendments/{Id(up)}/approve", new { note = "Checked with the supplier" }));
        Assert.Equal("10 NOS × ₹900.00 → 10 NOS × ₹1,500.00 + GST 0%", S(detail["lines"]![0]!, "detail"));
        Assert.Equal(9000m, D(Ok(await maker.GetAsync($"{co.Base}/purchase-orders/{po}")), "totalAmount"));
        Refused(await head.PostAsync(Url($"/{Id(up)}/approve")), "You already approved step 1 (Department head check); another person must decide step 2 (Director check).");
        Assert.Equal("Applied", S(Ok(await director.PostAsync(Url($"/{Id(up)}/approve"))), "status"));
        Assert.Equal(15000m, D(Ok(await maker.GetAsync($"{co.Base}/purchase-orders/{po}")), "totalAmount"));

        // Lowering an order of that value is decided by the same people: 15,000 → 5,000.
        var down = await AmendAsync(500m);
        Assert.Equal("PendingApproval", S(down, "status"));
        Assert.Equal(["Department head check: Pending", "Director check: Pending"], Steps(await StatusAsync(co, maker, "PurchaseOrderAmendment", Id(down))));
        var rejected = Ok(await head.PostAsync($"{co.Base}/approvals/po-amendments/{Id(down)}/reject", new { reason = "Keep the price" }));
        Assert.Equal("Rejected", S(rejected["item"]!, "status"));
        Assert.Equal(["Department head check: Rejected"], Steps(await StatusAsync(co, maker, "PurchaseOrderAmendment", Id(down))));
        Assert.Equal(15000m, D(Ok(await maker.GetAsync($"{co.Base}/purchase-orders/{po}")), "totalAmount"));
        Assert.Equal(HttpStatusCode.NotFound, (await head.PostAsync($"{co.Base}/approvals/po-amendments/{Guid.NewGuid()}/approve")).Status);
    }

    [PgFact]
    public async Task Waiting_documents_follow_the_chain_as_it_is_now()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var chain = await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);
        Task<ApiResult> ChangeAsync(bool active, params string[] roles) => co.Admin.PutAsync($"{co.Base}/workflows/{chain}", ChainBody(co, "PurchaseOrder", 0m, null, active, roles));
        var po = await OrderAsync(co, maker, 50m);
        Ok(await ApproveAsync(co, head, po));

        // Another role in the second place: the first approval stands.
        Ok(await ChangeAsync(true, Head, "Approver"));
        Refused(await ApproveAsync(co, director, po), "Step 2 (Approver check) is decided by the role 'Approver'.");
        Assert.True(B(await StatusAsync(co, approver, "PurchaseOrder", po), "yourTurn"));

        // Another role in the first place: that step was not decided by it, so it is open again.
        Ok(await ChangeAsync(true, Director, "Approver"));
        Refused(await ApproveAsync(co, approver, po), "Step 1 (Director check) is decided by the role 'Director'.");
        var changed = await StatusAsync(co, director, "PurchaseOrder", po);
        Assert.Equal(["Director check: Pending", "Approver check: Pending"], Steps(changed));
        Assert.Equal(["Department head check: Approved"], Steps(changed, "earlier"));

        // Shortened to what is already approved: one ordinary approval is left, by someone else than the preparer.
        Ok(await ChangeAsync(false, Head));
        Ok(await ChangeAsync(false, Head, Director));
        var second = await OrderAsync(co, maker, 60m, "Approved");       // the chain is off: this company approves nothing itself
        Assert.NotEqual(po, second);

        // Switched off while the first still waits: whoever may approve purchase orders does, and nobody without the permission.
        Assert.Null((await StatusAsync(co, director, "PurchaseOrder", po))["workflowId"]);
        Assert.Equal(HttpStatusCode.Forbidden, (await ApproveAsync(co, head, po)).Status);
        var left = Assert.Single(await InboxAsync(co, director));
        Assert.Equal(po, Id(left));
        Assert.Null(left["step"]);
        Assert.Equal("Approved", S(Ok(await ApproveAsync(co, director, po)), "status"));
    }

    [PgFact]
    public async Task The_highest_minimum_decides_and_old_entries_do_not_count()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var head = (await co.UserAsync(Head)).Api;
        Ok(await co.Admin.PostAsync($"{co.Base}/workflows", ChainBody(co, "PurchaseOrder", 100m, 5000m, true, Director)));
        await ChainAsync(co, "PurchaseOrder", 1000m, Head, Director);
        Ok(await co.Admin.PostAsync($"{co.Base}/workflows", ChainBody(co, "PurchaseOrder", 2000m, null, false, Director)));      // not active
        async Task<string?> ChainOfAsync(decimal rate) => (await StatusAsync(co, maker, "PurchaseOrder", await DraftOrderAsync(co, maker, rate)))["workflowName"]?.GetValue<string>();
        Assert.Null(await ChainOfAsync(9m));
        Assert.Equal("PurchaseOrder from 100", await ChainOfAsync(10m));
        Assert.Equal("PurchaseOrder from 100", await ChainOfAsync(99.99m));
        Assert.Equal("PurchaseOrder from 1000", await ChainOfAsync(100m));
        Assert.Equal("PurchaseOrder from 1000", await ChainOfAsync(600m));

        // Before chains decided on documents, an approval could be noted for any document, by anyone with the role. Such an entry has no step name.
        var po = await OrderAsync(co, maker, 100m);
        var step = await SqlAsync<Guid>("SELECT s.workflow_id FROM approval_workflow_steps s JOIN approval_workflows w ON w.id = s.workflow_id WHERE w.company_id = @c AND w.min_amount = 1000 LIMIT 1", ("c", co.Id));
        await SqlAsync<Guid>("""
            INSERT INTO document_approval_records (id, company_id, entity_type, entity_id, workflow_id, step_order, role_id, decided_by, decided_at, decision, created_at)
            VALUES (gen_random_uuid(), @c, 'PurchaseOrder', @po, @w, 1, @r, (SELECT id FROM users LIMIT 1), now(), 'Approved', now()) RETURNING id
            """, ("c", co.Id), ("po", po), ("w", step), ("r", co.Roles[Head]));
        var status = await StatusAsync(co, head, "PurchaseOrder", po);
        Assert.Equal((1, true), (status["nextPendingStepOrder"]!.GetValue<int>(), B(status, "yourTurn")));
        Assert.Empty(status["earlier"]!.AsArray());
    }

    [PgFact]
    public async Task A_role_for_one_branch_decides_for_that_branch_only()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var blr = Id(Ok(await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })));
        async Task<Api> UserAsync(params (string Role, Guid? Branch)[] grants)
        {
            var email = $"u{Guid.NewGuid():N}@test.rajex";
            Ok(await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch user", initialPassword = ApiFixture.UserPassword,
                roles = grants.Select(g => new { roleId = co.Roles[g.Role], branchId = g.Branch }) }));
            return await fx.LoginAsync(email, ApiFixture.UserPassword);
        }
        var bengaluru = await UserAsync((Head, blr));
        var headOffice = await UserAsync((Head, co.HeadOffice), ("Viewer", null));       // sees every branch, is head of one
        await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);
        var po = await DraftOrderAsync(co, maker, 50m, blr);
        Ok(await maker.PostAsync($"{co.Base}/purchase-orders/{po}/submit"));

        Assert.Empty(await InboxAsync(co, headOffice));
        Refused(await ApproveAsync(co, headOffice, po), "Step 1 (Department head check) is decided by the role 'Department head'.");
        Assert.False(B(await StatusAsync(co, headOffice, "PurchaseOrder", po), "yourTurn"));
        Assert.Equal(po, Id(Assert.Single(await InboxAsync(co, bengaluru))));
        Ok(await ApproveAsync(co, bengaluru, po));

        var home = await OrderAsync(co, maker, 50m);
        Assert.Equal(HttpStatusCode.NotFound, (await bengaluru.GetAsync($"{co.Base}/workflows/document/PurchaseOrder/{home}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ApproveAsync(co, bengaluru, home)).Status);
    }

    [PgFact]
    public async Task Two_people_at_the_same_moment_decide_one_step_once()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        Api[] heads = [(await co.UserAsync(Head)).Api, (await co.UserAsync(Head)).Api, (await co.UserAsync(Head)).Api];
        await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);
        for (var i = 0; i < 3; i++)
        {
            var po = await OrderAsync(co, maker, 50m);
            var answers = await Task.WhenAll(heads.Select(h => ApproveAsync(co, h, po)));
            Assert.Single(answers, a => a.Status == HttpStatusCode.OK);
            foreach (var late in answers.Where(a => a.Status != HttpStatusCode.OK)) Refused(late, "Step 2 (Director check) is decided by the role 'Director'.");
            Assert.Equal(1, await RecordsAsync(po));
            Assert.Equal("PendingApproval", await OrderStatusAsync(co, po));
        }
    }

    [PgFact]
    public async Task The_people_of_each_step_are_told_when_it_is_their_turn()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await RoleAsync(co, "Small director", 100m, "company.view", "purchase.view", "purchase.approve");
        var small = (await co.UserAsync("Small director", Director)).Api;                   // holds the step's role too, and its unlimited approval
        async Task<List<JsonNode>> NewsAsync(Api api)
        {
            await fx.NotifyAsync();
            return Ok(await api.GetAsync($"{co.Base}/notifications"))["page"]!["items"]!.AsArray().Select(n => n!).ToList();
        }
        static bool Open(JsonNode n) => n["resolvedAt"] is null;
        await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);
        var po = await OrderAsync(co, maker, 50m);

        // Not every approver is asked, only the people who decide the first step.
        var asked = Assert.Single(await NewsAsync(head));
        Assert.EndsWith("awaits your approval", S(asked, "title"));
        Assert.Equal("Amount ₹500.00 · Step 1 of 2: Department head check", S(asked, "body"));
        Assert.Empty(await NewsAsync(director));
        Assert.Empty(await NewsAsync(co.Admin));

        Ok(await ApproveAsync(co, head, po));
        var next = Assert.Single(await NewsAsync(director));
        Assert.Equal("Amount ₹500.00 · Step 2 of 2: Director check", S(next, "body"));
        Assert.True(Open(next));
        Assert.Single(await NewsAsync(small));
        Assert.False(Open(Assert.Single(await NewsAsync(head))));              // their step is done
        Assert.Empty(await NewsAsync(maker));                                   // nothing is decided yet

        Ok(await ApproveAsync(co, director, po));
        Assert.Contains("was approved by Test Director", S(Assert.Single(await NewsAsync(maker)), "title"));
        Assert.False(Open(Assert.Single(await NewsAsync(small))));

        // Sent, rejected and sent again before anyone was told: one request, for the step it is at now.
        var second = await OrderAsync(co, maker, 60m);
        Ok(await head.PostAsync($"{co.Base}/purchase-orders/{second}/reject", new { reason = "Wrong quantity" }));
        Ok(await maker.PostAsync($"{co.Base}/purchase-orders/{second}/submit"));
        Ok(await ApproveAsync(co, head, second));
        Assert.Single(await NewsAsync(director), Open);
        Assert.Single(await NewsAsync(head));
        Assert.Contains(await NewsAsync(maker), n => n["body"]?.GetValue<string>() == "Reason: Wrong quantity");
        Ok(await ApproveAsync(co, director, second));

        // Amendments are asked for and answered like orders.
        var line = Id(Ok(await maker.GetAsync($"{co.Base}/purchase-orders/{po}"))["lines"]![0]!);
        var a = Id(Created(await maker.PostAsync($"{co.Base}/purchase-orders/{po}/amendments", new { reason = "New price", lines = new[] { new { lineId = line, quantity = 10m, rate = 70m } } })));
        var number = S(Ok(await maker.GetAsync($"{co.Base}/purchase-orders/{po}")), "number");
        var amendment = Assert.Single(await NewsAsync(head), Open);
        Assert.Equal(($"Amendment 1 of purchase order {number} awaits your approval", "Amount ₹700.00 · Step 1 of 2: Department head check · New price", $"purchase-orders/{po}"),
            (S(amendment, "title"), S(amendment, "body"), S(amendment, "link")));
        Ok(await head.PostAsync($"{co.Base}/purchase-orders/{po}/amendments/{a}/reject", new { reason = "Too high" }));
        var answer = (await NewsAsync(maker))[0];
        Assert.Equal(($"Amendment 1 of purchase order {number} was rejected by Test Department head", "Reason: Too high"), (S(answer, "title"), S(answer, "body")));
        Assert.DoesNotContain(await NewsAsync(head), Open);
    }

    [PgFact]
    public async Task The_dashboard_counts_what_waits_for_the_reader()
    {
        var co = await CompanyAsync();
        var maker = (await co.UserAsync("Purchaser")).Api;
        var head = (await co.UserAsync(Head)).Api;
        var director = (await co.UserAsync(Director)).Api;
        await ChainAsync(co, "PurchaseOrder", 0m, Head, Director);
        async Task<int?> CountAsync(Api api) => Ok(await api.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2026-06-30"))["approvals"]!.AsArray()
            .FirstOrDefault(a => S(a!, "kind") == "purchase-orders")?["count"]!.GetValue<int>();

        Assert.Null(await CountAsync(head));                 // no approval permission and nothing to decide: no line
        Assert.Equal(0, await CountAsync(director));
        var po = await OrderAsync(co, maker, 50m);
        Assert.Equal(1, await CountAsync(head));
        Assert.Equal(0, await CountAsync(director));
        Assert.Null(await CountAsync(maker));
        Ok(await ApproveAsync(co, head, po));
        Assert.Null(await CountAsync(head));
        Assert.Equal(1, await CountAsync(director));
    }

    [PgFact]
    public async Task A_chain_that_could_never_finish_is_refused_or_flagged()
    {
        var co = await CompanyAsync();
        Task<ApiResult> SaveAsync(bool active, params string[] roles) => co.Admin.PostAsync($"{co.Base}/workflows", ChainBody(co, "PurchaseOrder", roles.Length, null, active, roles));
        void Unusable(ApiResult r, string text) { Assert.Equal("workflow.role_rights", r.Code); Assert.Equal(text, S(r.Body!, "title")); }

        Unusable(await SaveAsync(true, "Production", Director), "The role 'Production' cannot open these documents: it needs the permission 'purchase.view'.");
        Unusable(await SaveAsync(true, Director, Head), "The role 'Department head' decides the last step: it needs the permission 'purchase.approve'.");
        var viewer = (await co.UserAsync("Viewer")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/workflows", ChainBody(co, "PurchaseOrder", 1m, null, true, Head, Director))).Status);

        // Kept but switched off, it does nothing and may be incomplete.
        Assert.False(B(Ok(await SaveAsync(false, Director, Head, Head)), "isActive"));

        // Two steps of one role need two people.
        await co.UserAsync(Head);
        await co.UserAsync(Director);
        var two = Ok(await SaveAsync(true, Head, Head, Head, Director));
        Assert.Equal([1, 1, 1, 1], two["steps"]!.AsArray().Select(s => s!["people"]!.GetValue<int>()));
        Assert.Equal(["The role 'Department head' decides 3 step(s), but only 1 active user(s) hold it."], two["warnings"]!.AsArray().Select(w => w!.GetValue<string>()));
        await co.UserAsync(Head);
        await co.UserAsync(Head);
        var listed = Ok(await co.Admin.GetAsync($"{co.Base}/workflows")).AsArray().Single(w => B(w!, "isActive"))!;
        Assert.Empty(listed["warnings"]!.AsArray());

        // The place in the chain is what counts, not the numbers typed.
        var sparse = Ok(await co.Admin.PostAsync($"{co.Base}/workflows", new { documentType = "Journal", name = "Sparse", minAmount = 0m, isActive = true,
            steps = new[] { new { stepOrder = 7, roleId = co.Roles[Director], label = "Second" }, new { stepOrder = 3, roleId = co.Roles[Head], label = "First" } } }));
        Assert.Equal(["1 First", "2 Second"], sparse["steps"]!.AsArray().Select(s => $"{s!["stepOrder"]} {S(s, "label")}"));
    }
}
