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
}

public record TokenPair(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, User User, Guid RefreshTokenId);

public class AuthService(RajexDbContext db, PasswordService passwords, AuditWriter audit, IOptions<JwtOptions> options, UserAdminService users)
{
    private readonly JwtOptions _o = options.Value;
    private static readonly string DummyHash = new PasswordService().Hash(new User(), Guid.NewGuid().ToString());

    public async Task<TokenPair> LoginAsync(string email, string password, string? ip, CancellationToken ct)
    {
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
        user.FailedLoginCount = 0; user.LockoutEnd = null; user.LastLoginAt = now;
        var pair = Issue(user, Guid.NewGuid(), ip);
        audit.Add(null, "auth.login", nameof(User), user.Id, null, user.Id);
        await db.SaveChangesAsync(ct);
        return pair;
    }

    /// <summary>Rotates a refresh token. Presenting an already-used token revokes the whole token family (theft detection).</summary>
    public async Task<TokenPair> RefreshAsync(string refreshToken, string? ip, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct) ?? throw Unauthorized();
        var now = DateTimeOffset.UtcNow;
        if (token.RevokedAt is not null)
        {
            if (await InGraceAsync(token, now, ct)) return await GraceRefreshAsync(token, ip, ct);
            if (token.ReplacedById is not null)
            {
                await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedReason, "reuse detected"), ct);
                audit.Add(null, "auth.refresh_reuse_detected", nameof(User), token.UserId, null, token.UserId);
                await db.SaveChangesAsync(ct);
            }
            throw Unauthorized();
        }
        if (token.ExpiresAt <= now) throw Unauthorized();
        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, ct);
        if (!user.IsActive) throw Unauthorized();

        var pair = Issue(user, token.FamilyId, ip);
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
        return pair;
    }

    private async Task<bool> InGraceAsync(RefreshToken token, DateTimeOffset now, CancellationToken ct) =>
        _o.RefreshReuseGraceSeconds > 0 && token.RevokedReason == "rotated" && token.RevokedAt is { } at
        && now - at <= TimeSpan.FromSeconds(_o.RefreshReuseGraceSeconds) && token.ExpiresAt > now
        && await db.RefreshTokens.AnyAsync(t => t.FamilyId == token.FamilyId && t.RevokedAt == null && t.ExpiresAt > now, ct);

    private async Task<TokenPair> GraceRefreshAsync(RefreshToken token, string? ip, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, ct);
        if (!user.IsActive) throw Unauthorized();
        var pair = Issue(user, token.FamilyId, ip);
        audit.Add(null, "auth.refresh_grace", nameof(User), token.UserId, null, token.UserId);
        await db.SaveChangesAsync(ct);
        return pair;
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken)) return;
        var hash = Hash(refreshToken);
        var t = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash && x.RevokedAt == null, ct);
        if (t is null) return;
        t.RevokedAt = DateTimeOffset.UtcNow; t.RevokedReason = "logout";
        audit.Add(null, "auth.logout", nameof(User), t.UserId, null, t.UserId);
        await db.SaveChangesAsync(ct);
    }

    public async Task ChangePasswordAsync(Guid userId, string current, string next, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        if (!passwords.Verify(user, current).Valid) throw new BusinessRuleException("password.current_invalid", "Current password is incorrect.");
        PasswordService.EnsureStrong(next);
        user.PasswordHash = passwords.Hash(user, next);
        await users.RevokeSessionsAsync(userId, "password changed", ct);
        audit.Add(null, "auth.password_changed", nameof(User), userId, null, userId);
        await db.SaveChangesAsync(ct);
    }

    private TokenPair Issue(User user, Guid familyId, string? ip)
    {
        var now = DateTimeOffset.UtcNow;
        var accessExpires = now.AddMinutes(_o.AccessTokenMinutes);
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.SigningKey)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(_o.Issuer, _o.Audience,
            [new Claim("sub", user.Id.ToString()), new Claim("email", user.Email), new Claim("name", user.FullName), new Claim("jti", Guid.NewGuid().ToString("N"))],
            now.UtcDateTime, accessExpires.UtcDateTime, creds);
        var access = new JwtSecurityTokenHandler().WriteToken(jwt);

        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var rt = new RefreshToken
        {
            UserId = user.Id, TokenHash = Hash(raw), FamilyId = familyId, CreatedAt = now, ExpiresAt = now.AddDays(_o.RefreshTokenDays), CreatedByIp = ip,
        };
        db.RefreshTokens.Add(rt);
        return new TokenPair(access, accessExpires, raw, rt.ExpiresAt, user, rt.Id);
    }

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
