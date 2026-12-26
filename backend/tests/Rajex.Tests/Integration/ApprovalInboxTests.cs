using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>The cross-document approval inbox used by the mobile app.</summary>
[Collection("api")]
public class ApprovalInboxTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();

    private static async Task<Guid> SubmittedJournalAsync(CompanyCtx co, Api maker, decimal amount, string narration)
    {
        var body = new
        {
            branchId = co.HeadOffice, journalDate = "2026-05-10", narration, type = "Manual",
            lines = new object[] { new { accountId = co.Accounts["1121"], debit = amount, credit = 0m }, new { accountId = co.Accounts["3100"], debit = 0m, credit = amount } },
        };
        var c = await maker.PostAsync($"{co.Base}/journals", body);
        c.EnsureStatus(HttpStatusCode.Created);
        var id = Id(c.Body!);
        (await maker.PostAsync($"{co.Base}/journals/{id}/submit")).EnsureOk();
        return id;
    }

    private static async Task<Guid> SubmittedRequisitionAsync(CompanyCtx co, Api purchaser)
    {
        var pr = await purchaser.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = "2026-05-10", notes = "For the new office",
            lines = new[] { new { description = "Printer paper", quantity = 10m, uom = "box", estimatedRate = 95m } },
        });
        pr.EnsureStatus(HttpStatusCode.Created);
        var id = Id(pr.Body!);
        (await purchaser.PostAsync($"{co.Base}/purchase-requisitions/{id}/submit")).EnsureOk();
        return id;
    }

    private static JsonArray Items(ApiResult r) { r.EnsureOk(); return r.Body!["items"]!.AsArray(); }

    [PgFact]
    public async Task Inbox_lists_waiting_documents_with_their_details()
    {
        var co = await fx.NewCompanyAsync();
        var (accountant, _) = await co.UserAsync("Accountant");
        var (purchaser, _) = await co.UserAsync("Purchaser");
        var (approver, _) = await co.UserAsync("Approver");
        var jid = await SubmittedJournalAsync(co, accountant, 12500m, "Capital from the partner");
        var prId = await SubmittedRequisitionAsync(co, purchaser);

        var items = Items(await approver.GetAsync($"{co.Base}/approvals"));
        var j = items.Single(i => Id(i!) == jid)!;
        Assert.Equal("journals", j["kind"]!.GetValue<string>());
        Assert.Equal("Capital from the partner", j["title"]!.GetValue<string>());
        Assert.Equal(12500m, j["amount"]!.GetValue<decimal>());
        Assert.Equal("PendingApproval", j["status"]!.GetValue<string>());
        Assert.False(j["createdByMe"]!.GetValue<bool>());
        Assert.Equal("Journal", j["attachmentType"]!.GetValue<string>());
        var r = items.Single(i => Id(i!) == prId)!;
        Assert.Equal("purchase-requisitions", r["kind"]!.GetValue<string>());
        Assert.Equal(950m, r["amount"]!.GetValue<decimal>());

        // Filter by kind, and the detail with fields and lines.
        Assert.Single(Items(await approver.GetAsync($"{co.Base}/approvals?kind=purchase-requisitions")));
        var d = await approver.GetAsync($"{co.Base}/approvals/journals/{jid}");
        d.EnsureOk();
        var lines = d.Body!["lines"]!.AsArray();
        Assert.Equal(2, lines.Count);
        Assert.Equal(12500m, lines[0]!["amount"]!.GetValue<decimal>());
        Assert.Equal(-12500m, lines[1]!["amount"]!.GetValue<decimal>());
        Assert.Contains(d.Body!["fields"]!.AsArray(), f => f!["label"]!.GetValue<string>() == "Total debit" && f["value"]!.GetValue<string>() == "₹12,500.00");
        var pd = await approver.GetAsync($"{co.Base}/approvals/purchase-requisitions/{prId}");
        Assert.Equal("Printer paper", pd.Body!["lines"]![0]!["description"]!.GetValue<string>());
        Assert.Contains(pd.Body!["fields"]!.AsArray(), f => f!["value"]!.GetValue<string>() == "For the new office");
    }

    [PgFact]
    public async Task Approving_from_the_inbox_uses_the_documents_own_rules()
    {
        var co = await fx.NewCompanyAsync();
        var (accountant, _) = await co.UserAsync("Accountant", "Approver");
        var (approver, _) = await co.UserAsync("Approver");
        var jid = await SubmittedJournalAsync(co, accountant, 5000m, "Owner's capital");

        // The preparer sees it marked as theirs and cannot approve it (maker-checker of the journal service).
        var mine = Items(await accountant.GetAsync($"{co.Base}/approvals")).Single(i => Id(i!) == jid)!;
        Assert.True(mine["createdByMe"]!.GetValue<bool>());
        var self = await accountant.PostAsync($"{co.Base}/approvals/journals/{jid}/approve");
        Assert.Equal(HttpStatusCode.Forbidden, self.Status);   // same answer as POST /journals/{id}/approve
        Assert.Equal("PendingApproval", (await accountant.GetAsync($"{co.Base}/journals/{jid}")).Body!["status"]!.GetValue<string>());

        var ok = await approver.PostAsync($"{co.Base}/approvals/journals/{jid}/approve");
        ok.EnsureOk();
        Assert.Equal("Posted", ok.Body!["item"]!["status"]!.GetValue<string>());
        Assert.DoesNotContain(Items(await approver.GetAsync($"{co.Base}/approvals")), i => Id(i!) == jid);

        // A repeated approval (double tap, retry) changes nothing and posts nothing more.
        var again = await approver.PostAsync($"{co.Base}/approvals/journals/{jid}/approve");
        again.EnsureOk();
        Assert.Equal("Posted", again.Body!["item"]!["status"]!.GetValue<string>());
        var tb = await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31");
        var bank = tb.Body!["rows"]!.AsArray().Single(x => x!["code"]!.GetValue<string>() == "1121")!;
        Assert.Equal(5000m, bank["periodDebit"]!.GetValue<decimal>());
    }

    [PgFact]
    public async Task Rejecting_needs_a_reason_and_returns_the_document()
    {
        var co = await fx.NewCompanyAsync();
        var (purchaser, _) = await co.UserAsync("Purchaser");
        var (approver, _) = await co.UserAsync("Approver");
        var prId = await SubmittedRequisitionAsync(co, purchaser);
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.PostAsync($"{co.Base}/approvals/purchase-requisitions/{prId}/reject", new { })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await approver.PostAsync($"{co.Base}/approvals/purchase-requisitions/{prId}/reject", new { reason = "" })).Status);
        var r = await approver.PostAsync($"{co.Base}/approvals/purchase-requisitions/{prId}/reject", new { reason = "Use the existing stock first" });
        r.EnsureOk();
        Assert.Equal("Rejected", r.Body!["item"]!["status"]!.GetValue<string>());
        Assert.Contains(r.Body!["fields"]!.AsArray(), f => f!["label"]!.GetValue<string>() == "Rejection reason" && f["value"]!.GetValue<string>() == "Use the existing stock first");
        Assert.Equal("Rejected", (await purchaser.GetAsync($"{co.Base}/purchase-requisitions/{prId}")).Body!["status"]!.GetValue<string>());
    }

    [PgFact]
    public async Task Users_see_only_what_they_may_decide()
    {
        var co = await fx.NewCompanyAsync();
        var (accountant, _) = await co.UserAsync("Accountant");
        var (purchaser, _) = await co.UserAsync("Purchaser");
        var (viewer, _) = await co.UserAsync("Viewer");
        var jid = await SubmittedJournalAsync(co, accountant, 700m, "Petty cash top-up");
        var prId = await SubmittedRequisitionAsync(co, purchaser);

        Assert.Empty(Items(await viewer.GetAsync($"{co.Base}/approvals")));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/approvals/journals/{jid}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/approvals/journals/{jid}/approve")).Status);
        // The purchaser approves no journals; requisitions only with purchase.approve.
        Assert.DoesNotContain(Items(await purchaser.GetAsync($"{co.Base}/approvals")), i => Id(i!) == jid);
        Assert.Equal(HttpStatusCode.NotFound, (await co.Admin.GetAsync($"{co.Base}/approvals/unknown-kind/{jid}")).Status);
        // An id of another kind is not found under the wrong kind.
        Assert.Equal(HttpStatusCode.NotFound, (await co.Admin.GetAsync($"{co.Base}/approvals/journals/{prId}")).Status);
        // Another company's documents are invisible.
        var other = await fx.NewCompanyAsync();
        Assert.DoesNotContain(Items(await other.Admin.GetAsync($"{other.Base}/approvals")), i => Id(i!) == jid);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"{other.Base}/approvals/journals/{jid}")).Status);
    }

    [PgFact]
    public async Task Every_kind_is_queried_for_a_user_who_approves_everything()
    {
        var co = await fx.NewCompanyAsync();
        var r = await co.Admin.GetAsync($"{co.Base}/approvals");
        r.EnsureOk();
        Assert.Empty(r.Body!["items"]!.AsArray());
        Assert.Empty(r.Body!["webOnly"]!.AsArray());
        Assert.False(r.Body!["truncated"]!.GetValue<bool>());
        foreach (var kind in Rajex.Infrastructure.Services.ApprovalInboxService.KindNames)
            Assert.Equal(HttpStatusCode.OK, (await co.Admin.GetAsync($"{co.Base}/approvals?kind={kind}")).Status);
    }

    [PgFact]
    public async Task Advances_and_claims_are_decided_with_a_note()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (prep, _) = await co.UserAsync("Payroll");
        var (appr, _) = await co.UserAsync("Payroll approver");
        (await co.Admin.PutAsync($"{co.Base}/payroll-settings", new { salaryPayableAccountId = co.Accounts["2140"], employeeAdvanceAccountId = co.Accounts["1150"] })).EnsureOk();
        var emp = await co.Admin.PostAsync($"{co.Base}/employees", new { branchId = co.HeadOffice, code = "E1", name = "Meena R", employmentType = "Permanent", dateOfJoining = "2026-04-01" });
        emp.EnsureStatus(HttpStatusCode.Created);
        var e1 = Id(emp.Body!);
        var adv = await prep.PostAsync($"{co.Base}/employee-advances", new
        {
            employeeId = e1, advanceDate = "2026-05-20", amount = 5000m, paidFromAccountId = co.Accounts["1121"], monthlyRecovery = 2000m, recoverFrom = "2026-06-01",
        });
        adv.EnsureStatus(HttpStatusCode.Created);
        var claim = await prep.PostAsync($"{co.Base}/reimbursements", new
        {
            employeeId = e1, claimDate = "2026-06-20", description = "Client visit travel", amount = 1200m, expenseAccountId = co.Accounts["5800"],
        });
        claim.EnsureStatus(HttpStatusCode.Created);

        var items = Items(await appr.GetAsync($"{co.Base}/approvals"));
        var a = items.Single(i => Id(i!) == Id(adv.Body!))!;
        Assert.Equal("advances", a["kind"]!.GetValue<string>());
        Assert.Equal("Meena R", a["title"]!.GetValue<string>());
        Assert.Equal("HO", a["branchCode"]!.GetValue<string>());
        var c = items.Single(i => Id(i!) == Id(claim.Body!))!;
        Assert.Equal("Client visit travel", c["subtitle"]!.GetValue<string>());

        var ok = await appr.PostAsync($"{co.Base}/approvals/advances/{Id(adv.Body!)}/approve", new { note = "Approved for medical expense" });
        ok.EnsureOk();
        Assert.Contains(ok.Body!["fields"]!.AsArray(), f => f!["value"]!.GetValue<string>() == "Approved for medical expense");
        var rej = await appr.PostAsync($"{co.Base}/approvals/reimbursements/{Id(claim.Body!)}/reject", new { reason = "Attach the tickets" });
        rej.EnsureOk();
        Assert.Equal("Rejected", rej.Body!["item"]!["status"]!.GetValue<string>());
        Assert.Empty(Items(await appr.GetAsync($"{co.Base}/approvals")));
    }

    [PgFact]
    public async Task Everything_the_dashboard_counts_is_also_in_the_inbox()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var maker = co.Admin;
        var (approver, _) = await co.UserAsync("Approver", "Engineering");
        async Task<Guid> Created(string path, object body)
        {
            var r = await maker.PostAsync($"{co.Base}/{path}", body);
            Assert.True(r.Status is HttpStatusCode.Created or HttpStatusCode.OK, $"{path}: {(int)r.Status} {r.Body?.ToJsonString()}");
            return Id(r.Body!);
        }
        async Task Ok(string path) => (await maker.PostAsync($"{co.Base}/{path}")).EnsureOk();

        // One of each kind that is decided on its own page: supplier bank account, payment proposal, standard cost and engineering change.
        // The amendment and the requisition are decided in the inbox itself.
        var supplier = await co.SupplierAsync();
        await Created($"suppliers/{supplier}/bank-accounts", new { accountName = "Steel Traders", accountNumber = "50100123456789", ifsc = "HDFC0001234", bankName = "HDFC Bank", branchName = "Guindy" });
        var bill = await Created("supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = supplier, supplierInvoiceNumber = "B-1", invoiceDate = "2026-05-01", postingDate = "2026-05-01",
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Work", quantity = 1, rate = 1000m, gstRate = 18 } },
        });
        await Ok($"supplier-invoices/{bill}/post");
        var proposal = await Created("payment-proposals", new
        {
            branchId = co.HeadOffice, proposalDate = "2026-06-01", paymentDate = "2026-06-02", dueOnOrBefore = "2026-06-01", paidFromAccountId = co.Accounts["1121"], mode = "BankTransfer",
        });
        await Ok($"payment-proposals/{proposal}/submit");
        var po = await Created("purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01", expectedDate = "2026-05-15",
            lines = new[] { new { description = "Castings", accountId = co.Accounts["5200"], quantity = 10m, uom = "nos", rate = 100m, gstRate = 18m } },
        });
        await Ok($"purchase-orders/{po}/submit");
        var approved = await approver.PostAsync($"{co.Base}/purchase-orders/{po}/approve");
        approved.EnsureOk();
        await Created($"purchase-orders/{po}/amendments", new { reason = "More needed", expectedDate = "2026-05-25", lines = new[] { new { lineId = Id(approved.Body!["lines"]![0]!), quantity = 12m, rate = 100m } } });
        var nos = Id((await maker.GetAsync($"{co.Base}/units")).Body!.AsArray().Single(u => u!["code"]!.GetValue<string>() == "NOS")!);
        var seal = await Created("items", new { code = "SEAL", name = "Seal", unitId = nos, type = "Stock", hsnCode = "8484", gstRate = 18m });
        var pump = await Created("items", new { code = "PUMP", name = "Pump", unitId = nos, type = "Stock", hsnCode = "8413", gstRate = 18m });
        await Created("standard-costs", new { itemId = seal, effectiveFrom = "2026-04-01", materialCost = 5m, conversionCost = 0m, overheadCost = 0m });
        var bom = await Created("manufacturing/boms", new
        {
            code = "BOM-PUMP", name = "Pump", finishedItemId = pump, outputQuantity = 1m, isActive = true, lines = new[] { new { componentItemId = seal, quantity = 2m, scrapPercent = 0m } },
        });
        var eco = await Created("engineering-changes", new
        {
            branchId = co.HeadOffice, bomId = bom, title = "Viton seal", reason = "Leaks", priority = "Normal", effectiveDate = "2026-06-01", proposedOutputQuantity = 1m,
            lines = new[] { new { componentItemId = seal, quantity = 2m, scrapPercent = 1m } },
        });
        await Ok($"engineering-changes/{eco}/submit");
        await SubmittedRequisitionAsync(co, maker);

        static Dictionary<string, int> Waiting(JsonNode counts) => counts.AsArray()
            .Select(x => (Kind: x!["kind"]!.GetValue<string>(), Count: x["count"]!.GetValue<int>())).Where(x => x.Count > 0).ToDictionary(x => x.Kind, x => x.Count);
        var inbox = await approver.GetAsync($"{co.Base}/approvals");
        var own = Waiting(inbox.Body!["webOnly"]!);
        Assert.Equal(["engineering-changes", "payment-proposals", "standard-costs", "supplier-banks"], own.Keys.Order().ToArray());
        Assert.All(own.Values, n => Assert.Equal(1, n));
        Assert.Equal(["po-amendments", "purchase-requisitions"], Items(inbox).Select(i => i!["kind"]!.GetValue<string>()).Order().ToArray());
        foreach (var g in Items(inbox).GroupBy(i => i!["kind"]!.GetValue<string>())) own.Add(g.Key, g.Count());
        var dashboard = await approver.GetAsync($"{co.Base}/reports/executive?from=2026-04-01&to=2027-03-31");
        dashboard.EnsureOk();
        Assert.Equal(Waiting(dashboard.Body!["approvals"]!).OrderBy(x => x.Key), own.OrderBy(x => x.Key));

        // Only what the user may decide, and nothing of a module the company has switched off.
        var (hr, _) = await co.UserAsync("HR");
        Assert.Empty((await hr.GetAsync($"{co.Base}/approvals")).Body!["webOnly"]!.AsArray());
        (await maker.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PLM" } })).EnsureOk();
        Assert.DoesNotContain("engineering-changes", Waiting((await approver.GetAsync($"{co.Base}/approvals")).Body!["webOnly"]!).Keys);
    }
}
