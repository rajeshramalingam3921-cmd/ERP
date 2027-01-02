using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Integration tests for Module 11.9 (Custom Report Builder &amp; Saved Reports) and Module 12 (Unified Approval Inbox).</summary>
[Collection("api")]
public class ReportBuilderAndApprovalsTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();

    [PgFact]
    public async Task Report_builder_sources_respect_caller_permissions()
    {
        var co = await fx.NewCompanyAsync();
        var (viewer, _) = await co.UserAsync("Viewer");
        var (hr, _) = await co.UserAsync("HR");

        var adminSources = await co.Admin.GetAsync($"{co.Base}/report-builder/sources");
        adminSources.EnsureOk();
        var adminKeys = adminSources.Body!.AsArray().Select(x => x!["key"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("journals", adminKeys);
        Assert.Contains("sales-invoices", adminKeys);
        Assert.Contains("supplier-invoices", adminKeys);
        Assert.Contains("purchase-orders", adminKeys);
        Assert.Contains("sales-orders", adminKeys);
        Assert.Contains("production-orders", adminKeys);
        Assert.Contains("employees", adminKeys);
        Assert.Contains("shipments", adminKeys);
        Assert.Contains("projects", adminKeys);
        Assert.Contains("ehs-incidents", adminKeys);
        Assert.Contains("documents", adminKeys);

        // Viewer has journal.view, sales.view, reports.view, etc., but NOT hr.view.
        var viewerSources = await viewer.GetAsync($"{co.Base}/report-builder/sources");
        viewerSources.EnsureOk();
        var viewerKeys = viewerSources.Body!.AsArray().Select(x => x!["key"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("journals", viewerKeys);
        Assert.Contains("projects", viewerKeys);
        Assert.DoesNotContain("employees", viewerKeys);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/report-builder/run?source=employees")).Status);

        // HR user has hr.view and documents.view, but NOT journal.view or sales.view.
        var hrSources = await hr.GetAsync($"{co.Base}/report-builder/sources");
        hrSources.EnsureOk();
        var hrKeys = hrSources.Body!.AsArray().Select(x => x!["key"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("employees", hrKeys);
        Assert.Contains("documents", hrKeys);
        Assert.DoesNotContain("journals", hrKeys);
        Assert.DoesNotContain("sales-invoices", hrKeys);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{co.Base}/report-builder/run?source=journals")).Status);
    }

    [PgFact]
    public async Task Report_builder_runs_real_queries_supports_grouping_totals_and_exports_csv_and_pdf()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        await co.PostJournalAsync("2026-05-10", new Line("1121", 10000m, 0m), new Line("3100", 0m, 10000m));
        await co.PostJournalAsync("2026-05-15", new Line("1121", 4500m, 0m), new Line("3100", 0m, 4500m));

        var run = await co.Admin.GetAsync($"{co.Base}/report-builder/run?source=journals&from=2026-05-01&to=2026-05-31");
        run.EnsureOk();
        Assert.Equal("journals", run.Body!["dataSource"]!.GetValue<string>());
        Assert.Equal("INR", run.Body["currency"]!.GetValue<string>());
        Assert.Equal(2, run.Body["rowCount"]!.GetValue<int>());
        Assert.Equal(14500m, run.Body["totals"]!["totalDebit"]!.GetValue<decimal>());
        Assert.False(string.IsNullOrWhiteSpace(run.Body["generatedAtUtc"]!.GetValue<string>()));

        // Column projection
        var projected = await co.Admin.GetAsync($"{co.Base}/report-builder/run?source=journals&columns=number,status,totalDebit");
        projected.EnsureOk();
        var colKeys = projected.Body!["columns"]!.AsArray().Select(c => c!["key"]!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "number", "status", "totalDebit" }, colKeys);

        // Grouping by status computes count and sums numeric totals
        var grouped = await co.Admin.GetAsync($"{co.Base}/report-builder/run?source=journals&groupBy=status");
        grouped.EnsureOk();
        Assert.Equal("status", grouped.Body!["groupBy"]!.GetValue<string>());
        var groupedRows = grouped.Body["rows"]!.AsArray();
        var postedGroup = Assert.Single(groupedRows, r => r!["status"]!.GetValue<string>() == "Posted")!;
        Assert.Equal(2, postedGroup["count"]!.GetValue<int>());
        Assert.Equal(14500m, postedGroup["totalDebit"]!.GetValue<decimal>());
        Assert.Equal(2m, grouped.Body["totals"]!["count"]!.GetValue<decimal>());
        Assert.Equal(14500m, grouped.Body["totals"]!["totalDebit"]!.GetValue<decimal>());

        // CSV export
        var csv = await co.Admin.GetAsync($"{co.Base}/report-builder/run?source=journals&format=csv");
        csv.EnsureOk();
        Assert.Contains("text/csv", csv.Raw.Content.Headers.ContentType?.MediaType ?? "");
        var csvText = await csv.Raw.Content.ReadAsStringAsync();
        Assert.Contains("Total debit", csvText);
        Assert.Contains("14500.00", csvText);
        Assert.Contains("TOTAL", csvText);

        // PDF export
        var pdf = await co.Admin.GetAsync($"{co.Base}/report-builder/run?source=journals&format=pdf");
        pdf.EnsureOk();
        Assert.Equal("application/pdf", pdf.Raw.Content.Headers.ContentType?.MediaType);
        var pdfBytes = await pdf.Raw.Content.ReadAsByteArrayAsync();
        Assert.True(pdfBytes.Length > 100);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdfBytes, 0, 5));

        // A file tells the states in words, as the page does; the filter still takes the program's name.
        var waiting = await co.CreateAsync(co.Admin, "2026-05-20", [new Line("1121", 100m, 0m), new Line("3100", 0m, 100m)]);
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(waiting.Body!)}/submit")).EnsureOk();
        var state = await (await co.Admin.GetAsync($"{co.Base}/report-builder/run?source=journals&columns=status,totalDebit&status=PendingApproval&format=csv")).Raw.Content.ReadAsStringAsync();
        Assert.Contains("Pending approval,100.00", state);
        Assert.DoesNotContain("PendingApproval", state);
    }

    [PgFact]
    public async Task Saved_reports_crud_works_and_viewer_cannot_mutate()
    {
        var co = await fx.NewCompanyAsync();
        var (accountant, _) = await co.UserAsync("Accountant");
        var (viewer, _) = await co.UserAsync("Viewer");

        var createBody = new
        {
            name = "Monthly Posted Journals",
            description = "Summary of journals grouped by branch",
            dataSource = "journals",
            columns = new[] { "number", "entryDate", "status", "totalDebit", "branchCode" },
            filters = new { from = "2026-04-01", to = "2026-06-30", status = "Posted" },
            groupBy = "branchCode",
            sortBy = "totalDebit",
            sortDescending = true,
            isShared = true,
        };

        // Viewer cannot create saved reports (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/report-builder/saved", createBody)).Status);

        // Accountant creates saved report
        var created = await accountant.PostAsync($"{co.Base}/report-builder/saved", createBody);
        created.EnsureStatus(HttpStatusCode.Created);
        var savedId = Id(created.Body!);
        Assert.Equal("Monthly Posted Journals", created.Body!["name"]!.GetValue<string>());
        Assert.Equal("journals", created.Body["dataSource"]!.GetValue<string>());
        Assert.Equal("branchCode", created.Body["groupBy"]!.GetValue<string>());

        // Duplicate name rejected with 409 Conflict
        Assert.Equal(HttpStatusCode.Conflict, (await accountant.PostAsync($"{co.Base}/report-builder/saved", createBody)).Status);

        // Viewer CAN list shared saved reports and run queries
        var viewerList = await viewer.GetAsync($"{co.Base}/report-builder/saved");
        viewerList.EnsureOk();
        Assert.Contains(viewerList.Body!.AsArray(), r => Id(r!) == savedId);
        (await viewer.GetAsync($"{co.Base}/report-builder/run?source=journals")).EnsureOk();

        // Viewer cannot update or delete saved reports (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{co.Base}/report-builder/saved/{savedId}", createBody)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"{co.Base}/report-builder/saved/{savedId}")).Status);

        // Accountant updates saved report
        var updated = await accountant.PutAsync($"{co.Base}/report-builder/saved/{savedId}", new
        {
            name = "Quarterly Posted Journals",
            description = "Updated description",
            dataSource = "journals",
            columns = new[] { "number", "entryDate", "totalDebit" },
            filters = new { from = "2026-04-01", to = "2026-06-30" },
            groupBy = (string?)null,
            sortBy = "entryDate",
            sortDescending = false,
            isShared = true,
        });
        updated.EnsureOk();
        Assert.Equal("Quarterly Posted Journals", updated.Body!["name"]!.GetValue<string>());
        Assert.False(updated.Body["sortDescending"]!.GetValue<bool>());

        // Accountant deletes saved report
        var deleted = await accountant.DeleteAsync($"{co.Base}/report-builder/saved/{savedId}");
        deleted.EnsureStatus(HttpStatusCode.NoContent);

        var afterList = await accountant.GetAsync($"{co.Base}/report-builder/saved");
        afterList.EnsureOk();
        Assert.DoesNotContain(afterList.Body!.AsArray(), r => Id(r!) == savedId);
    }

    [PgFact]
    public async Task Approvals_inbox_lists_journal_po_and_requisition_enforces_maker_checker_and_decides()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (makerApprover, _) = await co.UserAsync("Accountant", "Approver");
        var (purchaser, _) = await co.UserAsync("Purchaser");
        var (approver, _) = await co.UserAsync("Approver");
        var supplierId = await co.SupplierAsync();

        // 1. Submit journal by makerApprover
        var jRes = await makerApprover.PostAsync($"{co.Base}/journals", new
        {
            branchId = co.HeadOffice,
            journalDate = "2026-05-12",
            narration = "Office renovation advance",
            type = "Manual",
            lines = new object[]
            {
                new { accountId = co.Accounts["1121"], debit = 8500m, credit = 0m },
                new { accountId = co.Accounts["3100"], debit = 0m, credit = 8500m },
            },
        });
        jRes.EnsureStatus(HttpStatusCode.Created);
        var journalId = Id(jRes.Body!);
        (await makerApprover.PostAsync($"{co.Base}/journals/{journalId}/submit")).EnsureOk();

        // 2. Submit purchase requisition by purchaser
        var prRes = await purchaser.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice,
            requisitionDate = "2026-05-12",
            notes = "Urgent stationery",
            lines = new[] { new { description = "A4 Reams", quantity = 20m, uom = "box", estimatedRate = 250m } },
        });
        prRes.EnsureStatus(HttpStatusCode.Created);
        var prId = Id(prRes.Body!);
        (await purchaser.PostAsync($"{co.Base}/purchase-requisitions/{prId}/submit")).EnsureOk();

        // 3. Submit purchase order by purchaser
        var poRes = await purchaser.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice,
            supplierId,
            orderDate = "2026-05-12",
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Ergonomic chairs", quantity = 4m, uom = "NOS", rate = 2500m, gstRate = 18m } },
        });
        poRes.EnsureStatus(HttpStatusCode.Created);
        var poId = Id(poRes.Body!);
        (await purchaser.PostAsync($"{co.Base}/purchase-orders/{poId}/submit")).EnsureOk();

        // Approver inbox sees all 3 pending items
        var inbox = await approver.GetAsync($"{co.Base}/approvals");
        inbox.EnsureOk();
        var items = inbox.Body!["items"]!.AsArray();
        Assert.Contains(items, i => i!["kind"]!.GetValue<string>() == "journals" && Id(i) == journalId && !i["createdByMe"]!.GetValue<bool>());
        Assert.Contains(items, i => i!["kind"]!.GetValue<string>() == "purchase-requisitions" && Id(i) == prId);
        Assert.Contains(items, i => i!["kind"]!.GetValue<string>() == "purchase-orders" && Id(i) == poId);

        // Maker-checker: makerApprover sees createdByMe=true and cannot approve own journal (403)
        var makerInbox = await makerApprover.GetAsync($"{co.Base}/approvals?kind=journals");
        makerInbox.EnsureOk();
        var ownItem = Assert.Single(makerInbox.Body!["items"]!.AsArray(), i => Id(i!) == journalId)!;
        Assert.True(ownItem["createdByMe"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Forbidden, (await makerApprover.PostAsync($"{co.Base}/approvals/journals/{journalId}/approve")).Status);

        // Second approver approves journal, approves PO, and rejects requisition
        var jApproved = await approver.PostAsync($"{co.Base}/approvals/journals/{journalId}/approve");
        jApproved.EnsureOk();
        Assert.Equal("Posted", jApproved.Body!["item"]!["status"]!.GetValue<string>());

        var poApproved = await approver.PostAsync($"{co.Base}/approvals/purchase-orders/{poId}/approve");
        poApproved.EnsureOk();
        Assert.Equal("Approved", poApproved.Body!["item"]!["status"]!.GetValue<string>());

        var prRejected = await approver.PostAsync($"{co.Base}/approvals/purchase-requisitions/{prId}/reject", new { reason = "Use existing stock" });
        prRejected.EnsureOk();
        Assert.Equal("Rejected", prRejected.Body!["item"]!["status"]!.GetValue<string>());

        // Inbox is now empty for approver
        var after = await approver.GetAsync($"{co.Base}/approvals");
        after.EnsureOk();
        Assert.Empty(after.Body!["items"]!.AsArray());
    }
}
