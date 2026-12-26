using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>P1 Core ERP Depth: bin-level stock/putaway/transfers/utilisation, extended approval chains (PR/StockAdjustment/PaymentProposal) and out-of-office delegations.</summary>
[Collection("api")]
public class P1BinStockAndDelegationTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static bool B(JsonNode n, string p) => n[p]!.GetValue<bool>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd");

    [PgFact]
    public async Task Bin_stock_putaway_transfer_capacity_and_utilisation_work_end_to_end()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fyStart = new DateOnly(today.Month >= 4 ? today.Year : today.Year - 1, 4, 1);
        var co = await fx.NewCompanyAsync(requireApproval: false, fyStart: Iso(fyStart));
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            inventoryValuationMethod = "WeightedAverage", requireStockAdjustmentApproval = false,
        }));

        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var item = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new { code = "RM-BIN", name = "Bearing 6204", unitId = nos, type = "Stock", hsnCode = "8482", gstRate = 18m })));

        // Opening stock: 100 units in MAIN warehouse
        var adj = Created(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            warehouseId = wh, kind = "Opening", adjustmentDate = Iso(today), reason = "opening",
            lines = new[] { new { itemId = item, quantity = 100m, unitCost = 50m } },
        }));
        Ok(await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit"));

        // Create two bins with capacity limits
        var binA = Id(Ok(await co.Admin.PostAsync($"{co.Base}/warehouse-bins", new { warehouseId = wh, code = "Z1-A1-B1", zone = "Z1", maxCapacity = 80m, isActive = true })));
        var binB = Id(Ok(await co.Admin.PostAsync($"{co.Base}/warehouse-bins", new { warehouseId = wh, code = "Z1-A1-B2", zone = "Z1", maxCapacity = 50m, isActive = true })));

        // Unbinned queue shows 100 available
        var unbinned0 = Ok(await co.Admin.GetAsync($"{co.Base}/warehouse-bins/unbinned?warehouseId={wh}")).AsArray();
        Assert.Single(unbinned0);
        Assert.Equal(100m, D(unbinned0[0]!, "unbinnedQuantity"));

        // Capacity overflow rejected
        var overCap = await co.Admin.PostAsync($"{co.Base}/warehouse-bins/putaway", new { warehouseId = wh, itemId = item, toBinId = binA, quantity = 90m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overCap.Status);

        // Putaway 60 into binA (75% utilisation)
        Ok(await co.Admin.PostAsync($"{co.Base}/warehouse-bins/putaway", new { warehouseId = wh, itemId = item, toBinId = binA, quantity = 60m, reference = "GRN-01" }));
        var bins1 = Ok(await co.Admin.GetAsync($"{co.Base}/warehouse-bins?warehouseId={wh}")).AsArray();
        var binAView = bins1.Single(b => Id(b!) == binA)!;
        Assert.Equal(60m, D(binAView, "storedQuantity"));
        Assert.Equal(75m, D(binAView, "utilisationPercent"));

        // Putting away 50 into binB fails because only 40 unbinned remain
        var overUnbinned = await co.Admin.PostAsync($"{co.Base}/warehouse-bins/putaway", new { warehouseId = wh, itemId = item, toBinId = binB, quantity = 50m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overUnbinned.Status);

        // Putaway remaining 40 into binB -> unbinned queue empties
        Ok(await co.Admin.PostAsync($"{co.Base}/warehouse-bins/putaway", new { warehouseId = wh, itemId = item, toBinId = binB, quantity = 40m }));
        Assert.Empty(Ok(await co.Admin.GetAsync($"{co.Base}/warehouse-bins/unbinned?warehouseId={wh}")).AsArray());

        // Transfer 20 from binA to binB exceeds binB capacity (40+20 > 50)
        var overTx = await co.Admin.PostAsync($"{co.Base}/warehouse-bins/transfer", new { warehouseId = wh, itemId = item, fromBinId = binA, toBinId = binB, quantity = 20m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overTx.Status);

        // Transfer 10 from binA to binB -> binA=50, binB=50 (100% utilisation)
        Ok(await co.Admin.PostAsync($"{co.Base}/warehouse-bins/transfer", new { warehouseId = wh, itemId = item, fromBinId = binA, toBinId = binB, quantity = 10m, reference = "REORG-1" }));

        // Release 15 from binA back to unbinned
        Ok(await co.Admin.PostAsync($"{co.Base}/warehouse-bins/adjust", new { warehouseId = wh, itemId = item, binId = binA, quantityDelta = -15m }));

        var stock = Ok(await co.Admin.GetAsync($"{co.Base}/warehouse-bins/stock?warehouseId={wh}")).AsArray();
        Assert.Equal(35m, D(stock.Single(s => S(s!, "binCode") == "Z1-A1-B1")!, "quantity"));
        Assert.Equal(50m, D(stock.Single(s => S(s!, "binCode") == "Z1-A1-B2")!, "quantity"));

        var unbinnedFinal = Ok(await co.Admin.GetAsync($"{co.Base}/warehouse-bins/unbinned?warehouseId={wh}")).AsArray();
        Assert.Single(unbinnedFinal);
        Assert.Equal(15m, D(unbinnedFinal[0]!, "unbinnedQuantity"));

        var moves = Ok(await co.Admin.GetAsync($"{co.Base}/warehouse-bins/movements?warehouseId={wh}")).AsArray();
        Assert.Equal(4, moves.Count);
    }

    [PgFact]
    public async Task Purchase_requisition_chain_and_out_of_office_delegation_enforce_maker_checker()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var company = Ok(await co.Admin.GetAsync(co.Base));
        Ok(await co.Admin.PutAsync(co.Base, new
        {
            name = S(company, "name"), stateCode = "33", requireJournalApproval = false,
            requirePurchaseApproval = false, requirePaymentApproval = false,
            requireSalesOrderApproval = false, requireStockAdjustmentApproval = false,
            inventoryValuationMethod = "WeightedAverage",
        }));

        // Roles: DeptHead (view only), Colleague (view only), Director (view + approve)
        var headRole = Id(Ok(await co.Admin.PostAsync($"{co.Base}/roles", new { name = "DeptHead", permissions = new[] { "company.view", "purchase.view" } })));
        Ok(await co.Admin.PostAsync($"{co.Base}/roles", new { name = "Colleague", permissions = new[] { "company.view", "purchase.view" } }));
        var dirRole = Id(Ok(await co.Admin.PostAsync($"{co.Base}/roles", new { name = "Director", permissions = new[] { "company.view", "purchase.view", "purchase.approve" } })));
        await co.LoadAsync();

        var (head, headId) = await co.UserAsync("DeptHead");
        var (colleague, colleagueId) = await co.UserAsync("Colleague");
        var (director, _) = await co.UserAsync("Director");

        // Create 2-step chain for PurchaseRequisition
        Ok(await co.Admin.PostAsync($"{co.Base}/workflows", new
        {
            documentType = "PurchaseRequisition", name = "PR 2-Step", minAmount = 1000m, maxAmount = (decimal?)null, isActive = true,
            steps = new[]
            {
                new { stepOrder = 1, roleId = headRole, label = "Head review" },
                new { stepOrder = 2, roleId = dirRole, label = "Director release" },
            },
        }));

        // Admin creates and submits PR worth 5,000 -> PendingApproval because chain applies
        var pr = Created(await co.Admin.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = Iso(today),
            lines = new[] { new { description = "CNC Tooling", quantity = 5m, uom = "NOS", estimatedRate = 1000m } },
        }));
        var prId = Id(pr);
        var submitted = Ok(await co.Admin.PostAsync($"{co.Base}/purchase-requisitions/{prId}/submit"));
        Assert.Equal("PendingApproval", S(submitted, "status"));

        // Colleague cannot approve Step 1 before delegation
        var refused = await colleague.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve");
        Assert.Equal(HttpStatusCode.Forbidden, refused.Status);

        // Self-delegation is rejected
        var selfDel = await head.PostAsync($"{co.Base}/workflows/delegations", new
        {
            delegateUserId = headId, documentType = "PurchaseRequisition",
            validFrom = Iso(today), validTo = Iso(today.AddDays(3)), reason = "Self test",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, selfDel.Status);

        // Head delegates PurchaseRequisition approvals to Colleague for today..+3 days
        var del = Ok(await head.PostAsync($"{co.Base}/workflows/delegations", new
        {
            delegateUserId = colleagueId, documentType = "PurchaseRequisition",
            validFrom = Iso(today), validTo = Iso(today.AddDays(3)), reason = "Annual leave",
        }));
        var delId = Id(del);
        Assert.True(B(del, "isActive"));

        // Colleague can now approve Step 1 on Head's behalf; PR stays PendingApproval for Step 2
        var afterStep1 = Ok(await colleague.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve"));
        Assert.Equal("PendingApproval", S(afterStep1, "status"));

        // Director approves Step 2 -> PR becomes Approved
        var afterStep2 = Ok(await director.PostAsync($"{co.Base}/purchase-requisitions/{prId}/approve"));
        Assert.Equal("Approved", S(afterStep2, "status"));

        // Revoke delegation -> Colleague can no longer approve a new PR
        var revoked = Ok(await head.PostAsync($"{co.Base}/workflows/delegations/{delId}/revoke"));
        Assert.False(B(revoked, "isActive"));

        var pr2Id = Id(Created(await co.Admin.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = Iso(today),
            lines = new[] { new { description = "Coolant", quantity = 2m, uom = "NOS", estimatedRate = 1500m } },
        })));
        Ok(await co.Admin.PostAsync($"{co.Base}/purchase-requisitions/{pr2Id}/submit"));
        var refusedAfterRevoke = await colleague.PostAsync($"{co.Base}/purchase-requisitions/{pr2Id}/approve");
        Assert.Equal(HttpStatusCode.Forbidden, refusedAfterRevoke.Status);
    }
}
