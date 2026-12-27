using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

/// <summary>Administration (12): notification templates, localization, master data quality, API keys and the integration API.</summary>
[Collection("api")]
public class Phase3CTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static string Day(int d) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(d).ToString("yyyy-MM-dd");

    private async Task ProcessAsync()
    {
        using var scope = fx.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationProcessor>().RunOnceAsync();
    }

    private async Task<Api> RoleUserAsync(CompanyCtx co, string name, params string[] permissions)
    {
        (await co.Admin.PostAsync($"{co.Base}/roles", new { name, permissions })).EnsureOk();
        await co.LoadAsync();
        return (await co.UserAsync(name)).Api;
    }

    [PgFact]
    public async Task Notification_templates_change_the_wording_and_only_accept_known_placeholders()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (maker, _) = await co.UserAsync("Accountant");
        var (approver, _) = await co.UserAsync("Approver");
        var viewer = (await co.UserAsync("Viewer")).Api;
        var url = $"{co.Base}/admin/notification-templates";

        var list = Ok(await viewer.GetAsync(url)).AsArray();
        Assert.Equal(4, list.Count);
        Assert.All(list, t => Assert.False(t!["customised"]!.GetValue<bool>()));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{url}/ApprovalRequest", new { titleTemplate = "x", isActive = true })).Status);
        Assert.Equal("template.placeholder", (await co.Admin.PutAsync($"{url}/ApprovalRequest", new { titleTemplate = "{document} {password}", isActive = true })).Code);
        Assert.Equal("template.placeholder", (await co.Admin.PutAsync($"{url}/LowStock", new { titleTemplate = "{document}", isActive = true })).Code);
        Assert.Equal("template.markup", (await co.Admin.PutAsync($"{url}/ApprovalRequest", new { titleTemplate = "<b>{document}</b>", isActive = true })).Code);

        var saved = Ok(await co.Admin.PutAsync($"{url}/ApprovalRequest", new
        {
            titleTemplate = "Please check {document} ({company})", bodyTemplate = "Value ₹{amount} · {detail}", isActive = true,
        }));
        Assert.True(saved["customised"]!.GetValue<bool>());
        Assert.StartsWith("Please check Purchase order", S(saved, "sampleTitle"));

        var j = await co.CreateAsync(maker, "2026-06-01", [new("1110", 750, 0), new("3100", 0, 750)]);
        j.EnsureStatus(HttpStatusCode.Created);
        (await maker.PostAsync($"{co.Base}/journals/{Id(j.Body!)}/submit")).EnsureOk();
        await ProcessAsync();
        var n = Ok(await approver.GetAsync($"{co.Base}/notifications"))["page"]!["items"]!.AsArray().Single()!;
        Assert.StartsWith("Please check Journal", S(n, "title"));
        Assert.EndsWith(")", S(n, "title"));
        Assert.StartsWith("Value ₹750.00", S(n, "body"));

        // Reset returns to the built-in wording; an inactive template is ignored.
        var reset = Ok(await co.Admin.DeleteAsync($"{url}/ApprovalRequest"));
        Assert.False(reset["customised"]!.GetValue<bool>());
        Ok(await co.Admin.PutAsync($"{url}/Decision", new { titleTemplate = "Done: {document}", isActive = false }));
        (await approver.PostAsync($"{co.Base}/journals/{Id(j.Body!)}/approve")).EnsureOk();
        await ProcessAsync();
        var decision = Ok(await maker.GetAsync($"{co.Base}/notifications"))["page"]!["items"]!.AsArray().Single()!;
        Assert.Contains(" was ", S(decision, "title"));
    }

    [PgFact]
    public async Task Localization_is_display_only_and_takes_known_time_zones()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var viewer = (await co.UserAsync("Viewer")).Api;
        var url = $"{co.Base}/admin/localization";

        var def = Ok(await viewer.GetAsync(url));
        Assert.Equal("Asia/Kolkata", S(def, "timeZone"));
        Assert.Equal("Indian", S(def, "numberGrouping"));
        Assert.False(def["customised"]!.GetValue<bool>());
        Assert.Equal("en", S(def, "language"));
        Assert.Contains("ta", def["languages"]!.AsArray().Select(x => x!.GetValue<string>()));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync(url, new { timeZone = "UTC", dateFormat = "IsoDate", numberGrouping = "International" })).Status);
        Assert.Equal("localization.time_zone", (await co.Admin.PutAsync(url, new { timeZone = "Mars/Olympus", dateFormat = "IsoDate", numberGrouping = "Indian" })).Code);
        var saved = Ok(await co.Admin.PutAsync(url, new { timeZone = "Asia/Dubai", dateFormat = "IsoDate", numberGrouping = "International" }));
        Assert.Equal("Asia/Dubai", S(saved, "timeZone"));
        Assert.True(saved["customised"]!.GetValue<bool>());
        Assert.Equal("IsoDate", S(Ok(await viewer.GetAsync(url)), "dateFormat"));
        Assert.Equal("localization.language", (await co.Admin.PutAsync(url, new { timeZone = "UTC", dateFormat = "IsoDate", numberGrouping = "Indian", language = "xx" })).Code);
        Ok(await co.Admin.PutAsync(url, new { timeZone = "Asia/Kolkata", dateFormat = "DayMonthYearSlash", numberGrouping = "Indian", language = "ta" }));
        var after = Ok(await viewer.GetAsync(url));
        Assert.Equal("DayMonthYearSlash", S(after, "dateFormat"));
        Assert.Equal("ta", S(after, "language"));
        // Leaving the language out keeps the one already chosen.
        Ok(await co.Admin.PutAsync(url, new { timeZone = "UTC", dateFormat = "IsoDate", numberGrouping = "Indian" }));
        Assert.Equal("ta", S(Ok(await viewer.GetAsync(url)), "language"));
    }

    [PgFact]
    public async Task Data_quality_lists_gst_and_duplicate_problems_without_changing_anything()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var plain = await RoleUserAsync(co, "Plain viewer", "company.view");
        var url = $"{co.Base}/admin/data-quality";
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync(url)).Status);

        var dupA = await co.CustomerAsync(code: "DUPA");
        var dupB = await co.CustomerAsync(code: "DUPB");
        var nostate = await co.CustomerAsync(stateCode: null, code: "NOST");
        var mismatch = await co.SupplierAsync(code: "MISM");
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        (await co.Admin.PostAsync($"{co.Base}/items", new { code = "NOHSN", name = "Loose part", unitId = nos, type = "Stock", gstRate = 18m }))
            .EnsureStatus(HttpStatusCode.Created);

        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            // Two customers with the same name, and a supplier whose GSTIN belongs to another state.
            await db.Customers.Where(c => c.Id == dupA || c.Id == dupB).ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, "Ravi Traders"));
            await db.Suppliers.Where(s => s.Id == mismatch).ExecuteUpdateAsync(s => s.SetProperty(x => x.StateCode, "29"));
        }

        var before = Ok(await co.Admin.GetAsync(url));
        var issues = before["issues"]!.AsArray();
        bool Has(Guid id, string rule) => issues.Any(i => i!["id"]!.GetValue<Guid>() == id && S(i!, "rule") == rule);
        Assert.True(Has(dupA, "customer.duplicate_name"));
        Assert.True(Has(dupB, "customer.duplicate_name"));
        Assert.True(Has(nostate, "customer.state_missing"));
        Assert.True(Has(mismatch, "supplier.gstin_state"));
        Assert.Contains(issues, i => S(i!, "code") == "NOHSN" && S(i!, "rule") == "item.hsn_missing");
        Assert.Equal(issues.Count, before["issueCount"]!.GetValue<int>());

        // A reports user may read it too; nothing was changed by the check.
        var reports = await RoleUserAsync(co, "Report reader", "company.view", "reports.view");
        Assert.Equal(before["issueCount"]!.GetValue<int>(), Ok(await reports.GetAsync(url))["issueCount"]!.GetValue<int>());
    }

    [PgFact]
    public async Task Api_keys_are_shown_once_scoped_read_only_and_revocable()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var other = await fx.NewCompanyAsync(requireApproval: false);
        var url = $"{co.Base}/admin/api-keys";
        var customer = await co.CustomerAsync(code: "APIC");
        await other.CustomerAsync(code: "OTHERCO");
        var supplier = await co.SupplierAsync(code: "APIS");
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = Id((await co.Admin.PostAsync($"{co.Base}/items", new { code = "APIITEM", name = "Bolt", unitId = nos, type = "Stock", hsnCode = "7318", gstRate = 18m, salesRate = 12m })).Body!);
        var wh = Id(Ok(await co.Admin.GetAsync($"{co.Base}/warehouses")).AsArray().Single(w => S(w!, "code") == "MAIN")!);
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            db.StockBalances.Add(new StockBalance { CompanyId = co.Id, ItemId = item, WarehouseId = wh, Quantity = 40, Value = 480, UpdatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        // Only scopes the creator could read themselves; expiry is required and at most a year away.
        var limited = await RoleUserAsync(co, "Integrator", "company.view", "company.manage", "customers.view");
        Assert.Equal(HttpStatusCode.Forbidden, (await limited.PostAsync(url, new { name = "ERP sync", scopes = new[] { "items.read" }, expiresOn = Day(30) })).Status);
        Assert.Equal("api_key.expiry", (await co.Admin.PostAsync(url, new { name = "ERP sync", scopes = new[] { "customers.read" }, expiresOn = Day(400) })).Code);
        Assert.Equal("api_key.expiry", (await co.Admin.PostAsync(url, new { name = "ERP sync", scopes = new[] { "customers.read" }, expiresOn = Day(0) })).Code);
        Assert.Equal("api_key.scopes", (await co.Admin.PostAsync(url, new { name = "ERP sync", scopes = new[] { "journals.write" }, expiresOn = Day(30) })).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Viewer")).Api.GetAsync(url)).Status);

        var created = await co.Admin.PostAsync(url, new { name = "Warehouse app", scopes = new[] { "customers.read", "suppliers.read", "items.read", "stock.read" }, expiresOn = Day(90) });
        created.EnsureStatus(HttpStatusCode.Created);
        var secret = S(created.Body!, "secret");
        var keyId = Id(created.Body!["key"]!);
        Assert.StartsWith("vk_", secret);
        var listed = Ok(await co.Admin.GetAsync(url)).ToJsonString();
        Assert.DoesNotContain(secret, listed);
        Assert.DoesNotContain(secret.Split('_')[2], listed);

        var anon = fx.Anonymous();
        Task<ApiResult> Call(string path, string? key) =>
            anon.SendAsync(HttpMethod.Get, $"/api/v1/integration/{path}", null, key is null ? null : new Dictionary<string, string> { ["X-Api-Key"] = key });

        Assert.Equal(HttpStatusCode.Unauthorized, (await Call("customers", null)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call("customers", secret[..^1] + (secret[^1] == 'a' ? 'b' : 'a'))).Status);
        var customers = Ok(await Call("customers?pageSize=50", secret));
        var rows = customers["rows"]!.AsArray();
        Assert.Contains(rows, r => S(r!, "code") == "APIC");
        Assert.DoesNotContain(rows, r => S(r!, "code") == "OTHERCO");
        Assert.Null(rows[0]!["email"]);
        var suppliers = Ok(await Call("suppliers", secret))["rows"]!.AsArray();
        Assert.Contains(suppliers, r => S(r!, "code") == "APIS");
        Assert.DoesNotContain("account", suppliers.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        var items = Ok(await Call("items", secret))["rows"]!.AsArray().Single(r => S(r!, "code") == "APIITEM")!;
        Assert.Equal("NOS", S(items, "unit"));
        Assert.Null(items["salesRate"]);
        var stock = Ok(await Call("stock", secret))["rows"]!.AsArray().Single()!;
        Assert.Equal(40m, stock["quantity"]!.GetValue<decimal>());
        Assert.Null(stock["value"]);

        var view = Ok(await co.Admin.GetAsync(url)).AsArray().Single(k => Id(k!) == keyId)!;
        Assert.True(view["useCount"]!.GetValue<long>() >= 4);
        Assert.NotNull(view["lastUsedAt"]);

        // A key without the scope, and a revoked key, are refused the same way.
        var narrow = await co.Admin.PostAsync(url, new { name = "CRM only", scopes = new[] { "customers.read" }, expiresOn = Day(10) });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call("items", S(narrow.Body!, "secret"))).Status);
        Assert.Equal("Revoked", S(Ok(await co.Admin.PostAsync($"{url}/{keyId}/revoke")), "status"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Call("customers", secret)).Status);

        var status = Ok(await co.Admin.GetAsync($"{co.Base}/admin/integrations"));
        Assert.Equal(1, status["activeApiKeys"]!.GetValue<int>());
        Assert.Contains(status["notAvailable"]!.AsArray(), x => x!.GetValue<string>().Contains("read-only"));
    }
}
