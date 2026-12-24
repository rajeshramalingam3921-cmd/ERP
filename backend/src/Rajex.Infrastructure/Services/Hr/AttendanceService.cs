using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Hr;

public record HrSettingsView(IReadOnlyList<DayOfWeek> WeeklyOffDays, UnmarkedAttendance UnmarkedAttendance);
public record HrSettingsInput(IReadOnlyList<DayOfWeek> WeeklyOffDays, UnmarkedAttendance UnmarkedAttendance);

public record HolidayInput(Guid? BranchId, DateOnly Date, [Required, MaxLength(200)] string Name);
public record HolidayView(Guid Id, Guid? BranchId, string? BranchName, DateOnly Date, string Name);

public record LeaveTypeInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, bool IsPaid, bool AllowHalfDay,
    bool CountNonWorkingDays, bool AllowNegativeBalance, bool IsActive = true);
public record LeaveTypeView(Guid Id, string Code, string Name, bool IsPaid, bool AllowHalfDay, bool CountNonWorkingDays, bool AllowNegativeBalance, bool IsActive);

/// <summary>Kind: Allocation (days must be positive) or Adjustment (positive or negative, e.g. carry-forward lapse or encashment).</summary>
public record LeaveCreditInput(Guid EmployeeId, Guid LeaveTypeId, DateOnly Date, LeaveLedgerKind Kind, decimal Days, [MaxLength(500)] string? Notes);
public record LeaveLedgerView(Guid Id, Guid LeaveTypeId, string LeaveTypeCode, DateOnly Date, LeaveLedgerKind Kind, decimal Days, Guid? LeaveApplicationId,
    [property: ServerText] string? Notes, DateTimeOffset At);
/// <summary>Balance as of a date; Pending is days in pending applications that would draw on it.</summary>
public record LeaveBalanceView(Guid LeaveTypeId, string Code, string Name, decimal Credited, decimal Taken, decimal Balance, decimal Pending, decimal Available);

public record LeaveApplicationInput(Guid EmployeeId, Guid LeaveTypeId, DateOnly FromDate, DateOnly ToDate, bool HalfDayStart, bool HalfDayEnd,
    [MaxLength(500)] string? Reason);
public record LeaveDecisionInput([MaxLength(500)] string? Note);
public record LeaveApplicationView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid LeaveTypeId, string LeaveTypeCode, bool IsPaid,
    DateOnly FromDate, DateOnly ToDate, bool HalfDayStart, bool HalfDayEnd, decimal Days, string? Reason, LeaveStatus Status, Guid? CreatedBy,
    DateTimeOffset CreatedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote);

/// <summary>Status null clears the day's mark.</summary>
public record AttendanceMark(Guid EmployeeId, DateOnly Date, AttendanceStatus? Status, [MaxLength(200)] string? Notes);
public record AttendanceMarkInput([Required] IReadOnlyList<AttendanceMark> Marks);
public record AttendanceDayView(DateOnly Date, AttendanceStatus Status, string? Notes);
public record LeaveDayView(DateOnly Date, decimal Fraction, string LeaveTypeCode, bool IsPaid, Guid LeaveApplicationId);
public record AttendanceEmployeeView(Guid EmployeeId, string Code, string Name, Guid BranchId, DateOnly EmployedFrom, DateOnly EmployedTo,
    IReadOnlyList<DateOnly> NonWorkingDates, IReadOnlyList<AttendanceDayView> Marks, IReadOnlyList<LeaveDayView> Leave);
public record AttendanceSheetView(DateOnly Month, bool IsLocked, IReadOnlyList<DayOfWeek> WeeklyOffDays, IReadOnlyList<AttendanceEmployeeView> Employees);

public record AttendanceSummaryView(Guid EmployeeId, string Code, string Name, Guid BranchId, int EmployedDays, decimal WorkingDays, decimal NonWorkingDays,
    decimal PresentDays, decimal PaidLeaveDays, decimal UnpaidLeaveDays, decimal AbsentDays, decimal UnmarkedDays, decimal LopDays, decimal PayableDays);
public record AttendanceMonthView(DateOnly Month, bool IsLocked, Guid? LockedBy, DateTimeOffset? LockedAt, UnmarkedAttendance UnmarkedAttendance,
    IReadOnlyList<AttendanceSummaryView> Rows);
public record UnlockInput([Required, MaxLength(500)] string Reason);

