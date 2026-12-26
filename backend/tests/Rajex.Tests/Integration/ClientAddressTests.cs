using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>Whose address the audit log, the session list and the limits per caller use when requests come through proxies.</summary>
[Collection("api")]
public class ClientAddressTests(ApiFixture fx)
{
    /// <summary>The web container, the way the API's socket reports it.</summary>
    private const string Web = "::ffff:172.18.0.4";

    /// <summary>The test server has no network. Each request names its sender in a header, and this puts it where Kestrel does.</summary>
    private sealed class SenderFromHeader : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, go) => { ctx.Connection.RemoteIpAddress = IPAddress.Parse(ctx.Request.Headers["Test-Sender"].ToString()); return go(ctx); });
            next(app);
        };
    }

    private WebApplicationFactory<Program> Trusting(string? networks, int signInsPerMinute = 1000) => fx.Factory.WithWebHostBuilder(b =>
    {
        b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownNetworks"] = networks, ["RateLimits:AuthPerMinute"] = signInsPerMinute.ToString(),
        }));
        b.ConfigureTestServices(s => s.AddSingleton<IStartupFilter, SenderFromHeader>());
    });

    private static Task<ApiResult> SignInAsync(WebApplicationFactory<Program> app, string email, string password, string sender, string? forwardedFor)
    {
        var headers = new Dictionary<string, string> { ["Test-Sender"] = sender };
        if (forwardedFor is not null) headers["X-Forwarded-For"] = forwardedFor;
        return new Api(app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") }))
            .PostAsync("/api/v1/auth/login", new { email, password }, headers);
    }

    /// <summary>Signs the user in and returns the address in the audit log, which has to be the one in the session list too.</summary>
    private static async Task<string?> RecordedAsync(WebApplicationFactory<Program> app, (string Email, Guid Id) user, string sender, string? forwardedFor)
    {
        (await SignInAsync(app, user.Email, ApiFixture.UserPassword, sender, forwardedFor)).EnsureOk();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var logged = await db.AuditLogs.Where(a => a.Action == "auth.login" && a.UserId == user.Id).OrderByDescending(a => a.Id).Select(a => a.IpAddress).FirstAsync();
        Assert.Equal(logged, await db.UserSessions.Where(s => s.UserId == user.Id).OrderByDescending(s => s.CreatedAt).Select(s => s.LastIp).FirstAsync());
        return logged;
    }

    private async Task<(string Email, Guid Id)> NewUserAsync()
    {
        var (api, id) = await (await fx.NewCompanyAsync()).UserAsync("Viewer");
        return ((await api.GetAsync("/api/v1/auth/me")).Body!["user"]!["email"]!.GetValue<string>(), id);
    }

    [PgFact]
    public async Task The_users_own_address_is_recorded_when_a_trusted_proxy_names_it()
    {
        var user = await NewUserAsync();
        await using var app = Trusting("172.16.0.0/12,fc00::/7");
        Assert.Equal("203.0.113.7", await RecordedAsync(app, user, Web, "203.0.113.7"));
        Assert.Equal("2001:db8:1:2::9", await RecordedAsync(app, user, "fd00::4", "2001:db8:1:2::9"));

        // The proxy in front wrote the last entry. What stands before it came from the caller, who can write anything.
        Assert.Equal("203.0.113.7", await RecordedAsync(app, user, Web, "9.9.9.9, 203.0.113.7"));

        // Nobody else is believed, and a proxy that names no address, or nonsense, is recorded itself.
        Assert.Equal("198.51.100.20", await RecordedAsync(app, user, "::ffff:198.51.100.20", "9.9.9.9"));
        Assert.Equal("172.18.0.4", await RecordedAsync(app, user, Web, null));
        Assert.Equal("172.18.0.4", await RecordedAsync(app, user, Web, "somebody"));

        // Without the setting that is what every user gets.
        await using var unset = Trusting(null);
        Assert.Equal("172.18.0.4", await RecordedAsync(unset, user, Web, "203.0.113.7"));
    }

    [PgFact]
    public async Task Wrong_sign_ins_use_up_the_limit_of_their_own_caller_only()
    {
        await using var app = Trusting("172.16.0.0/12", signInsPerMinute: 3);
        async Task<int> Wrong(string forwardedFor) => (int)(await SignInAsync(app, "nobody@nowhere.test", "wrong-password-1", Web, forwardedFor)).Status;

        for (var i = 0; i < 3; i++) Assert.Equal(422, await Wrong("203.0.113.7"));
        Assert.Equal(429, await Wrong("203.0.113.7"));
        Assert.Equal(429, await Wrong("9.9.9.9, 203.0.113.7")); // a made-up entry is no new caller
        Assert.Equal(422, await Wrong("203.0.113.8"));

        // An IPv6 line has a whole network of addresses, which counts as one caller.
        for (var i = 1; i <= 3; i++) Assert.Equal(422, await Wrong($"2001:db8:1:2::{i}"));
        Assert.Equal(429, await Wrong("2001:db8:1:2:aaaa:bbbb:cccc:dddd"));
        Assert.Equal(422, await Wrong("2001:db8:1:3::1"));
    }
}
