using Rajex.Domain.Common;

namespace Rajex.Domain.Crm;

/// <summary>A contact person at a customer (13 Contacts &amp; Accounts). The customer is the account.</summary>
public class CustomerContact : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid CustomerId { get; set; }
    public string Name { get; set; } = "";
    public string? Designation { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public uint Version { get; set; }
}

public enum CustomerActivityKind { Call, Meeting, Visit, Email, Demo, Other }

/// <summary>
/// A call, meeting, visit or e-mail with a customer (13 Customer Activities), with an optional follow-up. Activities are a log: they are not
/// edited; the follow-up is closed with an outcome.
/// </summary>
public class CustomerActivity : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid CustomerId { get; set; }
    public Guid? ContactId { get; set; }
    public CustomerActivityKind Kind { get; set; }
    public DateTimeOffset ActivityAt { get; set; }
    public string Subject { get; set; } = "";
    public string? Notes { get; set; }
    public DateOnly? FollowUpOn { get; set; }
    public bool FollowUpDone { get; set; }
    public DateTimeOffset? FollowUpDoneAt { get; set; }
    public Guid? FollowUpDoneBy { get; set; }
    public string? FollowUpOutcome { get; set; }
    public uint Version { get; set; }
}
