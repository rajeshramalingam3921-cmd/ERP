using Rajex.Domain.Common;

namespace Rajex.Domain.Reporting;

/// <summary>
/// A person's KPI dashboard (1.12) in one company: the KPI keys they chose, in their order. The figures are worked out when the dashboard
/// is opened, from the same calculations as the module overviews, and only for KPIs the person may see.
/// </summary>
public class KpiBoard : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid UserId { get; set; }
    public List<string> Keys { get; set; } = [];
}
