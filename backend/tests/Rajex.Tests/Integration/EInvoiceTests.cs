using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Services.Tax;

namespace Rajex.Tests.Integration;

/// <summary>A test double standing in for an authorised provider. It never talks to any real service.</summary>
public sealed class FakeGstPortalProvider : IGstPortalProvider
{
    public string Name => "test-double";
    public bool IsConfigured => true;
    public string? RejectNext { get; set; }
    public List<string> Calls { get; } = [];
    public IReadOnlyList<string> Validate(EInvoiceDocument document) => [];

    private void Check(string op)
    {
        Calls.Add(op);
        if (RejectNext is { } m) { RejectNext = null; throw new GstPortalException("portal.rejected", m, rejected: true); }
    }

    public Task<IrnResult> GenerateIrnAsync(EInvoiceDocument d, CancellationToken ct)
    {
        Check($"irn:{d.DocumentNumber}:{d.SupplyType}:{d.Items.Count}");
        return Task.FromResult(new IrnResult(Convert.ToHexString(Guid.NewGuid().ToByteArray()).ToLowerInvariant().PadRight(64, '0'), "TEST-ACK-1",
            DateTimeOffset.UtcNow, "test-qr"));
    }
    public Task CancelIrnAsync(string gstin, string irn, string reason, string remark, CancellationToken ct) { Check($"cancel-irn:{reason}"); return Task.CompletedTask; }
    public Task<EwayBillResult> GenerateEwayBillAsync(EwayBillRequest r, CancellationToken ct)
    {
        Check($"ewb:{r.Transport.VehicleNumber}:{r.Irn is not null}");
        return Task.FromResult(new EwayBillResult("TEST00000001", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1)));
    }
    public Task CancelEwayBillAsync(string gstin, string number, string reason, string remark, CancellationToken ct) { Check($"cancel-ewb:{reason}"); return Task.CompletedTask; }
}