/// <summary>
/// Holidays, leave types and balances, leave applications (recorded by HR, decided by a different user with hr.approve), daily attendance marks
/// and month locking. Locking freezes each employee's loss-of-pay and payable days for payroll; nothing touching a locked month can change.
/// </summary>
public class AttendanceService(RajexDbContext db, AuditWriter audit)
{
    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);
    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);
    private static DateOnly MonthEnd(DateOnly m) => m.AddMonths(1).AddDays(-1);

    // ------------------------------------------------------------------ settings & holidays

    public async Task<HrSettingsView> SettingsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var c = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == actor.CompanyId, ct);
        return new(ParseOffs(c.WeeklyOffDays), c.UnmarkedAttendance);
    }

    public async Task<HrSettingsView> UpdateSettingsAsync(Actor actor, HrSettingsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var offs = (input.WeeklyOffDays ?? []).Distinct().OrderBy(d => d).ToList();
        if (offs.Any(d => !Enum.IsDefined(d))) throw new BusinessRuleException("hr.weekly_off", "Unknown weekly off day.");
        if (offs.Count > 6) throw new BusinessRuleException("hr.weekly_off", "At least one day of the week must be a working day.");
        if (!Enum.IsDefined(input.UnmarkedAttendance)) throw new BusinessRuleException("hr.unmarked", "Unknown setting for unmarked days.");
        var c = await db.Companies.FirstAsync(x => x.Id == actor.CompanyId, ct);
        var before = new { c.WeeklyOffDays, c.UnmarkedAttendance };
        c.WeeklyOffDays = string.Join(',', offs);
        c.UnmarkedAttendance = input.UnmarkedAttendance;
        audit.Add(c.Id, "hr.settings_updated", "Company", c.Id, new { before, after = new { c.WeeklyOffDays, c.UnmarkedAttendance } });
        await db.SaveChangesAsync(ct);
        return new(offs, c.UnmarkedAttendance);
    }

    private static List<DayOfWeek> ParseOffs(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Enum.Parse<DayOfWeek>).ToList();

    public async Task<List<HolidayView>> HolidaysAsync(Actor actor, int? year, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = db.Holidays.AsNoTracking().Where(h => h.CompanyId == actor.CompanyId);
        if (year is { } y) q = q.Where(h => h.Date >= new DateOnly(y, 1, 1) && h.Date <= new DateOnly(y, 12, 31));
        return await q.OrderBy(h => h.Date)
            .Select(h => new HolidayView(h.Id, h.BranchId, db.Branches.Where(b => b.Id == h.BranchId).Select(b => b.Name).FirstOrDefault(), h.Date, h.Name))
            .ToListAsync(ct);
    }

    public async Task<HolidayView> AddHolidayAsync(Actor actor, HolidayInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var name = Clean(input.Name, 200) ?? throw new BusinessRuleException("holiday.required", "Name the holiday.");
        string? branchName = null;
        if (input.BranchId is { } bid)
            branchName = (await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == bid && b.CompanyId == actor.CompanyId, ct))?.Name
                ?? throw new BusinessRuleException("holiday.branch", "Branch not found.");
        await RequireUnlockedAsync(actor, input.Date, input.Date, ct);
        if (await db.Holidays.AnyAsync(h => h.CompanyId == actor.CompanyId && h.Date == input.Date && (h.BranchId == null || input.BranchId == null || h.BranchId == input.BranchId), ct))
            throw new ConflictException("holiday.duplicate", $"A holiday already covers {input.Date:yyyy-MM-dd}.");
        var h = new Holiday { CompanyId = actor.CompanyId, BranchId = input.BranchId, Date = input.Date, Name = name };
        db.Holidays.Add(h);
        audit.Add(actor.CompanyId, "holiday.added", nameof(Holiday), h.Id, new { h.Date, h.Name, h.BranchId });
        await db.SaveChangesAsync(ct);
        return new(h.Id, h.BranchId, branchName, h.Date, h.Name);
    }

    public async Task DeleteHolidayAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var h = await db.Holidays.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Holiday not found.");
        await RequireUnlockedAsync(actor, h.Date, h.Date, ct);
        db.Holidays.Remove(h);
        audit.Add(actor.CompanyId, "holiday.removed", nameof(Holiday), h.Id, new { h.Date, h.Name, h.BranchId });
        await db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------ leave types

    public async Task<List<LeaveTypeView>> LeaveTypesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        return await db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId).OrderBy(t => t.Code)
            .Select(t => new LeaveTypeView(t.Id, t.Code, t.Name, t.IsPaid, t.AllowHalfDay, t.CountNonWorkingDays, t.AllowNegativeBalance, t.IsActive))
            .ToListAsync(ct);
    }

    public async Task<LeaveTypeView> SaveLeaveTypeAsync(Actor actor, Guid? id, LeaveTypeInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var code = Clean(input.Code, 20)?.ToUpperInvariant() ?? throw new BusinessRuleException("leave_type.required", "Code is required.");
        var name = Clean(input.Name, 200) ?? throw new BusinessRuleException("leave_type.required", "Name is required.");
        if (!input.IsPaid && input.AllowNegativeBalance)
            throw new BusinessRuleException("leave_type.negative", "Unpaid leave keeps no balance, so a negative balance setting does not apply.");
        LeaveType t;
        if (id is null)
        {
            t = new LeaveType { CompanyId = actor.CompanyId };
            db.LeaveTypes.Add(t);
        }
        else
        {
            t = await db.LeaveTypes.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Leave type not found.");
            if (t.IsPaid != input.IsPaid && await db.LeaveApplications.AnyAsync(a => a.LeaveTypeId == t.Id, ct)
                || t.IsPaid != input.IsPaid && await db.LeaveLedger.AnyAsync(l => l.LeaveTypeId == t.Id, ct))
                throw new BusinessRuleException("leave_type.in_use", "Leave of this type has been recorded; paid/unpaid cannot change. Create a new type instead.");
        }
        t.Code = code; t.Name = name; t.IsPaid = input.IsPaid; t.AllowHalfDay = input.AllowHalfDay;
        t.CountNonWorkingDays = input.CountNonWorkingDays; t.AllowNegativeBalance = input.AllowNegativeBalance; t.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "leave_type.created" : "leave_type.updated", nameof(LeaveType), t.Id, input);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        { throw new ConflictException("leave_type.duplicate", $"Leave type code '{code}' is already used."); }
        return new(t.Id, t.Code, t.Name, t.IsPaid, t.AllowHalfDay, t.CountNonWorkingDays, t.AllowNegativeBalance, t.IsActive);
    }

    // ------------------------------------------------------------------ balances

    public async Task<LeaveLedgerView> CreditAsync(Actor actor, LeaveCreditInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrAttendance);
        if (input.Kind is not (LeaveLedgerKind.Allocation or LeaveLedgerKind.Adjustment))
            throw new BusinessRuleException("leave.credit_kind", "Only allocations and adjustments can be entered directly.");
        if (input.Days == 0 || decimal.Round(input.Days, 1) != input.Days || input.Days % 0.5m != 0)
            throw new BusinessRuleException("leave.credit_days", "Days must be a non-zero multiple of 0.5.");
        if (input.Kind == LeaveLedgerKind.Allocation && input.Days < 0)
            throw new BusinessRuleException("leave.credit_days", "An allocation adds days; use an adjustment to reduce a balance.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var emp = await LockEmployeeAsync(actor, input.EmployeeId, ct);
        var type = await PaidTypeAsync(actor, input.LeaveTypeId, ct);
        if (input.Days < 0 && !type.AllowNegativeBalance)
        {
            var bal = await BalanceAsync(emp.Id, type.Id, null, ct);
            if (bal + input.Days < 0) throw new BusinessRuleException("leave.insufficient", $"The {type.Code} balance is {bal}; it cannot go below zero.");
        }
        var e = new LeaveLedgerEntry
        {
            CompanyId = actor.CompanyId, EmployeeId = emp.Id, LeaveTypeId = type.Id, Date = input.Date, Kind = input.Kind, Days = input.Days,
            Notes = Clean(input.Notes, 500),
        };
        db.LeaveLedger.Add(e);
        audit.Add(actor.CompanyId, "leave.credited", nameof(Employee), emp.Id, new { type.Code, input.Kind, input.Days, input.Date });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(e.Id, type.Id, type.Code, e.Date, e.Kind, e.Days, null, e.Notes, e.CreatedAt);
    }

    public async Task<List<LeaveLedgerView>> LedgerAsync(Actor actor, Guid employeeId, Guid? leaveTypeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        await VisibleEmployeeAsync(actor, employeeId, ct);
        var q = db.LeaveLedger.AsNoTracking().Where(l => l.CompanyId == actor.CompanyId && l.EmployeeId == employeeId);
        if (leaveTypeId is { } tid) q = q.Where(l => l.LeaveTypeId == tid);
        return await q.OrderBy(l => l.Date).ThenBy(l => l.CreatedAt)
            .Join(db.LeaveTypes, l => l.LeaveTypeId, t => t.Id, (l, t) => new LeaveLedgerView(l.Id, t.Id, t.Code, l.Date, l.Kind, l.Days, l.LeaveApplicationId, l.Notes, l.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<List<LeaveBalanceView>> BalancesAsync(Actor actor, Guid employeeId, DateOnly? asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        await VisibleEmployeeAsync(actor, employeeId, ct);
        var types = await db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId && t.IsPaid).OrderBy(t => t.Code).ToListAsync(ct);
        var ledger = await db.LeaveLedger.AsNoTracking().Where(l => l.EmployeeId == employeeId && (asOf == null || l.Date <= asOf))
            .GroupBy(l => l.LeaveTypeId)
            .Select(g => new { g.Key, Credit = g.Where(l => l.Days > 0).Sum(l => l.Days), Debit = g.Where(l => l.Days < 0).Sum(l => l.Days) })
            .ToDictionaryAsync(x => x.Key, ct);
        var pending = await db.LeaveApplications.AsNoTracking().Where(a => a.EmployeeId == employeeId && a.Status == LeaveStatus.Pending)
            .GroupBy(a => a.LeaveTypeId).Select(g => new { g.Key, Days = g.Sum(a => a.Days) }).ToDictionaryAsync(x => x.Key, x => x.Days, ct);
        return types.Where(t => t.IsActive || ledger.ContainsKey(t.Id)).Select(t =>
        {
            var credit = ledger.TryGetValue(t.Id, out var l) ? l.Credit : 0;
            var debit = l is null ? 0 : -l.Debit;
            var p = pending.GetValueOrDefault(t.Id);
            return new LeaveBalanceView(t.Id, t.Code, t.Name, credit, debit, credit - debit, p, credit - debit - p);
        }).ToList();
    }

    private Task<decimal> BalanceAsync(Guid employeeId, Guid typeId, DateOnly? asOf, CancellationToken ct) =>
        db.LeaveLedger.Where(l => l.EmployeeId == employeeId && l.LeaveTypeId == typeId && (asOf == null || l.Date <= asOf)).SumAsync(l => l.Days, ct);

    private async Task<LeaveType> PaidTypeAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var t = await db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("leave.type", "Leave type not found.");
        if (!t.IsPaid) throw new BusinessRuleException("leave.unpaid_type", $"{t.Code} is unpaid leave and keeps no balance.");
        return t;
    }

    // ------------------------------------------------------------------ applications

    public async Task<Paged<LeaveApplicationView>> ApplicationsAsync(Actor actor, Guid? employeeId, LeaveStatus? status, DateOnly? from, DateOnly? to,
        PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = AppQuery(actor);
        if (employeeId is { } eid) q = q.Where(x => x.App.EmployeeId == eid);
        if (status is { } s) q = q.Where(x => x.App.Status == s);
        if (from is { } f) q = q.Where(x => x.App.ToDate >= f);
        if (to is { } t) q = q.Where(x => x.App.FromDate <= t);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.App.FromDate).ThenByDescending(x => x.App.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new(rows.Select(ToView).ToList(), page.SafePage, page.SafeSize, total);
    }

    public async Task<LeaveApplicationView> GetApplicationAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        return ToView(await AppQuery(actor).FirstOrDefaultAsync(x => x.App.Id == id, ct) ?? throw new NotFoundException("Leave application not found."));
    }

    private sealed class AppRow
    {
        public LeaveApplication App { get; init; } = null!;
        public Employee Emp { get; init; } = null!;
        public LeaveType Type { get; init; } = null!;
    }

    private IQueryable<AppRow> AppQuery(Actor actor)
    {
        var q = from a in db.LeaveApplications.AsNoTracking()
                join e in db.Employees.AsNoTracking() on a.EmployeeId equals e.Id
                join t in db.LeaveTypes.AsNoTracking() on a.LeaveTypeId equals t.Id
                where a.CompanyId == actor.CompanyId
                select new AppRow { App = a, Emp = e, Type = t };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.Emp.BranchId));
        return q;
    }

    private static LeaveApplicationView ToView(AppRow r) => new(r.App.Id, r.Emp.Id, r.Emp.Code, r.Emp.Name, r.Type.Id, r.Type.Code, r.Type.IsPaid,
        r.App.FromDate, r.App.ToDate, r.App.HalfDayStart, r.App.HalfDayEnd, r.App.Days, r.App.Reason, r.App.Status, r.App.CreatedBy, r.App.CreatedAt,
        r.App.DecidedBy, r.App.DecidedAt, r.App.DecisionNote);

    public async Task<LeaveApplicationView> ApplyAsync(Actor actor, LeaveApplicationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrAttendance);
        if (input.ToDate < input.FromDate) throw new BusinessRuleException("leave.dates", "The leave cannot end before it starts.");
        if (input.ToDate.DayNumber - input.FromDate.DayNumber > 366) throw new BusinessRuleException("leave.dates", "Record leave longer than a year as separate applications.");
        if (input.FromDate == input.ToDate && input.HalfDayStart && input.HalfDayEnd)
            throw new BusinessRuleException("leave.half_day", "For a single half day, tick only one half.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var emp = await LockEmployeeAsync(actor, input.EmployeeId, ct);
        var type = await db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.LeaveTypeId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("leave.type", "Leave type not found.");
        if (!type.IsActive) throw new BusinessRuleException("leave.type", $"{type.Code} is inactive.");
        if ((input.HalfDayStart || input.HalfDayEnd) && !type.AllowHalfDay) throw new BusinessRuleException("leave.half_day", $"{type.Code} cannot be taken in half days.");
        if (input.FromDate < emp.DateOfJoining || emp.ExitDate is { } x && input.ToDate > x)
            throw new BusinessRuleException("leave.employment", "The leave falls outside the employee's employment.");
        await RequireUnlockedAsync(actor, input.FromDate, input.ToDate, ct);

        var app = new LeaveApplication
        {
            CompanyId = actor.CompanyId, EmployeeId = emp.Id, LeaveTypeId = type.Id, FromDate = input.FromDate, ToDate = input.ToDate,
            HalfDayStart = input.HalfDayStart, HalfDayEnd = input.HalfDayEnd, Reason = Clean(input.Reason, 500), Status = LeaveStatus.Pending,
        };
        var cal = await CalendarAsync(actor.CompanyId, input.FromDate, input.ToDate, ct);
        app.Days = LeaveDays(app, type, cal.IsNonWorking(emp.BranchId, input.FromDate, input.ToDate)).Sum(d => d.Fraction);
        if (app.Days <= 0) throw new BusinessRuleException("leave.no_days", "The period has no working days to take as leave.");
        await CheckOverlapAndMarksAsync(app, type, cal.IsNonWorking(emp.BranchId, input.FromDate, input.ToDate), ct);
        if (type.IsPaid && !type.AllowNegativeBalance)
        {
            var bal = await BalanceAsync(emp.Id, type.Id, null, ct);
            var pending = await db.LeaveApplications.Where(a => a.EmployeeId == emp.Id && a.LeaveTypeId == type.Id && a.Status == LeaveStatus.Pending)
                .SumAsync(a => a.Days, ct);
            if (bal - pending < app.Days)
                throw new BusinessRuleException("leave.insufficient", $"{type.Code} available is {bal - pending} day(s) ({bal} balance, {pending} pending); {app.Days} requested.");
        }
        db.LeaveApplications.Add(app);
        audit.Add(actor.CompanyId, "leave.applied", nameof(LeaveApplication), app.Id,
            new { EmployeeCode = emp.Code, type.Code, app.FromDate, app.ToDate, app.Days });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetApplicationAsync(actor, app.Id, ct);
    }

    public async Task<LeaveApplicationView> ApproveAsync(Actor actor, Guid id, LeaveDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (app, emp, type) = await LockApplicationAsync(actor, id, ct);
        if (app.Status != LeaveStatus.Pending) throw new BusinessRuleException("leave.not_pending", $"The application is {app.Status}.");
        if (app.CreatedBy == actor.UserId) throw new BusinessRuleException("leave.self_approval", "Leave must be approved by someone other than the person who recorded it.");
        await RequireUnlockedAsync(actor, app.FromDate, app.ToDate, ct);
        if (app.FromDate < emp.DateOfJoining || emp.ExitDate is { } x && app.ToDate > x)
            throw new BusinessRuleException("leave.employment", "The leave falls outside the employee's employment.");
        var cal = await CalendarAsync(actor.CompanyId, app.FromDate, app.ToDate, ct);
        var nonWorking = cal.IsNonWorking(emp.BranchId, app.FromDate, app.ToDate);
        // Holidays or weekly offs may have changed since it was recorded; approve the days as they stand now.
        app.Days = LeaveDays(app, type, nonWorking).Sum(d => d.Fraction);
        if (app.Days <= 0) throw new BusinessRuleException("leave.no_days", "The period no longer has working days to take as leave.");
        await CheckOverlapAndMarksAsync(app, type, nonWorking, ct);
        if (type.IsPaid)
        {
            if (!type.AllowNegativeBalance)
            {
                var bal = await BalanceAsync(emp.Id, type.Id, null, ct);
                if (bal < app.Days) throw new BusinessRuleException("leave.insufficient", $"The {type.Code} balance is {bal} day(s); {app.Days} requested.");
            }
            db.LeaveLedger.Add(new LeaveLedgerEntry
            {
                CompanyId = actor.CompanyId, EmployeeId = emp.Id, LeaveTypeId = type.Id, Date = app.FromDate, Kind = LeaveLedgerKind.Taken,
                Days = -app.Days, LeaveApplicationId = app.Id,
            });
        }
        app.Status = LeaveStatus.Approved; app.DecidedBy = actor.UserId; app.DecidedAt = DateTimeOffset.UtcNow; app.DecisionNote = Clean(input.Note, 500);
        audit.Add(actor.CompanyId, "leave.approved", nameof(LeaveApplication), app.Id, new { app.Days });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetApplicationAsync(actor, id, ct);
    }

    public async Task<LeaveApplicationView> RejectAsync(Actor actor, Guid id, LeaveDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        var note = Clean(input.Note, 500) ?? throw new BusinessRuleException("leave.reason", "Give a reason for rejecting.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (app, _, _) = await LockApplicationAsync(actor, id, ct);
        if (app.Status != LeaveStatus.Pending) throw new BusinessRuleException("leave.not_pending", $"The application is {app.Status}.");
        app.Status = LeaveStatus.Rejected; app.DecidedBy = actor.UserId; app.DecidedAt = DateTimeOffset.UtcNow; app.DecisionNote = note;
        audit.Add(actor.CompanyId, "leave.rejected", nameof(LeaveApplication), app.Id, new { note });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetApplicationAsync(actor, id, ct);
    }

    /// <summary>Withdraws a pending application (hr.attendance) or cancels an approved one (hr.approve), restoring the balance.</summary>
    public async Task<LeaveApplicationView> CancelAsync(Actor actor, Guid id, LeaveDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrAttendance);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (app, emp, type) = await LockApplicationAsync(actor, id, ct);
        if (app.Status is not (LeaveStatus.Pending or LeaveStatus.Approved)) throw new BusinessRuleException("leave.not_cancellable", $"The application is {app.Status}.");
        if (app.Status == LeaveStatus.Approved)
        {
            actor.Require(Permissions.HrApprove);
            await RequireUnlockedAsync(actor, app.FromDate, app.ToDate, ct);
            if (type.IsPaid)
                db.LeaveLedger.Add(new LeaveLedgerEntry
                {
                    CompanyId = actor.CompanyId, EmployeeId = emp.Id, LeaveTypeId = type.Id, Date = app.FromDate, Kind = LeaveLedgerKind.Reversal,
                    Days = app.Days, LeaveApplicationId = app.Id, Notes = "Leave cancelled",
                });
        }
        var was = app.Status;
        app.Status = LeaveStatus.Cancelled; app.DecidedBy = actor.UserId; app.DecidedAt = DateTimeOffset.UtcNow; app.DecisionNote = Clean(input.Note, 500);
        audit.Add(actor.CompanyId, "leave.cancelled", nameof(LeaveApplication), app.Id, new { was, app.DecisionNote });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetApplicationAsync(actor, id, ct);
    }

    private async Task<(LeaveApplication, Employee, LeaveType)> LockApplicationAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var empId = await db.LeaveApplications.Where(a => a.Id == id && a.CompanyId == actor.CompanyId).Select(a => (Guid?)a.EmployeeId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Leave application not found.");
        Employee emp;
        try { emp = await LockEmployeeAsync(actor, empId, ct); }
        catch (NotFoundException) { throw new NotFoundException("Leave application not found."); }
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM leave_applications WHERE id = {id} FOR UPDATE", ct);
        var app = await db.LeaveApplications.FirstAsync(a => a.Id == id, ct);
        var type = await db.LeaveTypes.AsNoTracking().FirstAsync(t => t.Id == app.LeaveTypeId, ct);
        return (app, emp, type);
    }

    /// <summary>Refuses leave that overlaps other pending or approved leave of the employee, or days that already carry an attendance mark.</summary>
    private async Task CheckOverlapAndMarksAsync(LeaveApplication app, LeaveType type, Func<DateOnly, bool> nonWorking, CancellationToken ct)
    {
        var clash = await db.LeaveApplications.AsNoTracking()
            .Where(a => a.EmployeeId == app.EmployeeId && a.Id != app.Id && (a.Status == LeaveStatus.Pending || a.Status == LeaveStatus.Approved)
                && a.FromDate <= app.ToDate && a.ToDate >= app.FromDate)
            .OrderBy(a => a.FromDate).FirstOrDefaultAsync(ct);
        if (clash is not null)
            throw new BusinessRuleException("leave.overlap", $"It overlaps {clash.Status.ToString().ToLowerInvariant()} leave from {clash.FromDate:yyyy-MM-dd} to {clash.ToDate:yyyy-MM-dd}.");
        var days = LeaveDays(app, type, nonWorking).Where(d => d.Fraction == 1).Select(d => d.Date).ToList();
        var marked = await db.AttendanceEntries.AsNoTracking().Where(a => a.EmployeeId == app.EmployeeId && days.Contains(a.Date))
            .OrderBy(a => a.Date).Select(a => a.Date).ToListAsync(ct);
        if (marked.Count > 0)
            throw new BusinessRuleException("leave.marked", $"Attendance is already marked on {string.Join(", ", marked.Select(d => d.ToString("yyyy-MM-dd")))}; clear those marks first.");
        var halves = LeaveDays(app, type, nonWorking).Where(d => d.Fraction < 1).Select(d => d.Date).ToList();
        if (await db.AttendanceEntries.AnyAsync(a => a.EmployeeId == app.EmployeeId && halves.Contains(a.Date) && a.Status == AttendanceStatus.HalfDay, ct))
            throw new BusinessRuleException("leave.marked", "A half-day attendance mark exists on a half day of this leave; mark the other half as present or absent instead.");
    }

    /// <summary>The leave days of an application: each day it covers that counts (working days, or every day when the type counts non-working days), with 0.5 for half days.</summary>
    private static IEnumerable<(DateOnly Date, decimal Fraction)> LeaveDays(LeaveApplication a, LeaveType t, Func<DateOnly, bool> nonWorking)
    {
        for (var d = a.FromDate; d <= a.ToDate; d = d.AddDays(1))
        {
            if (!t.CountNonWorkingDays && nonWorking(d)) continue;
            var half = d == a.FromDate && a.HalfDayStart || d == a.ToDate && a.HalfDayEnd;
            yield return (d, half ? 0.5m : 1m);
        }
    }

    // ------------------------------------------------------------------ attendance

    public async Task<AttendanceSheetView> SheetAsync(Actor actor, DateOnly month, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var (start, end) = (MonthStart(month), MonthEnd(MonthStart(month)));
        var data = await MonthDataAsync(actor, start, branchId, ct);
        var rows = data.Employees.Select(e =>
        {
            var (from, to) = Employed(e, start, end);
            var nonWorking = data.Calendar.IsNonWorking(e.BranchId, start, end);
            var nw = new List<DateOnly>();
            for (var d = from; d <= to; d = d.AddDays(1)) if (nonWorking(d)) nw.Add(d);
            var marks = data.Marks.Where(m => m.EmployeeId == e.Id).OrderBy(m => m.Date).Select(m => new AttendanceDayView(m.Date, m.Status, m.Notes)).ToList();
            var leave = data.Leave.Where(l => l.App.EmployeeId == e.Id)
                .SelectMany(l => LeaveDays(l.App, l.Type, nonWorking).Where(d => d.Date >= start && d.Date <= end)
                    .Select(d => new LeaveDayView(d.Date, d.Fraction, l.Type.Code, l.Type.IsPaid, l.App.Id)))
                .OrderBy(l => l.Date).ToList();
            return new AttendanceEmployeeView(e.Id, e.Code, e.Name, e.BranchId, from, to, nw, marks, leave);
        }).ToList();
        return new(start, data.Locked?.IsLocked == true, data.Calendar.WeeklyOffs, rows);
    }

    public async Task<int> MarkAsync(Actor actor, AttendanceMarkInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrAttendance);
        if (input.Marks is null || input.Marks.Count == 0) throw new BusinessRuleException("attendance.empty", "No attendance marks were sent.");
        if (input.Marks.Count > 5000) throw new BusinessRuleException("attendance.too_many", "Send at most 5000 marks at a time.");
        if (input.Marks.GroupBy(m => (m.EmployeeId, m.Date)).Any(g => g.Count() > 1))
            throw new BusinessRuleException("attendance.duplicate", "The same employee and date appear more than once.");
        if (input.Marks.Any(m => m.Status is { } s && !Enum.IsDefined(s))) throw new BusinessRuleException("attendance.status", "Unknown attendance status.");
        var first = input.Marks.Min(m => m.Date);
        var last = input.Marks.Max(m => m.Date);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialise against month locking.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR SHARE", ct);
        await RequireUnlockedAsync(actor, first, last, ct);
        var ids = input.Marks.Select(m => m.EmployeeId).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        if (emps.Count != ids.Count || emps.Values.Any(e => !actor.CanAccessBranch(e.BranchId)))
            throw new BusinessRuleException("attendance.employee", "One or more employees were not found.");
        var cal = await CalendarAsync(actor.CompanyId, first, last, ct);
        var leave = await (from a in db.LeaveApplications.AsNoTracking()
                           join t in db.LeaveTypes.AsNoTracking() on a.LeaveTypeId equals t.Id
                           where ids.Contains(a.EmployeeId) && a.Status == LeaveStatus.Approved && a.FromDate <= last && a.ToDate >= first
                           select new { App = a, Type = t }).ToListAsync(ct);
        var existing = await db.AttendanceEntries.Where(a => ids.Contains(a.EmployeeId) && a.Date >= first && a.Date <= last).ToListAsync(ct);
        var changed = 0;
        foreach (var m in input.Marks)
        {
            var e = emps[m.EmployeeId];
            var label = $"{e.Code}, {m.Date:yyyy-MM-dd}";
            var current = existing.FirstOrDefault(a => a.EmployeeId == e.Id && a.Date == m.Date);
            if (m.Status is not { } status)
            {
                if (current is not null) { db.AttendanceEntries.Remove(current); changed++; }
                continue;
            }
            if (m.Date < e.DateOfJoining || e.ExitDate is { } x && m.Date > x)
                throw new BusinessRuleException("attendance.employment", $"{label}: outside the employee's employment.");
            if (cal.IsNonWorking(e.BranchId, first, last)(m.Date))
                throw new BusinessRuleException("attendance.non_working", $"{label}: a weekly off or holiday.");
            var nonWorking = cal.IsNonWorking(e.BranchId, first, last);
            var onLeave = leave.Where(l => l.App.EmployeeId == e.Id).SelectMany(l => LeaveDays(l.App, l.Type, nonWorking)).Where(d => d.Date == m.Date).Sum(d => d.Fraction);
            if (onLeave >= 1) throw new BusinessRuleException("attendance.on_leave", $"{label}: on approved leave.");
            if (onLeave > 0 && status == AttendanceStatus.HalfDay)
                throw new BusinessRuleException("attendance.on_leave", $"{label}: half the day is leave; mark the other half as present or absent.");
            var notes = Clean(m.Notes, 200);
            if (current is null)
            {
                db.AttendanceEntries.Add(new AttendanceEntry { CompanyId = actor.CompanyId, EmployeeId = e.Id, Date = m.Date, Status = status, Notes = notes });
                changed++;
            }
            else if (current.Status != status || current.Notes != notes)
            {
                current.Status = status; current.Notes = notes;
                changed++;
            }
        }
        audit.Add(actor.CompanyId, "attendance.marked", "Attendance", actor.CompanyId, new { first, last, marks = input.Marks.Count, changed });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return changed;
    }

    public async Task<AttendanceMonthView> SummaryAsync(Actor actor, DateOnly month, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var start = MonthStart(month);
        var unmarked = await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.UnmarkedAttendance).FirstAsync(ct);
        var locked = await db.AttendanceMonths.AsNoTracking().Include(m => m.Summaries)
            .FirstOrDefaultAsync(m => m.CompanyId == actor.CompanyId && m.Month == start && m.IsLocked, ct);
        if (locked is not null)
        {
            var ids = locked.Summaries.Select(s => s.EmployeeId).ToList();
            var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
            var rows = locked.Summaries.Select(s => (s, e: emps[s.EmployeeId]))
                .Where(x => actor.CanAccessBranch(x.e.BranchId) && (branchId is null || x.e.BranchId == branchId))
                .OrderBy(x => x.e.Code)
                .Select(x => new AttendanceSummaryView(x.e.Id, x.e.Code, x.e.Name, x.e.BranchId, x.s.EmployedDays, x.s.WorkingDays, x.s.NonWorkingDays,
                    x.s.PresentDays, x.s.PaidLeaveDays, x.s.UnpaidLeaveDays, x.s.AbsentDays, x.s.UnmarkedDays, x.s.LopDays, x.s.PayableDays)).ToList();
            return new(start, true, locked.LockedBy, locked.LockedAt, unmarked, rows);
        }
        var data = await MonthDataAsync(actor, start, branchId, ct);
        return new(start, false, null, null, unmarked, Compute(data, start, unmarked));
    }

    public async Task<AttendanceMonthView> LockAsync(Actor actor, DateOnly month, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        if (actor.BranchScope is not null) throw new ForbiddenException("Locking a month covers every branch; it needs a user without a branch restriction.");
        var start = MonthStart(month);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var m = await db.AttendanceMonths.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.Month == start, ct);
        if (m?.IsLocked == true) throw new BusinessRuleException("attendance.locked", $"{start:MMMM yyyy} is already locked.");
        var end = MonthEnd(start);
        var pending = await db.LeaveApplications.CountAsync(a => a.CompanyId == actor.CompanyId && a.Status == LeaveStatus.Pending
            && a.FromDate <= end && a.ToDate >= start, ct);
        if (pending > 0) throw new BusinessRuleException("attendance.pending_leave", $"{pending} leave application(s) in {start:MMMM yyyy} are still pending; approve or reject them first.");
        var unmarked = await db.Companies.Where(c => c.Id == actor.CompanyId).Select(c => c.UnmarkedAttendance).FirstAsync(ct);
        var data = await MonthDataAsync(actor, start, null, ct);
        var rows = Compute(data, start, unmarked);
        if (m is null)
        {
            m = new AttendanceMonth { CompanyId = actor.CompanyId, Month = start };
            db.AttendanceMonths.Add(m);
        }
        m.IsLocked = true; m.LockedBy = actor.UserId; m.LockedAt = DateTimeOffset.UtcNow;
        foreach (var r in rows)
            db.AttendanceSummaries.Add(new AttendanceSummary
            {
                AttendanceMonthId = m.Id, EmployeeId = r.EmployeeId, EmployedDays = r.EmployedDays, WorkingDays = r.WorkingDays, NonWorkingDays = r.NonWorkingDays,
                PresentDays = r.PresentDays, PaidLeaveDays = r.PaidLeaveDays, UnpaidLeaveDays = r.UnpaidLeaveDays, AbsentDays = r.AbsentDays,
                UnmarkedDays = r.UnmarkedDays, LopDays = r.LopDays, PayableDays = r.PayableDays,
            });
        audit.Add(actor.CompanyId, "attendance.locked", nameof(AttendanceMonth), m.Id, new { month = start, employees = rows.Count, lop = rows.Sum(r => r.LopDays) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await SummaryAsync(actor, start, null, ct);
    }

    public async Task<AttendanceMonthView> UnlockAsync(Actor actor, DateOnly month, UnlockInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrApprove);
        if (actor.BranchScope is not null) throw new ForbiddenException("Unlocking a month covers every branch; it needs a user without a branch restriction.");
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("attendance.reason", "Give a reason for unlocking.");
        var start = MonthStart(month);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var m = await db.AttendanceMonths.Include(x => x.Summaries).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.Month == start, ct);
        if (m is null || !m.IsLocked) throw new BusinessRuleException("attendance.not_locked", $"{start:MMMM yyyy} is not locked.");
        if (await db.PayrollRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Month == start && r.Status != PayrollRunStatus.Cancelled, ct))
            throw new BusinessRuleException("attendance.payroll_exists", $"Payroll for {start:MMMM yyyy} uses this attendance; cancel the payroll first.");
        db.AttendanceSummaries.RemoveRange(m.Summaries);
        m.IsLocked = false; m.LockedBy = null; m.LockedAt = null;
        audit.Add(actor.CompanyId, "attendance.unlocked", nameof(AttendanceMonth), m.Id, new { month = start, reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await SummaryAsync(actor, start, null, ct);
    }

    // ------------------------------------------------------------------ month computation

    private sealed record LeaveRow(LeaveApplication App, LeaveType Type);
    private sealed record MonthData(List<Employee> Employees, List<AttendanceEntry> Marks, List<LeaveRow> Leave, Calendar Calendar, AttendanceMonth? Locked);

    private async Task<MonthData> MonthDataAsync(Actor actor, DateOnly start, Guid? branchId, CancellationToken ct)
    {
        var end = MonthEnd(start);
        var q = db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.DateOfJoining <= end && (e.ExitDate == null || e.ExitDate >= start));
        if (actor.BranchScope is { } scope) q = q.Where(e => scope.Contains(e.BranchId));
        if (branchId is { } b) q = q.Where(e => e.BranchId == b);
        var emps = await q.OrderBy(e => e.Code).ToListAsync(ct);
        var ids = emps.Select(e => e.Id).ToList();
        var marks = await db.AttendanceEntries.AsNoTracking().Where(a => ids.Contains(a.EmployeeId) && a.Date >= start && a.Date <= end).ToListAsync(ct);
        var leave = await (from a in db.LeaveApplications.AsNoTracking()
                           join t in db.LeaveTypes.AsNoTracking() on a.LeaveTypeId equals t.Id
                           where ids.Contains(a.EmployeeId) && a.Status == LeaveStatus.Approved && a.FromDate <= end && a.ToDate >= start
                           select new LeaveRow(a, t)).ToListAsync(ct);
        var locked = await db.AttendanceMonths.AsNoTracking().FirstOrDefaultAsync(m => m.CompanyId == actor.CompanyId && m.Month == start, ct);
        return new(emps, marks, leave, await CalendarAsync(actor.CompanyId, start, end, ct), locked);
    }

    private static (DateOnly From, DateOnly To) Employed(Employee e, DateOnly start, DateOnly end) =>
        (e.DateOfJoining > start ? e.DateOfJoining : start, e.ExitDate is { } x && x < end ? x : end);

    /// <summary>
    /// Per employed day: non-working days (weekly offs, holidays) are paid unless taken as leave of a type that counts them. On working days,
    /// approved leave is taken first and the rest of the day follows the attendance mark (absent and half-day absence are loss of pay; an
    /// unmarked remainder follows the company's setting).
    /// </summary>
    private static List<AttendanceSummaryView> Compute(MonthData data, DateOnly start, UnmarkedAttendance unmarkedAs)
    {
        var end = MonthEnd(start);
        var result = new List<AttendanceSummaryView>();
        foreach (var e in data.Employees)
        {
            var (from, to) = Employed(e, start, end);
            var nonWorking = data.Calendar.IsNonWorking(e.BranchId, start, end);
            var leaveByDay = data.Leave.Where(l => l.App.EmployeeId == e.Id)
                .SelectMany(l => LeaveDays(l.App, l.Type, nonWorking).Select(d => (d.Date, d.Fraction, l.Type.IsPaid)))
                .ToLookup(d => d.Date);
            var marks = data.Marks.Where(m => m.EmployeeId == e.Id).ToDictionary(m => m.Date, m => m.Status);
            decimal working = 0, off = 0, present = 0, paid = 0, unpaid = 0, absent = 0, unmarked = 0;
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var dayLeave = leaveByDay[d].ToList();
                var paidPart = Math.Min(1m, dayLeave.Where(l => l.IsPaid).Sum(l => l.Fraction));
                var unpaidPart = Math.Min(1m - paidPart, dayLeave.Where(l => !l.IsPaid).Sum(l => l.Fraction));
                paid += paidPart; unpaid += unpaidPart;
                var rest = 1m - paidPart - unpaidPart;
                if (nonWorking(d)) { off += rest; continue; }
                working += 1;
                if (rest <= 0) continue;
                switch (marks.TryGetValue(d, out var s) ? s : (AttendanceStatus?)null)
                {
                    case AttendanceStatus.Present or AttendanceStatus.OnDuty: present += rest; break;
                    case AttendanceStatus.Absent: absent += rest; break;
                    case AttendanceStatus.HalfDay: present += rest / 2; absent += rest / 2; break;
                    default: unmarked += rest; break;
                }
            }
            var employed = to.DayNumber - from.DayNumber + 1;
            var lop = unpaid + absent + (unmarkedAs == UnmarkedAttendance.Absent ? unmarked : 0);
            result.Add(new AttendanceSummaryView(e.Id, e.Code, e.Name, e.BranchId, employed, working, off, present, paid, unpaid, absent, unmarked, lop, employed - lop));
        }
        return result;
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Calendar(List<DayOfWeek> WeeklyOffs, List<Holiday> Holidays)
    {
        public Func<DateOnly, bool> IsNonWorking(Guid branchId, DateOnly from, DateOnly to)
        {
            var hol = Holidays.Where(h => (h.BranchId == null || h.BranchId == branchId) && h.Date >= from && h.Date <= to).Select(h => h.Date).ToHashSet();
            var offs = WeeklyOffs.ToHashSet();
            return d => offs.Contains(d.DayOfWeek) || hol.Contains(d);
        }
    }

    private async Task<Calendar> CalendarAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var offs = await db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => c.WeeklyOffDays).FirstAsync(ct);
        var hol = await db.Holidays.AsNoTracking().Where(h => h.CompanyId == companyId && h.Date >= from && h.Date <= to).ToListAsync(ct);
        return new(ParseOffs(offs), hol);
    }

    private async Task RequireUnlockedAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var (a, b) = (MonthStart(from), MonthStart(to));
        var locked = await db.AttendanceMonths.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && m.IsLocked && m.Month >= a && m.Month <= b)
            .OrderBy(m => m.Month).Select(m => (DateOnly?)m.Month).FirstOrDefaultAsync(ct);
        if (locked is { } l) throw new BusinessRuleException("attendance.locked", $"Attendance for {l:MMMM yyyy} is locked.");
    }

    private async Task<Employee> VisibleEmployeeAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var e = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (e is null || !actor.CanAccessBranch(e.BranchId)) throw new NotFoundException("Employee not found.");
        return e;
    }

    /// <summary>Locks the employee row (callers hold a transaction) so balance checks and leave decisions for one employee run one at a time.</summary>
    private async Task<Employee> LockEmployeeAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employees WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        return await VisibleEmployeeAsync(actor, id, ct);
    }
}
