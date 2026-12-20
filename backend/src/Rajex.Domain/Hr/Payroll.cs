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

// ---------------------------------------------------------------------------------------------------------------- advances & reimbursements

public enum AdvanceStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>Money lent to an employee: approval pays it out (Dr advances, Cr bank); payroll recovers it in monthly instalments.</summary>
public class EmployeeAdvance : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid BranchId { get; set; }
    public DateOnly AdvanceDate { get; set; }
    public decimal Amount { get; set; }
    public Guid PaidFromAccountId { get; set; }
    public decimal MonthlyRecovery { get; set; }
    /// <summary>First payroll month (first day) that recovers it.</summary>
    public DateOnly RecoverFrom { get; set; }
    public AdvanceStatus Status { get; set; }
    public Guid? JournalId { get; set; }
    public string? Notes { get; set; }
    public string? DecisionNote { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public uint Version { get; set; }
}

public enum ReimbursementStatus { Pending, Approved, Rejected }

/// <summary>An expense claim. Once approved it is paid with the next payroll whose month ends on or after the claim date.</summary>
public class Reimbursement : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly ClaimDate { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public Guid ExpenseAccountId { get; set; }
    public ReimbursementStatus Status { get; set; }
    /// <summary>The payroll run (not cancelled) that pays it.</summary>
    public Guid? PayrollRunId { get; set; }
    public string? DecisionNote { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public uint Version { get; set; }
}

// ---------------------------------------------------------------------------------------------------------------- payroll runs

public enum PayrollRunStatus { Draft, PendingApproval, Approved, Cancelled }

/// <summary>
/// One month's payroll for the company, calculated from the locked attendance month and salary structures. Approval posts one accrual
/// journal per branch; payments then clear salaries payable. Amounts on the run and payslips are frozen when calculated.
/// </summary>
public class PayrollRun : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public DateOnly Month { get; set; }
    public PayrollRunStatus Status { get; set; }
    public decimal Gross { get; set; }
    public decimal Deductions { get; set; }
    public decimal AdvanceRecovery { get; set; }
    public decimal Reimbursements { get; set; }
    public decimal Net { get; set; }
    public decimal EmployerContributions { get; set; }
    public List<Guid> JournalIds { get; set; } = [];
    public string? IdempotencyKey { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>Why an approver sent it back to draft.</summary>
    public string? RejectionReason { get; set; }
    public List<Payslip> Payslips { get; set; } = [];
    public uint Version { get; set; }
}

public class Payslip
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PayrollRunId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid BranchId { get; set; }
    public Guid SalaryRevisionId { get; set; }
    public int DaysInMonth { get; set; }
    public decimal PayableDays { get; set; }
    public decimal LopDays { get; set; }
    public decimal Gross { get; set; }
    public decimal Deductions { get; set; }
    public decimal AdvanceRecovery { get; set; }
    public decimal Reimbursements { get; set; }
    public decimal Net { get; set; }
    public decimal EmployerContributions { get; set; }
    public Guid? SalaryPaymentId { get; set; }
    public List<PayslipLine> Lines { get; set; } = [];
}

public enum PayslipLineKind { Earning, Deduction, EmployerContribution, AdvanceRecovery, Reimbursement }

/// <summary>A frozen payslip line. AccountId is the ledger it posts to (expense for earnings, contributions and reimbursements; liability
/// for deductions; the advances ledger for recoveries); ContraAccountId is the liability side of an employer contribution.</summary>
public class PayslipLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PayslipId { get; set; }
    public int LineNo { get; set; }
    public PayslipLineKind Kind { get; set; }
    public Guid? PayComponentId { get; set; }
    public Guid? EmployeeAdvanceId { get; set; }
    public Guid? ReimbursementId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal FullAmount { get; set; }
    public decimal Amount { get; set; }
    public string? Basis { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ContraAccountId { get; set; }
}

public enum SalaryPaymentStatus { Posted, Cancelled }

/// <summary>Payment of approved payslips: Dr salaries payable (per employee), Cr bank — one journal per branch.</summary>
public class SalaryPayment : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid PayrollRunId { get; set; }
    public DateOnly PaymentDate { get; set; }
    public Guid PaidFromAccountId { get; set; }
    public decimal Amount { get; set; }
    public int Employees { get; set; }
    public string? Reference { get; set; }
    public SalaryPaymentStatus Status { get; set; }
    public List<Guid> JournalIds { get; set; } = [];
    /// <summary>Payslips this payment covered, kept after cancellation for the record.</summary>
    public List<Guid> PayslipIds { get; set; } = [];
    public string? IdempotencyKey { get; set; }
    public string? CancelReason { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// Which of the company's own pay components feed the monthly provident-fund (ECR) and ESI return files. No statutory rate or ceiling is built
/// in: the company maps its components and enters the wage ceiling that applies to it. One row per company.
/// </summary>
public class StatutoryReturnSettings : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>Earning components that make up PF wages (for example basic and dearness allowance).</summary>
    public List<Guid> EpfWageComponentIds { get; set; } = [];
    /// <summary>The employee's PF deduction.</summary>
    public Guid? EpfEmployeeComponentId { get; set; }
    /// <summary>Employer contribution to the pension scheme.</summary>
    public Guid? EpsComponentId { get; set; }
    /// <summary>Employer contribution to the provident fund (the EPF − EPS difference).</summary>
    public Guid? EpfEmployerComponentId { get; set; }
    /// <summary>Wage ceiling for pension and EDLI wages, as notified; null = no ceiling applied.</summary>
    public decimal? PensionWageCeiling { get; set; }
    /// <summary>Earning components that make up ESI wages; empty = the payslip's gross.</summary>
    public List<Guid> EsiWageComponentIds { get; set; } = [];
    public Guid? EsiEmployeeComponentId { get; set; }
    public Guid? EsiEmployerComponentId { get; set; }
    public uint Version { get; set; }
}
