using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Hr;

public record PayrollSettingsView(Guid? SalaryPayableAccountId, Guid? EmployeeAdvanceAccountId);
public record PayrollSettingsInput(Guid SalaryPayableAccountId, Guid EmployeeAdvanceAccountId);

public record AdvanceInput(Guid EmployeeId, DateOnly AdvanceDate, decimal Amount, Guid PaidFromAccountId, decimal MonthlyRecovery, DateOnly RecoverFrom,
    [MaxLength(500)] string? Notes);
public record DecisionInput([MaxLength(500)] string? Note);
public record AdvanceView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, DateOnly AdvanceDate, decimal Amount, Guid PaidFromAccountId,
    decimal MonthlyRecovery, DateOnly RecoverFrom, AdvanceStatus Status, decimal Recovered, decimal Outstanding, Guid? JournalId, string? Notes,
    string? DecisionNote, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt);

public record ReimbursementInput(Guid EmployeeId, DateOnly ClaimDate, [Required, MaxLength(300)] string Description, decimal Amount, Guid ExpenseAccountId);
public record ReimbursementView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, DateOnly ClaimDate, string Description, decimal Amount,
    Guid ExpenseAccountId, ReimbursementStatus Status, Guid? PayrollRunId, string? DecisionNote, Guid? CreatedBy, DateTimeOffset CreatedAt);

public record PayrollRunInput(DateOnly Month);
public record PayslipSummaryView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid BranchId, decimal PayableDays, decimal LopDays,
    decimal Gross, decimal Deductions, decimal AdvanceRecovery, decimal Reimbursements, decimal Net, decimal EmployerContributions, bool Paid);
public record ComponentTotalView(PayslipLineKind Kind, string Code, string Name, decimal Amount);
public record SkippedEmployeeView(Guid EmployeeId, string Code, string Name, [property: ServerText] string Reason);
public record SalaryPaymentView(Guid Id, DateOnly PaymentDate, Guid PaidFromAccountId, decimal Amount, int Employees, string? Reference,
    SalaryPaymentStatus Status, IReadOnlyList<Guid> JournalIds, string? CancelReason, DateTimeOffset CreatedAt);
public record PayrollRunView(Guid Id, DateOnly Month, PayrollRunStatus Status, decimal Gross, decimal Deductions, decimal AdvanceRecovery,
    decimal Reimbursements, decimal Net, decimal EmployerContributions, decimal Paid, IReadOnlyList<Guid> JournalIds, Guid? CreatedBy, DateTimeOffset CreatedAt,
    Guid? SubmittedBy, DateTimeOffset? SubmittedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, string? RejectionReason, string? CancelReason,
    IReadOnlyList<PayslipSummaryView> Payslips, IReadOnlyList<ComponentTotalView> ComponentTotals, IReadOnlyList<SkippedEmployeeView> Skipped,
    IReadOnlyList<SalaryPaymentView> Payments);
public record PayrollRunListItem(Guid Id, DateOnly Month, PayrollRunStatus Status, int Employees, decimal Gross, decimal Net, DateTimeOffset CreatedAt);

public record PayslipLineView(PayslipLineKind Kind, string Code, [property: ServerText] string Name, decimal FullAmount, decimal Amount, [property: ServerText] string? Basis);
/// <summary>Pan, Uan and the masked bank account are filled only for callers with hr.personal.</summary>
public record PayslipView(Guid Id, Guid PayrollRunId, DateOnly Month, PayrollRunStatus RunStatus, Guid EmployeeId, string EmployeeCode, string EmployeeName,
    string? Designation, string? Department, string BranchName, DateOnly DateOfJoining, string? Pan, string? Uan, string? BankAccount, int DaysInMonth,
    decimal PayableDays, decimal LopDays, IReadOnlyList<PayslipLineView> Lines, decimal Gross, decimal Deductions, decimal AdvanceRecovery,
    decimal Reimbursements, decimal Net, decimal EmployerContributions, Guid? SalaryPaymentId, DateOnly? PaidOn);
public record EmployeePayslipItem(Guid Id, Guid PayrollRunId, DateOnly Month, decimal PayableDays, decimal Gross, decimal Deductions, decimal Net, bool Paid);

public record SalaryPaymentInput(DateOnly PaymentDate, Guid PaidFromAccountId, IReadOnlyList<Guid>? EmployeeIds, [MaxLength(100)] string? Reference);
public record CancelInput([Required, MaxLength(500)] string Reason);

public record PayrollSummaryRow(DateOnly Month, PayslipLineKind Kind, string Code, string Name, decimal Amount);
public record PayrollSummaryView(DateOnly From, DateOnly To, int Runs, IReadOnlyList<PayrollSummaryRow> Rows, decimal Gross, decimal Deductions,
    decimal AdvanceRecovery, decimal Reimbursements, decimal Net, decimal EmployerContributions);

