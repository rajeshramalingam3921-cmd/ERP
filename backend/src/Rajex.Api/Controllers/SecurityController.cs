using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Rajex.Api.Auth;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>The signed-in user's own two-factor sign-in (authenticator app and recovery codes).</summary>
[ApiController, Authorize]
[Route("api/v1/auth/2fa")]
public class TwoFactorController(TwoFactorService twoFactor, RajexDbContext db) : ControllerBase
{
    private Guid UserId => User.UserId()!.Value;

    [HttpGet]
    public Task<TwoFactorStatus> Status(CancellationToken ct) => twoFactor.StatusAsync(UserId, ct);

    /// <summary>Starts setup: the password is asked again. Returns the secret, the otpauth URI and a QR code (generated here).</summary>
    [HttpPost("setup"), EnableRateLimiting("auth")]
    public Task<TwoFactorSetup> Setup(TwoFactorSetupRequest req, CancellationToken ct) => twoFactor.BeginSetupAsync(UserId, req.Password, ct);

    /// <summary>Confirms setup with a code from the app. Returns the ten recovery codes; they are not shown again.</summary>
    [HttpPost("enable"), EnableRateLimiting("auth")]
    public async Task<RecoveryCodesResponse> Enable(TwoFactorEnableRequest req, CancellationToken ct)
    {
        var user = await db.Users.FindAsync([UserId], ct) ?? throw new UnauthorizedAccessException();
        return new RecoveryCodesResponse(await twoFactor.EnableAsync(user, req.Code, ct));
    }

    [HttpPost("disable"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Disable(TwoFactorDisableRequest req, CancellationToken ct)
    {
        await twoFactor.DisableAsync(UserId, req.Password, req.Code, req.RecoveryCode, ct);
        return NoContent();
    }

    [HttpPost("recovery-codes"), EnableRateLimiting("auth")]
    public async Task<RecoveryCodesResponse> RecoveryCodes(TwoFactorRecoveryCodesRequest req, CancellationToken ct) =>
        new(await twoFactor.RegenerateRecoveryCodesAsync(UserId, req.Password, req.Code, ct));
}

/// <summary>"Forgot password". Both calls answer without revealing whether an address has an account.</summary>
[ApiController, AllowAnonymous]
[Route("api/v1/auth/password-reset")]
public class PasswordResetController(PasswordResetService resets) : ControllerBase
{
    /// <summary>Always 202 with the same message; an e-mail is queued only for an active account (and within the hourly limit).</summary>
    [HttpPost("request"), EnableRateLimiting("password-reset")]
    public async Task<IActionResult> RequestReset(PasswordResetRequestBody req, CancellationToken ct) =>
        Accepted(await resets.RequestAsync(req.Email, HttpContext.ClientIp(), ct));

    [HttpPost("confirm"), EnableRateLimiting("auth")]
    public async Task<IActionResult> Confirm(PasswordResetConfirmBody req, CancellationToken ct)
    {
        await resets.ConfirmAsync(req.Token, req.NewPassword, ct);
        return NoContent();
    }
}

/// <summary>Company administrators: members' two-factor status and reset, and the company's sign-in rules.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class CompanySecurityController(TwoFactorService twoFactor) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("users/two-factor")]
    public Task<List<MemberTwoFactor>> Members(Guid companyId, CancellationToken ct) => twoFactor.MembersAsync(Actor, ct);

    /// <summary>Removes a member's authenticator and recovery codes and signs them out everywhere (audited). The secret is never shown.</summary>
    [HttpPost("users/{userId:guid}/two-factor/reset")]
    public async Task<IActionResult> Reset(Guid companyId, Guid userId, CancellationToken ct)
    {
        await twoFactor.ResetAsync(Actor, userId, ct);
        return NoContent();
    }

    [HttpGet("security-policy")]
    public Task<SecurityPolicyView> Policy(Guid companyId, CancellationToken ct) => twoFactor.PolicyAsync(Actor, ct);

    [HttpPut("security-policy")]
    public Task<SecurityPolicyView> SetPolicy(Guid companyId, SecurityPolicyBody b, CancellationToken ct) => twoFactor.SetPolicyAsync(Actor, b.RequireTwoFactor, ct);
}
