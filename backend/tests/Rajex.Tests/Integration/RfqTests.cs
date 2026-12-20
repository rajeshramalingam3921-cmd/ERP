using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>P2.15: RFQ to several suppliers, technical + commercial evaluation, award through quotation selection.</summary>
[Collection("api")]
public class RfqTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Rfq_is_issued_scored_and_awarded()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var purchaser = (await co.UserAsync("Purchaser")).Api;
        var approver = (await co.UserAsync("Approver")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var s1 = await co.SupplierAsync(); var s2 = await co.SupplierAsync(); var s3 = await co.SupplierAsync(); var s4 = await co.SupplierAsync();

        var pr = CreatedBody(await purchaser.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = "2026-12-01",
            lines = new[] { new { description = "Paper", quantity = 10m, uom = "box", estimatedRate = 100m }, new { description = "Toner", quantity = 2m, uom = "nos", estimatedRate = 3000m } },
        }));
        var prId = Id(pr); var l1 = Id(pr["lines"]![0]!); var l2 = Id(pr["lines"]![1]!);
        object Rfq(params Guid[] suppliers) => new
        {
            requisitionId = prId, rfqDate = "2026-12-01", responseDueDate = "2027-01-15", technicalWeight = 40m, minimumTechnicalScore = 60m,
            terms = "Delivery to head office; 30 days credit", supplierIds = suppliers,
        };
        var url = $"{co.Base}/rfqs";
        Assert.Equal("rfq.requisition", (await purchaser.PostAsync(url, Rfq(s1, s2))).Code); // not approved yet
        OkBody(await purchaser.PostAsync($"{co.Base}/purchase-requisitions/{prId}/submit"));
        OkBody(await approver.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve"));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(url, Rfq(s1, s2))).Status);
        var rfq = CreatedBody(await purchaser.PostAsync(url, Rfq(s1)));
        Assert.Equal("Draft", S(rfq, "status"));
        Assert.Equal("rfq.suppliers", (await purchaser.PostAsync($"{url}/{Id(rfq)}/issue")).Code);
        Assert.Equal("rfq.live", (await purchaser.PostAsync(url, Rfq(s2, s3))).Code);
        rfq = OkBody(await purchaser.PutAsync($"{url}/{Id(rfq)}", Rfq(s1, s2, s3, s4)));
        Assert.Equal(4, rfq["suppliers"]!.AsArray().Count);
        Assert.Equal(2, rfq["lines"]!.AsArray().Count);
        rfq = OkBody(await purchaser.PostAsync($"{url}/{Id(rfq)}/issue"));
        Assert.Equal("Issued", S(rfq, "status"));
        Assert.StartsWith("RFQ", S(rfq, "number"));
        Assert.Equal("rfq.state", (await purchaser.PutAsync($"{url}/{Id(rfq)}", Rfq(s1, s2))).Code);

        object Quote(Guid supplier, decimal r1, decimal? r2, int days) => new
        {
            requisitionId = prId, supplierId = supplier, quotationDate = "2026-12-05", validUntil = "2027-12-31",
            lines = new object[] { new { requisitionLineId = l1, accountId = co.Accounts["5200"], quantity = 10m, uom = "box", rate = r1, gstRate = 18m, deliveryDays = days } }
                .Concat(r2 is { } x ? [new { requisitionLineId = l2, accountId = co.Accounts["5200"], quantity = 2m, uom = "nos", rate = x, gstRate = 18m, deliveryDays = days }] : []).ToArray(),
        };
        CreatedBody(await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s1, 95m, 3100m, 5)));   // 7150
        CreatedBody(await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s2, 105m, 2800m, 3)));  // 6650, technically weak
        CreatedBody(await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s3, 90m, 3000m, 9)));   // 6900
        CreatedBody(await purchaser.PostAsync($"{co.Base}/supplier-quotations", Quote(s4, 80m, null, 2)));    // paper only

        var ev = OkBody(await viewer.GetAsync($"{url}/{Id(rfq)}/evaluation"));
        Assert.All(ev["rows"]!.AsArray(), r => Assert.NotEqual("Ranked", S(r!, "standing")));
        Assert.Equal("rfq.score", (await purchaser.PutAsync($"{url}/{Id(rfq)}/evaluation", new { scores = new[] { new { supplierId = s1, technicalScore = (decimal?)101m, declined = false } } })).Code);
        ev = OkBody(await purchaser.PutAsync($"{url}/{Id(rfq)}/evaluation", new
        {
            scores = new[]
            {
                new { supplierId = s1, technicalScore = (decimal?)90m, notes = (string?)"ISO certified", declined = false },
                new { supplierId = s2, technicalScore = (decimal?)55m, notes = (string?)"Late deliveries", declined = false },
                new { supplierId = s3, technicalScore = (decimal?)80m, notes = (string?)null, declined = false },
                new { supplierId = s4, technicalScore = (decimal?)70m, notes = (string?)null, declined = false },
            },
        }));
        JsonNode Row(Guid s) => ev["rows"]!.AsArray().Single(r => r!["supplierId"]!.GetValue<Guid>() == s)!;
        // Price compared among qualified bidders (s1, s3): lowest 6,900. s1 = 90×0.4 + 96.50×0.6 = 93.90; s3 = 80×0.4 + 100×0.6 = 92.00.
        Assert.Equal("Ranked", S(Row(s1), "standing"));
        Assert.Equal(96.50m, D(Row(s1), "commercialScore"));
        Assert.Equal(93.90m, D(Row(s1), "weightedScore"));
        Assert.Equal(1, Row(s1)["rank"]!.GetValue<int>());
        Assert.Equal(92.00m, D(Row(s3), "weightedScore"));
        Assert.Equal(2, Row(s3)["rank"]!.GetValue<int>());
        Assert.Equal("Disqualified", S(Row(s2), "standing"));
        Assert.Equal("Partial", S(Row(s4), "standing"));
        Assert.Equal(s1, ev["bestSupplierId"]!.GetValue<Guid>());

        Assert.Equal("rfq.not_eligible", (await purchaser.PostAsync($"{url}/{Id(rfq)}/award", new { supplierId = s2, orderDate = "2026-12-20" })).Code);
        Assert.Equal("rfq.award_reason", (await purchaser.PostAsync($"{url}/{Id(rfq)}/award", new { supplierId = s3, orderDate = "2026-12-20" })).Code);
        var awarded = OkBody(await purchaser.PostAsync($"{url}/{Id(rfq)}/award", new { supplierId = s3, orderDate = "2026-12-20", reason = "Existing rate contract for toner" }));
        Assert.Equal("Awarded", S(awarded, "status"));
        Assert.Equal("Existing rate contract for toner", S(awarded, "awardReason"));
        // Retrying the same award is harmless; another supplier is refused.
        Assert.Equal("Awarded", S(OkBody(await purchaser.PostAsync($"{url}/{Id(rfq)}/award", new { supplierId = s3, orderDate = "2026-12-20", reason = "x" })), "status"));
        Assert.Equal("rfq.state", (await purchaser.PostAsync($"{url}/{Id(rfq)}/award", new { supplierId = s1, orderDate = "2026-12-20" })).Code);

        var q = OkBody(await purchaser.GetAsync($"{co.Base}/supplier-quotations/{awarded["awardedQuotationId"]!.GetValue<Guid>()}"));
        Assert.Equal("Selected", S(q, "status"));
        var po = OkBody(await purchaser.GetAsync($"{co.Base}/purchase-orders/{q["purchaseOrderId"]!.GetValue<Guid>()}"));
        Assert.Equal("Draft", S(po, "status"));
        Assert.Equal(s3, po["supplierId"]!.GetValue<Guid>());
        Assert.Equal("rfq.state", (await purchaser.PostAsync($"{url}/{Id(rfq)}/cancel", new { reason = "Changed mind" })).Code);

        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE rfq_suppliers SET technical_score = 100 WHERE rfq_id = {0}", Id(rfq)));
            Assert.Contains("ledger_integrity", ex.MessageText);
            ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM rfqs WHERE id = {0}", Id(rfq)));
            Assert.Contains("ledger_integrity", ex.MessageText);
        }
        Assert.Contains("rfq.awarded", OkBody(await co.Admin.GetAsync($"{co.Base}/audit-logs?entityId={Id(rfq)}")).ToJsonString());
        Assert.Single(OkBody(await viewer.GetAsync($"{url}?status=Awarded")).AsArray());
    }
}
