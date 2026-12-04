using System.Security.Claims;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Infrastructure;

public static class HttpContextExtensions
{
    public const string ActorKey = "rajex.actor";
    public const string CorrelationKey = "rajex.correlation";

    public static Guid? UserId(this ClaimsPrincipal p) =>
        Guid.TryParse(p.FindFirstValue("sub") ?? p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public static Actor GetActor(this HttpContext ctx) =>
        ctx.Items[ActorKey] as Actor ?? throw new InvalidOperationException("Endpoint is missing [CompanyAccess].");

    public static string? ClientIp(this HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString();
}

public class HttpCurrentUserAccessor(IHttpContextAccessor accessor) : ICurrentUserAccessor
{
    public Guid? UserId => accessor.HttpContext?.User.UserId();
    public string? CorrelationId => accessor.HttpContext?.Items[HttpContextExtensions.CorrelationKey] as string;
    public string? IpAddress => accessor.HttpContext?.ClientIp();
}
