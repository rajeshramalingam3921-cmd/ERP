using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Rajex.Infrastructure.Services.Admin;

namespace Rajex.Tests.Integration;

/// <summary>P2/P3: Outgoing webhooks (HMAC, SSRF guard, test/retry), Scheduled Reports (CSV generation & run history), Invoice JSON OCR extraction & connector status.</summary>
[Collection("api")]
public class P2P3AutomationAndAiTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static bool B(JsonNode n, string p) => n[p]!.GetValue<bool>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }

    [PgFact]
    public async Task Webhooks_enforce_https_and_ssrf_guard_and_queue_test_deliveries()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // Non-HTTPS and private/loopback endpoints are rejected
        var httpRefused = await co.Admin.PostAsync($"{co.Base}/admin/webhooks", new { name = "Insecure", url = "http://example.com/hook", events = new[] { "sales_invoice.posted" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, httpRefused.Status);

        var localRefused = await co.Admin.PostAsync($"{co.Base}/admin/webhooks", new { name = "Loopback", url = "https://127.0.0.1/hook", events = new[] { "sales_invoice.posted" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, localRefused.Status);

        var metaRefused = await co.Admin.PostAsync($"{co.Base}/admin/webhooks", new { name = "CloudMeta", url = "https://169.254.169.254/latest", events = new[] { "sales_invoice.posted" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, metaRefused.Status);

        // Valid public HTTPS endpoint succeeds and returns signing secret once
        var created = Ok(await co.Admin.PostAsync($"{co.Base}/admin/webhooks", new
        {
            name = "WMS Sync", url = "https://hooks.example.com/vornlo", events = new[] { "sales_invoice.posted", "purchase_order.approved" },
        }));
        var secret = S(created, "signingSecret");
        Assert.StartsWith("whsec_", secret);
        Assert.False(string.IsNullOrEmpty(AutomationService.SignPayload(secret, "123.{}")));
        var whId = Id(created["webhook"]!);

        // Listing never exposes signingSecret
        var list = Ok(await co.Admin.GetAsync($"{co.Base}/admin/webhooks")).AsArray();
        Assert.Single(list);
        Assert.Null(list[0]!["signingSecret"]);

        // Test delivery queues and can be retried
        var testDel = Ok(await co.Admin.PostAsync($"{co.Base}/admin/webhooks/{whId}/test"));
        Assert.Equal("webhook.test", S(testDel, "event"));
        var delId = Id(testDel);
        Ok(await co.Admin.PostAsync($"{co.Base}/admin/webhooks/deliveries/{delId}/retry"));

        // Pause & delete
        var paused = Ok(await co.Admin.PostAsync($"{co.Base}/admin/webhooks/{whId}/toggle", new { isActive = false }));
        Assert.False(B(paused, "isActive"));
        var delResp = await co.Admin.DeleteAsync($"{co.Base}/admin/webhooks/{whId}");
        delResp.EnsureStatus(HttpStatusCode.NoContent);
    }

    [PgFact]
    public async Task Scheduled_reports_execute_saved_report_and_return_csv_with_history()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // Save a custom report in Report Builder
        var savedRes = await co.Admin.PostAsync($"{co.Base}/report-builder/saved", new
        {
            name = "Journals Export", dataSource = "journals", columns = new[] { "number", "status", "totalDebit" }, isShared = true,
        });
        savedRes.EnsureStatus(HttpStatusCode.Created);
        var savedId = Id(savedRes.Body!);

        // Invalid email rejected
        var badEmail = await co.Admin.PostAsync($"{co.Base}/reports/schedules", new
        {
            name = "Bad", savedReportId = savedId, frequency = "Weekly", runHourUtc = 6, recipients = new[] { "not-an-email" },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badEmail.Status);

        // Create schedule & run immediately
        var sched = Ok(await co.Admin.PostAsync($"{co.Base}/reports/schedules", new
        {
            name = "Weekly Journals CSV", savedReportId = savedId, frequency = "Weekly", runHourUtc = 7, recipients = new[] { "finance@example.com" },
        }));
        var schedId = Id(sched);
        Assert.True(B(sched, "isActive"));

        var runRes = Ok(await co.Admin.PostAsync($"{co.Base}/reports/schedules/{schedId}/run"));
        Assert.Equal("GeneratedOnly", S(runRes["run"]!, "status"));
        Assert.Contains("Number", S(runRes, "csvContent"));
        Assert.EndsWith(".csv", S(runRes, "fileName"));

        var runs = Ok(await co.Admin.GetAsync($"{co.Base}/reports/schedules/{schedId}/runs")).AsArray();
        Assert.Single(runs);
    }

    [PgFact]
    public async Task Invoice_json_extraction_matches_supplier_by_gstin_and_reports_connector_status()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // Create supplier with GSTIN
        var sup = await co.Admin.PostAsync($"{co.Base}/suppliers", new
        {
            code = "SUP-OCR", name = "Precision Castings Pvt Ltd", gstin = "33AABCP1234K1Z5", stateCode = "33",
        });
        sup.EnsureStatus(HttpStatusCode.Created);
        var supId = Id(sup.Body!);

        // Check assistant status & integration status endpoints
        var aiStatus = Ok(await co.Admin.GetAsync($"{co.Base}/assistant/status"));
        Assert.False(B(aiStatus, "aiConfigured"));
        Assert.True(B(aiStatus, "supportsStructuredJson"));

        var intStatus = Ok(await co.Admin.GetAsync($"{co.Base}/admin/integrations"));
        Assert.True(B(intStatus, "storageConfigured"));
        Assert.False(B(intStatus, "aiConfigured"));
        Assert.False(B(intStatus, "gstPortalConfigured"));

        // Upload Indian NIC e-Invoice JSON -> parsed & supplier auto-matched by GSTIN
        const string eInvoiceJson = """
        {
          "DocDtls": { "No": "PC/26-27/0042", "Dt": "26/12/2026" },
          "SellerDtls": { "Gstin": "33AABCP1234K1Z5", "LglNm": "Precision Castings Pvt Ltd" },
          "ItemList": [
            { "PrdDesc": "Cast Iron Housing", "HsnCd": "7325", "Qty": 10, "UnitPrice": 500, "GstRt": 18, "TotItemVal": 5900 }
          ],
          "ValDtls": { "AssVal": 5000, "CgstVal": 450, "SgstVal": 450, "IgstVal": 0, "TotInvVal": 5900 }
        }
        """;
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(eInvoiceJson));
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        form.Add(fileContent, "file", "einvoice.json");

        using var httpResp = await co.Admin.Http.PostAsync($"{co.Base}/assistant/extract-invoice", form);
        Assert.Equal(HttpStatusCode.OK, httpResp.StatusCode);
        var body = JsonNode.Parse(await httpResp.Content.ReadAsStringAsync())!;
        Assert.Equal("PC/26-27/0042", S(body, "invoiceNumber"));
        Assert.Equal("2026-12-26", S(body, "invoiceDate"));
        Assert.Equal(supId, body["matchedSupplierId"]!.GetValue<Guid>());
        Assert.Equal(5900m, body["totalAmount"]!.GetValue<decimal>());
        Assert.Single(body["lines"]!.AsArray());
    }
}