[Collection("api")]
public class EInvoiceTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();

    private static async Task<JsonNode> InvoiceAsync(CompanyCtx co, Guid customer)
    {
        var d = await co.Admin.PostAsync($"{co.Base}/sales-invoices", new
        {
            branchId = co.HeadOffice, customerId = customer, invoiceDate = "2026-05-10",
            lines = new[] { new { accountId = co.Accounts["4100"], description = "Machine service", hsnCode = "998719", quantity = 1m, uom = "nos", rate = 10000m, discountPercent = 0m, gstRate = 18m } },
        });
        d.EnsureStatus(HttpStatusCode.Created);
        var p = (await co.Admin.PostAsync($"{co.Base}/sales-invoices/{Id(d.Body!)}/post")).Body!;
        Assert.Equal("Posted", S(p, "status"));
        return p;
    }

    private async Task<CompanyCtx> CompanyWithGstinAsync()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var c = (await co.Admin.GetAsync(co.Base)).Body!;
        (await co.Admin.PutAsync(co.Base, new { name = S(c, "name"), stateCode = "33", gstin = CompanyCtx.Gstin("33"), requireJournalApproval = false })).EnsureOk();
        return co;
    }

    [PgFact]
    public async Task Without_a_provider_nothing_is_simulated()
    {
        var co = await CompanyWithGstinAsync();
        var customer = await co.Admin.PostAsync($"{co.Base}/customers", new { code = "B2B", name = "Buyer", stateCode = "33", gstin = CompanyCtx.Gstin("33") });
        var inv = await InvoiceAsync(co, Id(customer.Body!));
        var url = $"{co.Base}/sales-invoices/{Id(inv)}";

        var ready = (await co.Admin.GetAsync($"{url}/einvoice/readiness")).Body!;
        Assert.False(ready["ready"]!.GetValue<bool>());
        Assert.False(ready["providerConfigured"]!.GetValue<bool>());
        Assert.Contains(ready["issues"]!.AsArray(), i => i!.GetValue<string>().Contains("No authorised"));
        Assert.Equal("B2B", S(ready["document"]!, "supplyType"));

        var gen = await co.Admin.PostAsync($"{url}/einvoice/generate");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, gen.Status);
        Assert.Equal("gst_portal.not_configured", gen.Code);
        var ewb = await co.Admin.PostAsync($"{url}/eway-bill/generate", new { mode = "Road", distanceKm = 120, vehicleNumber = "TN01AB1234" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ewb.Status);

        var state = (await co.Admin.GetAsync($"{url}/einvoice")).Body!;
        Assert.Equal("None", S(state, "eInvoiceStatus"));
        Assert.Null(state["irn"]);
        var log = (await co.Admin.GetAsync($"{url}/einvoice/log")).Body!.AsArray();
        Assert.Equal(2, log.Count);
        Assert.All(log, l => Assert.Equal("NotConfigured", S(l!, "outcome")));
    }

    [PgFact]
    public async Task Irn_and_eway_bill_lifecycle_through_a_provider()
    {
        var co = await CompanyWithGstinAsync();
        var fake = new FakeGstPortalProvider();
        await using var factory = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IGstPortalProvider>(fake)));
        var api = new Api(factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") }));
        api.Http.DefaultRequestHeaders.Authorization = co.Admin.Http.DefaultRequestHeaders.Authorization;

        // B2C invoices are not e-invoiced.
        var walkIn = await co.Admin.PostAsync($"{co.Base}/customers", new { code = "WALK", name = "Walk-in", stateCode = "33" });
        var b2c = await InvoiceAsync(co, Id(walkIn.Body!));
        var b2cReady = (await api.GetAsync($"{co.Base}/sales-invoices/{Id(b2c)}/einvoice/readiness")).Body!;
        Assert.False(b2cReady["ready"]!.GetValue<bool>());
        Assert.Equal("einvoice.not_ready", (await api.PostAsync($"{co.Base}/sales-invoices/{Id(b2c)}/einvoice/generate")).Code);

        var buyer = await co.Admin.PostAsync($"{co.Base}/customers", new { code = "B2B", name = "Buyer", stateCode = "33", gstin = CompanyCtx.Gstin("33") });
        var inv = await InvoiceAsync(co, Id(buyer.Body!));
        var url = $"{co.Base}/sales-invoices/{Id(inv)}";
        Assert.True((await api.GetAsync($"{url}/einvoice/readiness")).Body!["ready"]!.GetValue<bool>());

        // A rejection is logged and leaves the invoice unregistered.
        fake.RejectNext = "Invalid buyer details";
        var rejected = await api.PostAsync($"{url}/einvoice/generate");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.Status);
        Assert.Equal("None", S((await api.GetAsync($"{url}/einvoice")).Body!, "eInvoiceStatus"));

        // Viewers cannot submit.
        var (viewer, _) = await co.UserAsync("Viewer");
        var viewerApi = new Api(factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") }));
        viewerApi.Http.DefaultRequestHeaders.Authorization = viewer.Http.DefaultRequestHeaders.Authorization;
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerApi.PostAsync($"{url}/einvoice/generate")).Status);

        var irn = (await api.PostAsync($"{url}/einvoice/generate")).Body!;
        Assert.Equal("Active", S(irn, "eInvoiceStatus"));
        Assert.Equal(64, S(irn, "irn").Length);
        Assert.Equal("TEST-ACK-1", S(irn, "irnAckNumber"));
        Assert.Equal("einvoice.exists", (await api.PostAsync($"{url}/einvoice/generate")).Code);
        Assert.Contains(fake.Calls, c => c.StartsWith($"irn:{S(inv, "number")}:B2B:1"));

        // While the IRN is active the invoice cannot simply be cancelled.
        Assert.Equal("sales_invoice.irn_active", (await co.Admin.PostAsync($"{url}/cancel", new { reason = "Wrong" })).Code);

        // E-way bill: transport details are required; generated against the IRN.
        Assert.Equal("ewb.transport", (await api.PostAsync($"{url}/eway-bill/generate", new { mode = "Road", distanceKm = 120 })).Code);
        var ewb = (await api.PostAsync($"{url}/eway-bill/generate", new { mode = "Road", distanceKm = 120, vehicleNumber = "tn 01 ab 1234" })).Body!;
        Assert.Equal("Active", S(ewb, "ewayBillStatus"));
        Assert.Contains("ewb:TN01AB1234:True", fake.Calls);

        // Order of cancellation: e-way bill, then IRN, then the invoice itself.
        Assert.Equal("einvoice.ewb_active", (await api.PostAsync($"{url}/einvoice/cancel", new { reasonCode = "2", remark = "Data entry mistake" })).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.PostAsync($"{url}/eway-bill/cancel", new { reasonCode = " ", remark = "x" })).Status);
        (await api.PostAsync($"{url}/eway-bill/cancel", new { reasonCode = "3", remark = "Data entry mistake" })).EnsureOk();
        var cancelled = (await api.PostAsync($"{url}/einvoice/cancel", new { reasonCode = "2", remark = "Data entry mistake" })).Body!;
        Assert.Equal("Cancelled", S(cancelled, "eInvoiceStatus"));
        Assert.Equal("einvoice.cancelled", (await api.PostAsync($"{url}/einvoice/generate")).Code);
        (await co.Admin.PostAsync($"{url}/cancel", new { reason = "Raised in error" })).EnsureOk();

        var log = (await api.GetAsync($"{url}/einvoice/log")).Body!.AsArray();
        Assert.Equal(new[] { "Rejected", "Succeeded", "Succeeded", "Succeeded", "Succeeded" },
            log.OrderBy(l => l!["at"]!.GetValue<DateTimeOffset>()).Select(l => S(l!, "outcome")).ToArray());
        Assert.All(log, l => Assert.Equal("test-double", S(l!, "provider")));
    }
}
