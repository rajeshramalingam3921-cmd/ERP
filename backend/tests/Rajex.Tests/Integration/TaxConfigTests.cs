using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

// Rates, thresholds and the LUT used here are arbitrary test configuration, not statutory values.
[Collection("api")]
public class TaxConfigTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static object Settings(bool enforce = false, int hsn = 0, string? lut = null, decimal? b2cl = null) => new
    {
        enforceGstRates = enforce, minHsnDigits = hsn, b2clThreshold = b2cl, lutNumber = lut,
        lutValidFrom = lut is null ? null : "2026-04-01", lutValidTo = lut is null ? null : "2027-03-31", tdsRoundToRupee = true,
    };

    private static object SalesLine(CompanyCtx co, decimal gst = 18, string? hsn = "8471") =>
        new { accountId = co.Accounts["4100"], description = "Service", hsnCode = hsn, quantity = 1m, uom = "nos", rate = 1000m, discountPercent = 0m, gstRate = gst };

    private static object PoBody(CompanyCtx co, Guid supplier, decimal gst) => new
    {
        branchId = co.HeadOffice, supplierId = supplier, orderDate = "2026-05-01",
        lines = new[] { new { description = "Paper", accountId = co.Accounts["5200"], quantity = 1m, uom = "box", rate = 100m, gstRate = gst } },
    };

    [PgFact]
    public async Task Tax_settings_need_tax_manage_and_rate_slabs_before_enforcement()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (accountant, _) = await co.UserAsync("Accountant");
        var (viewer, _) = await co.UserAsync("Viewer");

        var s = (await viewer.GetAsync($"{co.Base}/tax-settings")).Body!;
        Assert.True(s["tdsRoundToRupee"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Forbidden, (await accountant.PutAsync($"{co.Base}/tax-settings", Settings())).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/gst-rates", new { rate = 18m, effectiveFrom = "2026-04-01" })).Status);

        Assert.Equal("tax.no_rates", (await co.Admin.PutAsync($"{co.Base}/tax-settings", Settings(enforce: true))).Code);
        Assert.Equal("tax.hsn_digits", (await co.Admin.PutAsync($"{co.Base}/tax-settings", Settings(hsn: 5))).Code);
        var lutMissingDates = await co.Admin.PutAsync($"{co.Base}/tax-settings", new { enforceGstRates = false, minHsnDigits = 0, lutNumber = "LUT1" });
        Assert.Equal("tax.lut", lutMissingDates.Code);

        // Rate slabs: overlapping periods for the same rate are refused; rate and start date are immutable.
        var slab = await co.Admin.PostAsync($"{co.Base}/gst-rates", new { rate = 18m, description = "Standard", effectiveFrom = "2026-04-01" });
        slab.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("gst.rate_overlap", (await co.Admin.PostAsync($"{co.Base}/gst-rates", new { rate = 18m, effectiveFrom = "2026-10-01" })).Code);
        Assert.Equal("gst.rate_immutable", (await co.Admin.PutAsync($"{co.Base}/gst-rates/{Id(slab.Body!)}", new { rate = 12m, effectiveFrom = "2026-04-01" })).Code);
        (await co.Admin.PutAsync($"{co.Base}/gst-rates/{Id(slab.Body!)}", new { rate = 18m, effectiveFrom = "2026-04-01", effectiveTo = "2026-09-30" })).EnsureOk();
        (await co.Admin.PostAsync($"{co.Base}/gst-rates", new { rate = 18m, effectiveFrom = "2026-10-01" })).EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PostAsync($"{co.Base}/gst-rates", new { rate = 0m, effectiveFrom = "2026-04-01" })).EnsureStatus(HttpStatusCode.Created);
        (await co.Admin.PutAsync($"{co.Base}/tax-settings", Settings(enforce: true))).EnsureOk();

        var on = (await accountant.GetAsync($"{co.Base}/gst-rates/on/2026-05-01")).Body!;
        Assert.True(on["enforced"]!.GetValue<bool>());
        Assert.Equal(new[] { 0m, 18m }, on["rates"]!.AsArray().Select(r => r!.GetValue<decimal>()).ToArray());

        // Enforced: an unconfigured rate is refused on purchase and sales documents; configured ones work.
        var supplier = await co.SupplierAsync();
        Assert.Equal("gst.rate_not_configured", (await co.Admin.PostAsync($"{co.Base}/purchase-orders", PoBody(co, supplier, 12))).Code);
        (await co.Admin.PostAsync($"{co.Base}/purchase-orders", PoBody(co, supplier, 18))).EnsureStatus(HttpStatusCode.Created);
        var customer = await co.CustomerAsync();
        var q = await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = customer, quoteDate = "2026-05-01", lines = new[] { SalesLine(co, gst: 5) } });
        Assert.Equal("gst.rate_not_configured", q.Code);

        var audit = (await co.Admin.GetAsync($"{co.Base}/audit-logs?entityType=Company&pageSize=200")).Body!;
        Assert.Contains("tax.settings_updated", audit.ToJsonString());
    }

    [PgFact]
    public async Task Gst_treatment_drives_registration_checks_and_inter_state_tax()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);

        // Suppliers: treatment defaults from the GSTIN; unregistered suppliers cannot charge GST we claim.
        var unreg = await co.SupplierAsync(registered: false);
        var sv = (await co.Admin.GetAsync($"{co.Base}/suppliers/{unreg}")).Body!;
        Assert.Equal("Unregistered", S(sv, "gstTreatment"));
        Assert.Equal("gst.supplier_not_registered", (await co.Admin.PostAsync($"{co.Base}/purchase-orders", PoBody(co, unreg, 18))).Code);
        (await co.Admin.PostAsync($"{co.Base}/purchase-orders", PoBody(co, unreg, 0))).EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("supplier.gstin_required", (await co.Admin.PostAsync($"{co.Base}/suppliers", new { code = "CMP", name = "Composition", stateCode = "33", gstTreatment = "Composition" })).Code);
        Assert.Equal("supplier.gstin_not_allowed", (await co.Admin.PostAsync($"{co.Base}/suppliers",
            new { code = "OVS", name = "Overseas", gstTreatment = "Overseas", gstin = CompanyCtx.Gstin("33") })).Code);
        Assert.Equal("gst.state_code", (await co.Admin.PostAsync($"{co.Base}/suppliers", new { code = "BAD", name = "Bad state", stateCode = "28" })).Code);

        // Customers: SEZ needs a GSTIN and is taxed as inter-state (IGST) even inside our state.
        Assert.Equal("customer.gstin_required", (await co.Admin.PostAsync($"{co.Base}/customers", new { code = "SEZ0", name = "SEZ", stateCode = "33", gstTreatment = "Sez" })).Code);
        var sez = await co.Admin.PostAsync($"{co.Base}/customers", new { code = "SEZ1", name = "SEZ unit", stateCode = "33", gstTreatment = "Sez", gstin = CompanyCtx.Gstin("33") });
        sez.EnsureStatus(HttpStatusCode.Created);
        var q = (await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = Id(sez.Body!), quoteDate = "2026-05-01", lines = new[] { SalesLine(co) } })).Body!;
        Assert.True(q["isInterState"]!.GetValue<bool>());
        Assert.Equal(180m, D(q, "igst"));
        Assert.Equal(0m, D(q, "cgst"));

        // Overseas buyers: place of supply 96 whatever is entered; IGST unless an LUT is in force, then only 0%.
        var ovs = await co.Admin.PostAsync($"{co.Base}/customers", new { code = "EXP1", name = "Export buyer", gstTreatment = "Overseas" });
        ovs.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("96", S(ovs.Body!, "stateCode"));
        var exp = (await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = Id(ovs.Body!), placeOfSupply = "33", quoteDate = "2026-05-01",
            lines = new[] { SalesLine(co) } })).Body!;
        Assert.Equal("96", S(exp, "placeOfSupply"));
        Assert.Equal(180m, D(exp, "igst"));
        (await co.Admin.PutAsync($"{co.Base}/tax-settings", Settings(lut: "AD330426000001X"))).EnsureOk();
        Assert.Equal("gst.lut_zero_rated", (await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = Id(ovs.Body!), quoteDate = "2026-05-01",
            lines = new[] { SalesLine(co) } })).Code);
        (await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = Id(ovs.Body!), quoteDate = "2026-05-01",
            lines = new[] { SalesLine(co, gst: 0) } })).EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("gst.state_code", (await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = Id(sez.Body!), placeOfSupply = "28",
            quoteDate = "2026-05-01", lines = new[] { SalesLine(co) } })).Code);
    }

    [PgFact]
    public async Task Tax_invoices_need_hsn_codes_of_the_configured_length()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        (await co.Admin.PutAsync($"{co.Base}/tax-settings", Settings(hsn: 6))).EnsureOk();
        var customer = await co.CustomerAsync();
        object Invoice(string? hsn) => new { branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-10", lines = new[] { SalesLine(co, hsn: hsn) } };

        // Quotations are not tax invoices; the invoice is where the HSN/SAC rule applies.
        (await co.Admin.PostAsync($"{co.Base}/quotations", new { branchId = co.HeadOffice, customerId = customer, quoteDate = "2026-05-01", lines = new[] { SalesLine(co, hsn: "8471") } }))
            .EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("gst.hsn_digits", (await co.Admin.PostAsync($"{co.Base}/sales-invoices", Invoice("8471"))).Code);
        Assert.Equal("gst.hsn_required", (await co.Admin.PostAsync($"{co.Base}/sales-invoices", Invoice(null))).Code);
        Assert.Equal("gst.hsn", (await co.Admin.PostAsync($"{co.Base}/sales-invoices", Invoice("84713"))).Code);
        (await co.Admin.PostAsync($"{co.Base}/sales-invoices", Invoice("847130"))).EnsureStatus(HttpStatusCode.Created);
    }

    [PgFact]
    public async Task Tds_sections_keep_dated_rates_and_link_to_suppliers()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        object Rate(string from, string? to, decimal other) =>
            new { effectiveFrom = from, effectiveTo = to, rateIndividual = 1m, rateOther = other, rateNoPan = 20m, singleThreshold = 30000m, aggregateThreshold = 100000m };

        var overlapping = await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "t1", name = "Contract work", thresholdMode = "FullAmountOnceExceeded", rates = new[] { Rate("2026-04-01", null, 2), Rate("2026-10-01", null, 3) },
        });
        Assert.Equal("tds.rate_overlap", overlapping.Code);
        Assert.Equal("tds.account", (await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "T1", name = "Contract work", thresholdMode = "FullAmountOnceExceeded", payableAccountId = co.Accounts["2121"], rates = new[] { Rate("2026-04-01", null, 2) },
        })).Code);
        Assert.Equal("tds.rate", (await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "T1", name = "Contract work", thresholdMode = "FullAmountOnceExceeded", rates = new[] { Rate("2026-04-01", null, 2.0001m) },
        })).Code);

        var sec = await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "t1", name = "Contract work", thresholdMode = "FullAmountOnceExceeded", payableAccountId = co.Accounts["2130"],
            rates = new[] { Rate("2026-10-01", null, 3), Rate("2026-04-01", "2026-09-30", 2) },
        });
        sec.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("T1", S(sec.Body!, "code"));
        Assert.Equal("2026-04-01", S(sec.Body!["rates"]![0]!, "effectiveFrom"));
        Assert.Equal("tds.duplicate_code", (await co.Admin.PostAsync($"{co.Base}/tds-sections", new
        {
            code = "T1", name = "Again", thresholdMode = "ExcessOverThreshold", rates = new[] { Rate("2026-04-01", null, 2) },
        })).Code);

        var supplier = await co.Admin.PostAsync($"{co.Base}/suppliers", new
        {
            code = "CONTR", name = "Contractor", stateCode = "33", gstin = CompanyCtx.Gstin("33"), deducteeType = "IndividualOrHuf", tdsSectionId = Id(sec.Body!),
        });
        supplier.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("IndividualOrHuf", S(supplier.Body!, "deducteeType"));
        Assert.Equal(Id(sec.Body!), supplier.Body!["tdsSectionId"]!.GetValue<Guid>());

        // Lookups are open to purchasing staff; changes are not.
        var (purchaser, _) = await co.UserAsync("Purchaser");
        Assert.Single((await purchaser.GetAsync($"{co.Base}/tds-sections")).Body!.AsArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await purchaser.PutAsync($"{co.Base}/tds-sections/{Id(sec.Body!)}", new
        {
            code = "T1", name = "Changed", thresholdMode = "FullAmountOnceExceeded", rates = new[] { Rate("2026-04-01", null, 2) },
        })).Status);
    }
}
