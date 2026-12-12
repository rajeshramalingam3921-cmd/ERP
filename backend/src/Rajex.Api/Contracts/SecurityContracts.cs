using System.ComponentModel.DataAnnotations;

namespace Rajex.Api.Contracts;

/// <summary>
/// Answer to a sign-in whose password was right when two-factor sign-in applies: no tokens yet. The client sends a code with
/// the challenge token (<c>auth/2fa/verify</c>, or <c>auth/mobile/2fa/verify</c> for the app), or, when
/// <see cref="EnrolmentRequired"/>, sets up an authenticator app first (<c>auth/2fa/enrol/*</c>, web only).
/// </summary>
public record TwoFactorChallengeResponse(bool TwoFactorRequired, bool EnrolmentRequired, string ChallengeToken, DateTimeOffset ChallengeExpiresAt);

public record TwoFactorVerifyRequest([Required, MaxLength(100)] string ChallengeToken, [MaxLength(12)] string? Code, [MaxLength(20)] string? RecoveryCode);
public record TwoFactorChallengeRequest([Required, MaxLength(100)] string ChallengeToken);
public record TwoFactorEnrolConfirmRequest([Required, MaxLength(100)] string ChallengeToken, [Required, MaxLength(12)] string Code);
public record TwoFactorEnrolResponse(IReadOnlyList<string> RecoveryCodes, AuthResponse Auth);

public record TwoFactorSetupRequest([Required, MaxLength(128)] string Password);
public record TwoFactorEnableRequest([Required, MaxLength(12)] string Code);
public record TwoFactorDisableRequest([Required, MaxLength(128)] string Password, [MaxLength(12)] string? Code, [MaxLength(20)] string? RecoveryCode);
public record TwoFactorRecoveryCodesRequest([Required, MaxLength(128)] string Password, [Required, MaxLength(12)] string Code);
public record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

public record PasswordResetRequestBody([Required, EmailAddress, MaxLength(254)] string Email);
public record PasswordResetConfirmBody([Required, MaxLength(100)] string Token, [Required, MaxLength(128)] string NewPassword);

public record SecurityPolicyBody(bool RequireTwoFactor);
