using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Notifications;

/// <summary>
/// Sends queued e-mails through <see cref="IEmailSender"/>. Rows are claimed with <c>FOR UPDATE SKIP LOCKED</c>, so several API
/// instances never send the same message. A failure is retried with growing delays (2, 4, 8, 16 minutes) and the message is marked
/// failed after five attempts; the error text is kept for the administrator. Nothing is marked sent unless the provider accepted it.
/// </summary>
public class EmailDispatcher(RajexDbContext db, IEmailSender sender, ILogger<EmailDispatcher> log)
{
    public const int MaxAttempts = 5;

    public async Task<int> SendDueAsync(CancellationToken ct = default)
    {
        if (!sender.IsConfigured) return 0;
        // Links that nobody can use any more are not sent: they wait here for months when the mail account is set up later than the application.
        await db.EmailMessages.Where(m => m.Status == EmailStatus.Pending && db.PasswordResetTokens.Any(t => t.EmailMessageId == m.Id && t.ExpiresAt <= DateTimeOffset.UtcNow))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, EmailStatus.Failed).SetProperty(m => m.LastError, "Not sent: the reset link has expired."), ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var due = await db.EmailMessages
            .FromSqlRaw("SELECT * FROM email_messages WHERE status = 'Pending' AND next_attempt_at <= now() ORDER BY created_at LIMIT 20 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
        var sent = 0;
        foreach (var m in due)
        {
            m.Attempts++;
            try
            {
                await sender.SendAsync(new OutgoingEmail(m.ToAddress, m.Subject, m.Body,
                    m.AttachmentContent is { } bytes ? new EmailAttachment(m.AttachmentFileName ?? "attachment", m.AttachmentContentType ?? "application/octet-stream", bytes) : null), ct);
                m.Status = EmailStatus.Sent;
                m.SentAt = DateTimeOffset.UtcNow;
                m.LastError = null;
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var error = $"{ex.GetType().Name}: {ex.Message}";
                m.LastError = error.Length > 500 ? error[..500] : error;
                if (m.Attempts >= MaxAttempts) m.Status = EmailStatus.Failed;
                else m.NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(Math.Pow(2, m.Attempts));
                log.LogWarning("E-mail {MessageId} attempt {Attempt} failed: {Error}", m.Id, m.Attempts, m.LastError);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return sent;
    }
}
