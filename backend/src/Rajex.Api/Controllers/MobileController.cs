using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Rajex.Api.Auth;
using Rajex.Api.Contracts;

namespace Rajex.Api.Controllers;

/// <summary>Settings the mobile app reads before signing in (e.g. to ask the user to update).</summary>
[ApiController, AllowAnonymous]
[Route("api/v1/mobile")]
public class MobileController(IOptions<MobileOptions> mobile, IOptions<JwtOptions> jwt) : ControllerBase
{
    [HttpGet("config")]
    public MobileConfigResponse Config() => new(string.IsNullOrWhiteSpace(mobile.Value.MinimumAppVersion) ? null : mobile.Value.MinimumAppVersion.Trim(),
        jwt.Value.AccessTokenMinutes, jwt.Value.MobileSessionDays, DateTimeOffset.UtcNow,
        mobile.Value.RequireAppLock, Math.Clamp(mobile.Value.AppLockMinutes, 1, 60), mobile.Value.AllowScreenshots);
}
