using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Rajex.Tests.Integration;

/// <summary>
/// Services that are off until an administrator puts their settings on the server (docs/OPS_ACTIVATION_CHECKLIST.md): what happens when they
/// are switched on in a system that is in use, and when they refuse or do not answer. The services are stand-ins on this machine.
/// </summary>
[Collection("api")]
public class OptionalServicesTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string? S(JsonNode n, string p) => n[p]?.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private sealed record Asked(string Method, string Path, string? Authorization, byte[] Body, System.Collections.Specialized.NameValueCollection Headers);

    /// <summary>A web server that answers as the test says, and keeps what it was asked.</summary>
    private sealed class StandIn : IDisposable
    {
        private readonly HttpListener listener = new();
        public string Url { get; }
        public ConcurrentQueue<Asked> Requests { get; } = new();

        public StandIn(Func<Asked, (int Status, byte[] Body)> answer)
        {
            var free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)free.LocalEndpoint).Port}";
            free.Stop();
            listener.Prefixes.Add(Url + "/");
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    HttpListenerContext c;
                    try { c = await listener.GetContextAsync(); } catch (Exception) { return; }
                    using var body = new MemoryStream();
                    await c.Request.InputStream.CopyToAsync(body);
                    var asked = new Asked(c.Request.HttpMethod, c.Request.Url!.PathAndQuery, c.Request.Headers["Authorization"], body.ToArray(), c.Request.Headers);
                    Requests.Enqueue(asked);
                    var (status, bytes) = answer(asked);
                    c.Response.StatusCode = status;
                    c.Response.ContentLength64 = bytes.Length;
                    if (bytes.Length > 0) await c.Response.OutputStream.WriteAsync(bytes);
                    c.Response.Close();
                }
            });
        }

        public void Dispose() => listener.Close();
    }

    private WebApplicationFactory<Program> With(params (string Name, string Value)[] settings) =>
        fx.Factory.WithWebHostBuilder(b => { foreach (var (name, value) in settings) b.UseSetting(name, value); });

    /// <summary>The same user, signed in at another instance of the application.</summary>
    private static Api At(WebApplicationFactory<Program> app, Api signedIn)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = signedIn.Http.DefaultRequestHeaders.Authorization;
        return new Api(client);
    }

    // ------------------------------------------------------------------ files in an object store

    private static (string, string)[] S3(string endpoint) =>
        [("Storage:Provider", "S3"), ("Storage:S3:Endpoint", endpoint), ("Storage:S3:Bucket", "files"), ("Storage:S3:KeyPrefix", "prod"), ("Storage:S3:AccessKey", "key-id"), ("Storage:S3:SecretKey", "secret")];

    private static async Task<Guid> UploadAsync(Api api, CompanyCtx co, Guid journal, string text)
    {
        using var form = new MultipartFormDataContent { { new StringContent("Journal"), "entityType" }, { new StringContent(journal.ToString()), "entityId" } };
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)) { Headers = { ContentType = new MediaTypeHeaderValue("text/plain") } }, "file", "note.txt");
        var r = await api.Http.PostAsync($"{co.Base}/attachments", form);
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, body);
        return Id(JsonNode.Parse(body)!);
    }

    [PgFact]
    public async Task When_an_object_store_takes_over_older_files_stay_readable()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var j = await co.CreateAsync(co.Admin, "2026-06-01", [new("1110", 100, 0), new("3100", 0, 100)]);
        j.EnsureStatus(HttpStatusCode.Created);
        var journal = Id(j.Body!);
        var before = await UploadAsync(co.Admin, co, journal, "saved on the server's disk");

        var store = new ConcurrentDictionary<string, byte[]>();
        using var s3 = new StandIn(q => q.Method switch
        {
            "PUT" => (200, store[q.Path] = q.Body),
            "GET" => store.TryGetValue(q.Path, out var found) ? (200, found) : (404, []),
            _ => (store.TryRemove(q.Path, out _) ? 204 : 404, []),
        });
        await using var app = With(S3(s3.Url));
        var admin = At(app, co.Admin);
        async Task<string> TextAsync(Api api, Guid file) => await (await api.Http.GetAsync($"{co.Base}/attachments/{file}/download")).EnsureSuccessStatusCode().Content.ReadAsStringAsync();

        Assert.Equal("saved on the server's disk", await TextAsync(admin, before));
        Assert.Empty(s3.Requests);
        var after = await UploadAsync(admin, co, journal, "saved in the store");
        Assert.Equal("saved in the store", await TextAsync(admin, after));
        Assert.StartsWith("/files/prod/", Assert.Single(store.Keys));
        Assert.All(s3.Requests, q => Assert.StartsWith("AWS4-HMAC-SHA256 Credential=key-id/", q.Authorization));
        Assert.DoesNotContain(Directory.EnumerateFiles(fx.StoragePath, "*", SearchOption.AllDirectories), f => File.ReadAllText(f) == "saved in the store");
        Assert.Equal("S3 (files)", S(Ok(await admin.GetAsync($"{co.Base}/admin/integrations")), "storageProvider"));

        // The container's health check asks every ten seconds; the store is asked once.
        var sofar = s3.Requests.Count;
        for (var i = 0; i < 3; i++) Assert.Equal("Healthy", Ok(await admin.GetAsync("/health/ready"))["checks"]!.AsArray().Single(c => S(c!, "name") == "storage")!["status"]!.GetValue<string>());
        Assert.Equal(["PUT", "GET", "DELETE"], s3.Requests.Skip(sofar).Select(q => q.Method));
    }

    [PgFact]
    public async Task A_store_that_refuses_or_does_not_answer_is_reported()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var journal = Id((await co.CreateAsync(co.Admin, "2026-06-01", [new("1110", 100, 0), new("3100", 0, 100)])).Body!);
        using var s3 = new StandIn(_ => (403, "<Error><Code>AccessDenied</Code></Error>"u8.ToArray()));
        await using var app = With(S3(s3.Url));
        var admin = At(app, co.Admin);
        Assert.Equal("Degraded", Ok(await admin.GetAsync("/health/ready"))["checks"]!.AsArray().Single(c => S(c!, "name") == "storage")!["status"]!.GetValue<string>());
        for (var i = 0; i < 2; i++)
        {
            using var form = new MultipartFormDataContent { { new StringContent("Journal"), "entityType" }, { new StringContent(journal.ToString()), "entityId" }, { new ByteArrayContent("text"u8.ToArray()), "file", "note.txt" } };
            var r = await admin.Http.PostAsync($"{co.Base}/attachments", form);
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "storage.unavailable"), (r.StatusCode, S(JsonNode.Parse(await r.Content.ReadAsStringAsync())!, "code")));
            s3.Dispose();     // the second time nobody answers
        }
        Assert.Empty(Ok(await admin.GetAsync($"{co.Base}/attachments?entityType=Journal&entityId={journal}"))["items"]!.AsArray());
    }

    // ------------------------------------------------------------------ settings

    /// <summary>With half of its settings a service would stay off, or files would go somewhere else than the administrator thinks.</summary>
    [PgTheory]
    [InlineData("Email:Smtp:From must be", "Email:Smtp:Host=smtp.example.com")]
    [InlineData("Storage:Provider must be Local or S3", "Storage:Provider=R2")]
    [InlineData("Storage:S3:Bucket must be set", "Storage:Provider=S3;Storage:S3:Endpoint=https://s3.example.com")]
    [InlineData("Storage:S3:Endpoint must be an address", "Storage:Provider=S3;Storage:S3:Endpoint=s3.example.com;Storage:S3:Bucket=b;Storage:S3:AccessKey=k;Storage:S3:SecretKey=s")]
    [InlineData("AI:ApiKey must be set", "AI:Provider=Gemini")]
    [InlineData("AI:Model must be set", "AI:Provider=Gemini;AI:ApiKey=k")]
    [InlineData("AI:Provider must be Gemini or OpenAi", "AI:ApiKey=k")]
    [InlineData("AI:Provider must be Gemini or OpenAi", "AI:Provider=Google;AI:ApiKey=k")]
    [InlineData("set all three, or none", "GstPortal:BaseUrl=https://gsp.example.com;GstPortal:ClientId=c")]
    public async Task A_service_that_is_half_set_up_stops_the_start_and_names_the_setting(string reason, string settings)
    {
        await using var app = With([.. settings.Split(';').Select(s => s.Split('=', 2)).Select(s => (s[0], s[1]))]);
        Assert.Contains(reason, Assert.ThrowsAny<Exception>(() => app.Server).ToString());
    }

    [PgFact]
    public async Task Settings_that_are_there_but_empty_leave_everything_as_it_is()
    {
        // As docker-compose.yml hands them on when .env does not have them.
        var co = await fx.NewCompanyAsync();
        await using var app = With(("Notifications:AppBaseUrl", ""), ("Email:Smtp:Host", ""), ("Email:Smtp:Port", "587"), ("Email:Smtp:From", ""), ("Email:Smtp:Username", ""), ("Email:Smtp:Password", ""),
            ("AI:Provider", ""), ("AI:ApiKey", ""), ("AI:Model", ""), ("AI:BaseUrl", ""), ("Storage:Provider", "Local"), ("Storage:S3:Endpoint", ""), ("Storage:S3:Bucket", ""),
            ("Storage:S3:AccessKey", ""), ("Storage:S3:SecretKey", ""), ("Storage:S3:KeyPrefix", ""), ("GstPortal:ProviderName", ""), ("GstPortal:BaseUrl", ""), ("GstPortal:ClientId", ""),
            ("GstPortal:ClientSecret", ""), ("Mobile:MinimumAppVersion", ""), ("Monitoring:MetricsToken", ""));
        var admin = At(app, co.Admin);
        var shown = Ok(await admin.GetAsync($"{co.Base}/admin/integrations"));
        Assert.Equal((false, false, false), (shown["emailConfigured"]!.GetValue<bool>(), shown["aiConfigured"]!.GetValue<bool>(), shown["gstPortalConfigured"]!.GetValue<bool>()));
        Assert.Equal("Local directory", S(shown, "storageProvider"));
        Assert.Null(S(Ok(await admin.GetAsync("/api/v1/mobile/config")), "minimumAppVersion"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/metrics")).Status);
    }

    // ------------------------------------------------------------------ AI

    private const string Question = "Write one sentence about how we are doing";

    private static (string, string)[] Gemini(string url) => [("AI:Provider", "Gemini"), ("AI:ApiKey", "test-key"), ("AI:Model", "a-model"), ("AI:BaseUrl", url)];

    private static Task<ApiResult> AskAsync(CompanyCtx co, Api api, string? language = null) => api.SendAsync(HttpMethod.Post, $"{co.Base}/assistant/ask", new { question = Question },
        language is null ? null : new Dictionary<string, string> { ["Accept-Language"] = language });

    /// <summary>The figures that went out with the question.</summary>
    private static JsonNode Sent(StandIn ai)
    {
        var prompt = JsonNode.Parse(ai.Requests.Last().Body)!["contents"]![0]!["parts"]![0]!["text"]!.GetValue<string>();
        Assert.Contains(Question, prompt);
        return JsonNode.Parse(prompt[prompt.IndexOf('{')..])!;
    }

    [PgFact]
    public async Task An_ai_service_gets_only_the_figures_the_user_may_see()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        using var ai = new StandIn(_ => (200, """{"candidates":[{"content":{"parts":[{"text":"All is well."}]}}]}"""u8.ToArray()));
        await using var app = With(Gemini(ai.Url));

        Assert.Equal("All is well.", S(Ok(await AskAsync(co, At(app, co.Admin))), "summary"));
        Assert.NotNull(Sent(ai)["Finance"]);
        Assert.NotNull(Sent(ai)["Sales"]);
        Assert.Equal(("/v1beta/models/a-model:generateContent", "test-key"), (ai.Requests.Last().Path, ai.Requests.Last().Headers["x-goog-api-key"]));

        var (store, _) = await co.UserAsync("Storekeeper");
        Ok(await AskAsync(co, At(app, store)));
        Assert.Null(Sent(ai)["Finance"]);
        Assert.Null(Sent(ai)["Sales"]);
        Assert.NotNull(Sent(ai)["Inventory"]);
    }

    [PgFact]
    public async Task An_ai_service_that_refuses_or_does_not_answer_is_named_as_the_reason()
    {
        var co = await fx.NewCompanyAsync();
        var answer = (Status: 403, Body: "{}"u8.ToArray());
        using var ai = new StandIn(_ => answer);
        await using var app = With(Gemini(ai.Url));
        var admin = At(app, co.Admin);
        async Task<(HttpStatusCode, string?, string)> FailsAsync(string? language = null)
        {
            var r = await AskAsync(co, admin, language);
            return (r.Status, r.Code, S(r.Body!, "title")!);
        }

        Assert.Equal((HttpStatusCode.BadGateway, "ai.refused", "The AI service refused the request (HTTP 403). An administrator should check the key, the model and the limits of the account."), await FailsAsync());
        Assert.StartsWith("AI சேவை கோரிக்கையை மறுத்தது (HTTP 403).", (await FailsAsync("ta")).Item3);
        answer = (503, []);
        Assert.Equal("ai.no_answer", (await FailsAsync()).Item2);
        answer = (200, """{"candidates":[]}"""u8.ToArray());
        Assert.Equal("ai.unreadable", (await FailsAsync()).Item2);
        ai.Dispose();
        Assert.Equal("ai.no_answer", (await FailsAsync()).Item2);
    }

    [PgFact]
    public async Task A_bill_that_an_ai_service_reads_comes_back_as_a_draft_to_check()
    {
        var co = await fx.NewCompanyAsync();
        var read = """{"supplierName":"Steel Mart","invoiceNumber":"SM-7","invoiceDate":"2026-06-05","totalAmount":1180.50,"lines":[]}""";
        using var ai = new StandIn(_ => (200, JsonSerializer.SerializeToUtf8Bytes(new { choices = new[] { new { message = new { content = read } } } })));
        await using var app = With(("AI:Provider", "OpenAi"), ("AI:ApiKey", "test-key"), ("AI:Model", "a-model"), ("AI:BaseUrl", ai.Url + "/v1"));
        var admin = At(app, co.Admin);
        async Task<(HttpStatusCode Status, JsonNode Body)> ReadAsync(string file, string content)
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.ASCII.GetBytes(content)), "file", file } };
            var r = await admin.Http.PostAsync($"{co.Base}/assistant/extract-invoice", form);
            return (r.StatusCode, JsonNode.Parse(await r.Content.ReadAsStringAsync())!);
        }

        var draft = await ReadAsync("bill.pdf", "%PDF-1.4");
        Assert.Equal(HttpStatusCode.OK, draft.Status);
        Assert.Equal(("SM-7", 1180.50m), (S(draft.Body, "invoiceNumber"), draft.Body["totalAmount"]!.GetValue<decimal>()));
        Assert.NotEmpty(draft.Body["warnings"]!.AsArray());
        var asked = Assert.Single(ai.Requests);
        Assert.Equal(("/v1/chat/completions", "Bearer test-key"), (asked.Path, asked.Authorization));
        JsonNode Bill() => JsonNode.Parse(ai.Requests.Last().Body)!["messages"]![0]!["content"]![1]!;
        Assert.Equal(("file", "data:application/pdf;base64,JVBERi0xLjQ="), (S(Bill(), "type"), S(Bill()["file"]!, "file_data")));
        await ReadAsync("bill.png", "PNG");
        Assert.Equal(("image_url", "data:image/png;base64,UE5H"), (S(Bill(), "type"), S(Bill()["image_url"]!, "url")));

        foreach (var rubbish in new[] { "I cannot read this.", "[]" })
        {
            read = rubbish;
            var failed = await ReadAsync("bill.pdf", "%PDF-1.4");
            Assert.Equal((HttpStatusCode.BadGateway, "ai.unreadable"), (failed.Status, S(failed.Body, "code")));
        }
        // A file that is no invoice is the user's to correct, with an AI service or without.
        var list = await ReadAsync("bill.json", "[]");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "assistant.invalid_json"), (list.Status, S(list.Body, "code")));
    }
}
