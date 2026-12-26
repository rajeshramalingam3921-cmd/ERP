using System.Net;
using System.Net.Sockets;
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

    /// <summary>The caller's address, for the audit log and the session list.</summary>
    public static string? ClientIp(this HttpContext ctx) => Address(ctx)?.ToString();

    /// <summary>
    /// What the limits per caller count by: the address, or for IPv6 its network (/64). Every IPv6 line gets at least one such
    /// network, so counting single addresses would let a caller take a new one for each attempt.
    /// </summary>
    public static string CallerKey(this HttpContext ctx)
    {
        if (Address(ctx) is not { } ip) return "unknown";
        if (ip.AddressFamily != AddressFamily.InterNetworkV6) return ip.ToString();
        var network = ip.GetAddressBytes();
        Array.Clear(network, 8, 8);
        return $"{new IPAddress(network)}/64";
    }

    // An IPv4 caller on a socket that takes both kinds arrives as ::ffff:a.b.c.d.
    private static IPAddress? Address(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is { IsIPv4MappedToIPv6: true } mapped ? mapped.MapToIPv4() : ctx.Connection.RemoteIpAddress;
}

public class HttpCurrentUserAccessor(IHttpContextAccessor accessor) : ICurrentUserAccessor
{
    public Guid? UserId => accessor.HttpContext?.User.UserId();
    public string? CorrelationId => accessor.HttpContext?.Items[HttpContextExtensions.CorrelationKey] as string;
    public string? IpAddress => accessor.HttpContext?.ClientIp();
}
