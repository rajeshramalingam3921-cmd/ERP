using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Rajex.Api.Auth;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class AuthController(AuthService auth, SessionService sessions, RajexDbContext db, PermissionService permissions, IWebHostEnvironment env) : ControllerBase
{
    public const string RefreshCookie = "rajex_rt";

    /// <summary>Returns tokens, or a <see cref="TwoFactorChallengeResponse"/> when the account uses two-factor sign-in.</summary>
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<object> Login(LoginRequest req, CancellationToken ct)
    {
        var r = await auth.LoginAsync(req.Email, req.Password, HttpContext.ClientIp(), ct, userAgent: Request.Headers.UserAgent.ToString(), returnRefreshToken: req.ReturnRefreshToken);
        if (r.Challenge is { } c) return Challenge(c);
        SetCookie(r.Tokens!);
        return ToResponse(r.Tokens!, req.ReturnRefreshToken);
    }

    /// <summary>Second step of a browser sign-in: a code from the authenticator app or a recovery code.</summary>
    [HttpPost("2fa/verify"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<AuthResponse> VerifyTwoFactor(TwoFactorVerifyRequest req, CancellationToken ct)
    {
        var (pair, returnRefresh) = await auth.CompleteTwoFactorAsync(req.ChallengeToken, req.Code, req.RecoveryCode, HttpContext.ClientIp(), Rajex.Domain.Identity.SessionClient.Web, ct);
        SetCookie(pair);
        return ToResponse(pair, returnRefresh);
    }

    /// <summary>Second step of an app sign-in.</summary>
    [HttpPost("mobile/2fa/verify"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<MobileAuthResponse> MobileVerifyTwoFactor(TwoFactorVerifyRequest req, CancellationToken ct) =>
        ToMobile((await auth.CompleteTwoFactorAsync(req.ChallengeToken, req.Code, req.RecoveryCode, HttpContext.ClientIp(), Rajex.Domain.Identity.SessionClient.Mobile, ct)).Tokens);

    /// <summary>A company requires two-factor sign-in and the user has none: a new secret and QR code for the authenticator app.</summary>
    [HttpPost("2fa/enrol/start"), AllowAnonymous, EnableRateLimiting("auth")]
    public Task<TwoFactorSetup> StartEnrolment(TwoFactorChallengeRequest req, CancellationToken ct) => auth.BeginEnrolmentAsync(req.ChallengeToken, ct);

    /// <summary>Confirms the forced setup with a code; returns the recovery codes (shown once) and signs the user in.</summary>
    [HttpPost("2fa/enrol/confirm"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<TwoFactorEnrolResponse> ConfirmEnrolment(TwoFactorEnrolConfirmRequest req, CancellationToken ct)
    {
        var (pair, codes, returnRefresh) = await auth.CompleteEnrolmentAsync(req.ChallengeToken, req.Code, HttpContext.ClientIp(), ct);
        SetCookie(pair);
        return new TwoFactorEnrolResponse(codes, ToResponse(pair, returnRefresh));
    }

    private static TwoFactorChallengeResponse Challenge(ChallengeIssued c) =>
        new(c.Kind == Rajex.Domain.Identity.TwoFactorChallengeKind.Verify, c.Kind == Rajex.Domain.Identity.TwoFactorChallengeKind.Enrol, c.Token, c.ExpiresAt);

    /// <summary>
    /// Sign-in for the mobile app: tokens are returned in the body only (no cookie) and the session is named after the device.
    /// Signing in again on the same installation replaces its previous session.
    /// </summary>
    [HttpPost("mobile/login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<object> MobileLogin(MobileLoginRequest req, CancellationToken ct)
    {
        var d = req.Device;
        var r = await auth.LoginAsync(req.Email, req.Password, HttpContext.ClientIp(), ct, new DeviceInfo(d.InstallationId, d.DeviceName, d.Platform, d.AppVersion));
        return r.Challenge is { } c ? Challenge(c) : ToMobile(r.Tokens!);
    }

    [HttpPost("mobile/refresh"), AllowAnonymous, EnableRateLimiting("refresh")]
    public async Task<MobileAuthResponse> MobileRefresh(MobileRefreshRequest req, CancellationToken ct) =>
        ToMobile(await auth.RefreshAsync(req.RefreshToken, HttpContext.ClientIp(), ct, req.AppVersion));

    /// <summary>The caller's signed-in browsers and devices.</summary>
    [HttpGet("sessions"), Authorize]
    public Task<List<SessionView>> Sessions(CancellationToken ct) => sessions.ListAsync(User.UserId()!.Value, CurrentSession, ct);

    [HttpDelete("sessions/{sessionId:guid}"), Authorize]
    public async Task<IActionResult> EndSession(Guid sessionId, CancellationToken ct)
    {
        await sessions.RevokeOwnAsync(User.UserId()!.Value, sessionId, ct);
        if (sessionId == CurrentSession) Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));
        return NoContent();
    }

    /// <summary>Signs out every other browser and device, keeping the one making the request.</summary>
    [HttpPost("sessions/revoke-others"), Authorize]
    public async Task<object> EndOtherSessions(CancellationToken ct)
    {
        var uid = User.UserId()!.Value;
        var n = await sessions.RevokeAllAsync(uid, CurrentSession, "revoked by user", ct);
        HttpContext.RequestServices.GetRequiredService<AuditWriter>().Add(null, "auth.sessions_revoked", nameof(Rajex.Domain.Identity.User), uid, new { sessions = n }, uid);
        await db.SaveChangesAsync(ct);
        return new { revoked = n };
    }

    private Guid? CurrentSession => Guid.TryParse(User.FindFirst("sid")?.Value, out var g) ? g : null;

    private static MobileAuthResponse ToMobile(TokenPair p) =>
        new(p.AccessToken, p.AccessTokenExpiresAt, p.RefreshToken, p.RefreshTokenExpiresAt, p.SessionId, new UserInfo(p.User.Id, p.User.Email, p.User.FullName, p.User.IsSystemAdmin));

    /// <summary>Web clients use the httpOnly cookie; mobile clients send the token in the body.</summary>
    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting("refresh")]
    public async Task<AuthResponse> Refresh(RefreshRequest? req, CancellationToken ct)
    {
        var fromBody = !string.IsNullOrEmpty(req?.RefreshToken);
        var token = fromBody ? req!.RefreshToken! : Request.Cookies[RefreshCookie];
        if (string.IsNullOrEmpty(token)) throw new UnauthorizedAccessException("Session expired. Please sign in again.");
        var pair = await auth.RefreshAsync(token, HttpContext.ClientIp(), ct);
        if (!fromBody) SetCookie(pair);
        return ToResponse(pair, fromBody);
    }

    [HttpPost("logout"), AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshRequest? req, CancellationToken ct)
    {
        await auth.LogoutAsync(req?.RefreshToken ?? Request.Cookies[RefreshCookie], ct);
        Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));
        return NoContent();
    }

    [HttpGet("me"), Authorize]
    public async Task<MeResponse> Me(CancellationToken ct)
    {
        var uid = User.UserId()!.Value;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid && u.IsActive, ct)
            ?? throw new UnauthorizedAccessException("Account is inactive.");
        var companies = await (from g in db.UserCompanyRoles join c in db.Companies on g.CompanyId equals c.Id
                               where g.UserId == uid && c.IsActive select new { c.Id, c.Code, c.Name }).Distinct().OrderBy(c => c.Name).ToListAsync(ct);
        var list = new List<CompanyMembership>();
        foreach (var c in companies)
        {
            var actor = await permissions.ResolveAsync(uid, c.Id, ct);
            if (actor is not null) list.Add(new CompanyMembership(c.Id, c.Code, c.Name, actor.Permissions.Order().ToList(), actor.BranchScope is null));
        }
        return new MeResponse(new UserInfo(user.Id, user.Email, user.FullName, user.IsSystemAdmin), list);
    }

    [HttpPost("change-password"), Authorize, EnableRateLimiting("auth")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(User.UserId()!.Value, req.CurrentPassword, req.NewPassword, ct);
        Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));
        return NoContent();
    }

    private static AuthResponse ToResponse(TokenPair p, bool includeRefresh) =>
        new(p.AccessToken, p.AccessTokenExpiresAt, new UserInfo(p.User.Id, p.User.Email, p.User.FullName, p.User.IsSystemAdmin), includeRefresh ? p.RefreshToken : null);

    private void SetCookie(TokenPair p) => Response.Cookies.Append(RefreshCookie, p.RefreshToken, CookieOptions(p.RefreshTokenExpiresAt));

    private CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true, Secure = !env.IsDevelopment() || Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/v1/auth", Expires = expires,
    };
}