/// <summary>
/// Payroll: settings, employee advances, reimbursements, monthly runs (prepared with payroll.manage, approved by a different user with
/// payroll.approve), accrual journals, salary payments, payslips and reports. Runs act on the whole company, so preparing, approving
/// and viewing them needs a user without a branch restriction; branch-restricted users see their branches' payslips per employee.
/// </summary>
public class PayrollService(RajexDbContext db, JournalService journals, AuditWriter audit)
{
    public const string RunSource = "PayrollRun";
    public const string PaymentSource = "SalaryPayment";
    public const string AdvanceSource = "EmployeeAdvance";

    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);
    private static bool Money(decimal v) => v > 0 && decimal.Round(v, 2) == v && v <= JournalRules.MaxLineAmount;
    private static DateOnly MonthEnd(DateOnly m) => m.AddMonths(1).AddDays(-1);

    // ------------------------------------------------------------------ settings

    public async Task<PayrollSettingsView> SettingsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var c = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == actor.CompanyId, ct);
        return new(c.SalaryPayableAccountId, c.EmployeeAdvanceAccountId);
    }

    public async Task<PayrollSettingsView> UpdateSettingsAsync(Actor actor, PayrollSettingsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        await LedgerAsync(actor, input.SalaryPayableAccountId, AccountType.Liability, "payroll.payable_account", "salaries payable", ct);
        await LedgerAsync(actor, input.EmployeeAdvanceAccountId, AccountType.Asset, "payroll.advance_account", "employee advances", ct);
        var c = await db.Companies.FirstAsync(x => x.Id == actor.CompanyId, ct);
        var before = new { c.SalaryPayableAccountId, c.EmployeeAdvanceAccountId };
        c.SalaryPayableAccountId = input.SalaryPayableAccountId;
        c.EmployeeAdvanceAccountId = input.EmployeeAdvanceAccountId;
        audit.Add(c.Id, "payroll.settings_updated", "Company", c.Id, new { before, after = input });
        await db.SaveChangesAsync(ct);
        return new(c.SalaryPayableAccountId, c.EmployeeAdvanceAccountId);
    }

    private async Task<Account> LedgerAsync(Actor actor, Guid id, AccountType type, string code, string label, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || a.IsGroup || !a.IsActive || a.Type != type
            || a.Subtype is AccountSubtype.Payable or AccountSubtype.Receivable or AccountSubtype.Cash or AccountSubtype.Bank or AccountSubtype.Inventory)
            throw new BusinessRuleException(code, $"The {label} ledger must be an active {type.ToString().ToLowerInvariant()} ledger, not a group, control, cash or bank account.");
        return a;
    }

    private async Task BankAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || a.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || a.IsGroup || !a.IsActive)
            throw new BusinessRuleException("payroll.paid_from", "Pay from an active bank or cash ledger.");
    }

    private async Task<(Guid Payable, Guid Advance)> RequireSettingsAsync(Actor actor, CancellationToken ct)
    {
        var c = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == actor.CompanyId, ct);
        if (c.SalaryPayableAccountId is not { } p || c.EmployeeAdvanceAccountId is not { } a)
            throw new BusinessRuleException("payroll.settings", "Set the salaries payable and employee advances ledgers in payroll settings first.");
        return (p, a);
    }

    // ------------------------------------------------------------------ advances

    public async Task<List<AdvanceView>> AdvancesAsync(Actor actor, Guid? employeeId, AdvanceStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var q = from a in db.EmployeeAdvances.AsNoTracking()
                join e in db.Employees.AsNoTracking() on a.EmployeeId equals e.Id
                where a.CompanyId == actor.CompanyId
                select new { a, e };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.e.BranchId));
        if (employeeId is { } eid) q = q.Where(x => x.a.EmployeeId == eid);
        if (status is { } s) q = q.Where(x => x.a.Status == s);
        var rows = await q.OrderByDescending(x => x.a.AdvanceDate).ThenByDescending(x => x.a.CreatedAt).Take(500).ToListAsync(ct);
        var recovered = await RecoveredAsync(rows.Select(r => r.a.Id).ToList(), null, approvedOnly: true, ct);
        return rows.Select(x => AdvanceView(x.a, x.e, recovered.GetValueOrDefault(x.a.Id))).ToList();
    }

    private static AdvanceView AdvanceView(EmployeeAdvance a, Employee e, decimal recovered) => new(a.Id, e.Id, e.Code, e.Name, a.AdvanceDate, a.Amount,
        a.PaidFromAccountId, a.MonthlyRecovery, a.RecoverFrom, a.Status, recovered, a.Status == AdvanceStatus.Approved ? a.Amount - recovered : 0, a.JournalId,
        a.Notes, a.DecisionNote, a.CreatedBy, a.CreatedAt, a.DecidedBy, a.DecidedAt);

    /// <summary>Recovered so far per advance: approved runs only, or every run that is not cancelled (to reserve amounts in drafts too);
    /// recoveries in full-and-final settlements count the same way (approved or paid, or not cancelled).</summary>
    private async Task<Dictionary<Guid, decimal>> RecoveredAsync(List<Guid> advanceIds, Guid? exceptRun, bool approvedOnly, CancellationToken ct)
    {
        var byPayroll = await (from l in db.PayslipLines.AsNoTracking()
                               join p in db.Payslips.AsNoTracking() on l.PayslipId equals p.Id
                               join r in db.PayrollRuns.AsNoTracking() on p.PayrollRunId equals r.Id
                               where l.EmployeeAdvanceId != null && advanceIds.Contains(l.EmployeeAdvanceId.Value) && r.Id != exceptRun
                                   && (approvedOnly ? r.Status == PayrollRunStatus.Approved : r.Status != PayrollRunStatus.Cancelled)
                               group l by l.EmployeeAdvanceId!.Value into g
                               select new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var bySettlement = await (from l in db.FinalSettlementLines.AsNoTracking()
                                  join s in db.FinalSettlements.AsNoTracking() on l.FinalSettlementId equals s.Id
                                  where l.EmployeeAdvanceId != null && advanceIds.Contains(l.EmployeeAdvanceId.Value)
                                      && (approvedOnly ? s.Status == SettlementStatus.Approved || s.Status == SettlementStatus.Paid : s.Status != SettlementStatus.Cancelled)
                                  group l by l.EmployeeAdvanceId!.Value into g
                                  select new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        foreach (var (k, v) in bySettlement) byPayroll[k] = byPayroll.GetValueOrDefault(k) + v;
        return byPayroll;
    }

    public async Task<(AdvanceView View, bool Replayed)> CreateAdvanceAsync(Actor actor, AdvanceInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        if (key is not null && await db.EmployeeAdvances.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await AdvanceAsync(actor, prior.Id, ct), true);
        var emp = await EmployeeAsync(actor, input.EmployeeId, ct);
        if (emp.Status != EmployeeStatus.Active) throw new BusinessRuleException("advance.employee", $"{emp.Name} has exited.");
        if (!Money(input.Amount)) throw new BusinessRuleException("advance.amount", "Enter a positive amount with up to 2 decimals.");
        if (!Money(input.MonthlyRecovery) || input.MonthlyRecovery > input.Amount)
            throw new BusinessRuleException("advance.recovery", "The monthly recovery must be positive and not more than the advance.");
        if (input.RecoverFrom.Day != 1 || input.RecoverFrom < new DateOnly(input.AdvanceDate.Year, input.AdvanceDate.Month, 1))
            throw new BusinessRuleException("advance.recover_from", "Recovery starts on the first of a month, no earlier than the advance's month.");
        if (input.AdvanceDate < emp.DateOfJoining) throw new BusinessRuleException("advance.date", "The advance cannot be dated before the employee joined.");
        await RequireSettingsAsync(actor, ct);
        await BankAsync(actor, input.PaidFromAccountId, ct);
        var a = new EmployeeAdvance
        {
            CompanyId = actor.CompanyId, EmployeeId = emp.Id, BranchId = emp.BranchId, AdvanceDate = input.AdvanceDate, Amount = input.Amount,
            PaidFromAccountId = input.PaidFromAccountId, MonthlyRecovery = input.MonthlyRecovery, RecoverFrom = input.RecoverFrom,
            Status = AdvanceStatus.Pending, Notes = Clean(input.Notes, 500), IdempotencyKey = key,
        };
        db.EmployeeAdvances.Add(a);
        audit.Add(actor.CompanyId, "advance.created", nameof(EmployeeAdvance), a.Id, new { EmployeeCode = emp.Code, a.AdvanceDate });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            db.ChangeTracker.Clear();
            var winner = await db.EmployeeAdvances.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return (await AdvanceAsync(actor, winner.Id, ct), true);
        }
        return (await AdvanceAsync(actor, a.Id, ct), false);
    }

    public async Task<AdvanceView> AdvanceAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var a = await db.EmployeeAdvances.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Advance not found.");
        var e = await EmployeeAsync(actor, a.EmployeeId, ct, "Advance not found.");
        var rec = await RecoveredAsync([a.Id], null, approvedOnly: true, ct);
        return AdvanceView(a, e, rec.GetValueOrDefault(a.Id));
    }

    public async Task<AdvanceView> ApproveAdvanceAsync(Actor actor, Guid id, DecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        var advancesLedger = (await RequireSettingsAsync(actor, ct)).Advance;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAdvanceAsync(actor, id, ct);
        if (a.Status == AdvanceStatus.Approved) return await AdvanceAsync(actor, id, ct); // repeated request
        if (a.Status != AdvanceStatus.Pending) throw new BusinessRuleException("advance.state", $"The advance is {a.Status}.");
        if (a.CreatedBy == actor.UserId) throw new BusinessRuleException("advance.self_approval", "An advance must be approved by someone other than the person who recorded it.");
        var emp = await db.Employees.AsNoTracking().FirstAsync(e => e.Id == a.EmployeeId, ct);
        var j = await journals.PostSystemJournalAsync(actor, a.BranchId, a.AdvanceDate, $"Salary advance to {emp.Name} ({emp.Code})", null, AdvanceSource, a.Id,
        [
            new JournalLineInput(advancesLedger, a.Amount, 0, $"Advance to {emp.Code}", null, PartyType.Employee, emp.Id),
            new JournalLineInput(a.PaidFromAccountId, 0, a.Amount, $"Advance to {emp.Code}"),
        ], ct);
        a.JournalId = j.Id; a.Status = AdvanceStatus.Approved; a.DecidedBy = actor.UserId; a.DecidedAt = DateTimeOffset.UtcNow; a.DecisionNote = Clean(input.Note, 500);
        audit.Add(actor.CompanyId, "advance.approved", nameof(EmployeeAdvance), a.Id, new { journal = j.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await AdvanceAsync(actor, id, ct);
    }

    public async Task<AdvanceView> RejectAdvanceAsync(Actor actor, Guid id, DecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        var note = Clean(input.Note, 500) ?? throw new BusinessRuleException("advance.reason", "Give a reason for rejecting.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAdvanceAsync(actor, id, ct);
        if (a.Status != AdvanceStatus.Pending) throw new BusinessRuleException("advance.state", $"The advance is {a.Status}.");
        a.Status = AdvanceStatus.Rejected; a.DecidedBy = actor.UserId; a.DecidedAt = DateTimeOffset.UtcNow; a.DecisionNote = note;
        audit.Add(actor.CompanyId, "advance.rejected", nameof(EmployeeAdvance), a.Id, new { note });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await AdvanceAsync(actor, id, ct);
    }

    /// <summary>Withdraws a pending advance (payroll.manage) or cancels a paid one that nothing has recovered yet (payroll.approve; reverses its journal).</summary>
    public async Task<AdvanceView> CancelAdvanceAsync(Actor actor, Guid id, CancelInput input, CancellationToken ct = default)
    {
        RequireEither(actor);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("advance.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAdvanceAsync(actor, id, ct);
        if (a.Status is not (AdvanceStatus.Pending or AdvanceStatus.Approved)) throw new BusinessRuleException("advance.state", $"The advance is {a.Status}.");
        actor.Require(a.Status == AdvanceStatus.Approved ? Permissions.PayrollApprove : Permissions.PayrollManage);
        if (a.Status == AdvanceStatus.Approved)
        {
            if ((await RecoveredAsync([a.Id], null, approvedOnly: false, ct)).Count > 0)
                throw new BusinessRuleException("advance.recovered", "Payroll has started recovering this advance; it cannot be cancelled.");
            await journals.ReverseSystemJournalAsync(actor, a.JournalId!.Value, a.AdvanceDate, $"Advance cancelled: {reason}", ct);
        }
        var was = a.Status;
        a.Status = AdvanceStatus.Cancelled; a.DecisionNote = reason; a.DecidedBy = actor.UserId; a.DecidedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "advance.cancelled", nameof(EmployeeAdvance), a.Id, new { was, reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await AdvanceAsync(actor, id, ct);
    }

    private async Task<EmployeeAdvance> LockAdvanceAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employee_advances WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var a = await db.EmployeeAdvances.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Advance not found.");
        if (!actor.CanAccessBranch(a.BranchId)) throw new NotFoundException("Advance not found.");
        return a;
    }

    // ------------------------------------------------------------------ reimbursements

    public async Task<List<ReimbursementView>> ReimbursementsAsync(Actor actor, Guid? employeeId, ReimbursementStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var q = from r in db.Reimbursements.AsNoTracking()
                join e in db.Employees.AsNoTracking() on r.EmployeeId equals e.Id
                where r.CompanyId == actor.CompanyId
                select new { r, e };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.e.BranchId));
        if (employeeId is { } eid) q = q.Where(x => x.r.EmployeeId == eid);
        if (status is { } s) q = q.Where(x => x.r.Status == s);
        return (await q.OrderByDescending(x => x.r.ClaimDate).ThenByDescending(x => x.r.CreatedAt).Take(500).ToListAsync(ct))
            .Select(x => ReimbursementView(x.r, x.e)).ToList();
    }

    private static ReimbursementView ReimbursementView(Reimbursement r, Employee e) => new(r.Id, e.Id, e.Code, e.Name, r.ClaimDate, r.Description, r.Amount,
        r.ExpenseAccountId, r.Status, r.PayrollRunId, r.DecisionNote, r.CreatedBy, r.CreatedAt);

    public async Task<ReimbursementView> CreateReimbursementAsync(Actor actor, ReimbursementInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        var emp = await EmployeeAsync(actor, input.EmployeeId, ct);
        var desc = Clean(input.Description, 300) ?? throw new BusinessRuleException("reimbursement.description", "Describe the claim.");
        if (!Money(input.Amount)) throw new BusinessRuleException("reimbursement.amount", "Enter a positive amount with up to 2 decimals.");
        if (input.ClaimDate < emp.DateOfJoining || emp.ExitDate is { } x && input.ClaimDate > x)
            throw new BusinessRuleException("reimbursement.date", "The claim date falls outside the employee's employment.");
        await LedgerAsync(actor, input.ExpenseAccountId, AccountType.Expense, "reimbursement.account", "expense", ct);
        var r = new Reimbursement
        {
            CompanyId = actor.CompanyId, EmployeeId = emp.Id, ClaimDate = input.ClaimDate, Description = desc, Amount = input.Amount,
            ExpenseAccountId = input.ExpenseAccountId, Status = ReimbursementStatus.Pending,
        };
        db.Reimbursements.Add(r);
        audit.Add(actor.CompanyId, "reimbursement.created", nameof(Reimbursement), r.Id, new { EmployeeCode = emp.Code, r.ClaimDate, r.Amount });
        await db.SaveChangesAsync(ct);
        return ReimbursementView(r, emp);
    }

    public async Task<ReimbursementView> DecideReimbursementAsync(Actor actor, Guid id, bool approve, DecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        var note = Clean(input.Note, 500);
        if (!approve && note is null) throw new BusinessRuleException("reimbursement.reason", "Give a reason for rejecting.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM reimbursements WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var r = await db.Reimbursements.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Claim not found.");
        var emp = await EmployeeAsync(actor, r.EmployeeId, ct, "Claim not found.");
        if (r.Status != ReimbursementStatus.Pending) throw new BusinessRuleException("reimbursement.state", $"The claim is {r.Status}.");
        if (approve && r.CreatedBy == actor.UserId)
            throw new BusinessRuleException("reimbursement.self_approval", "A claim must be approved by someone other than the person who recorded it.");
        r.Status = approve ? ReimbursementStatus.Approved : ReimbursementStatus.Rejected;
        r.DecidedBy = actor.UserId; r.DecidedAt = DateTimeOffset.UtcNow; r.DecisionNote = note;
        audit.Add(actor.CompanyId, approve ? "reimbursement.approved" : "reimbursement.rejected", nameof(Reimbursement), r.Id, new { note });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ReimbursementView(r, emp);
    }

    // ------------------------------------------------------------------ payroll runs

    /// <summary>Cancelling needs payroll.manage for unapproved records and payroll.approve for approved ones; the state decides which.</summary>
    private static void RequireEither(Actor actor)
    {
        if (!actor.Has(Permissions.PayrollManage) && !actor.Has(Permissions.PayrollApprove))
            throw new ForbiddenException("You do not have permission to cancel payroll records.");
    }

    private static void RequireCompanyWide(Actor actor)
    {
        if (actor.BranchScope is not null) throw new ForbiddenException("Payroll runs cover every branch; they need a user without a branch restriction.");
    }

    public async Task<List<PayrollRunListItem>> RunsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        return await db.PayrollRuns.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId).OrderByDescending(r => r.Month).ThenByDescending(r => r.CreatedAt)
            .Select(r => new PayrollRunListItem(r.Id, r.Month, r.Status, r.Payslips.Count, r.Gross, r.Net, r.CreatedAt)).Take(240).ToListAsync(ct);
    }

    public async Task<(PayrollRunView View, bool Replayed)> CreateRunAsync(Actor actor, PayrollRunInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        if (key is not null && await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } prior)
            return (await RunAsync(actor, prior.Id, ct), true);
        var month = new DateOnly(input.Month.Year, input.Month.Month, 1);
        var settings = await RequireSettingsAsync(actor, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialises with attendance locking/unlocking and with other payroll calculations (advance recoveries).
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        if (await db.PayrollRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Month == month && r.Status != PayrollRunStatus.Cancelled, ct))
            throw new ConflictException("payroll.exists", $"A payroll for {month:MMMM yyyy} already exists.");
        var run = new PayrollRun { CompanyId = actor.CompanyId, Month = month, Status = PayrollRunStatus.Draft, IdempotencyKey = key };
        db.PayrollRuns.Add(run);
        await CalculateAsync(actor, run, settings, ct);
        audit.Add(actor.CompanyId, "payroll.created", nameof(PayrollRun), run.Id, new { month, employees = run.Payslips.Count });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } w)
                return (await RunAsync(actor, w.Id, ct), true);
            throw new ConflictException("payroll.exists", $"A payroll for {month:MMMM yyyy} already exists.");
        }
        return (await RunAsync(actor, run.Id, ct), false);
    }

    public async Task<PayrollRunView> RecalculateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        var settings = await RequireSettingsAsync(actor, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status != PayrollRunStatus.Draft) throw new BusinessRuleException("payroll.state", $"Only a draft payroll can be recalculated (it is {run.Status}).");
        await ReleaseAsync(run, ct);
        db.PayslipLines.RemoveRange(run.Payslips.SelectMany(p => p.Lines));
        db.Payslips.RemoveRange(run.Payslips);
        run.Payslips = [];
        await db.SaveChangesAsync(ct);
        await CalculateAsync(actor, run, settings, ct);
        audit.Add(actor.CompanyId, "payroll.recalculated", nameof(PayrollRun), run.Id, new { employees = run.Payslips.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    /// <summary>Builds the payslips of a draft run from the locked attendance month, salary structures, approved advances and claims.</summary>
    private async Task CalculateAsync(Actor actor, PayrollRun run, (Guid Payable, Guid Advance) settings, CancellationToken ct)
    {
        var month = run.Month;
        var end = MonthEnd(month);
        var att = await db.AttendanceMonths.AsNoTracking().Include(m => m.Summaries)
            .FirstOrDefaultAsync(m => m.CompanyId == actor.CompanyId && m.Month == month && m.IsLocked, ct)
            ?? throw new BusinessRuleException("payroll.attendance", $"Lock attendance for {month:MMMM yyyy} before running payroll.");
        var empIds = att.Summaries.Select(s => s.EmployeeId).ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var revisions = (await db.SalaryRevisions.AsNoTracking().Include(r => r.Lines).Where(r => empIds.Contains(r.EmployeeId) && r.EffectiveFrom <= month)
                .ToListAsync(ct))
            .GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.EffectiveFrom).First());
        var compIds = revisions.Values.SelectMany(r => r.Lines).Select(l => l.PayComponentId).Distinct().ToList();
        var comps = await db.PayComponents.AsNoTracking().Include(c => c.Bases).Include(c => c.Rates).Include(c => c.Slabs)
            .Where(c => compIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var branchStates = await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).ToDictionaryAsync(b => b.Id, b => b.StateCode, ct);
        var companyState = await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.StateCode).FirstAsync(ct);
        var advances = await db.EmployeeAdvances.AsNoTracking()
            .Where(a => empIds.Contains(a.EmployeeId) && a.Status == AdvanceStatus.Approved && a.RecoverFrom <= month).OrderBy(a => a.AdvanceDate).ToListAsync(ct);
        var recovered = await RecoveredAsync(advances.Select(a => a.Id).ToList(), run.Id, approvedOnly: false, ct);
        var claims = await db.Reimbursements
            .Where(r => empIds.Contains(r.EmployeeId) && r.Status == ReimbursementStatus.Approved && r.PayrollRunId == null && r.ClaimDate <= end).ToListAsync(ct);

        var problems = new List<string>();
        // Salary days a full-and-final settlement already pays must not be paid again.
        var settled = (await db.FinalSettlements.AsNoTracking()
            .Where(f => empIds.Contains(f.EmployeeId) && f.Status != SettlementStatus.Cancelled && f.SalaryDays > 0 && f.ExitDate >= month && f.ExitDate <= end)
            .Select(f => f.EmployeeId).ToListAsync(ct)).ToHashSet();
        foreach (var s in att.Summaries.OrderBy(s => emps[s.EmployeeId].Code))
        {
            var emp = emps[s.EmployeeId];
            if (settled.Contains(emp.Id))
            {
                problems.Add($"{emp.Code}: a full-and-final settlement already pays salary for {month:MMMM yyyy}.");
                continue;
            }
            if (!revisions.TryGetValue(emp.Id, out var rev)) continue; // reported as skipped
            PayResult pay;
            try
            {
                pay = PayCalculator.Calculate(rev.Lines.Select(l => comps[l.PayComponentId]).ToList(), rev.Lines.ToDictionary(l => l.PayComponentId, l => l.Amount),
                    month, branchStates.GetValueOrDefault(emp.BranchId) ?? companyState, s.PayableDays);
            }
            catch (BusinessRuleException ex) { problems.Add($"{emp.Code}: {ex.Message}"); continue; }

            var slip = new Payslip
            {
                PayrollRunId = run.Id, EmployeeId = emp.Id, BranchId = emp.BranchId, SalaryRevisionId = rev.Id,
                DaysInMonth = DateTime.DaysInMonth(month.Year, month.Month), PayableDays = s.PayableDays, LopDays = s.LopDays,
                Gross = pay.Gross, Deductions = pay.Deductions, EmployerContributions = pay.EmployerContributions,
            };
            var no = 0;
            foreach (var l in pay.Lines)
            {
                var c = comps[l.ComponentId];
                slip.Lines.Add(new PayslipLine
                {
                    PayslipId = slip.Id, LineNo = ++no, Kind = l.Kind switch { PayComponentKind.Earning => PayslipLineKind.Earning, PayComponentKind.Deduction => PayslipLineKind.Deduction, _ => PayslipLineKind.EmployerContribution }, PayComponentId = c.Id, Code = l.Code, Name = l.Name,
                    FullAmount = l.FullAmount, Amount = l.Amount, Basis = l.Basis?.Truncate(200),
                    AccountId = c.Kind == PayComponentKind.Deduction ? c.PayableAccountId!.Value : c.ExpenseAccountId!.Value,
                    ContraAccountId = c.Kind == PayComponentKind.EmployerContribution ? c.PayableAccountId : null,
                });
            }
            foreach (var claim in claims.Where(c => c.EmployeeId == emp.Id).OrderBy(c => c.ClaimDate))
            {
                claim.PayrollRunId = run.Id;
                slip.Reimbursements += claim.Amount;
                slip.Lines.Add(new PayslipLine
                {
                    PayslipId = slip.Id, LineNo = ++no, Kind = PayslipLineKind.Reimbursement, ReimbursementId = claim.Id, Code = "REIMB",
                    Name = claim.Description.Truncate(200), FullAmount = claim.Amount, Amount = claim.Amount, AccountId = claim.ExpenseAccountId,
                });
            }
            foreach (var adv in advances.Where(a => a.EmployeeId == emp.Id))
            {
                var outstanding = adv.Amount - recovered.GetValueOrDefault(adv.Id);
                var room = slip.Gross - slip.Deductions + slip.Reimbursements - slip.AdvanceRecovery;
                var take = Math.Min(Math.Min(adv.MonthlyRecovery, outstanding), Math.Max(0, room));
                if (take <= 0) continue;
                slip.AdvanceRecovery += take;
                slip.Lines.Add(new PayslipLine
                {
                    PayslipId = slip.Id, LineNo = ++no, Kind = PayslipLineKind.AdvanceRecovery, EmployeeAdvanceId = adv.Id, Code = "ADV",
                    Name = $"Advance of {adv.AdvanceDate:dd MMM yyyy}", FullAmount = take, Amount = take, AccountId = settings.Advance,
                    Basis = $"outstanding {outstanding:0.00}",
                });
            }
            slip.Net = slip.Gross - slip.Deductions - slip.AdvanceRecovery + slip.Reimbursements;
            if (slip.Net < 0) problems.Add($"{emp.Code}: deductions of {slip.Deductions:0.00} exceed earnings of {slip.Gross:0.00}.");
            run.Payslips.Add(slip);
        }
        if (problems.Count > 0) throw new BusinessRuleException("payroll.calculation", "Payroll cannot be calculated: " + string.Join(" ", problems.Take(20)));
        run.Gross = run.Payslips.Sum(p => p.Gross);
        run.Deductions = run.Payslips.Sum(p => p.Deductions);
        run.AdvanceRecovery = run.Payslips.Sum(p => p.AdvanceRecovery);
        run.Reimbursements = run.Payslips.Sum(p => p.Reimbursements);
        run.Net = run.Payslips.Sum(p => p.Net);
        run.EmployerContributions = run.Payslips.Sum(p => p.EmployerContributions);
        foreach (var p in run.Payslips) { db.Payslips.Add(p); foreach (var l in p.Lines) db.PayslipLines.Add(l); }
    }

    /// <summary>Frees the reimbursements a run had picked up, so a later run can pay them.</summary>
    private async Task ReleaseAsync(PayrollRun run, CancellationToken ct)
    {
        foreach (var r in await db.Reimbursements.Where(r => r.PayrollRunId == run.Id).ToListAsync(ct)) r.PayrollRunId = null;
    }

    public async Task<PayrollRunView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status == PayrollRunStatus.PendingApproval) return await RunAsync(actor, id, ct);
        if (run.Status != PayrollRunStatus.Draft) throw new BusinessRuleException("payroll.state", $"The payroll is {run.Status}.");
        if (run.Payslips.Count == 0) throw new BusinessRuleException("payroll.empty", "The payroll has no payslips.");
        run.Status = PayrollRunStatus.PendingApproval; run.SubmittedBy = actor.UserId; run.SubmittedAt = DateTimeOffset.UtcNow; run.RejectionReason = null;
        audit.Add(actor.CompanyId, "payroll.submitted", nameof(PayrollRun), run.Id, new { run.Month, run.Net });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    public async Task<PayrollRunView> RejectAsync(Actor actor, Guid id, CancelInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        RequireCompanyWide(actor);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("payroll.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status != PayrollRunStatus.PendingApproval) throw new BusinessRuleException("payroll.state", $"The payroll is {run.Status}.");
        run.Status = PayrollRunStatus.Draft; run.RejectionReason = reason;
        audit.Add(actor.CompanyId, "payroll.rejected", nameof(PayrollRun), run.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    /// <summary>Approves and posts one accrual journal per branch, dated the last day of the month. A repeated request returns the approved run.</summary>
    public async Task<PayrollRunView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        RequireCompanyWide(actor);
        var settings = await RequireSettingsAsync(actor, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status == PayrollRunStatus.Approved) return await RunAsync(actor, id, ct);
        if (run.Status != PayrollRunStatus.PendingApproval) throw new BusinessRuleException("payroll.state", $"Submit the payroll for approval first (it is {run.Status}).");
        if (run.CreatedBy == actor.UserId || run.SubmittedBy == actor.UserId)
            throw new BusinessRuleException("payroll.self_approval", "Payroll must be approved by someone other than the person who prepared it.");
        var names = await db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
        var date = MonthEnd(run.Month);
        foreach (var branch in run.Payslips.GroupBy(p => p.BranchId).OrderBy(g => g.Key))
        {
            var lines = AccrualLines(branch.ToList(), settings, names);
            if (lines.Count == 0) continue;
            var j = await journals.PostSystemJournalAsync(actor, branch.Key, date, $"Payroll for {run.Month:MMMM yyyy}", $"PAY-{run.Month:yyyy-MM}", RunSource, run.Id, lines, ct);
            run.JournalIds.Add(j.Id);
        }
        run.Status = PayrollRunStatus.Approved; run.ApprovedBy = actor.UserId; run.ApprovedAt = DateTimeOffset.UtcNow;
        db.Entry(run).Property(r => r.JournalIds).IsModified = true;
        audit.Add(actor.CompanyId, "payroll.approved", nameof(PayrollRun), run.Id, new { run.Month, run.Net, journals = run.JournalIds.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    private static List<JournalLineInput> AccrualLines(List<Payslip> slips, (Guid Payable, Guid Advance) settings, IReadOnlyDictionary<Guid, string> codes)
    {
        var dr = new Dictionary<Guid, decimal>();
        var cr = new Dictionary<Guid, decimal>();
        void Add(Dictionary<Guid, decimal> d, Guid acc, decimal v) { if (v != 0) d[acc] = d.GetValueOrDefault(acc) + v; }
        var lines = new List<JournalLineInput>();
        foreach (var l in slips.SelectMany(s => s.Lines))
            switch (l.Kind)
            {
                case PayslipLineKind.Earning or PayslipLineKind.Reimbursement: Add(dr, l.AccountId, l.Amount); break;
                case PayslipLineKind.Deduction: Add(cr, l.AccountId, l.Amount); break;
                case PayslipLineKind.EmployerContribution: Add(dr, l.AccountId, l.Amount); Add(cr, l.ContraAccountId!.Value, l.Amount); break;
            }
        lines.AddRange(dr.Where(x => x.Value > 0).Select(x => new JournalLineInput(x.Key, x.Value, 0, "Payroll cost")));
        lines.AddRange(cr.Where(x => x.Value > 0).Select(x => new JournalLineInput(x.Key, 0, x.Value, "Payroll deductions and contributions")));
        foreach (var s in slips.OrderBy(s => codes[s.EmployeeId]))
        {
            foreach (var adv in s.Lines.Where(l => l.Kind == PayslipLineKind.AdvanceRecovery && l.Amount > 0))
                lines.Add(new JournalLineInput(adv.AccountId, 0, adv.Amount, $"Advance recovered from {codes[s.EmployeeId]}", null, PartyType.Employee, s.EmployeeId));
            if (s.Net > 0)
                lines.Add(new JournalLineInput(settings.Payable, 0, s.Net, $"Net pay {codes[s.EmployeeId]}", null, PartyType.Employee, s.EmployeeId));
        }
        return lines;
    }

    /// <summary>Cancels a draft or pending run (payroll.manage), or an approved run with no payments (payroll.approve; reverses its journals).</summary>
    public async Task<PayrollRunView> CancelAsync(Actor actor, Guid id, CancelInput input, CancellationToken ct = default)
    {
        RequireEither(actor);
        RequireCompanyWide(actor);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("payroll.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status == PayrollRunStatus.Cancelled) throw new BusinessRuleException("payroll.state", "The payroll is already cancelled.");
        actor.Require(run.Status == PayrollRunStatus.Approved ? Permissions.PayrollApprove : Permissions.PayrollManage);
        if (run.Status == PayrollRunStatus.Approved)
        {
            if (await db.SalaryPayments.AnyAsync(p => p.PayrollRunId == run.Id && p.Status == SalaryPaymentStatus.Posted, ct))
                throw new BusinessRuleException("payroll.paid", "Salary payments are recorded against this payroll; cancel them first.");
            foreach (var jid in run.JournalIds)
                await journals.ReverseSystemJournalAsync(actor, jid, MonthEnd(run.Month), $"Payroll for {run.Month:MMMM yyyy} cancelled: {reason}", ct);
        }
        await ReleaseAsync(run, ct);
        var was = run.Status;
        run.Status = PayrollRunStatus.Cancelled; run.CancelledBy = actor.UserId; run.CancelledAt = DateTimeOffset.UtcNow; run.CancelReason = reason;
        audit.Add(actor.CompanyId, "payroll.cancelled", nameof(PayrollRun), run.Id, new { was, reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    private async Task<PayrollRun> LockRunAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM payroll_runs WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        return await db.PayrollRuns.Include(r => r.Payslips).ThenInclude(p => p.Lines).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Payroll not found.");
    }

    public async Task<PayrollRunView> RunAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        var run = await db.PayrollRuns.AsNoTracking().Include(r => r.Payslips).ThenInclude(p => p.Lines)
            .FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Payroll not found.");
        var att = await db.AttendanceMonths.AsNoTracking().Include(m => m.Summaries)
            .FirstOrDefaultAsync(m => m.CompanyId == actor.CompanyId && m.Month == run.Month && m.IsLocked, ct);
        var ids = run.Payslips.Select(p => p.EmployeeId).Concat(att?.Summaries.Select(s => s.EmployeeId) ?? []).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var payments = await db.SalaryPayments.AsNoTracking().Where(p => p.PayrollRunId == id).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        var paid = payments.Where(p => p.Status == SalaryPaymentStatus.Posted).Sum(p => p.Amount);
        var slips = run.Payslips.OrderBy(p => emps[p.EmployeeId].Code).Select(p => new PayslipSummaryView(p.Id, p.EmployeeId, emps[p.EmployeeId].Code,
            emps[p.EmployeeId].Name, p.BranchId, p.PayableDays, p.LopDays, p.Gross, p.Deductions, p.AdvanceRecovery, p.Reimbursements, p.Net,
            p.EmployerContributions, p.SalaryPaymentId is not null)).ToList();
        var totals = run.Payslips.SelectMany(p => p.Lines).GroupBy(l => (l.Kind, l.Kind == PayslipLineKind.Reimbursement ? "REIMB" : l.Code))
            .Select(g => new ComponentTotalView(g.Key.Kind, g.Key.Item2, g.Key.Kind == PayslipLineKind.Reimbursement ? "Reimbursements" : g.First().Name, g.Sum(l => l.Amount)))
            .OrderBy(t => t.Kind).ThenBy(t => t.Code).ToList();
        var paidIds = run.Payslips.Select(p => p.EmployeeId).ToHashSet();
        var skipped = (att?.Summaries ?? []).Where(s => !paidIds.Contains(s.EmployeeId) && run.Status != PayrollRunStatus.Cancelled)
            .Select(s => emps[s.EmployeeId]).OrderBy(e => e.Code)
            .Select(e => new SkippedEmployeeView(e.Id, e.Code, e.Name, "No salary structure in force for the month")).ToList();
        return new(run.Id, run.Month, run.Status, run.Gross, run.Deductions, run.AdvanceRecovery, run.Reimbursements, run.Net, run.EmployerContributions,
            paid, run.JournalIds, run.CreatedBy, run.CreatedAt, run.SubmittedBy, run.SubmittedAt, run.ApprovedBy, run.ApprovedAt, run.RejectionReason,
            run.CancelReason, slips, totals, skipped, payments.Select(PaymentView).ToList());
    }

    // ------------------------------------------------------------------ payments

    private static SalaryPaymentView PaymentView(SalaryPayment p) => new(p.Id, p.PaymentDate, p.PaidFromAccountId, p.Amount, p.Employees, p.Reference,
        p.Status, p.JournalIds, p.CancelReason, p.CreatedAt);

    /// <summary>Pays the run's unpaid payslips (all, or the employees given): Dr salaries payable per employee, Cr bank, one journal per branch.</summary>
    public async Task<(SalaryPaymentView View, bool Replayed)> PayAsync(Actor actor, Guid runId, SalaryPaymentInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        if (key is not null && await db.SalaryPayments.AsNoTracking().FirstOrDefaultAsync(p => p.CompanyId == actor.CompanyId && p.IdempotencyKey == key, ct) is { } prior)
            return (PaymentView(prior), true);
        var settings = await RequireSettingsAsync(actor, ct);
        await BankAsync(actor, input.PaidFromAccountId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, runId, ct);
        if (run.Status != PayrollRunStatus.Approved) throw new BusinessRuleException("payroll.state", "Only an approved payroll can be paid.");
        if (input.PaymentDate < MonthEnd(run.Month)) throw new BusinessRuleException("payment.date", "Salaries are paid on or after the last day of the payroll month.");
        var slips = run.Payslips.Where(p => p.SalaryPaymentId is null && p.Net > 0).ToList();
        if (input.EmployeeIds is { Count: > 0 } chosen)
        {
            var set = chosen.ToHashSet();
            if (set.Any(e => run.Payslips.All(p => p.EmployeeId != e))) throw new BusinessRuleException("payment.employee", "An employee is not in this payroll.");
            if (run.Payslips.Any(p => set.Contains(p.EmployeeId) && p.SalaryPaymentId is not null))
                throw new BusinessRuleException("payment.already_paid", "An employee chosen has already been paid.");
            slips = slips.Where(p => set.Contains(p.EmployeeId)).ToList();
        }
        if (slips.Count == 0) throw new BusinessRuleException("payment.nothing", "There is nothing left to pay.");
        var codes = await db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
        var pay = new SalaryPayment
        {
            CompanyId = actor.CompanyId, PayrollRunId = run.Id, PaymentDate = input.PaymentDate, PaidFromAccountId = input.PaidFromAccountId,
            Amount = slips.Sum(s => s.Net), Employees = slips.Count, Reference = Clean(input.Reference, 100), Status = SalaryPaymentStatus.Posted,
            IdempotencyKey = key, PayslipIds = slips.Select(s => s.Id).ToList(),
        };
        db.SalaryPayments.Add(pay);
        foreach (var branch in slips.GroupBy(s => s.BranchId).OrderBy(g => g.Key))
        {
            var lines = branch.OrderBy(s => codes[s.EmployeeId])
                .Select(s => new JournalLineInput(settings.Payable, s.Net, 0, $"Salary paid {codes[s.EmployeeId]}", null, PartyType.Employee, s.EmployeeId)).ToList();
            lines.Add(new JournalLineInput(input.PaidFromAccountId, 0, branch.Sum(s => s.Net), $"Salaries for {run.Month:MMM yyyy}"));
            var j = await journals.PostSystemJournalAsync(actor, branch.Key, input.PaymentDate, $"Salary payment for {run.Month:MMMM yyyy}", pay.Reference,
                PaymentSource, pay.Id, lines, ct);
            pay.JournalIds.Add(j.Id);
        }
        foreach (var s in slips) s.SalaryPaymentId = pay.Id;
        audit.Add(actor.CompanyId, "salary_payment.posted", nameof(SalaryPayment), pay.Id, new { run.Month, pay.Amount, pay.Employees });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return (PaymentView(await db.SalaryPayments.AsNoTracking().FirstAsync(p => p.CompanyId == actor.CompanyId && p.IdempotencyKey == key, ct)), true);
        }
        return (PaymentView(pay), false);
    }

    public async Task<SalaryPaymentView> CancelPaymentAsync(Actor actor, Guid paymentId, CancelInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        RequireCompanyWide(actor);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("payment.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM salary_payments WHERE id = {paymentId} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var pay = await db.SalaryPayments.FirstOrDefaultAsync(p => p.Id == paymentId && p.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Payment not found.");
        if (pay.Status == SalaryPaymentStatus.Cancelled) return PaymentView(pay);
        foreach (var jid in pay.JournalIds)
            await journals.ReverseSystemJournalAsync(actor, jid, pay.PaymentDate, $"Salary payment cancelled: {reason}", ct);
        foreach (var s in await db.Payslips.Where(s => s.SalaryPaymentId == pay.Id).ToListAsync(ct)) s.SalaryPaymentId = null;
        pay.Status = SalaryPaymentStatus.Cancelled; pay.CancelReason = reason;
        audit.Add(actor.CompanyId, "salary_payment.cancelled", nameof(SalaryPayment), pay.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return PaymentView(pay);
    }

    // ------------------------------------------------------------------ payslips & reports

    public async Task<PayslipView> PayslipAsync(Actor actor, Guid runId, Guid employeeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var emp = await EmployeeAsync(actor, employeeId, ct, "Payslip not found.");
        var run = await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Payslip not found.");
        var slip = await db.Payslips.AsNoTracking().Include(p => p.Lines).FirstOrDefaultAsync(p => p.PayrollRunId == runId && p.EmployeeId == employeeId, ct)
            ?? throw new NotFoundException("Payslip not found.");
        var designation = emp.DesignationId is { } did ? await db.Designations.AsNoTracking().Where(d => d.Id == did).Select(d => d.Name).FirstOrDefaultAsync(ct) : null;
        var department = emp.DepartmentId is { } dep ? await db.Departments.AsNoTracking().Where(d => d.Id == dep).Select(d => d.Name).FirstOrDefaultAsync(ct) : null;
        var branch = await db.Branches.AsNoTracking().Where(b => b.Id == slip.BranchId).Select(b => b.Name).FirstAsync(ct);
        DateOnly? paidOn = slip.SalaryPaymentId is { } pid
            ? await db.SalaryPayments.AsNoTracking().Where(p => p.Id == pid).Select(p => (DateOnly?)p.PaymentDate).FirstOrDefaultAsync(ct) : null;
        var personal = actor.Has(Permissions.HrPersonal);
        string? Mask(string? acct) => acct is { Length: > 4 } a ? new string('X', a.Length - 4) + a[^4..] : acct;
        return new(slip.Id, run.Id, run.Month, run.Status, emp.Id, emp.Code, emp.Name, designation, department, branch, emp.DateOfJoining,
            personal ? emp.Pan : null, personal ? emp.Uan : null, personal ? Mask(emp.BankAccountNumber) : null, slip.DaysInMonth, slip.PayableDays, slip.LopDays,
            slip.Lines.OrderBy(l => l.Kind).ThenBy(l => l.LineNo).Select(l => new PayslipLineView(l.Kind, l.Code, l.Name, l.FullAmount, l.Amount, l.Basis)).ToList(),
            slip.Gross, slip.Deductions, slip.AdvanceRecovery, slip.Reimbursements, slip.Net, slip.EmployerContributions, slip.SalaryPaymentId, paidOn);
    }

    /// <summary>An employee's payslips from approved payroll.</summary>
    public async Task<List<EmployeePayslipItem>> EmployeePayslipsAsync(Actor actor, Guid employeeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        await EmployeeAsync(actor, employeeId, ct);
        return await (from p in db.Payslips.AsNoTracking()
                      join r in db.PayrollRuns.AsNoTracking() on p.PayrollRunId equals r.Id
                      where p.EmployeeId == employeeId && r.CompanyId == actor.CompanyId && r.Status == PayrollRunStatus.Approved
                      orderby r.Month descending
                      select new EmployeePayslipItem(p.Id, r.Id, r.Month, p.PayableDays, p.Gross, p.Deductions, p.Net, p.SalaryPaymentId != null)).ToListAsync(ct);
    }

    /// <summary>Component totals by month across approved payroll — the basis for statutory remittances and cost analysis.</summary>
    public async Task<PayrollSummaryView> SummaryAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        var (f, t) = (new DateOnly(from.Year, from.Month, 1), new DateOnly(to.Year, to.Month, 1));
        if (t < f) throw new BusinessRuleException("report.range", "The end month is before the start month.");
        var runs = await db.PayrollRuns.AsNoTracking().Include(r => r.Payslips).ThenInclude(p => p.Lines)
            .Where(r => r.CompanyId == actor.CompanyId && r.Status == PayrollRunStatus.Approved && r.Month >= f && r.Month <= t).ToListAsync(ct);
        var rows = runs.SelectMany(r => r.Payslips.SelectMany(p => p.Lines).Select(l => (r.Month, l)))
            .GroupBy(x => (x.Month, x.l.Kind, Code: x.l.Kind == PayslipLineKind.Reimbursement ? "REIMB" : x.l.Code))
            .Select(g => new PayrollSummaryRow(g.Key.Month, g.Key.Kind, g.Key.Code,
                g.Key.Kind == PayslipLineKind.Reimbursement ? "Reimbursements" : g.First().l.Name, g.Sum(x => x.l.Amount)))
            .OrderBy(r => r.Month).ThenBy(r => r.Kind).ThenBy(r => r.Code).ToList();
        return new(f, t, runs.Count, rows, runs.Sum(r => r.Gross), runs.Sum(r => r.Deductions), runs.Sum(r => r.AdvanceRecovery), runs.Sum(r => r.Reimbursements),
            runs.Sum(r => r.Net), runs.Sum(r => r.EmployerContributions));
    }

    private async Task<Employee> EmployeeAsync(Actor actor, Guid id, CancellationToken ct, string notFound = "Employee not found.")
    {
        var e = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (e is null || !actor.CanAccessBranch(e.BranchId)) throw new NotFoundException(notFound);
        return e;
    }
}
