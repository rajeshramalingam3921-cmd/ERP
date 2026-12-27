using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Rajex.Api.Auth;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

var connectionString = config.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings__Default is not configured.");

// ---------- JWT signing key: required outside Development ----------
var jwt = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.SigningKey))
{
    if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
        throw new InvalidOperationException("Jwt__SigningKey must be configured (at least 32 bytes).");
    jwt.SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)); // ephemeral dev key
}
if (Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32) throw new InvalidOperationException("Jwt__SigningKey must be at least 32 bytes.");
builder.Services.Configure<JwtOptions>(o =>
{
    o.Issuer = jwt.Issuer; o.Audience = jwt.Audience; o.SigningKey = jwt.SigningKey; o.AccessTokenMinutes = jwt.AccessTokenMinutes;
    o.RefreshTokenDays = jwt.RefreshTokenDays; o.MaxFailedLogins = jwt.MaxFailedLogins; o.LockoutMinutes = jwt.LockoutMinutes;
    o.RefreshReuseGraceSeconds = Math.Clamp(jwt.RefreshReuseGraceSeconds, 0, 120);
    // Session settings are read when first used (not at startup) so they follow configuration added by the host.
    var j = config.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
    o.MobileRefreshTokenDays = Math.Clamp(j.MobileRefreshTokenDays, 1, 365);
    o.WebSessionDays = Math.Clamp(j.WebSessionDays, 1, 365);
    o.MobileSessionDays = Math.Clamp(j.MobileSessionDays, 1, 365);
    o.MaxSessionsPerUser = Math.Clamp(j.MaxSessionsPerUser, 0, 1000);
});
builder.Services.Configure<MobileOptions>(config.GetSection("Mobile"));

