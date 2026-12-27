using Rajex.Domain.Common;

namespace Rajex.Domain.Organization;

/// <summary>Company-scoped outgoing webhook subscription. SigningSecret is generated server-side and shown once on creation.</summary>
public class WebhookSubscription : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string SigningSecret { get; set; } = "";
    public string EventsCsv { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastDeliveredAt { get; set; }
    public string? LastError { get; set; }
    public int ConsecutiveFailures { get; set; }
}

/// <summary>Delivery attempt log and retry queue item for an outgoing webhook subscription.</summary>
public class WebhookDelivery : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid SubscriptionId { get; set; }
    public long AuditLogId { get; set; }
    public string Event { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    /// <summary>Pending, Delivered, Failed, DeadLetter.</summary>
    public string Status { get; set; } = "Pending";
    public int Attempts { get; set; }
    public int? LastHttpStatus { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
}

/// <summary>Recurring report delivery schedule linked to a SavedReport definition.</summary>
public class ScheduledReport : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid SavedReportId { get; set; }
    public Guid OwnerUserId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Daily, Weekly, Monthly.</summary>
    public string Frequency { get; set; } = "Weekly";
    public int RunHourUtc { get; set; } = 6;
    public string RecipientsCsv { get; set; } = "";
    public string Format { get; set; } = "csv";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastRunAt { get; set; }
    public DateTimeOffset NextRunAt { get; set; }
    public string? LastStatus { get; set; }
    public string? LastError { get; set; }
}

/// <summary>Audit record of one scheduled report execution.</summary>
public class ScheduledReportRun : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ScheduleId { get; set; }
    public DateTimeOffset RunAt { get; set; }
    /// <summary>Sent, GeneratedOnly, Failed.</summary>
    public string Status { get; set; } = "GeneratedOnly";
    public int RowCount { get; set; }
    public string? Error { get; set; }
}
