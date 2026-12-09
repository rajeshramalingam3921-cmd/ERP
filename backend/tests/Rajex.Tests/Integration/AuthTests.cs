using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Api.Auth;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class AuthTests(ApiFixture fx)
{
    [PgFact]
    public async Task Protected_endpoints_require_authentication()
    {
        var r = await fx.Anonymous().GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
    }

    [PgFact]
    public async Task Wrong_password_gives_generic_error_and_unknown_user_gives_same_error()
    {
        var anon = fx.Anonymous();
        var wrong = await anon.PostAsync("/api/v1/auth/login", new { email = ApiFixture.AdminEmail, password = "Not-The-Password-1" });
        var unknown = await anon.PostAsync("/api/v1/auth/login", new { email = "nobody@test.rajex", password = "Not-The-Password-1" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.Status);
        Assert.Equal(wrong.Status, unknown.Status);
        Assert.Equal(wrong.Body!["title"]!.ToString(), unknown.Body!["title"]!.ToString());
    }

    [PgFact]
    public async Task Account_locks_after_repeated_failures()
    {
        var co = await fx.NewCompanyAsync();
        var email = $"lock{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Lock Test", initialPassword = ApiFixture.UserPassword, roles = new[] { new { roleId = co.Roles["Viewer"] } } })).EnsureOk();
        var anon = fx.Anonymous();
        for (var i = 0; i < 5; i++) await anon.PostAsync("/api/v1/auth/login", new { email, password = "Wrong-Password-1" });
        var r = await anon.PostAsync("/api/v1/auth/login", new { email, password = ApiFixture.UserPassword });
        Assert.Equal(HttpStatusCode.Forbidden, r.Status); // correct password refused while locked
    }

    [PgFact]
    public async Task Refresh_rotates_and_reuse_revokes_the_family()
    {
        var anon = fx.Anonymous();
        var login = await anon.PostAsync("/api/v1/auth/login", new { email = ApiFixture.AdminEmail, password = ApiFixture.AdminPassword, returnRefreshToken = true });
        login.EnsureOk();
        var rt1 = login.Body!["refreshToken"]!.GetValue<string>();

        var r2 = await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt1 });
        r2.EnsureOk();
        var rt2 = r2.Body!["refreshToken"]!.GetValue<string>();
        Assert.NotEqual(rt1, rt2);

        // Replaying the old token after the grace window (as a thief would) fails and revokes the newer token too.
        await AgeRotationAsync(rt1, TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt1 })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt2 })).Status);
    }

    /// <summary>Moves a rotated token's rotation time into the past, to test behaviour after the grace window.</summary>
    private async Task AgeRotationAsync(string token, TimeSpan by)
    {
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var hash = AuthService.Hash(token);
        var n = await db.RefreshTokens.Where(t => t.TokenHash == hash && t.RevokedReason == "rotated")
            .ExecuteUpdateAsync(x => x.SetProperty(t => t.RevokedAt, t => t.RevokedAt!.Value - by));
        Assert.Equal(1, n);
    }

    private async Task<string> LoginTokenAsync(Api anon)
    {
        var login = await anon.PostAsync("/api/v1/auth/login", new { email = ApiFixture.AdminEmail, password = ApiFixture.AdminPassword, returnRefreshToken = true });
        login.EnsureOk();
        return login.Body!["refreshToken"]!.GetValue<string>();
    }

    [PgFact]
    public async Task A_refresh_racing_a_rotation_keeps_the_session()
    {
        var anon = fx.Anonymous();
        var rt1 = await LoginTokenAsync(anon);
        var r2 = await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt1 });
        r2.EnsureOk();
        var rt2 = r2.Body!["refreshToken"]!.GetValue<string>();

        // A reload that lost the response of the first refresh sends the old token again within the window: it gets a new
        // token in the same session, and the token the first refresh issued keeps working.
        var replay = await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt1 });
        replay.EnsureOk();
        Assert.NotEqual(rt2, replay.Body!["refreshToken"]!.GetValue<string>());
        (await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt2 })).EnsureOk();

        // Two tabs refreshing with the same token at the same moment both stay signed in.
        var rt3 = await LoginTokenAsync(anon);
        var both = await Task.WhenAll(anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt3 }), anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt3 }));
        Assert.All(both, r => Assert.Equal(HttpStatusCode.OK, r.Status));
    }

    [PgFact]
    public async Task No_grace_after_logout_or_revocation()
    {
        var anon = fx.Anonymous();
        var rt1 = await LoginTokenAsync(anon);
        var r2 = await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt1 });
        r2.EnsureOk();
        Assert.Equal(HttpStatusCode.NoContent, (await anon.PostAsync("/api/v1/auth/logout", new { refreshToken = r2.Body!["refreshToken"]!.GetValue<string>() })).Status);
        // The session was ended: the recently rotated token must not bring it back.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/v1/auth/refresh", new { refreshToken = rt1 })).Status);
    }

    [PgFact]
    public async Task Logout_revokes_refresh_token_cookie_flow()
    {
        var api = fx.Anonymous(); // cookie-handling client, like the web app
        (await api.PostAsync("/api/v1/auth/login", new { email = ApiFixture.AdminEmail, password = ApiFixture.AdminPassword })).EnsureOk();
        (await api.PostAsync("/api/v1/auth/refresh")).EnsureOk();
        Assert.Equal(HttpStatusCode.NoContent, (await api.PostAsync("/api/v1/auth/logout")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.PostAsync("/api/v1/auth/refresh")).Status);
    }

    [PgFact]
    public async Task Only_system_admins_create_companies()
    {
        var co = await fx.NewCompanyAsync();
        var (accountant, _) = await co.UserAsync("Administrator");
        var r = await accountant.PostAsync("/api/v1/companies", new { code = "NOPE" + Random.Shared.Next(9999), name = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, r.Status);
    }

    [PgFact]
    public async Task Responses_carry_security_headers_and_correlation_id()
    {
        var r = await fx.Anonymous().SendAsync(HttpMethod.Get, "/health", headers: new Dictionary<string, string> { ["X-Correlation-Id"] = "abc-123" });
        Assert.Equal("abc-123", r.Raw.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal("nosniff", r.Raw.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", r.Raw.Headers.GetValues("X-Frame-Options").Single());
    }
}
