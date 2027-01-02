using Microsoft.AspNetCore.Hosting;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

/// <summary>Skips when RAJEX_TEST_PG (a PostgreSQL server connection string without Database) is not set.</summary>
public sealed class PgFactAttribute : FactAttribute
{
    public PgFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(ApiFixture.EnvVar)))
            Skip = $"Set {ApiFixture.EnvVar} to run PostgreSQL integration tests.";
    }
}

/// <summary>The same for a test with data.</summary>
public sealed class PgTheoryAttribute : TheoryAttribute
{
    public PgTheoryAttribute() => Skip = new PgFactAttribute().Skip;
}

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<ApiFixture>;

/// <summary>
/// Starts the real API against a brand-new, uniquely named PostgreSQL database (migrated on startup) and drops it afterwards.
/// Never points at an existing database.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string EnvVar = "RAJEX_TEST_PG";
    public const string AdminEmail = "sysadmin@test.rajex";
    public const string AdminPassword = "Test-Admin-Pass-1";
    public const string UserPassword = "Test-User-Pass-1";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private string? _server;
    public string DbName { get; } = "rajex_test_" + Guid.NewGuid().ToString("N")[..12];
    public string ConnectionString { get; private set; } = "";
    public string StoragePath { get; private set; } = "";
    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrEmpty(_server)) return;
        await using (var c = new NpgsqlConnection(_server))
        {
            await c.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{DbName}\"", c).ExecuteNonQueryAsync();
        }
        ConnectionString = new NpgsqlConnectionStringBuilder(_server) { Database = DbName }.ConnectionString;

        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "true");
        Environment.SetEnvironmentVariable("Bootstrap__AdminEmail", AdminEmail);
        Environment.SetEnvironmentVariable("Bootstrap__AdminPassword", AdminPassword);
        Environment.SetEnvironmentVariable("Jwt__SigningKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48)));
        Environment.SetEnvironmentVariable("RateLimits__AuthPerMinute", "100000");
        Environment.SetEnvironmentVariable("RateLimits__GlobalPerMinute", "100000");
        // Every test company signs the administrator in again; the per-user session limit is tested separately.
        Environment.SetEnvironmentVariable("Jwt__MaxSessionsPerUser", "0");
        // Tests drive the notification processor and e-mail dispatcher directly, so the background worker is off.
        Environment.SetEnvironmentVariable("Notifications__WorkerEnabled", "false");
        StoragePath = Path.Combine(Path.GetTempPath(), "rajex-test-files-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("Storage__LocalPath", StoragePath);
        Environment.SetEnvironmentVariable("DataProtection__KeysPath", StoragePath + "-keys");
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Testing"));
        _ = Factory.Server; // start + migrate + bootstrap
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrEmpty(_server)) return;
        await Factory.DisposeAsync();
        if (Directory.Exists(StoragePath)) Directory.Delete(StoragePath, recursive: true);
        if (Directory.Exists(StoragePath + "-keys")) Directory.Delete(StoragePath + "-keys", recursive: true);
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection(_server);
        await c.OpenAsync();
        await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DbName}\" WITH (FORCE)", c).ExecuteNonQueryAsync();
    }

    public Api Anonymous() => new(Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, BaseAddress = new Uri("https://localhost") }));

    public async Task<Api> LoginAsync(string email, string password)
    {
        var api = Anonymous();
        var r = await api.PostAsync("/api/v1/auth/login", new { email, password });
        r.EnsureOk();
        api.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", r.Body!["accessToken"]!.GetValue<string>());
        return api;
    }

    public Task<Api> AdminAsync() => LoginAsync(AdminEmail, AdminPassword);

    /// <summary>
    /// Makes the notifications of everything done so far and returns how many there were. One run of the processor takes the oldest 1,000 entries
    /// of the audit log, and the tests of one database leave thousands behind, so it runs until none is left.
    /// </summary>
    public async Task<int> NotifyAsync(IServiceProvider? services = null)
    {
        for (var made = 0; ;)
        {
            using var scope = (services ?? Factory.Services).CreateScope();
            made += await scope.ServiceProvider.GetRequiredService<NotificationProcessor>().RunOnceAsync();
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            var since = DateTimeOffset.UtcNow.AddMinutes(1 - new NotificationOptions().LookbackMinutes);
            if (!await db.AuditLogs.AnyAsync(a => a.CompanyId != null && a.Timestamp > since && !db.NotificationSources.Any(s => s.AuditLogId == a.Id))) return made;
        }
    }

    /// <summary>Creates a company (with its starter chart and current financial year) and returns a context for it.</summary>
    public async Task<CompanyCtx> NewCompanyAsync(bool requireApproval = true, string fyStart = "2026-04-01")
    {
        var admin = await AdminAsync();
        var code = "C" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var r = await admin.PostAsync("/api/v1/companies", new { code, name = $"Test Co {code}", stateCode = "33", requireJournalApproval = requireApproval, firstFinancialYearStart = fyStart });
        r.EnsureStatus(HttpStatusCode.Created);
        var id = r.Body!["id"]!.GetValue<Guid>();
        var ctx = new CompanyCtx(this, admin, id);
        await ctx.LoadAsync();
        return ctx;
    }
}

