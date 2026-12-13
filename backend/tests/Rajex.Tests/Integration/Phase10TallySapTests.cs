using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

/// <summary>
/// Phase 10 integration tests covering Tally + SAP enterprise upgrades:
/// RCM &amp; TCS, GSTR-1 JSON, GSTR-3B, GSTR-2B reconciliation, Price Lists, Document PDFs, Bulk CSV Import,
/// Multi-Currency &amp; Forex Gain/Loss, Cost Centre P&amp;L, Manufacturing (BOM, Work Orders, WIP, MRP),
/// Multi-Level Approval Workflows (incl. append-only DB trigger), and Warehouse Bins.
/// </summary>
[Collection("api")]
public class Phase10TallySapTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    private static async Task<decimal> BalanceAsync(CompanyCtx co, string account)
    {
        var tb = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/trial-balance?from=2026-04-01&to=2027-03-31"));
        Assert.True(tb["isBalanced"]!.GetValue<bool>());
        var row = tb["rows"]!.AsArray().FirstOrDefault(r => S(r!, "code") == account);
        return row is null ? 0m : D(row, "closingDebit") - D(row, "closingCredit");
    }

    [PgFact]
    public async Task GstCompliance_Rcm_Tcs_Gstr1Json_Gstr3b_And_Gstr2bReconcile()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // 1. Unregistered supplier with Reverse Charge (RCM) @ 18% intra-state (same state 33 as Head Office).
        var unregSup = CreatedBody(await co.Admin.PostAsync($"{co.Base}/suppliers", new
        {
            code = "GTA01", name = "Unregistered GTA", stateCode = "33", gstTreatment = "Unregistered", paymentTermsDays = 30
        }));
        var rcmBill = CreatedBody(await co.Admin.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = Id(unregSup), supplierInvoiceNumber = "GTA-101",
            invoiceDate = "2026-05-05", postingDate = "2026-05-05", isReverseCharge = true,
            lines = new[] { new { accountId = co.Accounts["5800"], description = "Freight GTA RCM", quantity = 1m, rate = 1000m, gstRate = 18m } }
        }));
        var rcmPosted = OkBody(await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(rcmBill)}/post"));
        // Under RCM, supplier payable is taxable value (1000), not 1180; GST is self-assessed (Dr Input 90+90, Cr Output 90+90).
        Assert.True(rcmPosted["isReverseCharge"]!.GetValue<bool>());
        Assert.Equal(1000m, D(rcmPosted, "payableAmount"));
        Assert.Equal(90m, await BalanceAsync(co, "1161")); // Input CGST
        Assert.Equal(-90m, await BalanceAsync(co, "2121")); // Output CGST (RCM liability)

        // 2. Registered supplier regular bill for GSTR-2B reconciliation.
        var regSup = await co.SupplierAsync("33");
        var regGstin = S(OkBody(await co.Admin.GetAsync($"{co.Base}/suppliers/{regSup}")), "gstin");
        var b1 = CreatedBody(await co.Admin.PostAsync($"{co.Base}/supplier-invoices", new
        {
            branchId = co.HeadOffice, supplierId = regSup, supplierInvoiceNumber = "REG-001",
            invoiceDate = "2026-05-08", postingDate = "2026-05-08",
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Parts", quantity = 1m, rate = 2000m, gstRate = 18m } }
        }));
        (await co.Admin.PostAsync($"{co.Base}/supplier-invoices/{Id(b1)}/post")).EnsureOk();

        // 3. Sales invoice to registered B2B customer with TCS (1%) + verify TCS Payable (2135) & PDF download.
        var cust = Id(CreatedBody(await co.Admin.PostAsync($"{co.Base}/customers", new { code = "B2B01", name = "Registered Buyer", stateCode = "33", gstin = CompanyCtx.Gstin("33") })));
        var si = CreatedBody(await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = cust, invoiceDate = "2026-05-10", tcsSection = "206C(1H)", tcsRate = 1m,
            lines = new[] { new { accountId = co.Accounts["4100"], description = "Consulting", hsnCode = "9983", quantity = 1m, rate = 10000m, discountPercent = 0m, gstRate = 18m } }
        }));
        var siPosted = OkBody(await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(si)}/post"));
        // Subtotal 10000 + 1800 GST = 11800; 1% TCS = 118; Total = 11918.
        Assert.Equal(118m, D(siPosted, "tcsAmount"));
        Assert.Equal(11918m, D(siPosted, "totalAmount"));
        Assert.Equal(-118m, await BalanceAsync(co, "2135")); // TCS Payable credit

        var pdfRes = await co.Admin.GetAsync($"{co.Base}/sales-invoices/{Id(siPosted)}/pdf");
        pdfRes.EnsureOk();
        Assert.Equal("application/pdf", pdfRes.Raw.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await pdfRes.Raw.Content.ReadAsByteArrayAsync(), 0, 5));

        // 4. GSTR-1 JSON & GSTR-3B working summary.
        var gstr1 = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/tax/gstr1-json?from=2026-05-01&to=2026-05-31"));
        Assert.Equal("052026", S(gstr1, "fp"));
        Assert.NotEmpty(gstr1["b2b"]!.AsArray());

        var gstr3b = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/tax/gstr3b?from=2026-05-01&to=2026-05-31"));
        Assert.Equal(118m, D(gstr3b, "tcsCollected"));
        var rcmRow = gstr3b["outwardAndRcm"]!.AsArray().Single(r => S(r!, "table") == "3.1(d)")!;
        Assert.Equal(1000m, D(rcmRow, "taxableValue"));
        Assert.Equal(90m, D(rcmRow, "cgst"));

        // 5. GSTR-2B reconciliation (1 Matched, 1 MissingInBooks).
        var csv2b = $"supplier_gstin,invoice_number,invoice_date,taxable_value,cgst,sgst,igst\n" +
                    $"{regGstin},reg 1,2026-05-08,2000,180,180,0\n" +
                    $"29ABCDE1234F1Z5,EXTRA-99,2026-05-12,500,0,0,90\n";
        var recon = OkBody(await co.Admin.PostAsync($"{co.Base}/reports/tax/gstr2b-reconcile", new { from = "2026-05-01", to = "2026-05-31", csvContent = csv2b }));
        Assert.Equal(1, recon["matchedCount"]!.GetValue<int>());
        Assert.Equal(1, recon["missingInBooksCount"]!.GetValue<int>());
        Assert.Equal(0m, D(recon, "atRiskItc"));
    }

    [PgFact]
    public async Task PriceLists_BulkImport_And_ExtraDocumentPdfs_WorkEndToEnd()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // 1. Bulk CSV import dry-run with error + valid atomic commit.
        var badCsv = "code,name,type,unit_code,gst_rate,sales_rate\nIMP-1,Widget A,Stock,BADUNIT,18,150\n";
        var dryErr = OkBody(await co.Admin.PostAsync($"{co.Base}/import/items", new { csvContent = badCsv, dryRun = true }));
        Assert.Equal(0, dryErr["importedCount"]!.GetValue<int>());
        Assert.Single(dryErr["errors"]!.AsArray());

        var goodCsv = "code,name,type,unit_code,hsn_code,gst_rate,sales_rate,purchase_rate\nIMP-1,Widget A,Stock,NOS,8481,18,150,90\nIMP-2,Widget B,Stock,NOS,8481,18,250,140\n";
        var committed = OkBody(await co.Admin.PostAsync($"{co.Base}/import/items", new { csvContent = goodCsv, dryRun = false }));
        Assert.Equal(2, committed["importedCount"]!.GetValue<int>());
        Assert.Empty(committed["errors"]!.AsArray());

        // Re-importing same CSV skips duplicates cleanly.
        var rerun = OkBody(await co.Admin.PostAsync($"{co.Base}/import/items", new { csvContent = goodCsv, dryRun = false, skipExisting = true }));
        Assert.Equal(2, rerun["skippedDuplicates"]!.GetValue<int>());

        // 2. Price list with quantity tiers + customer assignment + resolution.
        var items = OkBody(await co.Admin.GetAsync($"{co.Base}/items"))["items"]!.AsArray();
        var itemId = Id(items.First(i => S(i!, "code") == "IMP-1")!);
        var cust = await co.CustomerAsync("33");

        var pl = OkBody(await co.Admin.PostAsync($"{co.Base}/price-lists", new
        {
            code = "WHOLESALE", name = "Wholesale 2026", kind = "Sales", validFrom = "2026-04-01", validTo = "2027-03-31",
            isDefault = false, isActive = true,
            items = new[]
            {
                new { itemId, minQuantity = 1m, rate = 140m, discountPercent = 0m },
                new { itemId, minQuantity = 10m, rate = 125m, discountPercent = 5m },
            }
        }));
        (await co.Admin.PostAsync($"{co.Base}/price-lists/assign-customer/{cust}", new { priceListId = Id(pl) })).EnsureStatus(HttpStatusCode.NoContent);

        var r1 = OkBody(await co.Admin.GetAsync($"{co.Base}/price-lists/resolve?itemId={itemId}&customerId={cust}&quantity=5&date=2026-05-01"));
        Assert.Equal(140m, D(r1, "rate"));
        var r2 = OkBody(await co.Admin.GetAsync($"{co.Base}/price-lists/resolve?itemId={itemId}&customerId={cust}&quantity=15&date=2026-05-01"));
        Assert.Equal(125m, D(r2, "rate"));
        Assert.Equal(5m, D(r2, "discountPercent"));

        // 3. Extra server-side PDFs: Quotation + Purchase Order.
        var quote = CreatedBody(await co.Admin.PostAsync($"{co.Base}/quotations", new
        {
            branchId = co.HeadOffice, customerId = cust, quoteDate = "2026-05-01", validUntil = "2026-05-31",
            lines = new[] { new { accountId = co.Accounts["4100"], description = "Widget A", quantity = 2m, rate = 140m, discountPercent = 0m, gstRate = 18m } }
        }));
        var qPdf = await co.Admin.GetAsync($"{co.Base}/quotations/{Id(quote)}/pdf");
        qPdf.EnsureOk();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await qPdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));

        var sup = await co.SupplierAsync("33");
        var po = CreatedBody(await co.Admin.PostAsync($"{co.Base}/purchase-orders", new
        {
            branchId = co.HeadOffice, supplierId = sup, orderDate = "2026-05-01",
            lines = new[] { new { accountId = co.Accounts["5200"], description = "Steel", quantity = 5m, uom = "NOS", rate = 100m, gstRate = 18m } }
        }));
        var poPdf = await co.Admin.GetAsync($"{co.Base}/purchase-orders/{Id(po)}/pdf");
        poPdf.EnsureOk();
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(await poPdf.Raw.Content.ReadAsByteArrayAsync(), 0, 5));
    }

    [PgFact]
    public async Task MultiCurrency_ForexGainLoss_And_CostCentrePnl_Reconcile()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // 1. Currency + exchange rate + realized forex gain posted to 4310.
        (await co.Admin.PostAsync($"{co.Base}/currencies", new { code = "USD", name = "US Dollar", symbol = "$", decimalPlaces = 2, isActive = true })).EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/currencies/rates", new { currencyCode = "USD", effectiveDate = "2026-05-01", rateToBase = 84.00m })).EnsureOk();
        var resolved = OkBody(await co.Admin.GetAsync($"{co.Base}/currencies/resolve?currencyCode=USD&date=2026-05-15"));
        Assert.Equal(84m, D(resolved, "rateToBase"));

        var fxPost = OkBody(await co.Admin.PostAsync($"{co.Base}/currencies/forex-gain-loss", new
        {
            branchId = co.HeadOffice, entryDate = "2026-05-15", currencyCode = "USD",
            foreignAmount = 1000m, originalRate = 84.00m, settlementRate = 85.00m, counterAccountId = co.Accounts["1121"]
        }));
        Assert.Equal("Gain", S(fxPost, "kind"));
        Assert.Equal(1000m, D(fxPost, "gainLossAmount"));
        Assert.Equal(-1000m, await BalanceAsync(co, "4310"));

        // 2. Cost centre P&L matches main P&L.
        var cc = OkBody(await co.Admin.PostAsync($"{co.Base}/cost-centres", new { code = "PROJ-A", name = "Project Alpha", isProfitCentre = true, isActive = true }));
        var ccId = Id(cc);
        var j = CreatedBody(await co.Admin.PostAsync($"{co.Base}/journals", new
        {
            branchId = co.HeadOffice, journalDate = "2026-05-16", narration = "Project Alpha billing",
            lines = new object[]
            {
                new { accountId = co.Accounts["1121"], debit = 5000m, credit = 0m },
                new { accountId = co.Accounts["4100"], debit = 0m, credit = 5000m, costCentreId = ccId },
            }
        }));
        (await co.Admin.PostAsync($"{co.Base}/journals/{Id(j)}/post")).EnsureOk();

        var ccPnl = OkBody(await co.Admin.GetAsync($"{co.Base}/reports/cost-centres/profit-and-loss?from=2026-05-01&to=2026-05-31"));
        Assert.Equal(6000m, D(ccPnl, "totalIncome")); // 5000 sales + 1000 forex gain
        var projRow = ccPnl["costCentres"]!.AsArray().Single(x => S(x!, "code") == "PROJ-A")!;
        Assert.Equal(5000m, D(projRow, "income"));
        Assert.Equal(5000m, D(projRow, "netProfit"));
    }

    [PgFact]
    public async Task Manufacturing_Bom_ProductionOrder_WipAccounting_Mrp_And_Reversal()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var mainWh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        var nos = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);

        // Create Raw Material (RM1) and Finished Good (FG1).
        var rm = CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "RM-STEEL", name = "Steel Sheet", unitId = nos, type = "Stock", hsnCode = "7208", gstRate = 18m, purchaseRate = 10m
        }));
        var fg = CreatedBody(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "FG-BOX", name = "Steel Enclosure", unitId = nos, type = "Stock", hsnCode = "8538", gstRate = 18m, salesRate = 100m, reorderLevel = 5m
        }));

        // Add opening stock of 100 RM-STEEL @ ₹10 = ₹1000 (maker submits, approver posts).
        var approver = (await co.UserAsync("Approver")).Api;
        var adj = CreatedBody(await co.Admin.PostAsync($"{co.Base}/stock-adjustments", new
        {
            branchId = co.HeadOffice, warehouseId = mainWh, kind = "Opening", adjustmentDate = "2026-05-01", reason = "Opening raw material",
            lines = new[] { new { itemId = Id(rm), quantity = 100m, unitCost = 10m } }
        }));
        (await co.Admin.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/submit")).EnsureOk();
        (await approver.PostAsync($"{co.Base}/stock-adjustments/{Id(adj)}/approve")).EnsureOk();
        Assert.Equal(1000m, await BalanceAsync(co, "1140"));

        // Create BOM: 2 RM-STEEL (+10% scrap = 2.2 -> 22 for 10 units) -> 1 FG-BOX.
        var bom = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new
        {
            code = "BOM-BOX", name = "Enclosure BOM", finishedItemId = Id(fg), outputQuantity = 1m, standardOverhead = 8m, isActive = true,
            lines = new[] { new { componentItemId = Id(rm), quantity = 2m, scrapPercent = 10m } }
        }));

        // MRP should detect FG-BOX shortage (reorder level 5, on hand 0) and explode RM demand.
        var mrp = OkBody(await co.Admin.GetAsync($"{co.Base}/manufacturing/mrp"));
        var fgMrp = mrp["rows"]!.AsArray().Single(r => S(r!, "itemCode") == "FG-BOX")!;
        Assert.Equal(5m, D(fgMrp, "netShortage"));
        Assert.Equal("Manufacture", S(fgMrp, "suggestedAction"));

        // Create Production Order for 10 FG-BOX -> Release -> Issue Materials -> Complete.
        var mo = CreatedBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders", new
        {
            branchId = co.HeadOffice, bomId = Id(bom), sourceWarehouseId = mainWh, targetWarehouseId = mainWh,
            orderDate = "2026-05-10", plannedQuantity = 10m, overheadCost = 80m, overheadAccountId = co.Accounts["5800"]
        }));

        (await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo)}/release")).EnsureOk();
        var issued = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo)}/issue", new { issueDate = "2026-05-10" }));
        Assert.Equal("InProgress", S(issued, "status"));
        Assert.Equal(220m, D(issued, "actualMaterialCost")); // 22 RM * 10
        Assert.Equal(220m, await BalanceAsync(co, "1148")); // WIP debited 220
        Assert.Equal(780m, await BalanceAsync(co, "1140")); // Inventory reduced to 780

        var completed = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo)}/complete", new
        {
            completionDate = "2026-05-11", completedQuantity = 10m, scrapQuantity = 0m
        }));
        Assert.Equal("Completed", S(completed, "status"));
        Assert.Equal(300m, D(completed, "totalProductionCost")); // 220 material + 80 overhead
        Assert.Equal(30m, D(completed, "unitCost"));
        Assert.Equal(0m, await BalanceAsync(co, "1148")); // WIP cleared back to 0!
        Assert.Equal(1080m, await BalanceAsync(co, "1140")); // 780 RM + 300 FG

        // Cancel completed order -> reverses FG receipt, RM issue, and both journals cleanly!
        var cancelled = OkBody(await co.Admin.PostAsync($"{co.Base}/manufacturing/orders/{Id(mo)}/cancel", new { reversalDate = "2026-05-12", reason = "Rework required" }));
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.Equal(1000m, await BalanceAsync(co, "1140"));
        Assert.Equal(0m, await BalanceAsync(co, "1148"));
    }

    [PgFact]
    public async Task MultiLevelWorkflows_And_WarehouseBins_EnforceIntegrity()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var mainWh = Id(OkBody(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);

        // 1. Warehouse Bin.
        var bin = OkBody(await co.Admin.PostAsync($"{co.Base}/warehouse-bins", new
        {
            warehouseId = mainWh, code = "Z1-A01-R01-B01", zone = "Z1", aisle = "A01", rack = "R01", bin = "B01", maxCapacity = 500m
        }));
        Assert.Equal("Z1-A01-R01-B01", S(bin, "code"));

        // 2. Multi-level Approval Workflow (2 levels) + append-only DB trigger check.
        var roles = OkBody(await co.Admin.GetAsync($"{co.Base}/roles")).AsArray();
        var acctRole = Id(roles.First(r => S(r!, "name") == "Accountant")!);
        var apprRole = Id(roles.First(r => S(r!, "name") == "Approver")!);

        var wf = OkBody(await co.Admin.PostAsync($"{co.Base}/workflows", new
        {
            documentType = "PurchaseOrder", name = "High Value PO", minAmount = 10000m, maxAmount = (decimal?)null, isActive = true,
            steps = new[]
            {
                new { stepOrder = 1, roleId = acctRole, label = "Finance Check" },
                new { stepOrder = 2, roleId = apprRole, label = "Director Sign-off" },
            }
        }));
        Assert.Equal(2, wf["steps"]!.AsArray().Count);

        var acctUser = (await co.UserAsync("Accountant")).Api;
        var apprUser = (await co.UserAsync("Approver")).Api;
        var docId = Guid.NewGuid();

        // Approver cannot skip step 1!
        var skipAttempt = await apprUser.PostAsync($"{co.Base}/workflows/document/PurchaseOrder/{docId}/decide", new { documentAmount = 25000m, decision = "Approved", comment = "Skip" });
        Assert.Equal(HttpStatusCode.Forbidden, skipAttempt.Status);

        var step1 = OkBody(await acctUser.PostAsync($"{co.Base}/workflows/document/PurchaseOrder/{docId}/decide", new { documentAmount = 25000m, decision = "Approved", comment = "Checked" }));
        Assert.False(step1["allStepsApproved"]!.GetValue<bool>());
        Assert.Equal(2, step1["nextPendingStepOrder"]!.GetValue<int>());

        var step2 = OkBody(await apprUser.PostAsync($"{co.Base}/workflows/document/PurchaseOrder/{docId}/decide", new { documentAmount = 25000m, decision = "Approved", comment = "Approved" }));
        Assert.True(step2["allStepsApproved"]!.GetValue<bool>());

        // Verify PostgreSQL append-only trigger rejects direct SQL DELETE on document_approval_records.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("DELETE FROM document_approval_records WHERE entity_id = @id", conn);
        cmd.Parameters.AddWithValue("id", docId);
        var pgEx = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", pgEx.Message);
    }
}
