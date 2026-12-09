using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Api.Auth;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>Mobile sign-in and signed-in devices (sessions): listing, revocation, limits and app version checks.</summary>
[Collection("api")]
public class DeviceSessionTests(ApiFixture fx)
{
    private static object Device(string installation, string version = "1.0.0", string platform = "android", string name = "Pixel 8") =>
        new { installationId = installation, deviceName = name, platform, appVersion = version };

    private static string NewInstallation() => "inst-" + Guid.NewGuid().ToString("N");

    private static Api Bearer(Api api, string token)
    {
        api.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return api;
    }

    private async Task<(string Email, Guid UserId, Api Web)> NewUserAsync(string role = "Viewer")
    {
        var co = await fx.NewCompanyAsync();
        var (web, uid) = await co.UserAsync(role);
        var email = (await web.GetAsync("/api/v1/auth/me")).Body!["user"]!["email"]!.GetValue<string>();
        return (email, uid, web);
    }

    private async Task<(Api Api, JsonNode Body)> MobileLoginAsync(string email, string installation, string version = "1.0.0", Api? via = null)
    {
        var api = via ?? fx.Anonymous();
        var r = await api.PostAsync("/api/v1/auth/mobile/login", new { email, password = ApiFixture.UserPassword, device = Device(installation, version) });
        r.EnsureOk();
        return (Bearer(fx.Anonymous(), r.Body!["accessToken"]!.GetValue<string>()), r.Body!);
    }