public record ApiResult(HttpStatusCode Status, JsonNode? Body, HttpResponseMessage Raw)
{
    public string? Code => Body?["code"]?.GetValue<string>();
    public void EnsureOk() => EnsureStatus(HttpStatusCode.OK);
    public void EnsureStatus(HttpStatusCode s)
    {
        if (Status != s) throw new Xunit.Sdk.XunitException($"Expected {(int)s} but got {(int)Status}: {Body?.ToJsonString()}");
    }
}

public class Api(HttpClient http)
{
    public HttpClient Http { get; } = http;

    public async Task<ApiResult> SendAsync(HttpMethod method, string url, object? body = null, IDictionary<string, string>? headers = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body, options: ApiFixture.Json);
        foreach (var h in headers ?? new Dictionary<string, string>()) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
        var res = await Http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        JsonNode? node = null;
        if (!string.IsNullOrWhiteSpace(text) && (res.Content.Headers.ContentType?.MediaType?.Contains("json") ?? false)) node = JsonNode.Parse(text);
        return new ApiResult(res.StatusCode, node, res);
    }

    public Task<ApiResult> GetAsync(string url) => SendAsync(HttpMethod.Get, url);
    public Task<ApiResult> PostAsync(string url, object? body = null, IDictionary<string, string>? headers = null) => SendAsync(HttpMethod.Post, url, body ?? new { }, headers);
    public Task<ApiResult> PutAsync(string url, object body) => SendAsync(HttpMethod.Put, url, body);
    public Task<ApiResult> DeleteAsync(string url) => SendAsync(HttpMethod.Delete, url);
}

public record Line(string Account, decimal Debit, decimal Credit, Guid? Supplier = null, Guid? Customer = null);

public class CompanyCtx(ApiFixture fx, Api admin, Guid id)
{
    public Guid Id { get; } = id;
    public Api Admin { get; } = admin;
    public Guid HeadOffice { get; private set; }
    public Dictionary<string, Guid> Accounts { get; } = [];
    public Dictionary<string, Guid> Roles { get; } = [];
    public string Base => $"/api/v1/companies/{Id}";

    public async Task LoadAsync()
    {
        var b = await Admin.GetAsync($"{Base}/branches");
        HeadOffice = b.Body!.AsArray()[0]!["id"]!.GetValue<Guid>();
        foreach (var a in (await Admin.GetAsync($"{Base}/accounts")).Body!.AsArray())
            Accounts[a!["code"]!.GetValue<string>()] = a["id"]!.GetValue<Guid>();
        foreach (var r in (await Admin.GetAsync($"{Base}/roles")).Body!.AsArray())
            Roles[r!["name"]!.GetValue<string>()] = r["id"]!.GetValue<Guid>();
    }

