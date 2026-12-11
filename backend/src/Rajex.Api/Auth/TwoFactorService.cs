using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using QRCoder;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Auth;

/// <summary>Settings under <c>TwoFactor</c>.</summary>
public class TwoFactorOptions
{
    /// <summary>Name shown in the authenticator app next to the account.</summary>
    public string Issuer { get; set; } = "Rajex ERP";
    /// <summary>How long the second step of a sign-in may take.</summary>
    public int ChallengeMinutes { get; set; } = 5;
    /// <summary>Wrong codes allowed on one sign-in before the password must be entered again.</summary>
    public int MaxAttemptsPerChallenge { get; set; } = 5;
    /// <summary>Wrong codes in a row (across sign-ins) before the account is locked for Jwt:LockoutMinutes.</summary>
    public int MaxFailedCodes { get; set; } = 10;
    /// <summary>How long a new secret may wait for its confirming code.</summary>
    public int SetupMinutes { get; set; } = 30;
}

/// <summary>Whether the Data Protection keys that encrypt the secrets are kept across restarts (see Program).</summary>
public sealed record TwoFactorKeyStore(bool Persisted, string? Location);

/// <summary>Two-factor secrets cannot be used: the encryption keys are not configured or not readable (HTTP 503).</summary>
public sealed class TwoFactorUnavailableException(string message) : Exception(message);

public record TwoFactorStatus(bool Enabled, DateTimeOffset? EnabledAt, int RecoveryCodesLeft, IReadOnlyList<string> RequiredBy, bool Available, bool SetupPending);
public record TwoFactorSetup(string Secret, string OtpAuthUri, string QrCodeDataUrl);
public record ChallengeIssued(string Token, DateTimeOffset ExpiresAt, TwoFactorChallengeKind Kind);
public enum TwoFactorNeed { None, Verify, Enrol }
public record MemberTwoFactor(Guid UserId, bool Enabled, DateTimeOffset? EnabledAt, int RecoveryCodesLeft);
public record SecurityPolicyView(bool RequireTwoFactor, int MembersWithoutTwoFactor, bool TwoFactorAvailable, DateTimeOffset? UpdatedAt);

