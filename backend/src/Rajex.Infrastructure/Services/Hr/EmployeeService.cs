using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Hr;

public record DesignationInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, bool IsActive = true);
public record DesignationView(Guid Id, string Code, string Name, bool IsActive);

public record EmployeePersonalInput(DateOnly? DateOfBirth, Gender? Gender, [MaxLength(254)] string? PersonalEmail, [MaxLength(30)] string? PersonalPhone,
    [MaxLength(1000)] string? Address, [MaxLength(300)] string? EmergencyContact, [MaxLength(10)] string? Pan, [MaxLength(12)] string? Uan,
    [MaxLength(17)] string? EsiNumber, [MaxLength(100)] string? BankName, [MaxLength(20)] string? BankAccountNumber, [MaxLength(11)] string? BankIfsc);
public record EmployeePersonalView(DateOnly? DateOfBirth, Gender? Gender, string? PersonalEmail, string? PersonalPhone, string? Address, string? EmergencyContact,
    string? Pan, string? Uan, string? EsiNumber, string? BankName, string? BankAccountNumber, string? BankIfsc);

/// <summary>
/// <paramref name="Personal"/>: null leaves the personal group unchanged; supplying it needs hr.personal.
/// <paramref name="ChangeDate"/>: effective date recorded on the history entry when organisational fields change (default: today).
/// </summary>
public record EmployeeInput(Guid BranchId, [Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, Guid? DepartmentId, Guid? DesignationId,
    Guid? ManagerId, EmploymentType EmploymentType, DateOnly DateOfJoining, DateOnly? ConfirmationDate, [MaxLength(254)] string? WorkEmail,
    [MaxLength(30)] string? WorkPhone, EmployeePersonalInput? Personal = null, DateOnly? ChangeDate = null, [MaxLength(500)] string? ChangeNotes = null);

public record EmployeeView(Guid Id, Guid BranchId, string Code, string Name, Guid? DepartmentId, string? DepartmentName, Guid? DesignationId, string? DesignationName,
    Guid? ManagerId, string? ManagerName, EmploymentType EmploymentType, DateOnly DateOfJoining, DateOnly? ConfirmationDate, string? WorkEmail, string? WorkPhone,
    EmployeeStatus Status, DateOnly? ExitDate, ExitReason? ExitReason, DateTimeOffset CreatedAt, EmployeePersonalView? Personal);

public record ExitInput(DateOnly ExitDate, ExitReason Reason, [MaxLength(500)] string? Notes);
public record ReinstateInput(DateOnly EffectiveDate, [MaxLength(500)] string? Notes);
public record EmploymentEventView(Guid Id, EmploymentEventType Type, DateOnly EffectiveDate, string Details, string? Notes, Guid? By, DateTimeOffset At);

/// <summary>
/// Employee master and employment history. Directory data needs hr.view; personal, statutory-ID and bank details are returned and
/// accepted only with hr.personal, and are never written to the audit log. Branch-scoped users see their branches' employees only.
/// </summary>
public partial class EmployeeService(RajexDbContext db, AuditWriter audit)
{
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanRx();
    [GeneratedRegex("^[0-9]{12}$")] private static partial Regex UanRx();
    [GeneratedRegex("^[0-9]{10,17}$")] private static partial Regex EsiRx();
    [GeneratedRegex("^[A-Z]{4}0[A-Z0-9]{6}$")] private static partial Regex IfscRx();
    [GeneratedRegex("^[0-9A-Z]{6,20}$")] private static partial Regex AccountRx();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex EmailRx();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);

    // ------------------------------------------------------------------ designations

    public async Task<List<DesignationView>> DesignationsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        return await db.Designations.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId).OrderBy(d => d.Name)
            .Select(d => new DesignationView(d.Id, d.Code, d.Name, d.IsActive)).ToListAsync(ct);
    }

    public async Task<DesignationView> SaveDesignationAsync(Actor actor, Guid? id, DesignationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("designation.required", "Code and name are required.");
        if (await db.Designations.AnyAsync(d => d.CompanyId == actor.CompanyId && d.Code == code && d.Id != id, ct))
            throw new ConflictException("designation.duplicate_code", $"Designation code '{code}' is already used.");
        Designation d;
        if (id is null) { d = new Designation { CompanyId = actor.CompanyId }; db.Designations.Add(d); }
        else d = await db.Designations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Designation not found.");
        d.Code = code; d.Name = input.Name.Trim(); d.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "designation.created" : "designation.updated", nameof(Designation), d.Id, new { d.Code, d.Name, d.IsActive });
        await db.SaveChangesAsync(ct);
        return new DesignationView(d.Id, d.Code, d.Name, d.IsActive);
    }

    // ------------------------------------------------------------------ employees

    public async Task<Paged<EmployeeView>> ListAsync(Actor actor, string? search, EmployeeStatus? status, Guid? branchId, Guid? departmentId, PageRequest page,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var q = Scoped(actor);
        if (status is { } s) q = q.Where(e => e.Status == s);
        if (branchId is { } b) q = q.Where(e => e.BranchId == b);
        if (departmentId is { } d) q = q.Where(e => e.DepartmentId == d);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(e => EF.Functions.ILike(e.Name, t) || EF.Functions.ILike(e.Code, t) || (e.WorkEmail != null && EF.Functions.ILike(e.WorkEmail, t)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(e => e.Name).ThenBy(e => e.Code).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<EmployeeView>(await ViewsAsync(actor, items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<EmployeeView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        var e = await Scoped(actor).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Employee not found.");
        return (await ViewsAsync(actor, [e], ct))[0];
    }

    public async Task<List<EmploymentEventView>> EventsAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrView);
        if (!await Scoped(actor).AnyAsync(x => x.Id == id, ct)) throw new NotFoundException("Employee not found.");
        return await db.EmploymentEvents.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.EmployeeId == id)
            .OrderBy(e => e.EffectiveDate).ThenBy(e => e.CreatedAt)
            .Select(e => new EmploymentEventView(e.Id, e.Type, e.EffectiveDate, e.Details, e.Notes, e.CreatedBy, e.CreatedAt)).ToListAsync(ct);
    }

    public async Task<EmployeeView> SaveAsync(Actor actor, Guid? id, EmployeeInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        if (input.Personal is not null) actor.Require(Permissions.HrPersonal);
        actor.RequireBranch(input.BranchId);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("employee.required", "Employee code and name are required.");
        if (!Enum.IsDefined(input.EmploymentType)) throw new BusinessRuleException("employee.type", "Unknown employment type.");
        if (input.ConfirmationDate is { } cd && cd < input.DateOfJoining) throw new BusinessRuleException("employee.confirmation", "Confirmation date cannot be before the date of joining.");
        var workEmail = Email(input.WorkEmail, "employee.work_email", "Work email");

        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == input.BranchId && b.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("employee.branch", "Branch not found.");
        Department? dept = null; Designation? desig = null;
        if (input.DepartmentId is { } did)
            dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == did && d.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("employee.department", "Department not found.");
        if (input.DesignationId is { } gid)
            desig = await db.Designations.AsNoTracking().FirstOrDefaultAsync(d => d.Id == gid && d.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("employee.designation", "Designation not found.");
        if (await db.Employees.AnyAsync(e => e.CompanyId == actor.CompanyId && e.Code == code && e.Id != id, ct))
            throw new ConflictException("employee.duplicate_code", $"Employee code '{code}' is already used.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        Employee e;
        if (id is null)
        {
            e = new Employee { CompanyId = actor.CompanyId };
            db.Employees.Add(e);
        }
        else
        {
            e = await db.Employees.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Employee not found.");
            actor.RequireBranch(e.BranchId);
        }
        if (input.ManagerId is { } mid)
        {
            if (mid == e.Id) throw new BusinessRuleException("employee.manager", "An employee cannot report to themselves.");
            var mgr = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == mid && x.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("employee.manager", "Reporting manager not found.");
            if (mgr.Status != EmployeeStatus.Active && mgr.Id != e.ManagerId) throw new BusinessRuleException("employee.manager", $"{mgr.Name} has exited and cannot be a new reporting manager.");
            // Walk up the manager chain to refuse cycles.
            var seen = new HashSet<Guid> { e.Id };
            Guid? cur = mid;
            while (cur is { } c)
            {
                if (!seen.Add(c)) throw new BusinessRuleException("employee.manager", "This reporting line would create a loop.");
                cur = await db.Employees.AsNoTracking().Where(x => x.Id == c).Select(x => x.ManagerId).FirstOrDefaultAsync(ct);
            }
        }

        // History entry for organisational changes (and joining on create).
        var changes = new List<string>();
        string Name(Guid? x, IEnumerable<(Guid Id, string Name)> list) => x is null ? "—" : list.FirstOrDefault(i => i.Id == x).Name ?? "?";
        if (id is not null)
        {
            if (e.BranchId != input.BranchId)
            {
                var names = await db.Branches.AsNoTracking().Where(b => b.Id == e.BranchId || b.Id == input.BranchId).Select(b => new { b.Id, b.Name }).ToListAsync(ct);
                changes.Add($"Branch: {names.FirstOrDefault(n => n.Id == e.BranchId)?.Name} → {branch.Name}");
            }
            if (e.DepartmentId != input.DepartmentId)
            {
                var names = await db.Departments.AsNoTracking().Where(d => d.Id == e.DepartmentId || d.Id == input.DepartmentId).Select(d => new { d.Id, d.Name }).ToListAsync(ct);
                changes.Add($"Department: {Name(e.DepartmentId, names.Select(n => (n.Id, n.Name)))} → {Name(input.DepartmentId, names.Select(n => (n.Id, n.Name)))}");
            }
            if (e.DesignationId != input.DesignationId)
            {
                var names = await db.Designations.AsNoTracking().Where(d => d.Id == e.DesignationId || d.Id == input.DesignationId).Select(d => new { d.Id, d.Name }).ToListAsync(ct);
                changes.Add($"Designation: {Name(e.DesignationId, names.Select(n => (n.Id, n.Name)))} → {Name(input.DesignationId, names.Select(n => (n.Id, n.Name)))}");
            }
            if (e.EmploymentType != input.EmploymentType) changes.Add($"Employment type: {e.EmploymentType} → {input.EmploymentType}");
            if (e.DateOfJoining != input.DateOfJoining) changes.Add($"Date of joining corrected: {e.DateOfJoining:yyyy-MM-dd} → {input.DateOfJoining:yyyy-MM-dd}");
            if (e.ConfirmationDate != input.ConfirmationDate && input.ConfirmationDate is { } conf) changes.Add($"Confirmed with effect from {conf:yyyy-MM-dd}");
            if (e.ExitDate is { } ex && input.DateOfJoining > ex) throw new BusinessRuleException("employee.joining", "Date of joining cannot be after the exit date.");
        }

        e.BranchId = input.BranchId; e.Code = code; e.Name = input.Name.Trim(); e.DepartmentId = dept?.Id; e.DesignationId = desig?.Id; e.ManagerId = input.ManagerId;
        e.EmploymentType = input.EmploymentType; e.DateOfJoining = input.DateOfJoining; e.ConfirmationDate = input.ConfirmationDate;
        e.WorkEmail = workEmail; e.WorkPhone = Clean(input.WorkPhone, 30);
        var personalChanged = input.Personal is not null && await ApplyPersonalAsync(actor, e, input.Personal, ct);

        if (id is null)
            db.EmploymentEvents.Add(new EmploymentEvent
            {
                CompanyId = actor.CompanyId, EmployeeId = e.Id, Type = EmploymentEventType.Joined, EffectiveDate = e.DateOfJoining,
                Details = $"Joined {branch.Name}{(desig is null ? "" : $" as {desig.Name}")}{(dept is null ? "" : $", {dept.Name}")} ({e.EmploymentType})",
                Notes = Clean(input.ChangeNotes, 500),
            });
        else if (changes.Count > 0)
            db.EmploymentEvents.Add(new EmploymentEvent
            {
                CompanyId = actor.CompanyId, EmployeeId = e.Id, Type = EmploymentEventType.Changed, EffectiveDate = input.ChangeDate ?? Today,
                Details = string.Join("; ", changes), Notes = Clean(input.ChangeNotes, 500),
            });

        // Personal values are never written to the audit log; only the fact that they changed.
        audit.Add(actor.CompanyId, id is null ? "employee.created" : "employee.updated", nameof(Employee), e.Id,
            new { e.Code, e.Name, e.BranchId, e.DepartmentId, e.DesignationId, e.ManagerId, e.EmploymentType, e.DateOfJoining, e.ConfirmationDate, PersonalDetailsChanged = personalChanged });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("employee.duplicate", "Another employee already has this code or PAN.");
        }
        return (await ViewsAsync(actor, [e], ct))[0];
    }

    private async Task<bool> ApplyPersonalAsync(Actor actor, Employee e, EmployeePersonalInput p, CancellationToken ct)
    {
        var pan = Clean(p.Pan, 10)?.ToUpperInvariant();
        if (pan is not null && !PanRx().IsMatch(pan)) throw new BusinessRuleException("employee.pan", "PAN format is invalid.");
        if (pan is not null && await db.Employees.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Pan == pan && x.Id != e.Id, ct))
            throw new ConflictException("employee.duplicate_pan", "Another employee already has this PAN.");
        var uan = Clean(p.Uan, 12);
        if (uan is not null && !UanRx().IsMatch(uan)) throw new BusinessRuleException("employee.uan", "UAN must be 12 digits.");
        var esi = Clean(p.EsiNumber, 17);
        if (esi is not null && !EsiRx().IsMatch(esi)) throw new BusinessRuleException("employee.esi", "ESI number must be 10–17 digits.");
        var ifsc = Clean(p.BankIfsc, 11)?.ToUpperInvariant();
        if (ifsc is not null && !IfscRx().IsMatch(ifsc)) throw new BusinessRuleException("employee.ifsc", "IFSC must be 11 characters: 4 letters, 0, then 6 letters or digits.");
        var acct = Clean(p.BankAccountNumber, 20)?.Replace(" ", "").ToUpperInvariant();
        if (acct is not null && !AccountRx().IsMatch(acct)) throw new BusinessRuleException("employee.bank_account", "Bank account number must be 6–20 letters or digits.");
        if ((acct is null) != (ifsc is null)) throw new BusinessRuleException("employee.bank", "Give both the bank account number and the IFSC, or neither.");
        if (p.DateOfBirth is { } dob && dob >= e.DateOfJoining) throw new BusinessRuleException("employee.dob", "Date of birth must be before the date of joining.");
        if (p.Gender is { } g && !Enum.IsDefined(g)) throw new BusinessRuleException("employee.gender", "Unknown gender value.");

        var before = (e.DateOfBirth, e.Gender, e.PersonalEmail, e.PersonalPhone, e.Address, e.EmergencyContact, e.Pan, e.Uan, e.EsiNumber, e.BankName, e.BankAccountNumber, e.BankIfsc);
        e.DateOfBirth = p.DateOfBirth; e.Gender = p.Gender; e.PersonalEmail = Email(p.PersonalEmail, "employee.personal_email", "Personal email");
        e.PersonalPhone = Clean(p.PersonalPhone, 30); e.Address = Clean(p.Address, 1000); e.EmergencyContact = Clean(p.EmergencyContact, 300);
        e.Pan = pan; e.Uan = uan; e.EsiNumber = esi; e.BankName = Clean(p.BankName, 100); e.BankAccountNumber = acct; e.BankIfsc = ifsc;
        return before != (e.DateOfBirth, e.Gender, e.PersonalEmail, e.PersonalPhone, e.Address, e.EmergencyContact, e.Pan, e.Uan, e.EsiNumber, e.BankName, e.BankAccountNumber, e.BankIfsc);
    }

    public async Task<EmployeeView> ExitAsync(Actor actor, Guid id, ExitInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        if (!Enum.IsDefined(input.Reason)) throw new BusinessRuleException("employee.exit_reason", "Unknown exit reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LockAsync(actor, id, ct);
        if (e.Status == EmployeeStatus.Exited) throw new BusinessRuleException("employee.already_exited", $"{e.Name} has already exited.");
        if (input.ExitDate < e.DateOfJoining) throw new BusinessRuleException("employee.exit_date", "Exit date cannot be before the date of joining.");
        e.Status = EmployeeStatus.Exited; e.ExitDate = input.ExitDate; e.ExitReason = input.Reason;
        db.EmploymentEvents.Add(new EmploymentEvent
        {
            CompanyId = actor.CompanyId, EmployeeId = e.Id, Type = EmploymentEventType.Exited, EffectiveDate = input.ExitDate,
            Details = $"Exited: {input.Reason}", Notes = Clean(input.Notes, 500),
        });
        audit.Add(actor.CompanyId, "employee.exited", nameof(Employee), e.Id, new { e.Code, input.ExitDate, input.Reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [e], ct))[0];
    }

    public async Task<EmployeeView> ReinstateAsync(Actor actor, Guid id, ReinstateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.HrManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var e = await LockAsync(actor, id, ct);
        if (e.Status != EmployeeStatus.Exited) throw new BusinessRuleException("employee.not_exited", $"{e.Name} has not exited.");
        if (input.EffectiveDate < e.ExitDate) throw new BusinessRuleException("employee.reinstate_date", "Reinstatement cannot be before the exit date.");
        if (await db.FinalSettlements.AnyAsync(f => f.EmployeeId == e.Id && f.ExitDate == e.ExitDate && f.Status != SettlementStatus.Cancelled, ct))
            throw new BusinessRuleException("employee.settled", $"{e.Name} has a full-and-final settlement for this exit; cancel it before reinstating.");
        e.Status = EmployeeStatus.Active; e.ExitDate = null; e.ExitReason = null;
        db.EmploymentEvents.Add(new EmploymentEvent
        {
            CompanyId = actor.CompanyId, EmployeeId = e.Id, Type = EmploymentEventType.Reinstated, EffectiveDate = input.EffectiveDate,
            Details = "Reinstated", Notes = Clean(input.Notes, 500),
        });
        audit.Add(actor.CompanyId, "employee.reinstated", nameof(Employee), e.Id, new { e.Code, input.EffectiveDate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor, [e], ct))[0];
    }

    // ------------------------------------------------------------------ helpers

    private IQueryable<Employee> Scoped(Actor actor)
    {
        var q = db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(e => scope.Contains(e.BranchId));
        return q;
    }

    private async Task<Employee> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        // Callers hold a transaction; the row lock serialises concurrent exit/reinstate requests.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employees WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Employee not found.");
        if (!actor.CanAccessBranch(e.BranchId)) throw new NotFoundException("Employee not found.");
        return e;
    }

    private static string? Email(string? value, string code, string label)
    {
        var v = Clean(value, 254);
        if (v is not null && !EmailRx().IsMatch(v)) throw new BusinessRuleException(code, $"{label} is not a valid email address.");
        return v;
    }

    private async Task<List<EmployeeView>> ViewsAsync(Actor actor, IReadOnlyList<Employee> list, CancellationToken ct)
    {
        var deptIds = list.Where(e => e.DepartmentId is not null).Select(e => e.DepartmentId!.Value).Distinct().ToList();
        var desigIds = list.Where(e => e.DesignationId is not null).Select(e => e.DesignationId!.Value).Distinct().ToList();
        var mgrIds = list.Where(e => e.ManagerId is not null).Select(e => e.ManagerId!.Value).Distinct().ToList();
        var depts = await db.Departments.AsNoTracking().Where(d => deptIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var desigs = await db.Designations.AsNoTracking().Where(d => desigIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, ct);
        var mgrs = await db.Employees.AsNoTracking().Where(m => mgrIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name, ct);
        var personal = actor.Has(Permissions.HrPersonal);
        return list.Select(e => new EmployeeView(e.Id, e.BranchId, e.Code, e.Name, e.DepartmentId, e.DepartmentId is { } d ? depts.GetValueOrDefault(d) : null,
            e.DesignationId, e.DesignationId is { } g ? desigs.GetValueOrDefault(g) : null, e.ManagerId, e.ManagerId is { } m ? mgrs.GetValueOrDefault(m) : null,
            e.EmploymentType, e.DateOfJoining, e.ConfirmationDate, e.WorkEmail, e.WorkPhone, e.Status, e.ExitDate, e.ExitReason, e.CreatedAt,
            personal ? new EmployeePersonalView(e.DateOfBirth, e.Gender, e.PersonalEmail, e.PersonalPhone, e.Address, e.EmergencyContact, e.Pan, e.Uan,
                e.EsiNumber, e.BankName, e.BankAccountNumber, e.BankIfsc) : null)).ToList();
    }
}