    /// <summary>Adds a user with the given template role(s) and returns a logged-in client.</summary>
    public async Task<(Api Api, Guid UserId)> UserAsync(params string[] roles)
    {
        var email = $"u{Guid.NewGuid():N}@test.rajex";
        var r = await Admin.PostAsync($"{Base}/users", new { email, fullName = "Test " + string.Join("+", roles), initialPassword = ApiFixture.UserPassword,
            roles = roles.Select(x => new { roleId = Roles[x] }) });
        r.EnsureOk();
        return (await fx.LoginAsync(email, ApiFixture.UserPassword), r.Body!["id"]!.GetValue<Guid>());
    }

    public object JournalBody(string date, params Line[] lines) => new
    {
        branchId = HeadOffice, journalDate = date, narration = "Test entry", type = "Manual",
        lines = lines.Select(l => new { accountId = Accounts[l.Account], debit = l.Debit, credit = l.Credit,
            partyType = l.Supplier is not null ? "Supplier" : l.Customer is not null ? "Customer" : null, partyId = l.Supplier ?? l.Customer }),
    };

    public Task<ApiResult> CreateAsync(Api api, string date, Line[] lines, string? key = null) =>
        api.PostAsync($"{Base}/journals", JournalBody(date, lines), key is null ? null : new Dictionary<string, string> { ["Idempotency-Key"] = key });

    /// <summary>Creates a supplier (default: same GST state as the company, i.e. intra-state).</summary>
    /// <summary>Registered for GST (a unique GSTIN in that state) unless <paramref name="registered"/> is false.</summary>
    public async Task<Guid> SupplierAsync(string? stateCode = "33", int terms = 30, string? code = null, bool registered = true)
    {
        code ??= "S" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var gstin = registered && stateCode is not null ? Gstin(stateCode) : null;
        var r = await Admin.PostAsync($"{Base}/suppliers", new { code, name = $"Supplier {code}", stateCode, paymentTermsDays = terms, gstin });
        r.EnsureStatus(HttpStatusCode.Created);
        return r.Body!["id"]!.GetValue<Guid>();
    }

    /// <summary>A well-formed, unique test GSTIN for a state (format only; not a real registration).</summary>
    public static string Gstin(string stateCode)
    {
        var rnd = Random.Shared;
        string Letters(int n) => new(Enumerable.Range(0, n).Select(_ => (char)('A' + rnd.Next(26))).ToArray());
        return $"{stateCode}{Letters(5)}{rnd.Next(10000):D4}{Letters(1)}1Z{rnd.Next(10)}";
    }

    /// <summary>Creates a customer (default: same GST state as the company, i.e. intra-state).</summary>
    public async Task<Guid> CustomerAsync(string? stateCode = "33", int terms = 30, decimal? creditLimit = null, string? code = null)
    {
        code ??= "C" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var r = await Admin.PostAsync($"{Base}/customers", new { code, name = $"Customer {code}", stateCode, paymentTermsDays = terms, creditLimit });
        r.EnsureStatus(HttpStatusCode.Created);
        return r.Body!["id"]!.GetValue<Guid>();
    }

    /// <summary>Creates and posts a journal through the full maker-checker flow when required.</summary>
    public async Task<JsonNode> PostJournalAsync(string date, params Line[] lines)
    {
        var maker = Admin;
        var c = await CreateAsync(maker, date, lines);
        c.EnsureStatus(HttpStatusCode.Created);
        var jid = c.Body!["id"]!.GetValue<Guid>();
        var company = (await Admin.GetAsync(Base)).Body!;
        if (company["requireJournalApproval"]!.GetValue<bool>())
        {
            (await maker.PostAsync($"{Base}/journals/{jid}/submit")).EnsureOk();
            var (approver, _) = await UserAsync("Approver");
            var a = await approver.PostAsync($"{Base}/journals/{jid}/approve");
            a.EnsureOk();
            return a.Body!;
        }
        var p = await maker.PostAsync($"{Base}/journals/{jid}/post");
        p.EnsureOk();
        return p.Body!;
    }
}
