using Rajex.Domain.Common;

namespace Rajex.Domain.Maintenance;

public enum MaintenanceRequestStatus { Requested, Approved, Rejected, Cancelled }

/// <summary>
/// A request for maintenance (9.2) raised by anyone in the company — typically an operator — for a piece of equipment. Maintenance approves
/// it into a breakdown or corrective work order, or rejects it with a reason; the requester may withdraw it while it is waiting.
/// </summary>
public class MaintenanceRequest : Entity, IBranchDocument
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string? Number { get; set; }
    public Guid EquipmentId { get; set; }
    public string Problem { get; set; } = "";
    public MaintenancePriority Priority { get; set; }
    /// <summary>When the equipment stopped, if it has; such a request becomes a breakdown work order.</summary>
    public DateTimeOffset? StoppedAt { get; set; }
    public DateOnly RequestedDate { get; set; }
    public MaintenanceRequestStatus Status { get; set; }
    public Guid? WorkOrderId { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? IdempotencyKey { get; set; }
    public uint Version { get; set; }
}
