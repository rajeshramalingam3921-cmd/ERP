using Rajex.Domain.Common;

namespace Rajex.Domain.Hr;

// ---------------------------------------------------------------------------------------------------------------- provisions

/// <summary>Gratuity: a lump sum for years of service. LeaveEncashment: the value of unused paid leave.</summary>
public enum ProvisionKind { Gratuity, LeaveEncashment }

/// <summary>
/// How service is counted in years. Exact: completed years plus completed months as a fraction. Completed: whole years only.
/// RoundUpFromMonths: whole years, plus one more when the remaining completed months reach <see cref="ProvisionRule.RoundUpMonths"/>.
/// </summary>
public enum ServiceYearsBasis { Exact, Completed, RoundUpFromMonths }

/// <summary>
/// The company's own rule for working out a gratuity or leave-encashment amount. Nothing here is a statement of law: every input
/// (days per year of service, divisor, eligibility, wage components, caps) is entered by the company and must be reviewed by a
/// qualified professional. One rule per kind per company.
/// <para>Gratuity = monthly wage × DaysPerYear ÷ Divisor × years of service (capped at MaxAmount).</para>
/// <para>Leave encashment = monthly wage ÷ Divisor × unused leave days (days capped at MaxDays, amount at MaxAmount).</para>
/// The monthly wage is the full-month amount of the chosen earning components in the salary structure in force.
/// </summary>
public class ProvisionRule : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public ProvisionKind Kind { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Gratuity only: days of wages per year of service.</summary>
    public decimal DaysPerYear { get; set; }
    /// <summary>Days a monthly wage is divided by to give one day's wage.</summary>
    public decimal Divisor { get; set; }
    /// <summary>Years of service before any amount is payable (0 = no minimum).</summary>
    public decimal EligibilityYears { get; set; }
    /// <summary>Accrue a provision for employees who have not yet completed the eligibility period.</summary>
    public bool ProvideBeforeEligibility { get; set; }
    public ServiceYearsBasis YearsBasis { get; set; }
    public int RoundUpMonths { get; set; }
    /// <summary>Largest amount for one employee (null = no cap).</summary>
    public decimal? MaxAmount { get; set; }
    /// <summary>Leave encashment only: the leave type whose balance is encashed (null = every paid leave type).</summary>
    public Guid? LeaveTypeId { get; set; }
    /// <summary>Leave encashment only: most days that can be encashed (null = no cap).</summary>
    public decimal? MaxDays { get; set; }
    /// <summary>Expense ledger charged with the increase in the provision.</summary>
    public Guid ExpenseAccountId { get; set; }
    /// <summary>Liability ledger holding the provision, kept per employee (journal party).</summary>
    public Guid ProvisionAccountId { get; set; }
    public string? Notes { get; set; }
    public List<ProvisionRuleComponent> Components { get; set; } = [];
    public uint Version { get; set; }
}

/// <summary>An earning component counted in the wage of a provision rule.</summary>
public class ProvisionRuleComponent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProvisionRuleId { get; set; }
    public Guid PayComponentId { get; set; }
}

public enum ProvisionRunStatus { Draft, Posted, Reversed }

/// <summary>
/// A provision run as of a date: the liability each employee should carry under the rule, compared with what the provision ledger
/// already holds for that employee; posting books the difference (Dr expense / Cr provision, or the reverse for a decrease), one
/// journal per branch. Figures are worked out again when the run is posted.
/// </summary>
public class ProvisionRun : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public ProvisionKind Kind { get; set; }
    public DateOnly AsOf { get; set; }
    public ProvisionRunStatus Status { get; set; }
    /// <summary>The rule's inputs when calculated, as text, for the record.</summary>
    public string RuleSummary { get; set; } = "";
    public decimal Required { get; set; }
    public decimal Previous { get; set; }
    public decimal Change { get; set; }
    public List<Guid> JournalIds { get; set; } = [];
    public string? IdempotencyKey { get; set; }
    public Guid? PostedBy { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public Guid? ReversedBy { get; set; }
    public DateTimeOffset? ReversedAt { get; set; }
    public string? ReverseReason { get; set; }
    public List<ProvisionLine> Lines { get; set; } = [];
    public uint Version { get; set; }
}

