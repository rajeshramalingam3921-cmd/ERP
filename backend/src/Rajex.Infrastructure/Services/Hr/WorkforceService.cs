using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Hr;

public record ShiftInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(100)] string Name, TimeOnly StartTime, TimeOnly EndTime,
    int BreakMinutes, bool IsActive = true);
public record ShiftView(Guid Id, string Code, string Name, TimeOnly StartTime, TimeOnly EndTime, int BreakMinutes, decimal PaidHours, bool Overnight, bool IsActive);
public record ShiftAssignInput(Guid EmployeeId, Guid ShiftId, DateOnly FromDate, DateOnly? ToDate);
public record ShiftAssignmentView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid ShiftId, string ShiftCode, DateOnly FromDate, DateOnly? ToDate);
public record RosterView(DateOnly From, DateOnly To, IReadOnlyList<ShiftView> Shifts, IReadOnlyList<RosterRow> Employees);
public record RosterRow(Guid EmployeeId, string Code, string Name, Guid BranchId, IReadOnlyList<ShiftAssignmentView> Assignments);

public record CostRateInput(DateOnly EffectiveFrom, decimal RatePerHour);
public record CostRateView(Guid Id, DateOnly EffectiveFrom, decimal RatePerHour);

public record TimesheetEntryInput(DateOnly WorkDate, Guid? ProjectId, Guid? WbsElementId, decimal Hours, [MaxLength(300)] string? Description);
public record TimesheetInput(Guid EmployeeId, DateOnly WeekStart, [Required] IReadOnlyList<TimesheetEntryInput> Entries);
public record TimesheetEntryView(Guid Id, int LineNo, DateOnly WorkDate, Guid? ProjectId, string? ProjectCode, Guid? WbsElementId, string? WbsCode, decimal Hours, string? Description);
public record TimesheetView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid BranchId, DateOnly WeekStart, TimesheetStatus Status, decimal TotalHours,
    decimal ProjectHours, Guid? SubmittedBy, DateTimeOffset? SubmittedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote,
    IReadOnlyList<TimesheetEntryView> Entries);

public record BookableProject(Guid Id, string Code, string Name, IReadOnlyList<BookableWbs> Wbs);
public record BookableWbs(Guid Id, string Code, string Name);
public record DecisionBody([MaxLength(500)] string? Note);
public record CourseInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, int? ValidityMonths,
    [MaxLength(1000)] string? Notes, bool IsActive = true, bool IsSafety = false);
/// <summary><c>IsSafety</c> marks a course that counts in the EHS safety-training compliance view.</summary>
public record CourseView(Guid Id, string Code, string Name, int? ValidityMonths, bool IsActive, string? Notes, int Trained, bool IsSafety);
public record TrainingRecordInput(Guid EmployeeId, Guid CourseId, DateOnly CompletedOn, bool Passed, [MaxLength(100)] string? Trainer,
    [MaxLength(60)] string? CertificateNo, [MaxLength(500)] string? Notes);
public record TrainingRecordView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid CourseId, string CourseCode, string CourseName,
    DateOnly CompletedOn, bool Passed, DateOnly? ExpiresOn, string? Trainer, string? CertificateNo, string? Notes, bool IsVoided, string? VoidReason, string State);

