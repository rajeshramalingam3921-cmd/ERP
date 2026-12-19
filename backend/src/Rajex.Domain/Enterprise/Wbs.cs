using Rajex.Domain.Common;

namespace Rajex.Domain.Enterprise;

/// <summary>Work breakdown structure element of a project: a phase or work package with an hours and cost budget. Elements nest one under another.</summary>
public class WbsElement : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? ParentId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal BudgetHours { get; set; }
    public decimal BudgetCost { get; set; }
    public bool IsActive { get; set; } = true;
}
