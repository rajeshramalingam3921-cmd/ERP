using Rajex.Domain.Common;

namespace Rajex.Domain.Hr;

/// <summary>A working shift. An end time at or before the start time means the shift runs past midnight.</summary>
public class Shift : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public int BreakMinutes { get; set; }
    public bool IsActive { get; set; } = true;

    public decimal PaidHours()
    {
        var minutes = (EndTime.ToTimeSpan() - StartTime.ToTimeSpan()).TotalMinutes;
        if (minutes <= 0) minutes += 24 * 60;
        return decimal.Round((decimal)(minutes - BreakMinutes) / 60m, 2);
    }
}

/// <summary>Which shift an employee works from a date (to a date, or open-ended). Assignments of one employee never overlap.</summary>
public class ShiftAssignment : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid ShiftId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

/// <summary>Costing rate per hour for an employee from a date. Used to cost approved timesheet hours on projects; it does not post journals.</summary>
public class EmployeeCostRate : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal RatePerHour { get; set; }
}

public enum TimesheetStatus { Draft, Submitted, Approved, Rejected }

/// <summary>One employee's hours for one week (Monday to Sunday), booked to projects and WBS elements or to general work.</summary>
public class Timesheet : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid BranchId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly WeekStart { get; set; }
    public TimesheetStatus Status { get; set; }
    public Guid? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
    public uint Version { get; set; }
    public List<TimesheetEntry> Entries { get; set; } = [];
}

public class TimesheetEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TimesheetId { get; set; }
    public int LineNo { get; set; }
    public DateOnly WorkDate { get; set; }
    public Guid? ProjectId { get; set; }
    public Guid? WbsElementId { get; set; }
    public decimal Hours { get; set; }
    public string? Description { get; set; }
}

/// <summary>A training course. A validity in months makes completions expire (e.g. safety or forklift certification).</summary>
public class TrainingCourse : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int? ValidityMonths { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    /// <summary>A safety course (16): it counts in the EHS training-compliance view.</summary>
    public bool IsSafety { get; set; }
}

/// <summary>An employee's attendance of a course. Records are not edited; a wrong record is voided with a reason.</summary>
public class TrainingRecord : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid CourseId { get; set; }
    public DateOnly CompletedOn { get; set; }
    public bool Passed { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public string? Trainer { get; set; }
    public string? CertificateNo { get; set; }
    public string? Notes { get; set; }
    public bool IsVoided { get; set; }
    public string? VoidReason { get; set; }
}
