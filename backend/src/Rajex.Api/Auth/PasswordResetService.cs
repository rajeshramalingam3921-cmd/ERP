using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Api.Auth;

/// <summary>Settings under <c>PasswordReset</c>.</summary>
public class PasswordResetOptions
{
    /// <summary>How long a reset link works (minutes, 5–1440).</summary>
    public int TokenMinutes { get; set; } = 30;
    /// <summary>Reset e-mails per account per hour; further requests are answered the same way but send nothing.</summary>
    public int MaxPerAccountPerHour { get; set; } = 3;
}

public record PasswordResetRequested(string Message, bool EmailConfigured);

/// <summary>
/// "Forgot password": a single-use random token (only its SHA-256 hash is stored) e-mailed through the e-mail outbox. The
/// request is answered the same way whether or not the address has an account. Using the token sets a new password (same
/// policy as everywhere), ends every session and refresh token of the user and is audited.
/// </summary>
public class PasswordResetService(RajexDbContext db, PasswordService passwords, AuditWriter audit, UserAdminService users, IEmailSender email,
    IOptions<PasswordResetOptions> options, IOptions<NotificationOptions> notifications, CompanyLanguages companyLanguages)
{
    public const string SameAnswer = "If an account exists for that address, an e-mail with a reset link is on its way. The link works once and expires soon.";

    private int Minutes => Math.Clamp(options.Value.TokenMinutes, 5, 1440);

    public async Task<PasswordResetRequested> RequestAsync(string emailAddress, string? ip, CancellationToken ct)
    {
        var answer = new PasswordResetRequested(SameAnswer, email.IsConfigured);
        var normalized = UserAdminService.Normalize(emailAddress);
        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized && u.IsActive, ct);
        if (user is null) return answer;

        var now = DateTimeOffset.UtcNow;
        var recent = await db.PasswordResetTokens.CountAsync(t => t.UserId == user.Id && t.CreatedAt > now.AddHours(-1), ct);
        if (recent >= Math.Max(1, options.Value.MaxPerAccountPerHour))
        {
            audit.Add(null, "auth.password_reset_throttled", nameof(User), user.Id, new { ip }, user.Id);
            await db.SaveChangesAsync(ct);
            return answer;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EndOpenTokensAsync(db, user.Id, "superseded", ct);
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var token = new PasswordResetToken
        {
            UserId = user.Id, TokenHash = AuthService.Hash(raw), CreatedAt = now, ExpiresAt = now.AddMinutes(Minutes), RequestedIp = ip,
        };
        var language = await LanguageAsync(user.Id, ct);
        var message = new EmailMessage
        {
            UserId = user.Id, ToAddress = user.Email, Status = EmailStatus.Pending, CreatedAt = now, NextAttemptAt = now,
            Subject = ServerText.SayIn(language, "Reset your Vornlo password"), Body = Body(language, user, raw, token.ExpiresAt),
        };
        token.EmailMessageId = message.Id;
        db.PasswordResetTokens.Add(token);
        // Queued in the outbox and sent by the e-mail worker. Without a configured provider it stays queued: nothing pretends
        // it was delivered, and the request's answer says the server cannot send e-mail.
        db.EmailMessages.Add(message);
        audit.Add(null, "auth.password_reset_requested", nameof(User), user.Id, new { token.ExpiresAt, emailConfigured = email.IsConfigured, ip }, user.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return answer;
    }

    /// <summary>The language the reader has chosen; when they leave it to the company, the default of the company they work in.</summary>
    private async Task<string> LanguageAsync(Guid userId, CancellationToken ct)
    {
        if (!ReplyLanguage.Current.CompanyDecides) return ReplyLanguage.Current.Code;
        var company = await db.UserCompanyRoles.AsNoTracking().Where(r => r.UserId == userId).OrderBy(r => r.CompanyId).Select(r => (Guid?)r.CompanyId).FirstOrDefaultAsync(ct);
        return company is { } id ? await companyLanguages.GetAsync(id, ct) : ServerText.English;
    }

    private string Body(string language, User user, string raw, DateTimeOffset expires)
    {
        var baseUrl = notifications.Value.AppBaseUrl?.TrimEnd('/');
        string Say(string template, params object[] values) => ServerText.SayIn(language, template, values);
        return string.Join("\n", new[]
        {
            Say("Hello {0},", user.FullName), "",
            Say("Someone asked to reset the password of the Vornlo account {0}.", user.Email), "",
            baseUrl is not null
                ? Say("Choose a new password here: {0}", $"{baseUrl}/reset-password#token={raw}")
                : Say("Open the Vornlo sign-in page, choose \"Forgot password?\", then \"I have a reset code\", and enter this code:") + $"\n{raw}",
            "",
            Say("The link works once and expires at {0} UTC ({1} minutes). Setting a new password signs the account out on every device.", $"{expires:yyyy-MM-dd HH:mm}", Minutes),
            Say("If you did not ask for this, ignore this e-mail: your password stays the same."),
        });
    }

    public async Task ConfirmAsync(string rawToken, string newPassword, CancellationToken ct)
    {
        var hash = AuthService.Hash(rawToken?.Trim() ?? "");
        var now = DateTimeOffset.UtcNow;
        var token = await db.PasswordResetTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || token.UsedAt is not null || token.ExpiresAt <= now) throw Invalid();
        var user = await db.Users.FirstAsync(u => u.Id == token.UserId, ct);
        if (!user.IsActive) throw Invalid();
        PasswordService.EnsureStrong(newPassword);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Single use, even when two requests race: only one conditional update can claim the token.
        var claimed = await db.PasswordResetTokens.Where(t => t.Id == token.Id && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now).SetProperty(t => t.EndedReason, "used"), ct);
        if (claimed == 0) throw Invalid();
        user.PasswordHash = passwords.Hash(user, newPassword);
        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        await EndOpenTokensAsync(db, user.Id, "password changed", ct);
        var ended = await users.RevokeSessionsAsync(user.Id, "password reset", ct);
        audit.Add(null, "auth.password_reset", nameof(User), user.Id, new { sessionsEnded = ended }, user.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Ends the user's unused reset tokens and drops their e-mails that are still waiting to be sent.</summary>
    public static async Task EndOpenTokensAsync(RajexDbContext db, Guid userId, string reason, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var open = db.PasswordResetTokens.Where(t => t.UserId == userId && t.UsedAt == null);
        var mails = await open.Where(t => t.EmailMessageId != null).Select(t => t.EmailMessageId!.Value).ToListAsync(ct);
        if (mails.Count > 0)
            await db.EmailMessages.Where(m => mails.Contains(m.Id) && m.Status == EmailStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Failed).SetProperty(m => m.LastError, "Not sent: the reset link was replaced or is no longer needed."), ct);
        await open.ExecuteUpdateAsync(s => s.SetProperty(t => t.UsedAt, now).SetProperty(t => t.EndedReason, reason), ct);
    }

    private static BusinessRuleException Invalid() =>
        new("password_reset.invalid", "This reset link is invalid, already used or expired. Ask for a new one.");
}