builder.Services.AddRajexInfrastructure(connectionString);
builder.Services.AddRajexMonitoring(config);
// Logging:Format=json writes one JSON object per line (with the correlation-id scope) for log collectors.
if (string.Equals(config["Logging:Format"], "json", StringComparison.OrdinalIgnoreCase))
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(o => { o.IncludeScopes = true; o.UseUtcTimestamp = true; o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ"; });
}
builder.Services.Configure<Rajex.Infrastructure.Services.Notifications.NotificationOptions>(config.GetSection("Notifications"));
builder.Services.Configure<Rajex.Infrastructure.Services.Admin.BackupOptions>(config.GetSection("Backup"));
var smtp = config.GetSection("Email:Smtp").Get<Rajex.Infrastructure.Services.Notifications.SmtpOptions>() ?? new();
smtp.Validate();
if (smtp.IsSet)
    builder.Services.AddSingleton<Rajex.Infrastructure.Services.Notifications.IEmailSender>(new Rajex.Infrastructure.Services.Notifications.SmtpEmailSender(smtp));
if (config.GetValue("Notifications:WorkerEnabled", true)) builder.Services.AddHostedService<NotificationWorker>();
builder.Services.Configure<Rajex.Infrastructure.Services.Attachments.AttachmentOptions>(config.GetSection("Attachments"));
var attachmentMax = config.GetValue("Attachments:MaxBytes", 10L * 1024 * 1024);
if (attachmentMax < 1024 || attachmentMax > Rajex.Api.Controllers.AttachmentsController.BodyCeiling - 1024 * 1024)
    throw new InvalidOperationException("Attachments__MaxBytes must be between 1 KB and 31 MB.");
// Attachments & DMS: a local directory, or with Storage:Provider=S3 an S3-compatible object store. What was saved before such a change is
// still read from the directory.
var storagePath = config["Storage:LocalPath"];
if (string.IsNullOrWhiteSpace(storagePath) && (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")))
    storagePath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "attachments");
var directory = string.IsNullOrWhiteSpace(storagePath) ? null : new Rajex.Infrastructure.Services.Attachments.LocalFileStorage(storagePath);
Rajex.Infrastructure.Services.Attachments.IFileStorage? files = directory;
if (config["Storage:Provider"]?.Trim().ToLowerInvariant() is not (null or "" or "local" or "s3")) throw new InvalidOperationException("Storage:Provider must be Local or S3.");
if (string.Equals(config["Storage:Provider"]?.Trim(), "S3", StringComparison.OrdinalIgnoreCase))
{
    var s3 = config.GetSection(Rajex.Infrastructure.Services.Attachments.S3StorageOptions.Section).Get<Rajex.Infrastructure.Services.Attachments.S3StorageOptions>() ?? new();
    s3.Validate();
    files = new Rajex.Infrastructure.Services.Attachments.S3FileStorage(s3);
    if (directory is not null) files = new Rajex.Infrastructure.Services.Attachments.FileStorageWithOlderFiles(files, directory);
}
if (files is not null) builder.Services.AddSingleton(files);
// Optional AI provider (Gemini or OpenAI-compatible) for free-form business questions and PDF/image invoice OCR.
builder.Services.Configure<Rajex.Infrastructure.Services.Assistant.AiOptions>(config.GetSection(Rajex.Infrastructure.Services.Assistant.AiOptions.Section));
var aiOpt = config.GetSection(Rajex.Infrastructure.Services.Assistant.AiOptions.Section).Get<Rajex.Infrastructure.Services.Assistant.AiOptions>() ?? new();
aiOpt.Validate();
if (aiOpt.IsProvider("Gemini"))
    builder.Services.AddSingleton<Rajex.Infrastructure.Services.Assistant.IAiProvider, Rajex.Infrastructure.Services.Assistant.GeminiAiProvider>();
else if (aiOpt.IsProvider("OpenAi"))
    builder.Services.AddSingleton<Rajex.Infrastructure.Services.Assistant.IAiProvider, Rajex.Infrastructure.Services.Assistant.OpenAiCompatibleAiProvider>();
// Optional GST GSP HTTP provider for live Indian e-Invoice / e-Way Bill registration.
builder.Services.Configure<Rajex.Infrastructure.Services.Tax.GstPortalOptions>(config.GetSection(Rajex.Infrastructure.Services.Tax.GstPortalOptions.Section));
var gstOpt = config.GetSection(Rajex.Infrastructure.Services.Tax.GstPortalOptions.Section).Get<Rajex.Infrastructure.Services.Tax.GstPortalOptions>() ?? new();
gstOpt.Validate();
if (gstOpt.IsSet)
    builder.Services.AddSingleton<Rajex.Infrastructure.Services.Tax.IGstPortalProvider, Rajex.Infrastructure.Services.Tax.HttpGstPortalProvider>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserAccessor, HttpCurrentUserAccessor>();
builder.Services.AddSingleton<TallyImportJobs>();
builder.Services.AddScoped<AuthService>();
// Two-factor secrets are encrypted with ASP.NET Core Data Protection. The key ring must survive restarts and be shared by
// every API instance: DataProtection__KeysPath (a persistent volume, backed up with the database). Development and Testing
// fall back to a folder under the content root; elsewhere, without a path, two-factor setup is refused (503).
var keysPath = config["DataProtection:KeysPath"];
if (string.IsNullOrWhiteSpace(keysPath) && (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")))
    keysPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("rajex-erp");
if (!string.IsNullOrWhiteSpace(keysPath))
{
    // Like PersistKeysToFileSystem, but the backup container (in the API user's group) can read the keys.
    var keysDir = new DirectoryInfo(keysPath);
    builder.Services.AddSingleton<Microsoft.Extensions.Options.IConfigureOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>>(sp =>
        new Microsoft.Extensions.Options.ConfigureOptions<Microsoft.AspNetCore.DataProtection.KeyManagement.KeyManagementOptions>(o =>
            o.XmlRepository = new BackupReadableKeyRepository(keysDir, sp.GetRequiredService<ILoggerFactory>())));
}
builder.Services.AddSingleton(new TwoFactorKeyStore(!string.IsNullOrWhiteSpace(keysPath), keysPath));
builder.Services.Configure<TwoFactorOptions>(config.GetSection("TwoFactor"));
builder.Services.Configure<PasswordResetOptions>(config.GetSection("PasswordReset"));
builder.Services.AddScoped<TwoFactorService>();
builder.Services.AddScoped<PasswordResetService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer, ValidAudience = jwt.Audience, ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)), ValidateIssuerSigningKey = true,
        ClockSkew = TimeSpan.FromSeconds(30), NameClaimType = "name",
    };
    // An access token works only while its session does: revoking a device (or signing a user out everywhere) stops its
    // access tokens within SessionService.CheckCacheTime instead of at token expiry.
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var sid = ctx.Principal?.FindFirst("sid")?.Value;
            if (!Guid.TryParse(sid, out var sessionId)) { ctx.Fail("Session missing."); return; }
            var sessions = ctx.HttpContext.RequestServices.GetRequiredService<Rajex.Infrastructure.Services.SessionService>();
            if (!await sessions.IsActiveAsync(sessionId, ctx.HttpContext.RequestAborted)) ctx.Fail("Session ended.");
        },
    };
});
builder.Services.AddAuthorization();

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.CallerKey(),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:AuthPerMinute", 20), Window = TimeSpan.FromMinutes(1) }));
    // Refresh runs on every page load; it needs a valid 384-bit token, so it gets a larger budget than login.
    o.AddPolicy("refresh", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.CallerKey(),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:RefreshPerMinute", 120), Window = TimeSpan.FromMinutes(1) }));
    // "Forgot password" per client address; each account also gets at most PasswordReset:MaxPerAccountPerHour e-mails.
    o.AddPolicy("password-reset", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.CallerKey(),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:PasswordResetPerHour", 10), Window = TimeSpan.FromHours(1) }));
    // Integration API (X-Api-Key) per client address; a stolen or wrong key cannot be tried quickly.
    o.AddPolicy("integration", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.CallerKey(),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:IntegrationPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.UserId()?.ToString() ?? ctx.CallerKey(),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimits:GlobalPerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver { Modifiers = { ServerTextJson.Translate } };
    })
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ctx =>
    {
        // of a value that cannot be read, System.Text.Json names the .NET type and the byte; the reader needs the field ("$.lines[0].itemId")
        var errors = ctx.ModelState.Where(e => e.Value is { Errors.Count: > 0 }).ToDictionary(e => e.Key, e => e.Value!.Errors.Select(x =>
            x.ErrorMessage.StartsWith("The JSON value could not be converted", StringComparison.Ordinal)
                ? ServerText.Say("{0}: the value is missing or not in the right format.", e.Key.StartsWith("$.") ? e.Key[2..] : e.Key)
                : ServerText.ForReader(x.ErrorMessage)).ToArray());
        // such a body is reported a second time as a missing parameter: "The b field is required."
        if (errors.Count > 1 && ctx.ActionDescriptor.Parameters.FirstOrDefault(p => p.BindingInfo?.BindingSource == BindingSource.Body) is { } body) errors.Remove(body.Name);
        var problem = new ValidationProblemDetails(errors) { Status = 400, Title = ServerText.ForReader("Validation failed.") };
        problem.Extensions["code"] = "validation";
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "Vornlo API", Version = "v1", Description = "Company-scoped REST API. Authenticate via /api/v1/auth/login." });
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header });
    o.AddSecurityRequirement(new OpenApiSecurityRequirement { [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } }] = [] });
    o.CustomSchemaIds(t => t.FullName?.Replace("+", "."));
});

