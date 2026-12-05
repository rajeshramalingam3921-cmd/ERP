using Rajex.Domain.Common;

namespace Rajex.Domain.Hr;

/// <summary>Earning: paid to the employee (cost). Deduction: withheld from pay and owed to a third party. EmployerContribution: cost borne
/// by the employer on top of pay (for example the employer's share of a fund), owed to a third party.</summary>
public enum PayComponentKind { Earning, Deduction, EmployerContribution }

/// <summary>
/// Fixed: a monthly amount set in each employee's salary structure. PercentOfBase: a percentage of other (fixed earning) components,
/// using dated rates. Slab: an amount chosen by the month's earned gross from dated slabs, optionally by state.
/// </summary>
public enum PayCalculation { Fixed, PercentOfBase, Slab }

/// <summary>
/// A pay head the company defines. No statutory rates are built in: deductions such as provident fund, ESI or professional tax are
/// set up by the company as PercentOfBase or Slab components with the rates, ceilings and effective dates that apply to it.
/// </summary>
public class PayComponent : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public PayComponentKind Kind { get; set; }
    public PayCalculation Calculation { get; set; }
    /// <summary>Fixed components only: reduce the amount in proportion to payable days.</summary>
    public bool Prorate { get; set; } = true;
    public bool RoundToRupee { get; set; } = true;
    /// <summary>Earnings and employer contributions: the expense ledger charged.</summary>
    public Guid? ExpenseAccountId { get; set; }
    /// <summary>Deductions and employer contributions: the liability ledger credited.</summary>
    public Guid? PayableAccountId { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public List<PayComponentBase> Bases { get; set; } = [];
    public List<PayComponentRate> Rates { get; set; } = [];
    public List<PayComponentSlab> Slabs { get; set; } = [];
    public uint Version { get; set; }
}

/// <summary>A fixed earning whose amount forms part of a PercentOfBase component's base.</summary>
public class PayComponentBase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PayComponentId { get; set; }
    public Guid BaseComponentId { get; set; }
}

/// <summary>
/// Rate of a PercentOfBase component from a date. BaseCeiling caps the base before the rate applies; MaxAmount caps the result;
/// EligibleGrossLimit (deductions and contributions only) applies the component only when the full-month gross is at or below it.
/// </summary>
public class PayComponentRate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PayComponentId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal Rate { get; set; }
    public decimal? BaseCeiling { get; set; }
    public decimal? MaxAmount { get; set; }
    public decimal? EligibleGrossLimit { get; set; }
}

/// <summary>One band of a Slab component from a date: Amount applies when MinGross ≤ earned gross ≤ MaxGross (null = no upper limit).
/// StateCode null applies wherever no slab for the employee's state exists for that date.</summary>
public class PayComponentSlab
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PayComponentId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public string? StateCode { get; set; }
    public decimal MinGross { get; set; }
    public decimal? MaxGross { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>An employee's salary structure from the first day of a month until the next revision.</summary>
public class SalaryRevision : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public string? Notes { get; set; }
    public List<SalaryRevisionLine> Lines { get; set; } = [];
}

/// <summary>A component that applies to the employee; Amount is the monthly amount for Fixed components and null otherwise.</summary>
public class SalaryRevisionLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SalaryRevisionId { get; set; }
    public Guid PayComponentId { get; set; }
    public decimal? Amount { get; set; }
}
