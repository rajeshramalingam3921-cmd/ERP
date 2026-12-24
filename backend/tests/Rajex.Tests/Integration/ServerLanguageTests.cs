using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

/// <summary>The API answers in the language the reader asks for (Accept-Language); e-mails are in the company's language.</summary>
[Collection("api")]
public class ServerLanguageTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static Task<ApiResult> InAsync(string? language, Api api, HttpMethod method, string url, object? body = null) =>
        api.SendAsync(method, url, body, language is null ? null : new Dictionary<string, string> { ["Accept-Language"] = language });
    private static Task<ApiResult> GetAsync(string? language, Api api, string url) => InAsync(language, api, HttpMethod.Get, url);
    private static async Task CompanyLanguageAsync(CompanyCtx co, string language) =>
        Ok(await co.Admin.PutAsync($"{co.Base}/admin/localization", new { timeZone = "Asia/Kolkata", dateFormat = "DayMonthNameYear", numberGrouping = "Indian", language }));

    [PgFact]
    public async Task A_refusal_is_in_the_language_the_reader_asks_for()
    {
        var co = await fx.NewCompanyAsync();
        var missing = $"{co.Base}/journals/{Guid.NewGuid()}";
        async Task<string> TitleAsync(string? language)
        {
            var r = await GetAsync(language, co.Admin, missing);
            r.EnsureStatus(HttpStatusCode.NotFound);
            Assert.Equal("not_found", r.Code);
            return S(r.Body!, "title");
        }
        Assert.Equal("Journal not found.", await TitleAsync(null));
        Assert.Equal("ஜர்னல் கிடைக்கவில்லை.", await TitleAsync("ta"));
        var titles = new List<string>();
        foreach (var language in ServerText.Languages) titles.Add(await TitleAsync(language));
        Assert.Equal(ServerText.Languages.Length, titles.Distinct().Count());

        // What browsers and other programs send: the first language offered here counts.
        Assert.Equal("ஜர்னல் கிடைக்கவில்லை.", await TitleAsync("ta-IN,en;q=0.8"));
        Assert.Equal(await TitleAsync("fr"), await TitleAsync("pt-BR,en;q=0.5,fr-CA;q=0.9"));
        Assert.Equal("Journal not found.", await TitleAsync("pt"));
        Assert.Equal("Journal not found.", await TitleAsync("not a language !"));
    }

    [PgFact]
    public async Task A_reader_who_leaves_it_to_the_company_gets_its_default_language()
    {
        var co = await fx.NewCompanyAsync();
        var other = await fx.NewCompanyAsync();
        async Task<string> TitleAsync(string? language, CompanyCtx c, Api? api = null) => S((await GetAsync(language, api ?? c.Admin, $"{c.Base}/journals/{Guid.NewGuid()}")).Body!, "title");

        Assert.Equal("Journal not found.", await TitleAsync("*", co));
        await CompanyLanguageAsync(co, "hi");
        Assert.Equal(ServerText.Translate("Journal not found.", "hi"), await TitleAsync("*", co));
        await CompanyLanguageAsync(co, "ta");                                       // seen at once
        Assert.Equal("ஜர்னல் கிடைக்கவில்லை.", await TitleAsync("*", co));
        Assert.Equal(ServerText.Translate("Journal not found.", "fr"), await TitleAsync("fr", co));    // the own choice wins
        Assert.Equal("Journal not found.", await TitleAsync(null, co));             // a program that does not ask
        Assert.Equal("Journal not found.", await TitleAsync("*", other));

        // Before a company is known, and for a company the reader has no access to, it is English.
        var (outsider, _) = await other.UserAsync("Accountant");
        Assert.Equal("Company not found.", await TitleAsync("*", co, outsider));
        var anon = fx.Anonymous();
        var login = new { email = "nobody@test.rajex", password = "Wrong-Pass-123" };
        var english = S((await InAsync("*", anon, HttpMethod.Post, "/api/v1/auth/login", login)).Body!, "title");
        Assert.Matches("^[A-Za-z ,.]+$", english);
        Assert.Equal(ServerText.Translate(english, "ta"), S((await InAsync("ta", anon, HttpMethod.Post, "/api/v1/auth/login", login)).Body!, "title"));
        Assert.NotEqual(english, ServerText.Translate(english, "ta"));
    }

    [PgFact]
    public async Task What_is_wrong_with_a_request_is_said_in_the_readers_language()
    {
        var co = await fx.NewCompanyAsync();
        async Task<JsonNode> PostAsync(string? language)
        {
            var r = await InAsync(language, co.Admin, HttpMethod.Post, $"{co.Base}/journals", new { branchId = "x", journalDate = "2026-06-01" });
            r.EnsureStatus(HttpStatusCode.BadRequest);
            Assert.Equal("validation", r.Code);
            return r.Body!;
        }
        static List<string> Errors(JsonNode problem) => problem["errors"]!.AsObject().SelectMany(e => e.Value!.AsArray()).Select(e => e!.GetValue<string>()).ToList();

        var english = await PostAsync(null);
        var tamil = await PostAsync("ta");
        Assert.Equal("Validation failed.", S(english, "title"));
        Assert.Equal("சரிபார்ப்பு தோல்வியடைந்தது.", S(tamil, "title"));
        // the field, not the .NET type, and nothing about the body as a whole ("The b field is required.")
        Assert.Equal(["branchId: the value is missing or not in the right format."], Errors(english));
        Assert.Equal(["branchId: மதிப்பு இல்லை அல்லது சரியான வடிவத்தில் இல்லை."], Errors(tamil));
        Assert.Equal(["$.branchId"], english["errors"]!.AsObject().Select(e => e.Key));
        Assert.Equal(["$.branchId"], tamil["errors"]!.AsObject().Select(e => e.Key));

        var empty = await InAsync("ta", co.Admin, HttpMethod.Post, $"{co.Base}/journals", JsonDocument.Parse("null").RootElement);
        empty.EnsureStatus(HttpStatusCode.BadRequest);
        Assert.Equal(["கோரிக்கையில் தரவு இருக்க வேண்டும்."], Errors(empty.Body!));
    }

    [PgFact]
    public async Task Explanations_in_an_answer_are_translated_and_what_people_wrote_is_not()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        (await co.Admin.PostAsync($"{co.Base}/items", new { code = "NOHSN", name = "Company not found.", unitId = nos, type = "Stock", gstRate = 18m })).EnsureStatus(HttpStatusCode.Created);
        async Task<JsonNode> IssueAsync(string? language) =>
            Ok(await GetAsync(language, co.Admin, $"{co.Base}/admin/data-quality"))["issues"]!.AsArray().Single(i => S(i!, "code") == "NOHSN" && S(i!, "rule") == "item.hsn_missing")!;

        var english = await IssueAsync(null);
        var tamil = await IssueAsync("ta");
        Assert.NotEqual(S(english, "problem"), S(tamil, "problem"));
        Assert.Equal(ServerText.Translate(S(english, "problem"), "ta"), S(tamil, "problem"));
        Assert.Equal("Company not found.", S(tamil, "name"));       // the name of the item, whatever it looks like
    }

    private sealed class Mail : IEmailSender
    {
        public string Name => "Test sender";
        public bool IsConfigured => true;
        public Task SendAsync(OutgoingEmail message, CancellationToken ct) => Task.CompletedTask;
    }

    [PgFact]
    public async Task Notifications_are_kept_in_english_and_shown_and_mailed_in_the_readers_language()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        await CompanyLanguageAsync(co, "hi");
        var (maker, _) = await co.UserAsync("Accountant");
        var (approver, approverId) = await co.UserAsync("Approver");
        Ok(await approver.PutAsync($"{co.Base}/notifications/settings", new { emailEnabled = true }));
        await using var withMail = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(new Mail())));

        var j = await co.CreateAsync(maker, "2026-06-01", [new("1110", 750, 0), new("3100", 0, 750)]);
        j.EnsureStatus(HttpStatusCode.Created);
        (await maker.PostAsync($"{co.Base}/journals/{Id(j.Body!)}/submit")).EnsureOk();
        using var scope = withMail.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<NotificationProcessor>().RunOnceAsync();

        async Task<(string Title, string Body)> ShownAsync(string? language)
        {
            var n = Assert.Single(Ok(await GetAsync(language, approver, $"{co.Base}/notifications"))["page"]!["items"]!.AsArray())!;
            return (S(n, "title"), S(n, "body"));
        }
        var english = await ShownAsync(null);
        Assert.Contains("awaits your approval", english.Title);
        Assert.StartsWith("Amount ₹750.00", english.Body);
        var tamil = await ShownAsync("ta");
        Assert.EndsWith(": உங்கள் ஒப்புதலுக்காகக் காத்திருக்கிறது", tamil.Title);
        Assert.StartsWith("தொகை ₹750.00", tamil.Body);
        Assert.EndsWith(": आपके अनुमोदन की प्रतीक्षा में", (await ShownAsync("*")).Title);

        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        Assert.Equal(english.Title, await db.Notifications.AsNoTracking().Where(n => n.UserId == approverId).Select(n => n.Title).SingleAsync());
        var mail = await db.EmailMessages.AsNoTracking().SingleAsync(m => m.UserId == approverId);
        Assert.EndsWith(": आपके अनुमोदन की प्रतीक्षा में", mail.Subject);
        Assert.Contains("राशि ₹750.00", mail.Body);
        Assert.Contains("\nकंपनी: ", mail.Body);
        Assert.DoesNotContain("notifications are on", mail.Body);
    }

    [PgFact]
    public async Task The_password_reset_mail_is_in_the_language_of_the_sign_in_page()
    {
        var co = await fx.NewCompanyAsync();
        await CompanyLanguageAsync(co, "ta");
        async Task<EmailMessage> MailAsync(string? language)
        {
            var email = $"u{Guid.NewGuid():N}@test.rajex";
            (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Asha", initialPassword = ApiFixture.UserPassword, roles = new[] { new { roleId = co.Roles["Viewer"], branchId = (Guid?)null } } })).EnsureOk();
            (await InAsync(language, fx.Anonymous(), HttpMethod.Post, "/api/v1/auth/password-reset/request", new { email })).EnsureStatus(HttpStatusCode.Accepted);
            using var scope = fx.Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<RajexDbContext>().EmailMessages.AsNoTracking().SingleAsync(m => m.ToAddress == email);
        }
        Assert.Equal("Reset your Vornlo password", (await MailAsync(null)).Subject);
        var french = await MailAsync("fr");
        Assert.Equal("Réinitialisez votre mot de passe Vornlo", french.Subject);
        Assert.StartsWith("Bonjour Asha,", french.Body);
        Assert.Equal("உங்கள் Vornlo கடவுச்சொல்லை மீட்டமைக்கவும்", (await MailAsync("*")).Subject);     // left to the company they work in
    }
}
