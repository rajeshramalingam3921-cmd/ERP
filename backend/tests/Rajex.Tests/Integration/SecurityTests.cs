using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Api.Auth;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

/// <summary>Password reset by e-mail and two-factor sign-in (authenticator app, recovery codes, company requirement).</summary>
[Collection("api")]
public class SecurityTests(ApiFixture fx)
{
    private const string NewPassword = "Brand-New-Pass-9";

    private sealed class CapturingSender : IEmailSender
    {
        public ConcurrentQueue<OutgoingEmail> Sent { get; } = new();
        public string Name => "Test sender";
        public bool IsConfigured => true;
        public Task SendAsync(OutgoingEmail message, CancellationToken ct) { Sent.Enqueue(message); return Task.CompletedTask; }
    }

    private WebApplicationFactory<Program> WithSender(CapturingSender sender, Dictionary<string, string?>? settings = null) =>
        fx.Factory.WithWebHostBuilder(b =>
        {
            if (settings is not null) b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(settings));
            b.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(sender));
        });

    private static Api Client(WebApplicationFactory<Program> f) =>
        new(f.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, BaseAddress = new Uri("https://localhost") }));

    private static Api Bearer(Api api, string token)
    {
        api.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return api;
    }

    private async Task<(string Email, Guid UserId, Api Web, CompanyCtx Co)> NewUserAsync(string role = "Viewer")
    {
        var co = await fx.NewCompanyAsync();
        var (web, uid) = await co.UserAsync(role);
        var email = (await web.GetAsync("/api/v1/auth/me")).Body!["user"]!["email"]!.GetValue<string>();
        return (email, uid, web, co);
    }

    private async Task<T> DbAsync<T>(Func<RajexDbContext, Task<T>> f, IServiceProvider? sp = null)
    {
        using var scope = (sp ?? fx.Factory.Services).CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<RajexDbContext>());
    }

    private static async Task<int> DispatchAsync(IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().SendDueAsync();
    }

    private static string TokenFrom(OutgoingEmail mail) => Regex.Match(mail.Body, @"(?:#token=|code:\n)([A-Za-z0-9_-]{40,})").Groups[1].Value;

    // ------------------------------------------------------------------ password reset

    [PgFact]
    public async Task Password_reset_by_email_sets_a_new_password_once_and_signs_out_everywhere()
    {
        var (email, uid, web, _) = await NewUserAsync();
        var sender = new CapturingSender();
        await using var app = WithSender(sender, new() { ["Notifications:AppBaseUrl"] = "https://erp.example.test/" });
        var anon = Client(app);
        var phone = await anon.PostAsync("/api/v1/auth/mobile/login", new { email, password = ApiFixture.UserPassword,
            device = new { installationId = "inst-" + Guid.NewGuid().ToString("N"), deviceName = "Pixel", platform = "android", appVersion = "1.0.0" } });
        phone.EnsureOk();

        // The same answer for an account and for an unknown address (no account enumeration).
        var known = await anon.PostAsync("/api/v1/auth/password-reset/request", new { email = email.ToUpperInvariant() });
        var unknown = await anon.PostAsync("/api/v1/auth/password-reset/request", new { email = $"nobody-{Guid.NewGuid():N}@test.rajex" });
        known.EnsureStatus(HttpStatusCode.Accepted);
        unknown.EnsureStatus(HttpStatusCode.Accepted);
        Assert.Equal(known.Body!.ToJsonString(), unknown.Body!.ToJsonString());
        Assert.True(known.Body!["emailConfigured"]!.GetValue<bool>());

        // Queued in the outbox, sent by the dispatcher; only the token's hash is stored.
        var queued = await DbAsync(db => db.EmailMessages.AsNoTracking().Where(m => m.UserId == uid).ToListAsync(), app.Services);
        var msg = Assert.Single(queued);
        Assert.Equal(EmailStatus.Pending, msg.Status);
        Assert.Null(msg.CompanyId);
        Assert.True(await DispatchAsync(app.Services) >= 1);
        var mail = Assert.Single(sender.Sent, m => m.To == email);
        Assert.Contains("https://erp.example.test/reset-password#token=", mail.Body);
        var token = TokenFrom(mail);
        Assert.NotEmpty(token);
        var stored = await DbAsync(db => db.PasswordResetTokens.AsNoTracking().SingleAsync(t => t.UserId == uid), app.Services);
        Assert.Equal(AuthService.Hash(token), stored.TokenHash);
        Assert.InRange(stored.ExpiresAt - stored.CreatedAt, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(31));

        // The password policy applies; a refused password leaves the token usable. (Confirmed through the main host, whose
        // session cache the signed-in clients use: another instance would stop them within SessionService.CheckCacheTime.)
        anon = fx.Anonymous();
        var weak = await anon.PostAsync("/api/v1/auth/password-reset/confirm", new { token, newPassword = "short" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, weak.Status);
        Assert.Equal("password.too_short", weak.Code);
        (await anon.PostAsync("/api/v1/auth/password-reset/confirm", new { token, newPassword = NewPassword })).EnsureStatus(HttpStatusCode.NoContent);

        // Single use; every session and refresh token of the user ended.
        var again = await anon.PostAsync("/api/v1/auth/password-reset/confirm", new { token, newPassword = "Another-Pass-77" });
        Assert.Equal("password_reset.invalid", again.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.GetAsync("/api/v1/auth/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fx.Anonymous().PostAsync("/api/v1/auth/mobile/refresh",
            new { refreshToken = phone.Body!["refreshToken"]!.GetValue<string>() })).Status);
        Assert.Equal("auth.invalid_credentials", (await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword })).Code);
        await fx.LoginAsync(email, NewPassword);
        Assert.True(await DbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "auth.password_reset" && a.EntityId == uid.ToString())));
        Assert.False(await DbAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == uid && t.RevokedAt == null && t.CreatedAt < stored.CreatedAt)));
    }

    [PgFact]
    public async Task Without_an_email_provider_the_reset_message_stays_queued_and_the_answer_says_so()
    {
        var (email, uid, _, _) = await NewUserAsync();
        var r = await fx.Anonymous().PostAsync("/api/v1/auth/password-reset/request", new { email });
        r.EnsureStatus(HttpStatusCode.Accepted);
        Assert.False(r.Body!["emailConfigured"]!.GetValue<bool>());
        Assert.Equal(0, await DispatchAsync(fx.Factory.Services));
        var m = await DbAsync(db => db.EmailMessages.AsNoTracking().SingleAsync(x => x.UserId == uid));
        Assert.Equal(EmailStatus.Pending, m.Status);
        Assert.Null(m.SentAt);
        // Without Notifications:AppBaseUrl the e-mail carries the code to type on the reset page.
        Assert.Contains("I have a reset code", m.Body);
    }

    [PgFact]
    public async Task When_a_mail_account_is_set_up_later_only_links_that_still_work_are_sent()
    {
        var (old, oldId, _, co) = await NewUserAsync();
        var (_, newId) = await co.UserAsync("Viewer");
        var recent = await DbAsync(db => db.Users.Where(u => u.Id == newId).Select(u => u.Email).SingleAsync());
        foreach (var email in new[] { old, recent })
            (await fx.Anonymous().PostAsync("/api/v1/auth/password-reset/request", new { email })).EnsureStatus(HttpStatusCode.Accepted);
        await DbAsync(db => db.PasswordResetTokens.Where(t => t.UserId == oldId).ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddDays(-40))));

        var sender = new CapturingSender();
        await using var app = WithSender(sender, new() { ["Notifications:AppBaseUrl"] = "" });      // there, but empty: as Compose hands it on
        await DispatchAsync(app.Services);
        Assert.DoesNotContain(sender.Sent, m => m.To == old);
        Assert.Contains("I have a reset code", Assert.Single(sender.Sent, m => m.To == recent).Body);
        var dropped = await DbAsync(db => db.EmailMessages.AsNoTracking().SingleAsync(m => m.UserId == oldId));
        Assert.Equal((EmailStatus.Failed, null, "Not sent: the reset link has expired."), (dropped.Status, dropped.SentAt, dropped.LastError));

        // With the setting empty, a new mail has the code to type, not half a link.
        (await Client(app).PostAsync("/api/v1/auth/password-reset/request", new { email = recent })).EnsureStatus(HttpStatusCode.Accepted);
        await DispatchAsync(app.Services);
        Assert.All(sender.Sent.Where(m => m.To == recent), m => Assert.DoesNotContain("/reset-password#", m.Body));
    }

    [PgFact]
    public async Task Reset_requests_are_limited_per_account_and_a_newer_link_replaces_the_older()
    {
        var (email, uid, _, _) = await NewUserAsync();
        var sender = new CapturingSender();
        await using var app = WithSender(sender);
        var anon = Client(app);
        for (var i = 0; i < 4; i++)
            (await anon.PostAsync("/api/v1/auth/password-reset/request", new { email })).EnsureStatus(HttpStatusCode.Accepted);
        // Three per hour (default); the fourth is answered the same way but sends nothing.
        Assert.Equal(3, await DbAsync(db => db.PasswordResetTokens.CountAsync(t => t.UserId == uid), app.Services));
        var mails = await DbAsync(db => db.EmailMessages.AsNoTracking().Where(m => m.UserId == uid).OrderBy(m => m.CreatedAt).ToListAsync(), app.Services);
        Assert.Equal(3, mails.Count);
        // Only the newest link is still waiting to be sent; older ones are withdrawn.
        Assert.Equal([EmailStatus.Failed, EmailStatus.Failed, EmailStatus.Pending], mails.Select(m => m.Status));
        Assert.True(await DbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "auth.password_reset_throttled" && a.EntityId == uid.ToString())));
        await DispatchAsync(app.Services);
        var token = TokenFrom(Assert.Single(sender.Sent, m => m.To == email));

        // An expired link is refused.
        await DbAsync(db => db.PasswordResetTokens.Where(t => t.UserId == uid && t.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));
        var expired = await anon.PostAsync("/api/v1/auth/password-reset/confirm", new { token, newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, expired.Status);
        Assert.Equal("password_reset.invalid", expired.Code);
        Assert.Equal("password_reset.invalid", (await anon.PostAsync("/api/v1/auth/password-reset/confirm", new { token = "made-up-token", newPassword = NewPassword })).Code);
    }

    [PgFact]
    public async Task Reset_requests_are_limited_per_client_address()
    {
        await using var app = fx.Factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimits:PasswordResetPerHour"] = "2" })));
        var anon = Client(app);
        for (var i = 0; i < 2; i++)
            (await anon.PostAsync("/api/v1/auth/password-reset/request", new { email = $"x{i}@nowhere.test" })).EnsureStatus(HttpStatusCode.Accepted);
        Assert.Equal((HttpStatusCode)429, (await anon.PostAsync("/api/v1/auth/password-reset/request", new { email = "x3@nowhere.test" })).Status);
    }

    // ------------------------------------------------------------------ two-factor

    private static byte[] SecretOf(JsonNode setup) => Totp.Base32Decode(setup["secret"]!.GetValue<string>());
    private static string Now(byte[] secret, int offset = 0) => Totp.Code(secret, Totp.StepAt(DateTimeOffset.UtcNow) + offset);

    /// <summary>Turns two-factor on for the signed-in user; returns the secret and recovery codes.</summary>
    private static async Task<(byte[] Secret, List<string> Codes)> EnableAsync(Api api, string password = ApiFixture.UserPassword)
    {
        var setup = await api.PostAsync("/api/v1/auth/2fa/setup", new { password });
        setup.EnsureOk();
        var secret = SecretOf(setup.Body!);
        var on = await api.PostAsync("/api/v1/auth/2fa/enable", new { code = Now(secret, -1) });
        on.EnsureOk();
        return (secret, on.Body!["recoveryCodes"]!.AsArray().Select(c => c!.GetValue<string>()).ToList());
    }

    private async Task<string> ChallengeAsync(string email, string password = ApiFixture.UserPassword)
    {
        var r = await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email, password });
        r.EnsureOk();
        Assert.True(r.Body!["twoFactorRequired"]!.GetValue<bool>());
        Assert.Null(r.Body!["accessToken"]);
        return r.Body!["challengeToken"]!.GetValue<string>();
    }

    [PgFact]
    public async Task Two_factor_setup_and_sign_in_with_codes_replay_refused_and_recovery_codes_once()
    {
        var (email, uid, web, _) = await NewUserAsync();
        Assert.False((await web.GetAsync("/api/v1/auth/2fa")).Body!["enabled"]!.GetValue<bool>());

        // Setup asks for the password again and is confirmed with a code before it is on.
        Assert.Equal("password.current_invalid", (await web.PostAsync("/api/v1/auth/2fa/setup", new { password = "Wrong-Pass-123" })).Code);
        var setup = await web.PostAsync("/api/v1/auth/2fa/setup", new { password = ApiFixture.UserPassword });
        setup.EnsureOk();
        Assert.StartsWith("otpauth://totp/Vornlo:", setup.Body!["otpAuthUri"]!.GetValue<string>());
        Assert.StartsWith("data:image/svg+xml;base64,", setup.Body!["qrCodeDataUrl"]!.GetValue<string>());
        var secret = SecretOf(setup.Body!);
        var s0 = Totp.StepAt(DateTimeOffset.UtcNow);
        string At(long step) => Totp.Code(secret, step);
        // Not on until confirmed: the password alone still signs in.
        Assert.NotNull((await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword })).Body!["accessToken"]);
        Assert.Equal("auth.invalid_code", (await web.PostAsync("/api/v1/auth/2fa/enable", new { code = At(s0) == "000000" ? "111111" : "000000" })).Code);
        var enable = await web.PostAsync("/api/v1/auth/2fa/enable", new { code = At(s0) });
        enable.EnsureOk();
        var codes = enable.Body!["recoveryCodes"]!.AsArray().Select(c => c!.GetValue<string>()).ToList();
        Assert.Equal(10, codes.Distinct().Count());
        var status = (await web.GetAsync("/api/v1/auth/2fa")).Body!;
        Assert.True(status["enabled"]!.GetValue<bool>());
        Assert.Equal(10, status["recoveryCodesLeft"]!.GetValue<int>());

        // Stored encrypted (Data Protection), recovery codes only as hashes.
        var row = await DbAsync(db => db.UserTwoFactors.AsNoTracking().SingleAsync(t => t.UserId == uid));
        Assert.DoesNotContain(Totp.Base32Encode(secret), row.ProtectedSecret);
        Assert.DoesNotContain(Convert.ToBase64String(secret), row.ProtectedSecret);
        var hashes = await DbAsync(db => db.TwoFactorRecoveryCodes.AsNoTracking().Where(r => r.UserId == uid).Select(r => r.CodeHash).ToListAsync());
        Assert.Equal(10, hashes.Count);
        Assert.DoesNotContain(hashes, h => codes.Any(c => h.Contains(c.Replace("-", ""))));

        // The password now gives a challenge, not tokens (and no cookie).
        var login = await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword });
        Assert.False(login.Raw.Headers.Contains("Set-Cookie"));
        var challenge = login.Body!["challengeToken"]!.GetValue<string>();
        Assert.False(login.Body!["enrolmentRequired"]!.GetValue<bool>());
        var browser = fx.Anonymous();
        var wrong = await browser.PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = challenge, code = "12345a" });
        Assert.Equal("auth.invalid_code", wrong.Code);
        // The code used to enable was this step: it cannot be used again. The next step's code (within the ±1 window) works.
        Assert.Equal("auth.invalid_code", (await browser.PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = challenge, code = At(s0) })).Code);
        var ok = await browser.PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = challenge, code = At(s0 + 1) });
        ok.EnsureOk();
        Assert.True(ok.Raw.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.OK, (await Bearer(fx.Anonymous(), ok.Body!["accessToken"]!.GetValue<string>()).GetAsync("/api/v1/auth/me")).Status);
        // The browser's refresh cookie works as for any sign-in.
        (await browser.PostAsync("/api/v1/auth/refresh")).EnsureOk();
        // A challenge works once.
        Assert.Equal("auth.challenge_expired", (await browser.PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = challenge, code = At(s0 + 1) })).Code);

        // Replay of the same code on a new sign-in is refused.
        var c2 = await ChallengeAsync(email);
        Assert.Equal("auth.invalid_code", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c2, code = At(s0 + 1) })).Code);

        // A recovery code works once (any case, with or without the dash).
        var rc = codes[3];
        (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c2, recoveryCode = rc.ToLowerInvariant().Replace("-", "") })).EnsureOk();
        var c3 = await ChallengeAsync(email);
        Assert.Equal("auth.invalid_code", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c3, recoveryCode = rc })).Code);
        Assert.Equal(9, (await web.GetAsync("/api/v1/auth/2fa")).Body!["recoveryCodesLeft"]!.GetValue<int>());

        // An expired challenge is refused.
        var c4 = await ChallengeAsync(email);
        await DbAsync(db => db.TwoFactorChallenges.Where(c => c.TokenHash == AuthService.Hash(c4))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1))));
        Assert.Equal("auth.challenge_expired", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c4, recoveryCode = codes[5] })).Code);

        var actions = await DbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.EntityId == uid.ToString()).Select(a => a.Action).ToListAsync());
        Assert.Contains("auth.two_factor_enabled", actions);
        Assert.Contains("auth.two_factor_verified", actions);
        Assert.Contains("auth.two_factor_failed", actions);
    }

    [PgFact]
    public async Task Wrong_codes_end_the_challenge_and_then_lock_the_account()
    {
        var (email, _, web, _) = await NewUserAsync();
        var (secret, _) = await EnableAsync(web);
        string Bad() { var c = Now(secret); return c == "999999" ? "999998" : "999999"; }
        var c1 = await ChallengeAsync(email);
        for (var i = 0; i < 4; i++)
            Assert.Equal("auth.invalid_code", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c1, code = Bad() })).Code);
        // Fifth wrong code: the password must be entered again.
        Assert.Equal("auth.challenge_expired", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c1, code = Bad() })).Code);
        Assert.Equal("auth.challenge_expired", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c1, code = Now(secret, 1) })).Code);
        var c2 = await ChallengeAsync(email);
        for (var i = 0; i < 4; i++)
            await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c2, code = Bad() });
        // Tenth wrong code in a row locks the account (Jwt:LockoutMinutes), even for a right code or the right password.
        var locked = await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = c2, code = Bad() });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, locked.Status);
        var login = await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword });
        Assert.Equal(HttpStatusCode.Forbidden, login.Status);
    }

    [PgFact]
    public async Task Turning_two_factor_off_needs_the_password_and_a_code()
    {
        var (email, _, web, _) = await NewUserAsync();
        var (secret, codes) = await EnableAsync(web);
        Assert.Equal("password.current_invalid", (await web.PostAsync("/api/v1/auth/2fa/disable", new { password = "Wrong-Pass-123", code = Now(secret) })).Code);
        Assert.Equal("auth.invalid_code", (await web.PostAsync("/api/v1/auth/2fa/disable", new { password = ApiFixture.UserPassword, code = "000001" })).Code);
        Assert.Equal("auth.invalid_code", (await web.PostAsync("/api/v1/auth/2fa/disable", new { password = ApiFixture.UserPassword })).Code);
        // New recovery codes replace the old ones.
        var fresh = await web.PostAsync("/api/v1/auth/2fa/recovery-codes", new { password = ApiFixture.UserPassword, code = Now(secret) });
        fresh.EnsureOk();
        var newCodes = fresh.Body!["recoveryCodes"]!.AsArray().Select(c => c!.GetValue<string>()).ToList();
        Assert.Equal("auth.invalid_code", (await web.PostAsync("/api/v1/auth/2fa/disable", new { password = ApiFixture.UserPassword, recoveryCode = codes[0] })).Code);
        (await web.PostAsync("/api/v1/auth/2fa/disable", new { password = ApiFixture.UserPassword, recoveryCode = newCodes[0] })).EnsureStatus(HttpStatusCode.NoContent);
        Assert.False((await web.GetAsync("/api/v1/auth/2fa")).Body!["enabled"]!.GetValue<bool>());
        await fx.LoginAsync(email, ApiFixture.UserPassword); // tokens straight from the password again
    }

    [PgFact]
    public async Task The_app_signs_in_in_two_steps_and_gets_its_tokens_in_the_body()
    {
        var (email, _, web, _) = await NewUserAsync();
        var (secret, _) = await EnableAsync(web);
        var device = new { installationId = "inst-" + Guid.NewGuid().ToString("N"), deviceName = "Asha's phone", platform = "android", appVersion = "1.0.0" };
        var r = await fx.Anonymous().PostAsync("/api/v1/auth/mobile/login", new { email, password = ApiFixture.UserPassword, device });
        r.EnsureOk();
        Assert.True(r.Body!["twoFactorRequired"]!.GetValue<bool>());
        Assert.Null(r.Body!["refreshToken"]);
        var challenge = r.Body!["challengeToken"]!.GetValue<string>();
        // A challenge from the app is answered only through the app's endpoint.
        Assert.Equal("auth.challenge_expired", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = challenge, code = Now(secret) })).Code);
        var ok = await fx.Anonymous().PostAsync("/api/v1/auth/mobile/2fa/verify", new { challengeToken = challenge, code = Now(secret) });
        ok.EnsureOk();
        Assert.False(ok.Raw.Headers.Contains("Set-Cookie"));
        var refresh = ok.Body!["refreshToken"]!.GetValue<string>();
        (await fx.Anonymous().PostAsync("/api/v1/auth/mobile/refresh", new { refreshToken = refresh, appVersion = "1.0.0" })).EnsureOk();
        var sessions = (await web.GetAsync("/api/v1/auth/sessions")).Body!.AsArray();
        Assert.Contains(sessions, s => s!["deviceName"]!.GetValue<string>() == "Asha's phone" && s["client"]!.GetValue<string>() == "mobile");
    }

    [PgFact]
    public async Task An_administrator_resets_a_members_two_factor_without_seeing_the_secret()
    {
        var (email, uid, web, co) = await NewUserAsync();
        var (secret, _) = await EnableAsync(web);
        var (viewer, _) = await co.UserAsync("Viewer");
        var list = await co.Admin.GetAsync($"{co.Base}/users/two-factor");
        list.EnsureOk();
        var mine = list.Body!.AsArray().Single(x => x!["userId"]!.GetValue<Guid>() == uid)!;
        Assert.True(mine["enabled"]!.GetValue<bool>());
        Assert.DoesNotContain("secret", list.Body!.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/users/{uid}/two-factor/reset")).Status);
        var adminId = (await co.Admin.GetAsync("/api/v1/auth/me")).Body!["user"]!["id"]!.GetValue<Guid>();
        Assert.Equal("two_factor.self_reset", (await co.Admin.PostAsync($"{co.Base}/users/{adminId}/two-factor/reset")).Code);
        var other = await fx.NewCompanyAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.PostAsync($"{other.Base}/users/{uid}/two-factor/reset")).Status);

        (await co.Admin.PostAsync($"{co.Base}/users/{uid}/two-factor/reset")).EnsureStatus(HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.Unauthorized, (await web.GetAsync("/api/v1/auth/me")).Status);  // signed out everywhere
        await fx.LoginAsync(email, ApiFixture.UserPassword);                                       // password only again
        var audit = await DbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.two_factor_reset" && a.EntityId == uid.ToString()));
        Assert.Equal(co.Id, audit.CompanyId);
        Assert.DoesNotContain(Totp.Base32Encode(secret), audit.Data ?? "");
    }

    [PgFact]
    public async Task A_company_can_require_two_factor_and_members_set_it_up_after_their_password()
    {
        // A company whose own administrator is not the shared test administrator (so other tests keep password-only sign-in).
        var co = await fx.NewCompanyAsync();
        var adminEmail = $"owner{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email = adminEmail, fullName = "Owner", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Administrator"] } } })).EnsureOk();
        var owner = await fx.LoginAsync(adminEmail, ApiFixture.UserPassword);
        var sysId = (await co.Admin.GetAsync("/api/v1/auth/me")).Body!["user"]!["id"]!.GetValue<Guid>();
        (await owner.DeleteAsync($"{co.Base}/users/{sysId}")).EnsureStatus(HttpStatusCode.NoContent);
        var memberEmail = $"member{Guid.NewGuid():N}@test.rajex";
        (await owner.PostAsync($"{co.Base}/users", new { email = memberEmail, fullName = "Member", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Accountant"] } } })).EnsureOk();
        var member = await fx.LoginAsync(memberEmail, ApiFixture.UserPassword);

        Assert.False((await owner.GetAsync($"{co.Base}/security-policy")).Body!["requireTwoFactor"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsync($"{co.Base}/security-policy", new { requireTwoFactor = true })).Status);
        Assert.Equal("two_factor.enable_own_first", (await owner.PutAsync($"{co.Base}/security-policy", new { requireTwoFactor = true })).Code);
        await EnableAsync(owner);
        var set = await owner.PutAsync($"{co.Base}/security-policy", new { requireTwoFactor = true });
        set.EnsureOk();
        Assert.True(set.Body!["requireTwoFactor"]!.GetValue<bool>());
        Assert.Equal(1, set.Body!["membersWithoutTwoFactor"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/auth/me")).Status);       // has two-factor: stays signed in
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync("/api/v1/auth/me")).Status); // signed out until set up

        // The app cannot do the setup: it is told to use the web app.
        var app = await fx.Anonymous().PostAsync("/api/v1/auth/mobile/login", new { email = memberEmail, password = ApiFixture.UserPassword,
            device = new { installationId = "inst-" + Guid.NewGuid().ToString("N"), deviceName = "Phone", platform = "ios", appVersion = "1.0.0" } });
        Assert.Equal("auth.two_factor_setup_required", app.Code);

        // The browser sign-in continues with setup.
        var login = await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email = memberEmail, password = ApiFixture.UserPassword });
        login.EnsureOk();
        Assert.True(login.Body!["enrolmentRequired"]!.GetValue<bool>());
        Assert.Null(login.Body!["accessToken"]);
        var challenge = login.Body!["challengeToken"]!.GetValue<string>();
        // A setup challenge cannot be answered as a code challenge.
        Assert.Equal("auth.challenge_expired", (await fx.Anonymous().PostAsync("/api/v1/auth/2fa/verify", new { challengeToken = challenge, code = "123456" })).Code);
        var browser = fx.Anonymous();
        var start = await browser.PostAsync("/api/v1/auth/2fa/enrol/start", new { challengeToken = challenge });
        start.EnsureOk();
        var secret = SecretOf(start.Body!);
        Assert.Equal("auth.invalid_code", (await browser.PostAsync("/api/v1/auth/2fa/enrol/confirm", new { challengeToken = challenge, code = Now(secret) == "000000" ? "000001" : "000000" })).Code);
        var done = await browser.PostAsync("/api/v1/auth/2fa/enrol/confirm", new { challengeToken = challenge, code = Now(secret) });
        done.EnsureOk();
        Assert.Equal(10, done.Body!["recoveryCodes"]!.AsArray().Count);
        var signedIn = Bearer(fx.Anonymous(), done.Body!["auth"]!["accessToken"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync($"{co.Base}/accounts")).Status);
        Assert.Equal("auth.challenge_expired", (await browser.PostAsync("/api/v1/auth/2fa/enrol/confirm", new { challengeToken = challenge, code = Now(secret, 1) })).Code);

        // It cannot be turned off while the company requires it; next sign-in asks for a code.
        Assert.Equal("two_factor.required_by_company", (await signedIn.PostAsync("/api/v1/auth/2fa/disable", new { password = ApiFixture.UserPassword, code = Now(secret, 1) })).Code);
        var status = (await signedIn.GetAsync("/api/v1/auth/2fa")).Body!;
        Assert.Single(status["requiredBy"]!.AsArray());
        await ChallengeAsync(memberEmail);

        // A member added later who is already signed in is signed out at the next refresh.
        var laterEmail = $"later{Guid.NewGuid():N}@test.rajex";
        var other = await fx.NewCompanyAsync();
        (await other.Admin.PostAsync($"{other.Base}/users", new { email = laterEmail, fullName = "Later", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = other.Roles["Viewer"] } } })).EnsureOk();
        var laterBrowser = fx.Anonymous();
        (await laterBrowser.PostAsync("/api/v1/auth/login", new { email = laterEmail, password = ApiFixture.UserPassword })).EnsureOk();
        (await owner.PostAsync($"{co.Base}/users", new { email = laterEmail, fullName = "Later", roles = new[] { new { roleId = co.Roles["Viewer"] } } })).EnsureOk();
        Assert.Equal(HttpStatusCode.Unauthorized, (await laterBrowser.PostAsync("/api/v1/auth/refresh")).Status);

        // Turning the rule off again is audited; password-only sign-in returns for members without two-factor.
        (await owner.PutAsync($"{co.Base}/security-policy", new { requireTwoFactor = false })).EnsureOk();
        Assert.NotNull((await fx.Anonymous().PostAsync("/api/v1/auth/login", new { email = laterEmail, password = ApiFixture.UserPassword })).Body!["accessToken"]);
        Assert.Equal(2, await DbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "company.security_policy_changed" && a.CompanyId == co.Id)));
    }
}