public class ProvisionLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProvisionRunId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid BranchId { get; set; }
    public decimal Wage { get; set; }
    public decimal ServiceYears { get; set; }
    /// <summary>Leave encashment: unused leave days counted.</summary>
    public decimal Days { get; set; }
    public bool Eligible { get; set; }
    public decimal Required { get; set; }
    /// <summary>Provision already held for the employee on the as-of date.</summary>
    public decimal Previous { get; set; }
    public decimal Change { get; set; }
    public string? Basis { get; set; }
}

// ---------------------------------------------------------------------------------------------------------------- full and final

public enum SettlementStatus { Draft, PendingApproval, Approved, Paid, Cancelled }

public enum SettlementLineKind { Earning, Deduction, EmployerContribution, LeaveEncashment, Gratuity, AdvanceRecovery, OtherEarning, OtherDeduction }

/// <summary>
/// Full-and-final settlement of an employee who has exited: salary for days not covered by payroll, leave encashment and gratuity
/// (from the company's provision rules), recovery of outstanding advances and other earnings or deductions. Prepared with
/// payroll.manage, approved by a different user with payroll.approve (which posts it), then paid like salaries. One settlement per
/// exit (cancelled ones excepted).
/// </summary>
public class FinalSettlement : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid BranchId { get; set; }
    public DateOnly ExitDate { get; set; }
    /// <summary>Date the settlement is posted (on or after the exit date).</summary>
    public DateOnly SettlementDate { get; set; }
    /// <summary>Days of the exit month paid here (0 when payroll pays the month).</summary>
    public decimal SalaryDays { get; set; }
    public decimal ServiceYears { get; set; }
    public decimal LeaveDays { get; set; }
    public decimal? GratuityOverride { get; set; }
    public decimal? LeaveEncashmentOverride { get; set; }
    public string? OverrideNote { get; set; }
    public decimal TotalEarnings { get; set; }
    public decimal TotalDeductions { get; set; }
    public decimal Net { get; set; }
    public SettlementStatus Status { get; set; }
    public string? Notes { get; set; }
    public string? IdempotencyKey { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }
    public Guid? JournalId { get; set; }
    public DateOnly? PaymentDate { get; set; }
    public Guid? PaidFromAccountId { get; set; }
    public string? PaymentReference { get; set; }
    public Guid? PaymentJournalId { get; set; }
    public string? PaymentIdempotencyKey { get; set; }
    public Guid? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public List<FinalSettlementLine> Lines { get; set; } = [];
    public uint Version { get; set; }
}

/// <summary>
/// A line of a settlement. AccountId: the expense ledger (earnings, contributions, gratuity, leave encashment, other earnings) or the
/// ledger credited (deductions, advance recovery, other deductions). Gratuity and leave encashment first use up the employee's
/// provision (ProvisionAccountId, amount used in ProvisionUsed, worked out when posted); only the rest is charged to expense.
/// </summary>
public class FinalSettlementLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FinalSettlementId { get; set; }
    public int LineNo { get; set; }
    public SettlementLineKind Kind { get; set; }
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public Guid AccountId { get; set; }
    public Guid? ContraAccountId { get; set; }
    public Guid? ProvisionAccountId { get; set; }
    public decimal ProvisionUsed { get; set; }
    public Guid? PayComponentId { get; set; }
    public Guid? EmployeeAdvanceId { get; set; }
    public string? Basis { get; set; }
}

// ---------------------------------------------------------------------------------------------------------------- payslip e-mail

/// <summary>
/// A payslip queued for e-mail to the employee. One per payslip, so retrying never sends twice; the delivery state is the outbox
/// message's (queued, sent or failed).
/// </summary>
public class PayslipEmail : ICompanyOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid PayrollRunId { get; set; }
    public Guid PayslipId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid EmailMessageId { get; set; }
    /// <summary>Address shown on screens, partly hidden.</summary>
    public string MaskedAddress { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}
