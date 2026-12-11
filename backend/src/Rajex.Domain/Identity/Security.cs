namespace Rajex.Domain.Identity;

/// <summary>
/// A password reset link sent by e-mail. Only the SHA-256 hash of the random token is stored; the token works once and
/// only until <see cref="ExpiresAt"/>. A newer request for the same account ends older unused tokens.
/// </summary>
public class PasswordResetToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>When the token was used or ended (see <see cref="EndedReason"/>).</summary>
    public DateTimeOffset? UsedAt { get; set; }
    /// <summary>"used", "superseded" or "password changed".</summary>
    public string? EndedReason { get; set; }
    public string? RequestedIp { get; set; }
    /// <summary>The queued e-mail that carries the link.</summary>
    public Guid? EmailMessageId { get; set; }
}

/// <summary>
/// A user's authenticator-app (TOTP, RFC 6238) secret. Encrypted at rest with ASP.NET Core Data Protection; never shown again
/// after enrolment and never to administrators. A row without <see cref="EnabledAt"/> is an enrolment not yet confirmed.
/// </summary>
public class UserTwoFactor
{
    public Guid UserId { get; set; }
    public string ProtectedSecret { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EnabledAt { get; set; }
    /// <summary>Time step (Unix time / 30 s) of the last accepted code: a code of this step or older is refused (no replay).</summary>
    public long LastUsedStep { get; set; }
    /// <summary>Wrong codes since the last correct one; reaching the limit locks the account for a while.</summary>
    public int FailedAttempts { get; set; }
}

/// <summary>A one-time recovery code (stored as a hash), for signing in without the authenticator app.</summary>
public class TwoFactorRecoveryCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

public enum TwoFactorChallengeKind { Verify, Enrol }

/// <summary>
/// The short-lived second step of a sign-in: the password was right, and the client must now give a code (Verify) or set up
/// two-factor sign-in because a company requires it (Enrol). Only the hash of the challenge token is stored; it works once.
/// </summary>
public class TwoFactorChallenge
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public TwoFactorChallengeKind Kind { get; set; }
    public SessionClient Client { get; set; }
    /// <summary>The web client asked for the refresh token in the body too.</summary>
    public bool ReturnRefreshToken { get; set; }
    public string? UserAgent { get; set; }
    public string? InstallationId { get; set; }
    public string? DeviceName { get; set; }
    public string? Platform { get; set; }
    public string? AppVersion { get; set; }
    public string? Ip { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int FailedAttempts { get; set; }
}

/// <summary>Company-wide sign-in rules.</summary>
public class CompanySecurityPolicy
{
    public Guid CompanyId { get; set; }
    /// <summary>Every member must use two-factor sign-in; members without it set it up right after their password.</summary>
    public bool RequireTwoFactor { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}