/// <summary>
/// Two-factor sign-in with an authenticator app (TOTP). Secrets are encrypted with ASP.NET Core Data Protection and never
/// returned after setup; recovery codes are stored as hashes and work once. Every change is audited.
/// </summary>
public class TwoFactorService(RajexDbContext db, IDataProtectionProvider protection, TwoFactorKeyStore keys, PasswordService passwords,
    AuditWriter audit, SessionService sessions, IOptions<TwoFactorOptions> options, IOptions<JwtOptions> jwt)
{
    public const int RecoveryCodeCount = 10;
    private const string RecoveryAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly IDataProtector _protector = protection.CreateProtector("Rajex.TwoFactor.Secret.v1");
    private TwoFactorOptions O => options.Value;

    // ------------------------------------------------------------------ what a sign-in needs

    /// <summary>Companies (active, where the user is a member) that require two-factor sign-in.</summary>
    public Task<List<string>> RequiredByAsync(Guid userId, CancellationToken ct) =>
        (from g in db.UserCompanyRoles
         join c in db.Companies on g.CompanyId equals c.Id
         join p in db.CompanySecurityPolicies on c.Id equals p.CompanyId
         where g.UserId == userId && c.IsActive && p.RequireTwoFactor
         select c.Name).Distinct().OrderBy(n => n).ToListAsync(ct);

    public async Task<TwoFactorNeed> NeedAsync(Guid userId, CancellationToken ct)
    {
        if (await db.UserTwoFactors.AnyAsync(t => t.UserId == userId && t.EnabledAt != null, ct)) return TwoFactorNeed.Verify;
        return (await RequiredByAsync(userId, ct)).Count > 0 ? TwoFactorNeed.Enrol : TwoFactorNeed.None;
    }

    /// <summary>Adds a challenge for the second step of a sign-in (saved by the caller).</summary>
    public ChallengeIssued CreateChallenge(User user, TwoFactorChallengeKind kind, string? ip, DeviceInfo? device, string? userAgent, bool returnRefreshToken)
    {
        var raw = NewToken();
        var now = DateTimeOffset.UtcNow;
        var c = new TwoFactorChallenge
        {
            UserId = user.Id, TokenHash = AuthService.Hash(raw), Kind = kind, Client = device is null ? SessionClient.Web : SessionClient.Mobile,
            ReturnRefreshToken = returnRefreshToken, UserAgent = Clip(userAgent, 400), InstallationId = device?.InstallationId,
            DeviceName = Clip(device?.DeviceName, 100), Platform = device?.Platform, AppVersion = device?.AppVersion, Ip = ip,
            CreatedAt = now, ExpiresAt = now.AddMinutes(Math.Clamp(O.ChallengeMinutes, 1, 30)),
        };
        db.TwoFactorChallenges.Add(c);
        return new ChallengeIssued(raw, c.ExpiresAt, kind);
    }

    /// <summary>A challenge that can still be answered. Throws <c>auth.challenge_expired</c> otherwise.</summary>
    public async Task<(TwoFactorChallenge Challenge, User User)> OpenChallengeAsync(string token, TwoFactorChallengeKind kind, SessionClient client, CancellationToken ct)
    {
        var hash = AuthService.Hash(token ?? "");
        var now = DateTimeOffset.UtcNow;
        var c = await db.TwoFactorChallenges.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (c is null || c.Kind != kind || c.Client != client || c.CompletedAt is not null || c.ExpiresAt <= now
            || c.FailedAttempts >= Math.Max(1, O.MaxAttemptsPerChallenge))
            throw ChallengeExpired();
        var user = await db.Users.FirstAsync(u => u.Id == c.UserId, ct);
        if (!user.IsActive) throw ChallengeExpired();
        if (user.LockoutEnd > now) throw new ForbiddenException("Account temporarily locked after repeated failed sign-ins. Try again later.");
        return (c, user);
    }

    /// <summary>Marks the challenge used; false if a concurrent request already used it.</summary>
    public async Task<bool> CompleteChallengeAsync(TwoFactorChallenge c, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var n = await db.TwoFactorChallenges.Where(x => x.Id == c.Id && x.CompletedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.CompletedAt, now), ct);
        return n == 1;
    }

    /// <summary>
    /// Checks the second step of a sign-in: an authenticator code or an unused recovery code. A wrong code counts against the
    /// challenge and the account (lock-out after <see cref="TwoFactorOptions.MaxFailedCodes"/> in a row).
    /// </summary>
    public async Task VerifySignInAsync(TwoFactorChallenge challenge, User user, string? code, string? recoveryCode, CancellationToken ct)
    {
        var tf = await db.UserTwoFactors.FirstOrDefaultAsync(t => t.UserId == user.Id && t.EnabledAt != null, ct) ?? throw ChallengeExpired();
        var method = await CheckAsync(tf, code, recoveryCode, ct);
        if (method is null)
        {
            challenge.FailedAttempts++;
            await FailAsync(tf, user, "sign-in", ct);
            throw InvalidCode(challenge.FailedAttempts >= O.MaxAttemptsPerChallenge);
        }
        tf.FailedAttempts = 0;
        audit.Add(null, "auth.two_factor_verified", nameof(User), user.Id, new { method }, user.Id);
    }

    private async Task FailAsync(UserTwoFactor tf, User user, string during, CancellationToken ct)
    {
        tf.FailedAttempts++;
        audit.Add(null, "auth.two_factor_failed", nameof(User), user.Id, new { during }, user.Id);
        if (tf.FailedAttempts >= Math.Max(1, O.MaxFailedCodes))
        {
            var now = DateTimeOffset.UtcNow;
            tf.FailedAttempts = 0;
            user.LockoutEnd = now.AddMinutes(jwt.Value.LockoutMinutes);
            await db.TwoFactorChallenges.Where(x => x.UserId == user.Id && x.CompletedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CompletedAt, now), ct);
            audit.Add(null, "auth.locked_out", nameof(User), user.Id, new { reason = "two-factor codes" }, user.Id);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>"authenticator app" or "recovery code" when the code is right (and consumes it), null otherwise.</summary>
    private async Task<string?> CheckAsync(UserTwoFactor tf, string? code, string? recoveryCode, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(recoveryCode))
        {
            var hash = RecoveryHash(tf.UserId, recoveryCode);
            var now = DateTimeOffset.UtcNow;
            var used = await db.TwoFactorRecoveryCodes.Where(r => r.UserId == tf.UserId && r.CodeHash == hash && r.UsedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.UsedAt, now), ct);
            return used == 1 ? "recovery code" : null;
        }
        return await CheckTotpAsync(tf, code, ct) ? "authenticator app" : null;
    }

    /// <summary>Accepts a code once: the step is recorded with a conditional update, so a replay (even a concurrent one) fails.</summary>
    private async Task<bool> CheckTotpAsync(UserTwoFactor tf, string? code, CancellationToken ct)
    {
        var step = Totp.Match(Unprotect(tf.ProtectedSecret), code, DateTimeOffset.UtcNow, tf.LastUsedStep);
        if (step is null) return false;
        var n = await db.UserTwoFactors.Where(x => x.UserId == tf.UserId && x.LastUsedStep < step.Value)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedStep, step.Value), ct);
        return n == 1;
    }

    // ------------------------------------------------------------------ the user's own settings

    public async Task<TwoFactorStatus> StatusAsync(Guid userId, CancellationToken ct)
    {
        var tf = await db.UserTwoFactors.AsNoTracking().FirstOrDefaultAsync(t => t.UserId == userId, ct);
        var left = await db.TwoFactorRecoveryCodes.CountAsync(r => r.UserId == userId && r.UsedAt == null, ct);
        var pending = tf is { EnabledAt: null } && tf.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-O.SetupMinutes);
        return new TwoFactorStatus(tf?.EnabledAt is not null, tf?.EnabledAt, tf?.EnabledAt is null ? 0 : left, await RequiredByAsync(userId, ct), keys.Persisted, pending);
    }

    /// <summary>Starts setup from the account page: the password is asked again.</summary>
    public async Task<TwoFactorSetup> BeginSetupAsync(Guid userId, string password, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        if (!passwords.Verify(user, password).Valid) throw WrongPassword();
        return await BeginSetupAsync(user, ct);
    }

    /// <summary>A new secret waiting for its confirming code (replaces an unconfirmed one).</summary>
    public async Task<TwoFactorSetup> BeginSetupAsync(User user, CancellationToken ct)
    {
        EnsureAvailable();
        var tf = await db.UserTwoFactors.FirstOrDefaultAsync(t => t.UserId == user.Id, ct);
        if (tf?.EnabledAt is not null) throw new ConflictException("two_factor.already_enabled", "Two-factor sign-in is already on.");
        var secret = Totp.NewSecret();
        if (tf is null) { tf = new UserTwoFactor { UserId = user.Id }; db.UserTwoFactors.Add(tf); }
        tf.ProtectedSecret = Protect(secret);
        tf.CreatedAt = DateTimeOffset.UtcNow;
        tf.LastUsedStep = 0;
        tf.FailedAttempts = 0;
        audit.Add(null, "auth.two_factor_setup_started", nameof(User), user.Id, null, user.Id);
        await db.SaveChangesAsync(ct);
        var uri = Totp.Uri(O.Issuer, user.Email, secret);
        var b32 = Totp.Base32Encode(secret);
        var grouped = string.Join(' ', Enumerable.Range(0, (b32.Length + 3) / 4).Select(i => b32.Substring(i * 4, Math.Min(4, b32.Length - i * 4))));
        return new TwoFactorSetup(grouped, uri, QrDataUrl(uri));
    }

    /// <summary>Confirms setup with a code from the app; returns the recovery codes (shown once).</summary>
    public async Task<List<string>> EnableAsync(User user, string? code, CancellationToken ct, TwoFactorChallenge? during = null)
    {
        var tf = await db.UserTwoFactors.FirstOrDefaultAsync(t => t.UserId == user.Id, ct);
        if (tf?.EnabledAt is not null) throw new ConflictException("two_factor.already_enabled", "Two-factor sign-in is already on.");
        if (tf is null || tf.CreatedAt <= DateTimeOffset.UtcNow.AddMinutes(-O.SetupMinutes))
            throw new BusinessRuleException("two_factor.setup_expired", "Setup has expired. Start again to get a new QR code.");
        if (!await CheckTotpAsync(tf, code, ct))
        {
            if (during is not null) { during.FailedAttempts++; await db.SaveChangesAsync(ct); }
            throw InvalidCode(during is not null && during.FailedAttempts >= O.MaxAttemptsPerChallenge);
        }
        tf.EnabledAt = DateTimeOffset.UtcNow;
        var codes = await ReplaceRecoveryCodesAsync(user.Id, ct);
        audit.Add(null, "auth.two_factor_enabled", nameof(User), user.Id, new { duringSignIn = during is not null }, user.Id);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    /// <summary>Turns two-factor sign-in off: needs the password and a current code (or a recovery code).</summary>
    public async Task DisableAsync(Guid userId, string password, string? code, string? recoveryCode, CancellationToken ct)
    {
        var (user, _) = await ReauthenticateAsync(userId, password, code, recoveryCode, "disable", ct);
        var requiredBy = await RequiredByAsync(userId, ct);
        if (requiredBy.Count > 0)
            throw new BusinessRuleException("two_factor.required_by_company", $"Two-factor sign-in is required by {string.Join(", ", requiredBy)} and cannot be turned off.");
        await RemoveAsync(userId, ct);
        audit.Add(null, "auth.two_factor_disabled", nameof(User), user.Id, null, user.Id);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>New recovery codes (the old ones stop working): needs the password and a current code.</summary>
    public async Task<List<string>> RegenerateRecoveryCodesAsync(Guid userId, string password, string? code, CancellationToken ct)
    {
        var (user, _) = await ReauthenticateAsync(userId, password, code, null, "recovery codes", ct);
        var codes = await ReplaceRecoveryCodesAsync(userId, ct);
        audit.Add(null, "auth.two_factor_recovery_codes_replaced", nameof(User), user.Id, null, user.Id);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    private async Task<(User, UserTwoFactor)> ReauthenticateAsync(Guid userId, string password, string? code, string? recoveryCode, string during, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        var tf = await db.UserTwoFactors.FirstOrDefaultAsync(t => t.UserId == userId && t.EnabledAt != null, ct)
            ?? throw new BusinessRuleException("two_factor.not_enabled", "Two-factor sign-in is not on.");
        if (!passwords.Verify(user, password).Valid) throw WrongPassword();
        if (await CheckAsync(tf, code, recoveryCode, ct) is null)
        {
            await FailAsync(tf, user, during, ct);
            throw InvalidCode(false);
        }
        tf.FailedAttempts = 0;
        return (user, tf);
    }

    private async Task<List<string>> ReplaceRecoveryCodesAsync(Guid userId, CancellationToken ct)
    {
        await db.TwoFactorRecoveryCodes.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var codes = new List<string>();
        for (var i = 0; i < RecoveryCodeCount; i++)
        {
            var chars = Enumerable.Range(0, 10).Select(_ => RecoveryAlphabet[RandomNumberGenerator.GetInt32(RecoveryAlphabet.Length)]).ToArray();
            var code = new string(chars, 0, 5) + "-" + new string(chars, 5, 5);
            codes.Add(code);
            db.TwoFactorRecoveryCodes.Add(new TwoFactorRecoveryCode { UserId = userId, CodeHash = RecoveryHash(userId, code), CreatedAt = now });
        }
        return codes;
    }

    private async Task RemoveAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await db.TwoFactorRecoveryCodes.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserTwoFactors.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await db.TwoFactorChallenges.Where(x => x.UserId == userId && x.CompletedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.CompletedAt, now), ct);
        foreach (var e in db.ChangeTracker.Entries<UserTwoFactor>().Where(e => e.Entity.UserId == userId).ToList()) e.State = EntityState.Detached;
    }

    // ------------------------------------------------------------------ administrators

    public async Task<List<MemberTwoFactor>> MembersAsync(Actor actor, CancellationToken ct)
    {
        actor.Require(Permissions.UsersView);
        var ids = await db.UserCompanyRoles.Where(g => g.CompanyId == actor.CompanyId).Select(g => g.UserId).Distinct().ToListAsync(ct);
        var rows = await db.UserTwoFactors.AsNoTracking().Where(t => ids.Contains(t.UserId) && t.EnabledAt != null)
            .Select(t => new { t.UserId, t.EnabledAt, left = db.TwoFactorRecoveryCodes.Count(r => r.UserId == t.UserId && r.UsedAt == null) })
            .ToDictionaryAsync(x => x.UserId, ct);
        return ids.Select(id => rows.TryGetValue(id, out var r) ? new MemberTwoFactor(id, true, r.EnabledAt, r.left) : new MemberTwoFactor(id, false, null, 0)).ToList();
    }

    /// <summary>
    /// Removes a member's two-factor setup (lost phone and recovery codes) and signs them out everywhere. The administrator
    /// never sees the secret; the member sets up a new one (at the next sign-in when the company requires it).
    /// </summary>
    public async Task ResetAsync(Actor actor, Guid userId, CancellationToken ct)
    {
        actor.Require(Permissions.UsersManage);
        if (!await db.UserCompanyRoles.AnyAsync(g => g.UserId == userId && g.CompanyId == actor.CompanyId, ct))
            throw new NotFoundException("User not found in this company.");
        if (userId == actor.UserId)
            throw new BusinessRuleException("two_factor.self_reset", "You cannot reset your own two-factor sign-in. Turn it off from your account page, or ask another administrator.");
        if (!await db.UserTwoFactors.AnyAsync(t => t.UserId == userId, ct))
            throw new BusinessRuleException("two_factor.not_enabled", "This user has not set up two-factor sign-in.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RemoveAsync(userId, ct);
        var n = await sessions.RevokeAllAsync(userId, null, "two-factor reset", ct);
        audit.Add(actor.CompanyId, "user.two_factor_reset", nameof(User), userId, new { sessions = n });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<SecurityPolicyView> PolicyAsync(Actor actor, CancellationToken ct)
    {
        actor.Require(Permissions.CompanyView);
        var p = await db.CompanySecurityPolicies.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId, ct);
        var without = await MembersWithoutTwoFactor(actor.CompanyId).CountAsync(ct);
        return new SecurityPolicyView(p?.RequireTwoFactor ?? false, without, keys.Persisted, p?.UpdatedAt);
    }

    private IQueryable<Guid> MembersWithoutTwoFactor(Guid companyId) =>
        db.UserCompanyRoles.Where(g => g.CompanyId == companyId).Select(g => g.UserId).Distinct()
            .Where(id => !db.UserTwoFactors.Any(t => t.UserId == id && t.EnabledAt != null));

    /// <summary>
    /// Turns the company's "two-factor for everyone" rule on or off. Turning it on needs the administrator's own two-factor
    /// sign-in, and signs out members who do not have it yet (they set it up at their next sign-in).
    /// </summary>
    public async Task<SecurityPolicyView> SetPolicyAsync(Actor actor, bool requireTwoFactor, CancellationToken ct)
    {
        actor.Require(Permissions.CompanyManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var p = await db.CompanySecurityPolicies.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId, ct);
        var before = p?.RequireTwoFactor ?? false;
        var signedOut = 0;
        if (requireTwoFactor && !before)
        {
            EnsureAvailable();
            if (!await db.UserTwoFactors.AnyAsync(t => t.UserId == actor.UserId && t.EnabledAt != null, ct))
                throw new BusinessRuleException("two_factor.enable_own_first", "Turn on two-factor sign-in for your own account first (Your account → Two-factor sign-in).");
            var ids = await MembersWithoutTwoFactor(actor.CompanyId).ToListAsync(ct);
            signedOut = await sessions.RevokeAsync(db.UserSessions.Where(s => ids.Contains(s.UserId)), "two-factor required", ct);
        }
        if (p is null) { p = new CompanySecurityPolicy { CompanyId = actor.CompanyId }; db.CompanySecurityPolicies.Add(p); }
        p.RequireTwoFactor = requireTwoFactor;
        p.UpdatedAt = DateTimeOffset.UtcNow;
        p.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "company.security_policy_changed", nameof(CompanySecurityPolicy), actor.CompanyId,
            new { before = new { requireTwoFactor = before }, after = new { requireTwoFactor }, sessionsEnded = signedOut });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await PolicyAsync(actor, ct);
    }

    // ------------------------------------------------------------------ helpers

    private void EnsureAvailable()
    {
        if (!keys.Persisted)
            throw new TwoFactorUnavailableException("Two-factor sign-in is not available: the server has no persistent key store (DataProtection__KeysPath). Ask your administrator.");
    }

    private string Protect(byte[] secret) => _protector.Protect(Convert.ToBase64String(secret));

    private byte[] Unprotect(string stored)
    {
        try { return Convert.FromBase64String(_protector.Unprotect(stored)); }
        catch (CryptographicException)
        {
            throw new TwoFactorUnavailableException("Two-factor codes cannot be checked: the server's encryption keys have changed or are missing. An administrator can reset your two-factor sign-in.");
        }
    }

    private static string QrDataUrl(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var svg = new SvgQRCode(data).GetGraphic(6);
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }

    public static string NormalizeRecovery(string code) => new(code.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string RecoveryHash(Guid userId, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:N}:{NormalizeRecovery(code)}")));

    private static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static string? Clip(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    public static BusinessRuleException ChallengeExpired() =>
        new("auth.challenge_expired", "This sign-in has expired or was already used. Enter your password again.");

    private static BusinessRuleException InvalidCode(bool exhausted) => exhausted
        ? new("auth.challenge_expired", "Too many wrong codes. Enter your password again.")
        : new("auth.invalid_code", "That code is not right. Check the time on your phone and try the newest code.");

    private static BusinessRuleException WrongPassword() => new("password.current_invalid", "Current password is incorrect.");
}
