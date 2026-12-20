using Rajex.Domain.Common;

namespace Rajex.Domain.Hr;

public class Designation : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public enum EmploymentType { Permanent, Probation, Contract, Intern, Consultant }
public enum EmployeeStatus { Active, Exited }
public enum Gender { Female, Male, Other, Undisclosed }
public enum ExitReason { Resignation, Termination, Retirement, ContractEnd, Death, Other }

/// <summary>
/// Employee master. Directory fields are visible with hr.view; personal, statutory-ID and bank fields (the "personal" group)
/// are read and written only with hr.personal. Aadhaar numbers are deliberately not stored.
/// </summary>
public class Employee : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? DepartmentId { get; set; }
    public Guid? DesignationId { get; set; }
    public Guid? ManagerId { get; set; }
    public EmploymentType EmploymentType { get; set; }
    public DateOnly DateOfJoining { get; set; }
    public DateOnly? ConfirmationDate { get; set; }
    public string? WorkEmail { get; set; }
    public string? WorkPhone { get; set; }
    /// <summary>Optional direct link to the ERP user account for Employee Self-Service (ESS).</summary>
    public Guid? UserId { get; set; }
    public EmployeeStatus Status { get; set; } = EmployeeStatus.Active;
    public DateOnly? ExitDate { get; set; }
    public ExitReason? ExitReason { get; set; }

    // ---- personal group (hr.personal) ----
    public DateOnly? DateOfBirth { get; set; }
    public Gender? Gender { get; set; }
    public string? PersonalEmail { get; set; }
    public string? PersonalPhone { get; set; }
    public string? Address { get; set; }
    public string? EmergencyContact { get; set; }
    public string? Pan { get; set; }
    /// <summary>Universal account number (provident fund), if the employee has one.</summary>
    public string? Uan { get; set; }
    /// <summary>Employees' State Insurance number, if the employee is covered.</summary>
    public string? EsiNumber { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountNumber { get; set; }
    public string? BankIfsc { get; set; }

    public uint Version { get; set; }
}

public enum EmploymentEventType { Joined, Changed, Exited, Reinstated }

/// <summary>Append-only employment history: joining, changes of branch/department/designation/type, exit and reinstatement.</summary>
public class EmploymentEvent : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public EmploymentEventType Type { get; set; }
    public DateOnly EffectiveDate { get; set; }
    /// <summary>Human-readable summary of what changed, e.g. "Designation: Executive → Senior Executive".</summary>
    public string Details { get; set; } = "";
    public string? Notes { get; set; }
}

// ---------------------------------------------------------------------------------------------------------------- leave & attendance

/// <summary>How a working day with no attendance mark counts when a month's attendance is summarised.</summary>
public enum UnmarkedAttendance { Present, Absent }

/// <summary>A paid holiday. BranchId null applies to every branch.</summary>
public class Holiday : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid? BranchId { get; set; }
    public DateOnly Date { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// A kind of leave the company grants. Paid types keep a balance (allocations less leave taken) and cannot go below zero
/// unless <see cref="AllowNegativeBalance"/>; unpaid types keep no balance and every day taken is loss of pay.
/// <see cref="CountNonWorkingDays"/>: weekly offs and holidays inside a leave period count as leave days.
/// </summary>
public class LeaveType : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsPaid { get; set; } = true;
    public bool AllowHalfDay { get; set; } = true;
    public bool CountNonWorkingDays { get; set; }
    public bool AllowNegativeBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public uint Version { get; set; }
}

public enum LeaveLedgerKind { Allocation, Adjustment, Taken, Reversal }

/// <summary>Append-only movements of a paid leave balance. Days are positive for credits, negative for leave taken or debits.</summary>
public class LeaveLedgerEntry : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public DateOnly Date { get; set; }
    public LeaveLedgerKind Kind { get; set; }
    public decimal Days { get; set; }
    public Guid? LeaveApplicationId { get; set; }
    public string? Notes { get; set; }
}

public enum LeaveStatus { Pending, Approved, Rejected, Cancelled }

/// <summary>
/// A leave request for an employee, recorded by HR. HalfDayStart: only the second half of the first day is taken;
/// HalfDayEnd: only the first half of the last day. Days is worked out when recorded and fixed at approval.
/// </summary>
public class LeaveApplication : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public bool HalfDayStart { get; set; }
    public bool HalfDayEnd { get; set; }
    public decimal Days { get; set; }
    public string? Reason { get; set; }
    public LeaveStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public uint Version { get; set; }
}

public enum AttendanceStatus { Present, Absent, HalfDay, OnDuty }

/// <summary>A day's attendance mark. Days covered by approved leave, weekly offs and holidays are not marked.</summary>
public class AttendanceEntry : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public AttendanceStatus Status { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A locked attendance month. While locked, attendance and leave touching the month cannot change.</summary>
public class AttendanceMonth : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public DateOnly Month { get; set; }
    public bool IsLocked { get; set; }
    public Guid? LockedBy { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public uint Version { get; set; }
    public List<AttendanceSummary> Summaries { get; set; } = [];
}

/// <summary>Per-employee figures frozen when a month is locked; payroll reads these.</summary>
public class AttendanceSummary
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AttendanceMonthId { get; set; }
    public Guid EmployeeId { get; set; }
    /// <summary>Calendar days of the month the employee was employed (joining/exit pro-rata).</summary>
    public int EmployedDays { get; set; }
    public decimal WorkingDays { get; set; }
    public decimal NonWorkingDays { get; set; }
    public decimal PresentDays { get; set; }
    public decimal PaidLeaveDays { get; set; }
    public decimal UnpaidLeaveDays { get; set; }
    public decimal AbsentDays { get; set; }
    public decimal UnmarkedDays { get; set; }
    /// <summary>Loss-of-pay days: unpaid leave plus absence (and unmarked days when the company counts them as absent).</summary>
    public decimal LopDays { get; set; }
    /// <summary>EmployedDays less LopDays.</summary>
    public decimal PayableDays { get; set; }
}
