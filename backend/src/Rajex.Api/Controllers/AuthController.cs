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
public class AuthController(AuthService auth, RajexDbContext db, PermissionService permissions, IWebHostEnvironment env) : ControllerBase
{
    public const string RefreshCookie = "rajex_rt";

    [HttpPost("login"), AllowAnonymous, EnableRateLimiting("auth")]
    public async Task<AuthResponse> Login(LoginRequest req, CancellationToken ct)
    {
        var pair = await auth.LoginAsync(req.Email, req.Password, HttpContext.ClientIp(), ct);
        SetCookie(pair);
        return ToResponse(pair, req.ReturnRefreshToken);
    }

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