    private WebApplicationFactory<Program> With(Dictionary<string, string?> settings) =>
        fx.Factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings)));

    private static Api Client(WebApplicationFactory<Program> f) =>
        new(f.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, BaseAddress = new Uri("https://localhost") }));

    [PgFact]
    public async Task Mobile_sign_in_returns_tokens_in_the_body_and_names_the_device()
    {
        var (email, _, _) = await NewUserAsync();
        var anon = fx.Anonymous();
        var r = await anon.PostAsync("/api/v1/auth/mobile/login", new { email, password = ApiFixture.UserPassword, device = Device(NewInstallation(), "1.4.2", "ios", "Asha's iPhone") });
        r.EnsureOk();
        Assert.False(r.Raw.Headers.Contains("Set-Cookie"));             // no browser cookie for the app
        var refresh = r.Body!["refreshToken"]!.GetValue<string>();
        var sessionId = r.Body!["sessionId"]!.GetValue<Guid>();
        var refreshExpires = r.Body!["refreshTokenExpiresAt"]!.GetValue<DateTimeOffset>();
        Assert.InRange(refreshExpires, DateTimeOffset.UtcNow.AddDays(29), DateTimeOffset.UtcNow.AddDays(31));   // mobile refresh lifetime

        var app = Bearer(fx.Anonymous(), r.Body!["accessToken"]!.GetValue<string>());
        Assert.Equal(email, (await app.GetAsync("/api/v1/auth/me")).Body!["user"]!["email"]!.GetValue<string>());
        var list = (await app.GetAsync("/api/v1/auth/sessions")).Body!.AsArray();
        var mine = list.Single(s => s!["id"]!.GetValue<Guid>() == sessionId)!;
        Assert.Equal("mobile", mine["client"]!.GetValue<string>());
        Assert.Equal("Asha's iPhone", mine["deviceName"]!.GetValue<string>());
        Assert.Equal("ios", mine["platform"]!.GetValue<string>());
        Assert.Equal("1.4.2", mine["appVersion"]!.GetValue<string>());
        Assert.True(mine["current"]!.GetValue<bool>());
        Assert.Contains(list, s => s!["client"]!.GetValue<string>() == "web" && !s["current"]!.GetValue<bool>());

        // Refresh rotates within the same session and records the app version the app now reports.
        var r2 = await anon.PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = refresh, appVersion = "1.5.0" });
        r2.EnsureOk();
        Assert.Equal(sessionId, r2.Body!["sessionId"]!.GetValue<Guid>());
        Assert.NotEqual(refresh, r2.Body!["refreshToken"]!.GetValue<string>());
        var after = (await app.GetAsync("/api/v1/auth/sessions")).Body!.AsArray().Single(s => s!["id"]!.GetValue<Guid>() == sessionId)!;
        Assert.Equal("1.5.0", after["appVersion"]!.GetValue<string>());
    }

    [PgFact]
    public async Task Mobile_sign_in_validates_the_device_and_the_password()
    {
        var (email, _, _) = await NewUserAsync();
        var anon = fx.Anonymous();
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync("/api/v1/auth/mobile/login", new { email, password = ApiFixture.UserPassword })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync("/api/v1/auth/mobile/login",
            new { email, password = ApiFixture.UserPassword, device = Device(NewInstallation(), platform: "windows") })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync("/api/v1/auth/mobile/login",
            new { email, password = ApiFixture.UserPassword, device = Device("short") })).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await anon.PostAsync("/api/v1/auth/mobile/login",
            new { email, password = ApiFixture.UserPassword, device = Device(NewInstallation(), version: "latest") })).Status);
        var wrong = await anon.PostAsync("/api/v1/auth/mobile/login", new { email, password = "Wrong-Password-1", device = Device(NewInstallation()) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.Status);
        Assert.Equal("auth.invalid_credentials", wrong.Code);
    }

    [PgFact]
    public async Task Ending_a_device_session_stops_its_access_and_refresh_tokens_at_once()
    {
        var (email, _, web) = await NewUserAsync();
        var (phone, body) = await MobileLoginAsync(email, NewInstallation());
        var sid = body["sessionId"]!.GetValue<Guid>();
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/v1/auth/me")).Status);

        // Someone else cannot end it.
        var (_, _, other) = await NewUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/v1/auth/sessions/{sid}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/v1/auth/me")).Status);

        // The owner ends it from the browser: the phone's access token stops working before it expires, and so does its refresh token.
        Assert.Equal(HttpStatusCode.NoContent, (await web.DeleteAsync($"/api/v1/auth/sessions/{sid}")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fx.Anonymous().PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = body["refreshToken"]!.GetValue<string>() })).Status);
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await web.DeleteAsync($"/api/v1/auth/sessions/{sid}")).Status);
        Assert.DoesNotContain((await web.GetAsync("/api/v1/auth/sessions")).Body!.AsArray(), s => s!["id"]!.GetValue<Guid>() == sid);

        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "auth.session_revoked" && a.EntityId == sid.ToString()));
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.FamilyId == sid && t.RevokedAt == null));
    }

    [PgFact]
    public async Task Signing_in_again_on_the_same_installation_replaces_its_session()
    {
        var (email, _, web) = await NewUserAsync();
        var installation = NewInstallation();
        var (first, b1) = await MobileLoginAsync(email, installation);
        var (second, b2) = await MobileLoginAsync(email, installation);
        Assert.NotEqual(b1["sessionId"]!.GetValue<Guid>(), b2["sessionId"]!.GetValue<Guid>());
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/api/v1/auth/me")).Status);
        Assert.Single((await web.GetAsync("/api/v1/auth/sessions")).Body!.AsArray(), s => s!["client"]!.GetValue<string>() == "mobile");
        // A different installation is a separate device.
        await MobileLoginAsync(email, NewInstallation());
        Assert.Equal(2, (await web.GetAsync("/api/v1/auth/sessions")).Body!.AsArray().Count(s => s!["client"]!.GetValue<string>() == "mobile"));
    }

    [PgFact]
    public async Task Signing_out_other_devices_keeps_the_current_one()
    {
        var (email, _, web) = await NewUserAsync();
        var (phone, _) = await MobileLoginAsync(email, NewInstallation());
        var laptop = await fx.LoginAsync(email, ApiFixture.UserPassword);
        var r = await phone.PostAsync("/api/v1/auth/sessions/revoke-others");
        r.EnsureOk();
        Assert.Equal(2, r.Body!["revoked"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync("/api/v1/auth/me")).Status);
        Assert.Single((await phone.GetAsync("/api/v1/auth/sessions")).Body!.AsArray());
    }

    [PgFact]
    public async Task Logout_ends_only_that_device_and_password_change_ends_all()
    {
        var (email, _, web) = await NewUserAsync();
        var (phone, body) = await MobileLoginAsync(email, NewInstallation());
        var (tablet, _) = await MobileLoginAsync(email, NewInstallation());
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Anonymous().PostAsync("/api/v1/auth/logout", new { refreshToken = body["refreshToken"]!.GetValue<string>() })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await tablet.GetAsync("/api/v1/auth/me")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await web.PostAsync("/api/v1/auth/change-password",
            new { currentPassword = ApiFixture.UserPassword, newPassword = "An0ther-Strong-Pass!" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tablet.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.GetAsync("/api/v1/auth/me")).Status);
    }

    [PgFact]
    public async Task A_session_cannot_be_refreshed_past_its_absolute_end()
    {
        var (email, _, _) = await NewUserAsync();
        var (_, body) = await MobileLoginAsync(email, NewInstallation());
        var sid = body["sessionId"]!.GetValue<Guid>();
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
            var s = await db.UserSessions.SingleAsync(x => x.Id == sid);
            Assert.InRange(s.ExpiresAt, DateTimeOffset.UtcNow.AddDays(89), DateTimeOffset.UtcNow.AddDays(91));
            await db.UserSessions.Where(x => x.Id == sid).ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await fx.Anonymous().PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = body["refreshToken"]!.GetValue<string>() })).Status);
    }

    [PgFact]
    public async Task Old_app_versions_are_refused_when_a_minimum_is_set()
    {
        var (email, _, _) = await NewUserAsync();
        // A session started before the minimum was raised.
        var (_, oldBody) = await MobileLoginAsync(email, NewInstallation(), "2.0.0");

        await using var f = With(new() { ["Mobile:MinimumAppVersion"] = "2.1.0" });
        var api = Client(f);
        var cfg = await api.GetAsync("/api/v1/mobile/config");
        cfg.EnsureOk();
        Assert.Equal("2.1.0", cfg.Body!["minimumAppVersion"]!.GetValue<string>());

        var login = (string v) => api.PostAsync("/api/v1/auth/mobile/login", new { email, password = ApiFixture.UserPassword, device = Device(NewInstallation(), v) });
        var old = await login("2.0.9");
        Assert.Equal((HttpStatusCode)426, old.Status);
        Assert.Equal("app.update_required", old.Code);
        Assert.Contains("2.1.0", old.Body!["message"]?.GetValue<string>() ?? old.Body!["detail"]?.GetValue<string>() ?? old.Body!.ToJsonString());
        (await login("2.1.0")).EnsureOk();
        (await login("2.10.1+45")).EnsureOk();   // numeric comparison, build metadata ignored

        // The old session must update before it can refresh; reporting a supported version lets it continue.
        var refresh = oldBody["refreshToken"]!.GetValue<string>();
        Assert.Equal((HttpStatusCode)426, (await api.PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = refresh })).Status);
        Assert.Equal((HttpStatusCode)426, (await api.PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = refresh, appVersion = "1.9.9" })).Status);
        (await api.PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = refresh, appVersion = "2.2.0" })).EnsureOk();

        // Browser sign-in is not affected.
        Assert.Equal(HttpStatusCode.OK, (await api.PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword })).Status);
        var defaults = (await fx.Anonymous().GetAsync("/api/v1/mobile/config")).Body!;
        Assert.False(defaults["minimumAppVersion"] is JsonValue);
        // App protection defaults: lock offered but not required, 5 minutes, no screenshots.
        Assert.False(defaults["requireAppLock"]!.GetValue<bool>());
        Assert.Equal(5, defaults["appLockMinutes"]!.GetValue<int>());
        Assert.False(defaults["allowScreenshots"]!.GetValue<bool>());
        Assert.True(cfg.Body!["requireAppLock"] is JsonValue);
    }

    [PgFact]
    public async Task App_protection_settings_are_published_to_the_app()
    {
        await using var f = With(new() { ["Mobile:RequireAppLock"] = "true", ["Mobile:AppLockMinutes"] = "500", ["Mobile:AllowScreenshots"] = "true" });
        var cfg = await Client(f).GetAsync("/api/v1/mobile/config");
        cfg.EnsureOk();
        Assert.True(cfg.Body!["requireAppLock"]!.GetValue<bool>());
        Assert.Equal(60, cfg.Body!["appLockMinutes"]!.GetValue<int>()); // capped
        Assert.True(cfg.Body!["allowScreenshots"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Signing_in_beyond_the_session_limit_ends_the_least_recently_used_session()
    {
        var (email, _, _) = await NewUserAsync();
        await using var f = With(new() { ["Jwt:MaxSessionsPerUser"] = "2" });
        async Task<Api> SignIn()
        {
            var api = Client(f);
            var r = await api.PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword });
            r.EnsureOk();
            return Bearer(api, r.Body!["accessToken"]!.GetValue<string>());
        }
        // The user already has one session (from NewUserAsync); two more sign-ins leave the two newest.
        var a = await SignIn();
        var b = await SignIn();
        Assert.Equal(2, (await b.GetAsync("/api/v1/auth/sessions")).Body!.AsArray().Count);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync("/api/v1/auth/me")).Status);
        await SignIn();
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync("/api/v1/auth/me")).Status);
    }

    [PgFact]
    public async Task Administrators_see_and_end_a_members_sessions()
    {
        var co = await fx.NewCompanyAsync();
        var (viewer, uid) = await co.UserAsync("Viewer");
        var email = (await viewer.GetAsync("/api/v1/auth/me")).Body!["user"]!["email"]!.GetValue<string>();
        var (phone, _) = await MobileLoginAsync(email, NewInstallation());

        var list = await co.Admin.GetAsync($"{co.Base}/users/{uid}/sessions");
        list.EnsureOk();
        Assert.Equal(2, list.Body!.AsArray().Count);
        Assert.All(list.Body!.AsArray(), s => Assert.False(s!["current"]!.GetValue<bool>()));

        // Not a member of this company → not found; members without users.manage cannot end sessions.
        var outsider = await fx.NewCompanyAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.Admin.GetAsync($"{outsider.Base}/users/{uid}/sessions")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/users/{uid}/sessions/revoke")).Status);

        var r = await co.Admin.PostAsync($"{co.Base}/users/{uid}/sessions/revoke");
        r.EnsureOk();
        Assert.Equal(2, r.Body!["revoked"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await viewer.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.OK, (await co.Admin.GetAsync("/api/v1/auth/me")).Status);

        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "user.sessions_revoked" && a.EntityId == uid.ToString() && a.CompanyId == co.Id));
    }

    [PgFact]
    public async Task Browser_sessions_are_named_from_the_user_agent()
    {
        var (email, _, _) = await NewUserAsync();
        var api = fx.Anonymous();
        var r = await api.PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword },
            new Dictionary<string, string> { ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36" });
        r.EnsureOk();
        Bearer(api, r.Body!["accessToken"]!.GetValue<string>());
        var current = (await api.GetAsync("/api/v1/auth/sessions")).Body!.AsArray().Single(s => s!["current"]!.GetValue<bool>())!;
        Assert.Equal("Chrome on Windows", current["deviceName"]!.GetValue<string>());
        Assert.Equal("web", current["client"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(null, "Web browser")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 14_5) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 Safari/605.1.15", "Safari on macOS")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0", "Edge on Windows")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0", "Firefox on Linux")]
    [InlineData("Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36", "Chrome on Android")]
    [InlineData("curl/8.5.0", "Web browser")]
    public void Browser_names(string? ua, string expected) => Assert.Equal(expected, AuthService.DescribeBrowser(ua));
}
