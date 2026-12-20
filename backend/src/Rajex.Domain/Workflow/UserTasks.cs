using Rajex.Domain.Common;

namespace Rajex.Domain.Workflow;

public enum UserTaskStatus { Open, Done, Cancelled }
public enum UserTaskPriority { Low, Normal, High }

/// <summary>
/// A to-do for one company member, raised by themselves or by a colleague. <see cref="Link"/> is an optional page inside the
/// application (a relative path such as "purchase-orders"), never an external address.
/// </summary>
public class UserTask : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Title { get; set; } = "";
    public string? Notes { get; set; }
    public Guid AssignedToUserId { get; set; }
    public DateOnly? DueDate { get; set; }
    public UserTaskPriority Priority { get; set; } = UserTaskPriority.Normal;
    public UserTaskStatus Status { get; set; } = UserTaskStatus.Open;
    public string? Link { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? CompletedBy { get; set; }
    public string? CancelReason { get; set; }
}
