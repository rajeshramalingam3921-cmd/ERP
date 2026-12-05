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