// X-Forwarded-For/Proto are honoured only from the proxies named here (client IPs feed rate limiting and the audit log,
// so they must not be spoofable). Unset = loopback only: behind a proxy on another address every user then has the proxy's
// address, and one of them can use up the sign-in limit of all. Both Compose files set the networks of their containers.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = Math.Clamp(config.GetValue("ForwardedHeaders:ForwardLimit", 1), 1, 5);
    foreach (var n in (config["ForwardedHeaders:KnownNetworks"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var parts = n.Split('/');
        if (parts.Length != 2 || !System.Net.IPAddress.TryParse(parts[0], out var ip) || !int.TryParse(parts[1], out var len))
            throw new InvalidOperationException($"ForwardedHeaders__KnownNetworks: '{n}' is not a CIDR network.");
        o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(ip, len));
    }
    foreach (var p in (config["ForwardedHeaders:KnownProxies"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        o.KnownProxies.Add(System.Net.IPAddress.TryParse(p, out var ip) ? ip : throw new InvalidOperationException($"ForwardedHeaders__KnownProxies: '{p}' is not an IP address."));
});

var app = builder.Build();

// `--migrate-only`: apply pending migrations and exit (used by the deploy script before new containers start).
if (args.Contains("--migrate-only"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    await db.Database.MigrateAsync();
    app.Logger.LogInformation("Applied {Count} migration(s): {Names}", pending.Count, pending.Count == 0 ? "none" : string.Join(", ", pending));
    await BootstrapAdmin.EnsureAsync(app.Services, config, app.Logger);
    return;
}

app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<LanguageMiddleware>();
app.UseMiddleware<ErrorHandlingMiddleware>();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing")) app.UseHsts();
if (config.GetValue("Swagger:Enabled", app.Environment.IsDevelopment()))
{
    app.UseSwagger();
    app.UseSwaggerUI(o => o.DocumentTitle = "Vornlo API");
}
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
// Kept for existing probes (database only); new deployments use /health/live and /health/ready.
app.MapGet("/health", async (RajexDbContext db) => await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));
app.MapRajexMonitoring();

if (config.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<RajexDbContext>().Database.MigrateAsync();
}
await BootstrapAdmin.EnsureAsync(app.Services, config, app.Logger);

app.Run();

public partial class Program;
