using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Auth;

public class JwtOptions
{
    public string Issuer { get; set; } = "rajex-erp";
    public string Audience { get; set; } = "rajex-erp";
    /// <summary>HMAC signing key (at least 32 bytes). Supplied via environment/secret store, never committed.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    /// <summary>
    /// A refresh token replaced by normal rotation less than this many seconds ago may still be refreshed once more, so a
    /// page reload or a second tab that races a refresh does not sign the user out. Not after logout, session revocation or
    /// detected reuse (the session then has no active token). 0 disables it.
    /// </summary>
    public int RefreshReuseGraceSeconds { get; set; } = 30;
    /// <summary>Lifetime of each refresh token issued to the mobile app (sliding: every refresh issues a new one).</summary>
    public int MobileRefreshTokenDays { get; set; } = 30;
    /// <summary>Absolute session lifetime: after this many days a browser (web) or app (mobile) must sign in again.</summary>
    public int WebSessionDays { get; set; } = 30;
    public int MobileSessionDays { get; set; } = 90;
    /// <summary>Live sessions per user; signing in beyond this ends the least recently used session. 0 = no limit.</summary>
    public int MaxSessionsPerUser { get; set; } = 20;
}

public class MobileOptions
{
    /// <summary>Oldest app version (e.g. "1.2.0") allowed to sign in or refresh; older apps get 426 app.update_required. Empty = any.</summary>
    public string? MinimumAppVersion { get; set; }

    /// <summary>The app must be unlocked with the device's biometrics or screen lock; users cannot turn the app lock off.
    /// Enforced by the app (the server cannot see the device); access control stays on the server.</summary>
    public bool RequireAppLock { get; set; }

    /// <summary>Longest time (minutes) the app may stay unlocked while in the background or unused; users may choose less. 1–60.</summary>
    public int AppLockMinutes { get; set; } = 5;

    /// <summary>Allow screenshots and screen recording of the app (Android). Off by default: financial data stays off shared screens.</summary>
    public bool AllowScreenshots { get; set; }
}

/// <summary>The app's own description of the device, sent when it signs in.</summary>
public record DeviceInfo(string InstallationId, string DeviceName, string Platform, string AppVersion);

/// <summary>The client must be updated before it can be used (HTTP 426).</summary>
public class UpdateRequiredException(string minimum) : Exception($"This version of the app is no longer supported. Update to {minimum} or later.")
{
    public string MinimumVersion { get; } = minimum;
}

/// <summary>Either tokens (signed in) or a two-factor challenge to answer first.</summary>
public record LoginResult(TokenPair? Tokens, ChallengeIssued? Challenge);

public record TokenPair(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, User User, Guid RefreshTokenId, Guid SessionId);

