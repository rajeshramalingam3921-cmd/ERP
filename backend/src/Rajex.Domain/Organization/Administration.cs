using Rajex.Domain.Common;

namespace Rajex.Domain.Organization;

/// <summary>Which notifications a template rewrites. Each has its own placeholders (see the template service).</summary>
public enum NotificationTemplateKey { ApprovalRequest, Exception, Decision, LowStock }

/// <summary>
/// A company's wording for one kind of notification (12, administration). Title and body are text with placeholders such as {document};
/// the same wording is used in the app and in e-mails. Without a template (or when it is switched off) the built-in wording is used.
/// </summary>
public class NotificationTemplate : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public NotificationTemplateKey Key { get; set; }
    public string TitleTemplate { get; set; } = "";
    public string? BodyTemplate { get; set; }
    public bool IsActive { get; set; } = true;
    public uint Version { get; set; }
}

public enum DateDisplayFormat { DayMonthNameYear, DayMonthYearSlash, MonthDayYearSlash, IsoDate }
public enum NumberGrouping { Indian, International }

/// <summary>
/// How the company's screens show dates, times and numbers (12, administration). The time zone also decides which day is today for the
/// company (CompanyClock). Dates and amounts that are stored already do not change with it.
/// </summary>
public class CompanyLocalization : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>IANA time zone of the company's calendar and of the times shown, for example "Asia/Kolkata".</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public DateDisplayFormat DateFormat { get; set; }
    public NumberGrouping NumberGrouping { get; set; }
    /// <summary>Default screen language for the company's users (a code such as "en", "ta"); each user may choose another on their device.</summary>
    public string Language { get; set; } = "en";
    public uint Version { get; set; }
}

/// <summary>
/// A read-only key for another system to fetch master data and stock from the integration API (12, API &amp; integrations). Only a
/// SHA-256 hash of the key is stored; the key itself is shown once when it is created. Every key expires, can be revoked, and can only
/// read what its scopes allow.
/// </summary>
public class ApiKey : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The first characters of the key, shown so a key can be recognised; not enough to use it.</summary>
    public string Prefix { get; set; } = "";
    public byte[] KeyHash { get; set; } = [];
    /// <summary>Comma-separated scopes, e.g. "items.read,stock.read".</summary>
    public string Scopes { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }
    public long UseCount { get; set; }
}
