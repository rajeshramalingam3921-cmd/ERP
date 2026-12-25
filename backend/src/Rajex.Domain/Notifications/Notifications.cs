namespace Rajex.Domain.Notifications;

public enum NotificationKind { ApprovalRequest, Decision, Exception }
public enum EmailStatus { Pending, Sent, Failed }

/// <summary>
/// An in-app message to one user of one company. Created by the notification processor from audit entries (a document
/// waiting for the user's approval, a decision on the user's own document) and from condition checks (stock at or below
/// its reorder level, backups that stopped). It is resolved automatically once the document is no longer waiting or the condition is over.
/// </summary>
public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid UserId { get; set; }
    public NotificationKind Kind { get; set; }
    /// <summary>Short machine name of what happened, e.g. <c>journal.submitted</c> or <c>stock.low</c>.</summary>
    public string Event { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Body { get; set; }
    /// <summary>Path inside the company in the web app, e.g. <c>journals/{id}</c>.</summary>
    public string? Link { get; set; }
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public long? AuditLogId { get; set; }
    /// <summary>At most one open notification per user and key.</summary>
    public string DedupKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>An audit entry the processor has already looked at (kept for a day; the processor only reads the last minutes).</summary>
public class NotificationSourceEntry
{
    public long AuditLogId { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}

/// <summary>Per-user delivery choices. E-mail is opt-in and applies to every company the user belongs to.</summary>
public class UserNotificationSettings
{
    public Guid UserId { get; set; }
    public bool EmailEnabled { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Outgoing e-mail, queued with the notification and sent by the background worker with retries.</summary>
public class EmailMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? CompanyId { get; set; }
    /// <summary>The user it is for; null for e-mail to someone who is not a user (an employee's payslip).</summary>
    public Guid? UserId { get; set; }
    public Guid? NotificationId { get; set; }
    public string ToAddress { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public EmailStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    /// <summary>Optional single attachment (e.g. a payslip PDF), stored with the message so what is sent is what was queued.</summary>
    public string? AttachmentFileName { get; set; }
    public string? AttachmentContentType { get; set; }
    public byte[]? AttachmentContent { get; set; }
}