public class AuthService(RajexDbContext db, PasswordService passwords, AuditWriter audit, IOptions<JwtOptions> options, IOptions<MobileOptions> mobile,
    UserAdminService users, SessionService sessions, TwoFactorService twoFactor)
{
    private readonly JwtOptions _o = options.Value;
    private static readonly string DummyHash = new PasswordService().Hash(new User(), Guid.NewGuid().ToString());

    /// <summary>Refuses app versions older than Mobile:MinimumAppVersion. Unparseable versions are refused while a minimum is set.</summary>
    public void EnsureSupportedApp(string? appVersion)
    {
        var min = mobile.Value.MinimumAppVersion;
        if (string.IsNullOrWhiteSpace(min) || !TryVersion(min, out var minV)) return;
        if (!TryVersion(appVersion, out var v) || v < minV) throw new UpdateRequiredException(min.Trim());
    }

    private static bool TryVersion(string? s, out Version v)
    {
        v = new Version();
        if (string.IsNullOrWhiteSpace(s)) return false;
        var core = s.Trim().Split('+', '-')[0];
        if (!Version.TryParse(core.Contains('.') ? core : core + ".0", out var parsed)) return false;
        v = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
        return true;
    }

    /// <param name="device">Null for a browser; the app's device description for a mobile sign-in.</param>
    /// <param name="userAgent">Browser user agent, used only to name a web session.</param>
    /// <returns>Tokens, or a challenge when the account uses (or must set up) two-factor sign-in.</returns>
    public async Task<LoginResult> LoginAsync(string email, string password, string? ip, CancellationToken ct, DeviceInfo? device = null, string? userAgent = null,
        bool returnRefreshToken = false)
    {
        if (device is not null) EnsureSupportedApp(device.AppVersion);
        var normalized = UserAdminService.Normalize(email);
        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (user is null)
        {
            passwords.Verify(new User { PasswordHash = DummyHash }, password); // equalise timing
            throw Invalid();
        }
        var now = DateTimeOffset.UtcNow;
        if (user.LockoutEnd > now)
            throw new ForbiddenException("Account temporarily locked after repeated failed sign-ins. Try again later.");

        var (valid, rehash) = passwords.Verify(user, password);
        if (!valid || !user.IsActive)
        {
            if (valid is false)
            {
                user.FailedLoginCount++;
                if (user.FailedLoginCount >= _o.MaxFailedLogins)
                {
                    user.LockoutEnd = now.AddMinutes(_o.LockoutMinutes);
                    user.FailedLoginCount = 0;
                    audit.Add(null, "auth.locked_out", nameof(User), user.Id, null, user.Id);
                }
                audit.Add(null, "auth.login_failed", nameof(User), user.Id, null, user.Id);
                await db.SaveChangesAsync(ct);
            }
            throw Invalid();
        }

        if (rehash) user.PasswordHash = passwords.Hash(user, password);
        user.FailedLoginCount = 0; user.LockoutEnd = null;

        // Two-factor: the password alone is not enough. The client answers the challenge with a code (or sets up an
        // authenticator app when a company requires it) and only then receives tokens.
        var need = await twoFactor.NeedAsync(user.Id, ct);
        if (need == TwoFactorNeed.Enrol && device is not null)
        {
            await db.SaveChangesAsync(ct);
            throw new BusinessRuleException("auth.two_factor_setup_required",
                "Your company requires two-factor sign-in. Set it up in the web app first (Your account → Two-factor sign-in), then sign in here.");
        }
        if (need != TwoFactorNeed.None)
        {
            var challenge = twoFactor.CreateChallenge(user, need == TwoFactorNeed.Verify ? TwoFactorChallengeKind.Verify : TwoFactorChallengeKind.Enrol,
                ip, device, userAgent, returnRefreshToken);
            audit.Add(null, "auth.password_verified", nameof(User), user.Id, new { next = challenge.Kind.ToString() }, user.Id);
            await db.SaveChangesAsync(ct);
            return new LoginResult(null, challenge);
        }
        return new LoginResult(await StartSessionAsync(user, ip, device, userAgent, ct), null);
    }

    /// <summary>The second step of a sign-in: a code from the authenticator app or a recovery code.</summary>
    public async Task<(TokenPair Tokens, bool ReturnRefreshToken)> CompleteTwoFactorAsync(string challengeToken, string? code, string? recoveryCode, string? ip,
        SessionClient client, CancellationToken ct)
    {
        var (challenge, user) = await twoFactor.OpenChallengeAsync(challengeToken, TwoFactorChallengeKind.Verify, client, ct);
        if (challenge.Client == SessionClient.Mobile) EnsureSupportedApp(challenge.AppVersion);
        await twoFactor.VerifySignInAsync(challenge, user, code, recoveryCode, ct);
        if (!await twoFactor.CompleteChallengeAsync(challenge, ct)) throw TwoFactorService.ChallengeExpired();
        return (await StartSessionAsync(user, ip, DeviceOf(challenge), challenge.UserAgent, ct), challenge.ReturnRefreshToken);
    }

    /// <summary>Forced setup during sign-in (a company requires two-factor): returns the secret and QR code.</summary>
    public async Task<TwoFactorSetup> BeginEnrolmentAsync(string challengeToken, CancellationToken ct)
    {
        var (_, user) = await twoFactor.OpenChallengeAsync(challengeToken, TwoFactorChallengeKind.Enrol, SessionClient.Web, ct);
        return await twoFactor.BeginSetupAsync(user, ct);
    }

    /// <summary>Confirms forced setup with a code: turns two-factor on, returns the recovery codes and signs the user in.</summary>
    public async Task<(TokenPair Tokens, List<string> RecoveryCodes, bool ReturnRefreshToken)> CompleteEnrolmentAsync(string challengeToken, string? code, string? ip,
        CancellationToken ct)
    {
        var (challenge, user) = await twoFactor.OpenChallengeAsync(challengeToken, TwoFactorChallengeKind.Enrol, SessionClient.Web, ct);
        var codes = await twoFactor.EnableAsync(user, code, ct, challenge);
        if (!await twoFactor.CompleteChallengeAsync(challenge, ct)) throw TwoFactorService.ChallengeExpired();
        return (await StartSessionAsync(user, ip, null, challenge.UserAgent, ct), codes, challenge.ReturnRefreshToken);
    }

    private static DeviceInfo? DeviceOf(TwoFactorChallenge c) => c.Client == SessionClient.Mobile
        ? new DeviceInfo(c.InstallationId ?? "", c.DeviceName ?? "", c.Platform ?? "", c.AppVersion ?? "") : null;

    /// <summary>Creates the session (browser or device) and its first tokens once every sign-in step has passed.</summary>
    private async Task<TokenPair> StartSessionAsync(User user, string? ip, DeviceInfo? device, string? userAgent, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        user.LastLoginAt = now;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var session = new UserSession
        {
            UserId = user.Id, CreatedAt = now, LastSeenAt = now, LastIp = ip,
            Client = device is null ? SessionClient.Web : SessionClient.Mobile,
            ExpiresAt = now.AddDays(device is null ? _o.WebSessionDays : _o.MobileSessionDays),
            DeviceName = device is null ? DescribeBrowser(userAgent) : Clip(device.DeviceName, 100),
            InstallationId = device?.InstallationId, Platform = device?.Platform.ToLowerInvariant(), AppVersion = device?.AppVersion,
        };
        if (device is not null)
            await sessions.RevokeAsync(db.UserSessions.Where(s => s.UserId == user.Id && s.InstallationId == device.InstallationId), "replaced by new sign-in", ct);
        // Keep at most MaxSessionsPerUser live sessions: the least recently used make room.
        var excess = _o.MaxSessionsPerUser <= 0 ? 0
            : await SessionService.Live(db.UserSessions, now).CountAsync(s => s.UserId == user.Id, ct) - (_o.MaxSessionsPerUser - 1);
        if (excess > 0)
            await sessions.RevokeAsync(SessionService.Live(db.UserSessions, now).Where(s => s.UserId == user.Id)
                .OrderBy(s => s.LastSeenAt).Take(excess), "session limit", ct);
        db.UserSessions.Add(session);
        var pair = Issue(user, session, ip);
        audit.Add(null, "auth.login", nameof(User), user.Id, new { client = session.Client.ToString(), device = session.DeviceName, session = session.Id }, user.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return pair;
    }

    private static string Clip(string s, int max) { s = s.Trim(); return s.Length <= max ? s : s[..max]; }

    /// <summary>A readable name for a browser session, e.g. "Chrome on Windows". Only a label: never used for decisions.</summary>
    public static string DescribeBrowser(string? ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return "Web browser";
        string browser = ua.Contains("Edg/") ? "Edge" : ua.Contains("OPR/") ? "Opera" : ua.Contains("Firefox/") ? "Firefox"
            : ua.Contains("Chrome/") || ua.Contains("CriOS/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : "Web browser";
        string? os = ua.Contains("Windows") ? "Windows" : ua.Contains("Android") ? "Android" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS"
            : ua.Contains("Mac OS X") ? "macOS" : ua.Contains("Linux") ? "Linux" : null;
        return os is null ? browser : $"{browser} on {os}";
    }

    /// <summary>Rotates a refresh token. Presenting an already-used token revokes the whole token family (theft detection).</summary>
    /// <param name="appVersion">Sent by the mobile app with each refresh; checked against Mobile:MinimumAppVersion.</param>
    public async Task<TokenPair> RefreshAsync(string refreshToken, string? ip, CancellationToken ct, string? appVersion = null)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct) ?? throw Unauthorized();
        var now = DateTimeOffset.UtcNow;
        var session = await db.UserSessions.FirstAsync(s => s.Id == token.FamilyId, ct);
        if (token.RevokedAt is not null)
        {
            if (await InGraceAsync(token, now, ct)) return await GraceRefreshAsync(token, session, ip, appVersion, ct);
            if (token.ReplacedById is not null && session.RevokedAt is null)
            {
                await sessions.RevokeAsync(db.UserSessions.Where(s => s.Id == session.Id), "reuse detected", ct);
                audit.Add(null, "auth.refresh_reuse_detected", nameof(User), token.UserId, new { session = session.Id, device = session.DeviceName }, token.UserId);
                await db.SaveChangesAsync(ct);
            }
            throw Unauthorized();
        }
        if (token.ExpiresAt <= now || session.RevokedAt is not null || session.ExpiresAt <= now) throw Unauthorized();
        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, ct);
        if (!user.IsActive) throw Unauthorized();
        await EnsureTwoFactorAsync(session, ct);
        if (session.Client == SessionClient.Mobile) EnsureSupportedApp(appVersion ?? session.AppVersion);
        Touch(session, ip, appVersion, now);

        var pair = Issue(user, session, ip);
        // Rotation and the new token commit together: a request aborted in between (a page reload) must not leave the old
        // token rotated to a token that was never stored, which the next refresh would take for reuse and end the session.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Conditional update: only one of two concurrent refreshes with the same token can win.
        var rotated = await db.RefreshTokens.Where(t => t.Id == token.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedReason, "rotated")
                                      .SetProperty(t => t.ReplacedById, pair.RefreshTokenId), ct);
        if (rotated == 0)
        {
            // A concurrent refresh with the same token won the rotation a moment ago: within the grace window this request
            // gets its own token in the same session instead of a 401.
            await db.Entry(token).ReloadAsync(ct);
            if (!await InGraceAsync(token, now, ct)) throw Unauthorized();
            audit.Add(null, "auth.refresh_grace", nameof(User), token.UserId, null, token.UserId);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return pair;
    }

    private async Task<bool> InGraceAsync(RefreshToken token, DateTimeOffset now, CancellationToken ct) =>
        _o.RefreshReuseGraceSeconds > 0 && token.RevokedReason == "rotated" && token.RevokedAt is { } at
        && now - at <= TimeSpan.FromSeconds(_o.RefreshReuseGraceSeconds) && token.ExpiresAt > now
        && await db.RefreshTokens.AnyAsync(t => t.FamilyId == token.FamilyId && t.RevokedAt == null && t.ExpiresAt > now, ct);

    private async Task<TokenPair> GraceRefreshAsync(RefreshToken token, UserSession session, string? ip, string? appVersion, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (session.RevokedAt is not null || session.ExpiresAt <= now) throw Unauthorized();
        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, ct);
        if (!user.IsActive) throw Unauthorized();
        await EnsureTwoFactorAsync(session, ct);
        if (session.Client == SessionClient.Mobile) EnsureSupportedApp(appVersion ?? session.AppVersion);
        Touch(session, ip, appVersion, now);
        var pair = Issue(user, session, ip);
        audit.Add(null, "auth.refresh_grace", nameof(User), token.UserId, null, token.UserId);
        await db.SaveChangesAsync(ct);
        return pair;
    }

    /// <summary>
    /// A company the user belongs to now requires two-factor sign-in and the user has not set it up: the session ends, and the
    /// next sign-in asks for setup.
    /// </summary>
    private async Task EnsureTwoFactorAsync(UserSession session, CancellationToken ct)
    {
        if (await twoFactor.NeedAsync(session.UserId, ct) != TwoFactorNeed.Enrol) return;
        await sessions.RevokeAsync(db.UserSessions.Where(s => s.Id == session.Id), "two-factor required", ct);
        audit.Add(null, "auth.session_ended_two_factor_required", nameof(User), session.UserId, new { session = session.Id }, session.UserId);
        await db.SaveChangesAsync(ct);
        throw Unauthorized();
    }

    private static void Touch(UserSession s, string? ip, string? appVersion, DateTimeOffset now)
    {
        s.LastSeenAt = now; s.LastIp = ip;
        if (s.Client == SessionClient.Mobile && !string.IsNullOrWhiteSpace(appVersion)) s.AppVersion = Clip(appVersion, 20);
    }

    /// <summary>Ends the session the refresh token belongs to (this device only).</summary>
    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var hash = Hash(refreshToken);
        var t = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash && x.RevokedAt == null, ct);
        if (t is null) return;
        await sessions.RevokeAsync(db.UserSessions.Where(s => s.Id == t.FamilyId), "logout", ct);
        audit.Add(null, "auth.logout", nameof(User), t.UserId, new { session = t.FamilyId }, t.UserId);
        await db.SaveChangesAsync(ct);
    }

    public async Task ChangePasswordAsync(Guid userId, string current, string next, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        if (!passwords.Verify(user, current).Valid) throw new BusinessRuleException("password.current_invalid", "Current password is incorrect.");
        PasswordService.EnsureStrong(next);
        user.PasswordHash = passwords.Hash(user, next);
        await PasswordResetService.EndOpenTokensAsync(db, userId, "password changed", ct);
        await users.RevokeSessionsAsync(userId, "password changed", ct);
        audit.Add(null, "auth.password_changed", nameof(User), userId, null, userId);
        await db.SaveChangesAsync(ct);
    }

    private TokenPair Issue(User user, UserSession session, string? ip)
    {
        var now = DateTimeOffset.UtcNow;
        var familyId = session.Id;
        var accessExpires = now.AddMinutes(_o.AccessTokenMinutes);
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.SigningKey)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(_o.Issuer, _o.Audience,
            [new Claim("sub", user.Id.ToString()), new Claim("email", user.Email), new Claim("name", user.FullName), new Claim("jti", Guid.NewGuid().ToString("N")), new Claim("sid", session.Id.ToString())],
            now.UtcDateTime, accessExpires.UtcDateTime, creds);
        var access = new JwtSecurityTokenHandler().WriteToken(jwt);

        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var rt = new RefreshToken
        {
            UserId = user.Id, TokenHash = Hash(raw), FamilyId = familyId, CreatedAt = now, CreatedByIp = ip,
            ExpiresAt = Min(now.AddDays(session.Client == SessionClient.Mobile ? _o.MobileRefreshTokenDays : _o.RefreshTokenDays), session.ExpiresAt),
        };
        db.RefreshTokens.Add(rt);
        return new TokenPair(access, accessExpires, raw, rt.ExpiresAt, user, rt.Id, session.Id);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static BusinessRuleException Invalid() => new("auth.invalid_credentials", "Invalid email or password.");
    private static UnauthorizedAccessException Unauthorized() => new("Session expired. Please sign in again.");
}

