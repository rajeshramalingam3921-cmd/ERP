using Rajex.Domain.Common;

namespace Rajex.Domain.Manufacturing;

public enum ClockActivity { Setup, Run, Downtime }
public enum ClockStatus { Running, Stopped, Cancelled }

/// <summary>
/// An operation clock (7.3): an operator starts and stops setup, run or downtime on an operation of a production order. Start and stop
/// times are the server's clock when the buttons are pressed, never typed in. Stopping records a shop-floor confirmation with the elapsed
/// minutes and the quantities entered at stop. Times come from people pressing buttons; no machine is connected.
/// </summary>
public class OperationClock : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid ProductionOrderId { get; set; }
    public Guid? RoutingOperationId { get; set; }
    public Guid WorkCentreId { get; set; }
    public ClockActivity Activity { get; set; }
    public DowntimeReason? DowntimeReason { get; set; }
    public string? Operator { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? StoppedAt { get; set; }
    public Guid? StoppedBy { get; set; }
    public ClockStatus Status { get; set; }
    public decimal? Minutes { get; set; }
    public Guid? ConfirmationId { get; set; }
    public string? CancelReason { get; set; }
    public uint Version { get; set; }
}