/// <summary>
/// Shifts and the shift roster, weekly timesheets booked to projects and WBS elements (approved by a second person), employee costing rates,
/// and training records with certificate expiry.
/// </summary>
public class WorkforceService(RajexDbContext db, AuditWriter audit)
{
    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);

    // ---------------------------------------------------------------- shifts

    public async Task<List<ShiftView>> ShiftsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        return (await db.Shifts.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).OrderBy(s => s.StartTime).ThenBy(s => s.Code).ToListAsync(ct)).Select(View).ToList();
    }

    public async Task<ShiftView> SaveShiftAsync(Actor actor, Guid? id, ShiftInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (input.StartTime == input.EndTime) throw new BusinessRuleException("shift.times", "The shift must start and end at different times.");
        if (await db.Shifts.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Code == code && s.Id != id, ct))
            throw new ConflictException("shift.duplicate_code", $"Shift code '{code}' is already used.");
        Shift s;
        if (id is null) { s = new Shift { CompanyId = actor.CompanyId }; db.Shifts.Add(s); }
        else s = await db.Shifts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Shift not found.");
        s.Code = code; s.Name = Clean(input.Name, 100) ?? throw new BusinessRuleException("shift.name", "Name is required.");
        s.StartTime = input.StartTime; s.EndTime = input.EndTime; s.BreakMinutes = input.BreakMinutes; s.IsActive = input.IsActive;
        if (input.BreakMinutes < 0 || s.PaidHours() <= 0) throw new BusinessRuleException("shift.break", "The break must be shorter than the shift.");
        audit.Add(actor.CompanyId, id is null ? "shift.created" : "shift.updated", nameof(Shift), s.Id, new { s.Code, s.StartTime, s.EndTime, s.BreakMinutes });
        await db.SaveChangesAsync(ct);
        return View(s);
    }

    private static ShiftView View(Shift s) => new(s.Id, s.Code, s.Name, s.StartTime, s.EndTime, s.BreakMinutes, s.PaidHours(), s.EndTime <= s.StartTime, s.IsActive);

    public async Task<RosterView> RosterAsync(Actor actor, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        if (end < start || end.DayNumber - start.DayNumber > 62) throw new BusinessRuleException("roster.range", "Choose a range of up to two months.");
        var emps = await db.Employees.AsNoTracking()
            .Where(e => e.CompanyId == actor.CompanyId && e.DateOfJoining <= end && (e.ExitDate == null || e.ExitDate >= start))
            .OrderBy(e => e.Code).Select(e => new { e.Id, e.Code, e.Name, e.BranchId }).ToListAsync(ct);
        emps = emps.Where(e => actor.CanAccessBranch(e.BranchId)).ToList();
        var ids = emps.Select(e => e.Id).ToList();
        var assigns = await AssignmentViewsAsync(db.ShiftAssignments.AsNoTracking()
            .Where(a => ids.Contains(a.EmployeeId) && a.FromDate <= end && (a.ToDate == null || a.ToDate >= start)), ct);
        return new RosterView(start, end, await ShiftsAsync(actor, ct),
            emps.Select(e => new RosterRow(e.Id, e.Code, e.Name, e.BranchId, assigns.Where(a => a.EmployeeId == e.Id).OrderBy(a => a.FromDate).ToList())).ToList());
    }

    /// <summary>Assigns a shift from a date. An earlier open assignment is ended the day before; a clash with a later one is refused.</summary>
    public async Task<ShiftAssignmentView> AssignShiftAsync(Actor actor, ShiftAssignInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var emp = await EmployeeAsync(actor, input.EmployeeId, ct);
        var shift = await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.Id == input.ShiftId && s.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("shift.not_found", "Shift not found.");
        if (!shift.IsActive) throw new BusinessRuleException("shift.inactive", $"Shift {shift.Code} is inactive.");
        if (input.ToDate is { } to && to < input.FromDate) throw new BusinessRuleException("shift.dates", "'To' is before 'from'.");
        if (input.FromDate < emp.DateOfJoining || (emp.ExitDate is { } x && input.FromDate > x))
            throw new BusinessRuleException("shift.employment", $"{emp.Code} is not employed on {input.FromDate:dd MMM yyyy}.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employees WHERE id = {emp.Id} FOR UPDATE", ct);
        var existing = await db.ShiftAssignments.Where(a => a.EmployeeId == emp.Id).ToListAsync(ct);
        var newEnd = input.ToDate ?? DateOnly.MaxValue;
        foreach (var a in existing)
        {
            var aEnd = a.ToDate ?? DateOnly.MaxValue;
            if (a.FromDate > newEnd || aEnd < input.FromDate) continue;
            if (a.FromDate < input.FromDate && aEnd > newEnd)
                throw new BusinessRuleException("shift.overlap", $"Falls inside the assignment from {a.FromDate:dd MMM yyyy}; end that one first.");
            if (a.FromDate < input.FromDate) { a.ToDate = input.FromDate.AddDays(-1); continue; }
            throw new BusinessRuleException("shift.overlap", $"Overlaps the assignment from {a.FromDate:dd MMM yyyy}.");
        }
        var asg = new ShiftAssignment { CompanyId = actor.CompanyId, EmployeeId = emp.Id, ShiftId = shift.Id, FromDate = input.FromDate, ToDate = input.ToDate };
        db.ShiftAssignments.Add(asg);
        audit.Add(actor.CompanyId, "shift.assigned", nameof(ShiftAssignment), asg.Id, new { emp.Code, shift = shift.Code, asg.FromDate, asg.ToDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await AssignmentViewsAsync(db.ShiftAssignments.AsNoTracking().Where(a => a.Id == asg.Id), ct))[0];
    }

    private async Task<List<ShiftAssignmentView>> AssignmentViewsAsync(IQueryable<ShiftAssignment> q, CancellationToken ct) =>
        await (from a in q
               join e in db.Employees.AsNoTracking() on a.EmployeeId equals e.Id
               join s in db.Shifts.AsNoTracking() on a.ShiftId equals s.Id
               select new ShiftAssignmentView(a.Id, a.EmployeeId, e.Code, e.Name, a.ShiftId, s.Code, a.FromDate, a.ToDate)).ToListAsync(ct);

    private async Task<Employee> EmployeeAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var emp = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("employee.not_found", "Employee not found.");
        actor.RequireBranch(emp.BranchId);
        return emp;
    }

    // ---------------------------------------------------------------- cost rates

    public async Task<List<CostRateView>> CostRatesAsync(Actor actor, Guid employeeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        await EmployeeAsync(actor, employeeId, ct);
        return await db.EmployeeCostRates.AsNoTracking().Where(r => r.EmployeeId == employeeId).OrderByDescending(r => r.EffectiveFrom)
            .Select(r => new CostRateView(r.Id, r.EffectiveFrom, r.RatePerHour)).ToListAsync(ct);
    }

    public async Task<List<CostRateView>> AddCostRateAsync(Actor actor, Guid employeeId, CostRateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        var emp = await EmployeeAsync(actor, employeeId, ct);
        if (input.RatePerHour < 0 || decimal.Round(input.RatePerHour, 2) != input.RatePerHour) throw new BusinessRuleException("cost_rate.value", "Rate must be zero or more with at most 2 decimals.");
        if (await db.EmployeeCostRates.AnyAsync(r => r.EmployeeId == employeeId && r.EffectiveFrom == input.EffectiveFrom, ct))
            throw new ConflictException("cost_rate.duplicate", "A rate from that date already exists.");
        var r = new EmployeeCostRate { CompanyId = actor.CompanyId, EmployeeId = employeeId, EffectiveFrom = input.EffectiveFrom, RatePerHour = input.RatePerHour };
        db.EmployeeCostRates.Add(r);
        audit.Add(actor.CompanyId, "cost_rate.added", nameof(EmployeeCostRate), r.Id, new { emp.Code, r.EffectiveFrom, r.RatePerHour });
        await db.SaveChangesAsync(ct);
        return await CostRatesAsync(actor, employeeId, ct);
    }

    // ---------------------------------------------------------------- timesheets

    public async Task<List<TimesheetView>> TimesheetsAsync(Actor actor, DateOnly? weekStart, TimesheetStatus? status, Guid? employeeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = db.Timesheets.AsNoTracking().Include(t => t.Entries).Where(t => t.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(t => scope.Contains(t.BranchId));
        if (weekStart is { } w) q = q.Where(t => t.WeekStart == w);
        if (status is { } s) q = q.Where(t => t.Status == s);
        if (employeeId is { } e) q = q.Where(t => t.EmployeeId == e);
        return await ViewsAsync(await q.OrderByDescending(t => t.WeekStart).Take(500).ToListAsync(ct), ct);
    }

    public async Task<TimesheetView> TimesheetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        return (await ViewsAsync([await LoadAsync(actor, id, false, ct)], ct))[0];
    }

    /// <summary>Active projects and their active WBS elements, for booking hours.</summary>
    public async Task<List<BookableProject>> BookableAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.HrAttendance)) actor.Require(Permissions.HrView);
        var ps = await db.Projects.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId && p.Status == ProjectStatus.Active).OrderBy(p => p.Code).ToListAsync(ct);
        var ids = ps.Select(p => p.Id).ToList();
        var ws = await db.WbsElements.AsNoTracking().Where(w => ids.Contains(w.ProjectId) && w.IsActive).OrderBy(w => w.Code).ToListAsync(ct);
        return ps.Select(p => new BookableProject(p.Id, p.Code, p.Name, ws.Where(w => w.ProjectId == p.Id).Select(w => new BookableWbs(w.Id, w.Code, w.Name)).ToList())).ToList();
    }

    /// <summary>Creates or replaces the employee's timesheet for the week. Only a draft or rejected timesheet can change; a rejected one goes back to draft.</summary>
    public async Task<TimesheetView> SaveTimesheetAsync(Actor actor, TimesheetInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrAttendance);
        var emp = await EmployeeAsync(actor, input.EmployeeId, ct);
        if (input.WeekStart.DayOfWeek != DayOfWeek.Monday) throw new BusinessRuleException("timesheet.week", "A timesheet week starts on a Monday.");
        var weekEnd = input.WeekStart.AddDays(6);
        var entries = input.Entries ?? [];
        if (entries.Count > 200) throw new BusinessRuleException("timesheet.entries", "At most 200 entries a week.");

        var projectIds = entries.Where(x => x.ProjectId != null).Select(x => x.ProjectId!.Value).Distinct().ToList();
        var projects = await db.Projects.AsNoTracking().Where(p => projectIds.Contains(p.Id) && p.CompanyId == actor.CompanyId).ToDictionaryAsync(p => p.Id, ct);
        var wbsIds = entries.Where(x => x.WbsElementId != null).Select(x => x.WbsElementId!.Value).Distinct().ToList();
        var wbs = await db.WbsElements.AsNoTracking().Where(w => wbsIds.Contains(w.Id) && w.CompanyId == actor.CompanyId).ToDictionaryAsync(w => w.Id, ct);
        var leave = await db.LeaveApplications.AsNoTracking()
            .Where(l => l.EmployeeId == emp.Id && l.Status == LeaveStatus.Approved && l.FromDate <= weekEnd && l.ToDate >= input.WeekStart).ToListAsync(ct);
        foreach (var x in entries)
        {
            if (x.WorkDate < input.WeekStart || x.WorkDate > weekEnd) throw new BusinessRuleException("timesheet.date", $"{x.WorkDate:dd MMM} is outside the week.");
            if (x.Hours <= 0 || x.Hours > 24 || decimal.Round(x.Hours, 2) != x.Hours) throw new BusinessRuleException("timesheet.hours", "Hours are more than 0 and at most 24, with at most 2 decimals.");
            if (x.WorkDate < emp.DateOfJoining || (emp.ExitDate is { } ex && x.WorkDate > ex))
                throw new BusinessRuleException("timesheet.employment", $"{emp.Code} is not employed on {x.WorkDate:dd MMM yyyy}.");
            if (x.WbsElementId is { } wid)
            {
                if (!wbs.TryGetValue(wid, out var w) || w.ProjectId != x.ProjectId) throw new BusinessRuleException("timesheet.wbs", "The WBS element does not belong to the project.");
                if (!w.IsActive) throw new BusinessRuleException("timesheet.wbs", $"WBS {w.Code} is inactive.");
            }
            if (x.ProjectId is { } pid)
            {
                if (!projects.TryGetValue(pid, out var p)) throw new BusinessRuleException("timesheet.project", "Project not found.");
                if (p.Status != ProjectStatus.Active) throw new BusinessRuleException("timesheet.project", $"Project {p.Code} is {p.Status}; hours are booked only to active projects.");
            }
            var onLeave = leave.FirstOrDefault(l => l.FromDate <= x.WorkDate && l.ToDate >= x.WorkDate
                && !(x.WorkDate == l.FromDate && l.HalfDayStart) && !(x.WorkDate == l.ToDate && l.HalfDayEnd));
            if (onLeave is not null) throw new BusinessRuleException("timesheet.on_leave", $"{emp.Code} is on approved leave on {x.WorkDate:dd MMM yyyy}.");
        }
        foreach (var day in entries.GroupBy(x => x.WorkDate))
            if (day.Sum(x => x.Hours) > 24) throw new BusinessRuleException("timesheet.day_total", $"More than 24 hours on {day.Key:dd MMM yyyy}.");

        var t = await db.Timesheets.Include(x => x.Entries).FirstOrDefaultAsync(x => x.EmployeeId == emp.Id && x.WeekStart == input.WeekStart, ct);
        if (t is null)
        {
            t = new Timesheet { CompanyId = actor.CompanyId, BranchId = emp.BranchId, EmployeeId = emp.Id, WeekStart = input.WeekStart, Status = TimesheetStatus.Draft };
            db.Timesheets.Add(t);
        }
        else
        {
            if (t.Status is not (TimesheetStatus.Draft or TimesheetStatus.Rejected))
                throw new BusinessRuleException("timesheet.state", $"A {t.Status} timesheet cannot change.");
            db.TimesheetEntries.RemoveRange(t.Entries);
            t.Entries.Clear();
            t.Status = TimesheetStatus.Draft;
        }
        var n = 0;
        foreach (var x in entries.OrderBy(x => x.WorkDate))
        {
            // Added explicitly: an entry with a preset key attached through a tracked parent would be taken for an existing row.
            var entry = new TimesheetEntry { TimesheetId = t.Id, LineNo = ++n, WorkDate = x.WorkDate, ProjectId = x.ProjectId, WbsElementId = x.WbsElementId, Hours = x.Hours,
                Description = Clean(x.Description, 300) };
            db.TimesheetEntries.Add(entry);
            if (!t.Entries.Contains(entry)) t.Entries.Add(entry);
        }
        t.UpdatedAt = DateTimeOffset.UtcNow; t.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "timesheet.saved", nameof(Timesheet), t.Id, new { emp.Code, t.WeekStart, Hours = entries.Sum(x => x.Hours) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex)) { throw new ConflictException("timesheet.concurrent", "The timesheet was created by someone else just now; reload it."); }
        return (await ViewsAsync([t], ct))[0];
    }

    public async Task<TimesheetView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrAttendance);
        var t = await LoadAsync(actor, id, true, ct);
        if (t.Status == TimesheetStatus.Submitted) return (await ViewsAsync([t], ct))[0];
        if (t.Status != TimesheetStatus.Draft) throw new BusinessRuleException("timesheet.state", $"A {t.Status} timesheet cannot be submitted.");
        if (t.Entries.Count == 0) throw new BusinessRuleException("timesheet.empty", "Enter hours before submitting.");
        t.Status = TimesheetStatus.Submitted; t.SubmittedBy = actor.UserId; t.SubmittedAt = DateTimeOffset.UtcNow; t.DecisionNote = null;
        audit.Add(actor.CompanyId, "timesheet.submitted", nameof(Timesheet), t.Id, new { t.WeekStart });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync([t], ct))[0];
    }

    public async Task<TimesheetView> DecideAsync(Actor actor, Guid id, bool approve, string? note, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        var t = await LoadAsync(actor, id, true, ct);
        if (t.Status != TimesheetStatus.Submitted)
        {
            if ((approve && t.Status == TimesheetStatus.Approved) || (!approve && t.Status == TimesheetStatus.Rejected)) return (await ViewsAsync([t], ct))[0];
            throw new BusinessRuleException("timesheet.state", $"Only a submitted timesheet can be decided; this one is {t.Status}.");
        }
        if (t.SubmittedBy == actor.UserId) throw new BusinessRuleException("timesheet.self_approval", "Someone other than the person who submitted it must decide.");
        var cleaned = Clean(note, 500);
        if (!approve && cleaned is null) throw new BusinessRuleException("timesheet.reason_required", "Give a reason for rejecting.");
        t.Status = approve ? TimesheetStatus.Approved : TimesheetStatus.Rejected;
        t.DecidedBy = actor.UserId; t.DecidedAt = DateTimeOffset.UtcNow; t.DecisionNote = cleaned;
        audit.Add(actor.CompanyId, approve ? "timesheet.approved" : "timesheet.rejected", nameof(Timesheet), t.Id, new { t.WeekStart, t.DecisionNote });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("timesheet.concurrent", "The timesheet changed while you were deciding; reload it."); }
        return (await ViewsAsync([t], ct))[0];
    }

    private async Task<Timesheet> LoadAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        var q = db.Timesheets.Include(t => t.Entries).Where(t => t.Id == id && t.CompanyId == actor.CompanyId);
        var t = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (t is null || !actor.CanAccessBranch(t.BranchId)) throw new NotFoundException("Timesheet not found.");
        return t;
    }

    private async Task<List<TimesheetView>> ViewsAsync(IReadOnlyList<Timesheet> list, CancellationToken ct)
    {
        var empIds = list.Select(t => t.EmployeeId).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => new { e.Code, e.Name }, ct);
        var pIds = list.SelectMany(t => t.Entries).Where(x => x.ProjectId != null).Select(x => x.ProjectId!.Value).Distinct().ToList();
        var ps = await db.Projects.AsNoTracking().Where(p => pIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Code, ct);
        var wIds = list.SelectMany(t => t.Entries).Where(x => x.WbsElementId != null).Select(x => x.WbsElementId!.Value).Distinct().ToList();
        var ws = await db.WbsElements.AsNoTracking().Where(w => wIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        return list.Select(t => new TimesheetView(t.Id, t.EmployeeId, emps[t.EmployeeId].Code, emps[t.EmployeeId].Name, t.BranchId, t.WeekStart, t.Status,
            t.Entries.Sum(x => x.Hours), t.Entries.Where(x => x.ProjectId != null).Sum(x => x.Hours), t.SubmittedBy, t.SubmittedAt, t.DecidedBy, t.DecidedAt, t.DecisionNote,
            t.Entries.OrderBy(x => x.LineNo).Select(x => new TimesheetEntryView(x.Id, x.LineNo, x.WorkDate, x.ProjectId, x.ProjectId is { } p ? ps.GetValueOrDefault(p) : null,
                x.WbsElementId, x.WbsElementId is { } w ? ws.GetValueOrDefault(w) : null, x.Hours, x.Description)).ToList())).ToList();
    }

    // ---------------------------------------------------------------- training

    public async Task<List<CourseView>> CoursesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var counts = await db.TrainingRecords.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId && !r.IsVoided && r.Passed)
            .GroupBy(r => r.CourseId).Select(g => new { g.Key, N = g.Select(r => r.EmployeeId).Distinct().Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return (await db.TrainingCourses.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code).ToListAsync(ct))
            .Select(c => new CourseView(c.Id, c.Code, c.Name, c.ValidityMonths, c.IsActive, c.Notes, counts.GetValueOrDefault(c.Id), c.IsSafety)).ToList();
    }

    public async Task<CourseView> SaveCourseAsync(Actor actor, Guid? id, CourseInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (input.ValidityMonths is < 1 or > 240) throw new BusinessRuleException("course.validity", "Validity is 1 to 240 months, or blank for no expiry.");
        if (await db.TrainingCourses.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code && c.Id != id, ct))
            throw new ConflictException("course.duplicate_code", $"Course code '{code}' is already used.");
        TrainingCourse c;
        if (id is null) { c = new TrainingCourse { CompanyId = actor.CompanyId }; db.TrainingCourses.Add(c); }
        else
        {
            c = await db.TrainingCourses.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Course not found.");
            if (c.ValidityMonths != input.ValidityMonths && await db.TrainingRecords.AnyAsync(r => r.CourseId == c.Id, ct))
                throw new BusinessRuleException("course.validity_locked", "The validity cannot change once people are trained; create a new course instead.");
        }
        c.Code = code; c.Name = Clean(input.Name, 200) ?? throw new BusinessRuleException("course.name", "Name is required.");
        c.ValidityMonths = input.ValidityMonths; c.Notes = Clean(input.Notes, 1000); c.IsActive = input.IsActive; c.IsSafety = input.IsSafety;
        audit.Add(actor.CompanyId, id is null ? "course.created" : "course.updated", nameof(TrainingCourse), c.Id, new { c.Code, c.ValidityMonths, c.IsSafety });
        await db.SaveChangesAsync(ct);
        return (await CoursesAsync(actor, ct)).First(x => x.Id == c.Id);
    }

    public async Task<List<TrainingRecordView>> RecordsAsync(Actor actor, Guid? employeeId, Guid? courseId, DateOnly? expiringBy, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = db.TrainingRecords.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (employeeId is { } e) q = q.Where(r => r.EmployeeId == e);
        if (courseId is { } c) q = q.Where(r => r.CourseId == c);
        var rows = await RecordViewsAsync(actor, q, ct);
        if (expiringBy is { } by)
        {
            // Latest passed record per employee and course, still current, that expires by the date (or has expired).
            rows = rows.Where(r => r.Passed && !r.IsVoided).GroupBy(r => (r.EmployeeId, r.CourseId)).Select(g => g.OrderByDescending(r => r.CompletedOn).First())
                .Where(r => r.ExpiresOn is { } x && x <= by).OrderBy(r => r.ExpiresOn).ToList();
        }
        return rows;
    }

    public async Task<TrainingRecordView> AddRecordAsync(Actor actor, TrainingRecordInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var emp = await EmployeeAsync(actor, input.EmployeeId, ct);
        var course = await db.TrainingCourses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CourseId && c.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("course.not_found", "Course not found.");
        if (!course.IsActive) throw new BusinessRuleException("course.inactive", $"Course {course.Code} is inactive.");
        if (input.CompletedOn > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("training.date", "The completion date is in the future.");
        var r = new TrainingRecord
        {
            CompanyId = actor.CompanyId, EmployeeId = emp.Id, CourseId = course.Id, CompletedOn = input.CompletedOn, Passed = input.Passed,
            ExpiresOn = input.Passed && course.ValidityMonths is { } v ? input.CompletedOn.AddMonths(v) : null,
            Trainer = Clean(input.Trainer, 100), CertificateNo = Clean(input.CertificateNo, 60), Notes = Clean(input.Notes, 500),
        };
        db.TrainingRecords.Add(r);
        audit.Add(actor.CompanyId, "training.recorded", nameof(TrainingRecord), r.Id, new { emp.Code, course = course.Code, r.CompletedOn, r.Passed, r.ExpiresOn });
        await db.SaveChangesAsync(ct);
        return (await RecordViewsAsync(actor, db.TrainingRecords.AsNoTracking().Where(x => x.Id == r.Id), ct))[0];
    }

    public async Task<TrainingRecordView> VoidRecordAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var r = await db.TrainingRecords.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Training record not found.");
        await EmployeeAsync(actor, r.EmployeeId, ct);
        if (!r.IsVoided)
        {
            r.IsVoided = true; r.VoidReason = Clean(reason, 500) ?? throw new BusinessRuleException("training.reason_required", "Give a reason.");
            audit.Add(actor.CompanyId, "training.voided", nameof(TrainingRecord), r.Id, new { r.VoidReason });
            await db.SaveChangesAsync(ct);
        }
        return (await RecordViewsAsync(actor, db.TrainingRecords.AsNoTracking().Where(x => x.Id == r.Id), ct))[0];
    }

    private async Task<List<TrainingRecordView>> RecordViewsAsync(Actor actor, IQueryable<TrainingRecord> q, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = await (from r in q
                          join e in db.Employees.AsNoTracking() on r.EmployeeId equals e.Id
                          join c in db.TrainingCourses.AsNoTracking() on r.CourseId equals c.Id
                          orderby r.CompletedOn descending
                          select new { r, e.Code, e.Name, e.BranchId, CCode = c.Code, CName = c.Name }).Take(2000).ToListAsync(ct);
        return rows.Where(x => actor.CanAccessBranch(x.BranchId)).Select(x => new TrainingRecordView(x.r.Id, x.r.EmployeeId, x.Code, x.Name, x.r.CourseId, x.CCode, x.CName,
            x.r.CompletedOn, x.r.Passed, x.r.ExpiresOn, x.r.Trainer, x.r.CertificateNo, x.r.Notes, x.r.IsVoided, x.r.VoidReason,
            x.r.IsVoided ? "Voided" : !x.r.Passed ? "Failed" : x.r.ExpiresOn is { } d && d < today ? "Expired" : x.r.ExpiresOn is { } d2 && d2 <= today.AddDays(30) ? "Expiring" : "Valid")).ToList();
    }
}
