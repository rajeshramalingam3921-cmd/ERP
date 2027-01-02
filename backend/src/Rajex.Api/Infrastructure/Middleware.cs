using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Localization;

namespace Rajex.Api.Infrastructure;

public partial class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string Header = "X-Correlation-Id";
    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")] private static partial Regex Valid();

    public async Task Invoke(HttpContext ctx)
    {
        var incoming = ctx.Request.Headers[Header].ToString();
        var id = Valid().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");
        ctx.Items[HttpContextExtensions.CorrelationKey] = id;
        ctx.Response.Headers[Header] = id;
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
            await next(ctx);
    }
}

public class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task Invoke(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        if (!ctx.Request.Path.StartsWithSegments("/swagger"))
            h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        if (ctx.Request.Path.StartsWithSegments("/api")) h["Cache-Control"] = "no-store";
        return next(ctx);
    }
}

/// <summary>
/// The language the caller asks for (Accept-Language). The web app sends the user's own choice, or "*" when they have none and the
/// company's default applies. Anything else, and a caller that sends nothing, is answered in English.
/// </summary>
public class LanguageMiddleware(RequestDelegate next)
{
    public async Task Invoke(HttpContext ctx)
    {
        ReplyLanguage.Begin(Preferred(ctx.Request.GetTypedHeaders().AcceptLanguage));
        CompanyClock.Begin();
        await next(ctx);
    }

    internal static string? Preferred(IEnumerable<Microsoft.Net.Http.Headers.StringWithQualityHeaderValue> accepted)
    {
        foreach (var l in accepted.OrderByDescending(x => x.Quality ?? 1))
        {
            if (l.Value == "*") return null;
            var code = l.Value.ToString().Split('-')[0].ToLowerInvariant();
            if (ServerText.Languages.Contains(code)) return code;
        }
        return ServerText.English;
    }
}

/// <summary>Maps domain and database exceptions to RFC 7807 problem responses. Internal details are never returned.</summary>
public class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public async Task Invoke(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            var (status, code, title) = Map(ex);
            if (status >= 500) logger.LogError(ex, "Unhandled error");
            else logger.LogInformation("Request failed with {Status} {Code}: {Message}", status, code, ex.Message);

            var problem = new ProblemDetails { Status = status, Title = ServerText.ForReader(title) };
            problem.Extensions["code"] = code;
            problem.Extensions["correlationId"] = ctx.Items[HttpContextExtensions.CorrelationKey];
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
        }
    }

    private static (int, string, string) Map(Exception ex) => ex switch
    {
        BusinessRuleException b => (422, b.Code, b.Message),
        Rajex.Infrastructure.Services.Tax.GstPortalException g => (g.Code == Rajex.Infrastructure.Services.Tax.UnconfiguredGstPortalProvider.NotConfiguredCode ? 503
            : g.Rejected ? 422 : 502, g.Code, g.Message),
        Rajex.Infrastructure.Services.Banking.BankingProviderException bp => (bp.Code == Rajex.Infrastructure.Services.Banking.UnconfiguredBankingProvider.NotConfiguredCode ? 503 : 502,
            bp.Code, bp.Message),
        Rajex.Infrastructure.Services.Assistant.AiProviderException ai => (502, ai.Code, ai.Message),
        NotFoundException n => (404, "not_found", n.Message),
        UnauthorizedAccessException u => (401, "unauthorized", u.Message),
        Rajex.Api.Auth.UpdateRequiredException up => (426, "app.update_required", up.Message),
        Rajex.Api.Auth.TwoFactorUnavailableException tf => (503, "two_factor.unavailable", tf.Message),
        ForbiddenException f => (403, "forbidden", f.Message),
        ConflictException c => (409, c.Code, c.Message),
        DbUpdateConcurrencyException => (409, "concurrency", "The record was changed by someone else. Reload and try again."),
        DbUpdateException { InnerException: PostgresException pg } => MapPg(pg),
        PostgresException pg => MapPg(pg),
        Rajex.Infrastructure.Services.Attachments.StorageNotConfiguredException => (503, "storage.not_configured", "File storage is not configured on this server, so attachments are unavailable."),
        Rajex.Infrastructure.Services.Attachments.StorageUnavailableException => (503, "storage.unavailable", "The file storage of this server refused the request or did not answer. An administrator should check its settings."),
        BadHttpRequestException { StatusCode: 413 } => (413, "attachment.too_large", "The upload is larger than the server accepts."),
        BadHttpRequestException => (400, "bad_request", "The request was malformed."),
        OperationCanceledException => (499, "cancelled", "The request was cancelled."),
        _ => (500, "server_error", "An unexpected error occurred."),
    };

    private static (int, string, string) MapPg(PostgresException pg) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation => (409, "duplicate", "A record with the same unique value already exists."),
        PostgresErrorCodes.ForeignKeyViolation => (422, "reference", "The record is referenced by, or refers to, data that does not allow this change."),
        PostgresErrorCodes.CheckViolation => (422, "constraint", "The data violates an integrity rule."),
        PostgresErrorCodes.RaiseException when pg.MessageText.StartsWith("ledger_integrity") => (422, "ledger_integrity", $"The books are protected against this change: {pg.MessageText["ledger_integrity: ".Length..]}."),
        _ => (500, "database_error", "A database error occurred."),
    };
}
