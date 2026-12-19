using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

/// <summary>
/// Profit centre: a responsibility area whose profit is measured. Cost centres are assigned to one profit centre, and
/// postings carry it through their cost centre, so profit-centre P&amp;L always reconciles to the general ledger.
/// </summary>
public class ProfitCentre : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ResponsiblePerson { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum InternalOrderType { Overhead, Investment, Marketing, Event, Maintenance, Other }
public enum InternalOrderStatus { Created, Released, TechnicallyComplete, Closed }

/// <summary>
/// Internal order: collects the costs (and revenues) of a one-off job — an event, a campaign, a capital project — against a budget.
/// Postings are accepted only while the order is Released.
/// </summary>
public class InternalOrder : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public InternalOrderType OrderType { get; set; }
    public Guid? CostCentreId { get; set; }
    public decimal Budget { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public InternalOrderStatus Status { get; set; } = InternalOrderStatus.Created;
    public string? Description { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}