public static class BootstrapAdmin
{
    private static async Task<bool> CanCheckAsync(RajexDbContext db)
    {
        try { return await db.Database.CanConnectAsync(); } catch { return false; }
    }

    /// <summary>Creates the first system administrator from configuration when the database has no users.</summary>
    public static async Task EnsureAsync(IServiceProvider sp, IConfiguration config, ILogger logger)
    {
        var email = config["Bootstrap:AdminEmail"];
        var password = config["Bootstrap:AdminPassword"];
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        // Without bootstrap settings there is nothing to do, so the database is not touched: an instance whose database
        // is briefly unavailable still starts and reports "not ready" on /health/ready instead of crashing.
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            if (await CanCheckAsync(db) && !await db.Users.AnyAsync())
                logger.LogWarning("No users exist. Set Bootstrap__AdminEmail and Bootstrap__AdminPassword to create the first administrator.");
            return;
        }
        if (await db.Users.AnyAsync()) return;
        PasswordService.EnsureStrong(password);
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordService>();
        var user = new User
        {
            Email = email.Trim(), NormalizedEmail = UserAdminService.Normalize(email), FullName = config["Bootstrap:AdminName"] ?? "System Administrator", IsSystemAdmin = true,
        };
        user.PasswordHash = hasher.Hash(user, password);
        db.Users.Add(user);
        scope.ServiceProvider.GetRequiredService<AuditWriter>().Add(null, "bootstrap.admin_created", nameof(User), user.Id, new { user.Email }, user.Id);
        await db.SaveChangesAsync();
        logger.LogInformation("Created bootstrap system administrator {Email}.", user.Email);
    }
}
