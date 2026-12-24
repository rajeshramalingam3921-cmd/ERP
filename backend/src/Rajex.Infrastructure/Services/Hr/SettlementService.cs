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

public record SettlementOtherLineInput(SettlementLineKind Kind, [Required, MaxLength(200)] string Description, decimal Amount, Guid AccountId);
public record SettlementInput(Guid EmployeeId, DateOnly SettlementDate, decimal SalaryDays, decimal? GratuityOverride, decimal? LeaveEncashmentOverride,
    [MaxLength(500)] string? OverrideNote, [MaxLength(500)] string? Notes, IReadOnlyList<SettlementOtherLineInput>? OtherLines);
public record SettlementLineView(int LineNo, SettlementLineKind Kind, [property: ServerText] string Description, decimal Amount, Guid AccountId, Guid? ProvisionAccountId,
    decimal ProvisionUsed, [property: ServerText] string? Basis);
public record SettlementView(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid BranchId, string BranchName, DateOnly DateOfJoining,
    DateOnly ExitDate, string? ExitReason, DateOnly SettlementDate, decimal SalaryDays, decimal ServiceYears, decimal LeaveDays, decimal? GratuityOverride,
    decimal? LeaveEncashmentOverride, string? OverrideNote, IReadOnlyList<SettlementLineView> Lines, decimal TotalEarnings, decimal TotalDeductions, decimal Net,
    SettlementStatus Status, string? Notes, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? SubmittedBy, DateTimeOffset? SubmittedAt, Guid? ApprovedBy,
    DateTimeOffset? ApprovedAt, string? RejectionReason, Guid? JournalId, DateOnly? PaymentDate, Guid? PaidFromAccountId, string? PaymentReference,
    Guid? PaymentJournalId, string? CancelReason, string ReviewNotice);
public record SettlementListItem(Guid Id, Guid EmployeeId, string EmployeeCode, string EmployeeName, DateOnly ExitDate, DateOnly SettlementDate, decimal Net,
    SettlementStatus Status, DateTimeOffset CreatedAt);
public record SettlementSuggestion(Guid EmployeeId, DateOnly ExitDate, decimal EmployedDaysInExitMonth, bool PayrollCoversExitMonth, decimal SuggestedSalaryDays,
    bool HasGratuityRule, bool HasLeaveRule, [property: ServerText] string Note);
public record SettlementPaymentInput(DateOnly PaymentDate, Guid PaidFromAccountId, [MaxLength(100)] string? Reference);
public record SettlementReasonInput([Required, MaxLength(500)] string Reason);

/// <summary>
/// Full-and-final settlement of an exited employee. Prepared and submitted with payroll.manage, approved by a different user with
/// payroll.approve, which posts one journal: salary for the days payroll does not pay (earnings, deductions and employer contributions
/// from the salary structure), gratuity and leave encashment (using up the employee's provision first; the rest is expense, a surplus
/// is released to expense), advance recovery, other earnings and deductions, and the net to salaries payable. Paid like salaries; an
/// approved settlement is cancelled by reversal. One settlement per exit.
/// </summary>
public class SettlementService(RajexDbContext db, JournalService journals, ProvisionService provisions, AuditWriter audit)
{
    public const string Source = "FinalSettlement";
    public const string PaymentSource = "FinalSettlementPayment";

    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);
    private static bool Money(decimal v) => v > 0 && decimal.Round(v, 2) == v && v <= JournalRules.MaxLineAmount;
    private static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);

    private async Task<Employee> EmployeeAsync(Actor actor, Guid id, CancellationToken ct, string notFound = "Employee not found.")
    {
        var e = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (e is null || !actor.CanAccessBranch(e.BranchId)) throw new NotFoundException(notFound);
        return e;
    }

    private async Task<(Guid Payable, Guid Advance)> SettingsAsync(Actor actor, CancellationToken ct)
    {
        var c = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == actor.CompanyId, ct);
        if (c.SalaryPayableAccountId is not { } p || c.EmployeeAdvanceAccountId is not { } a)
            throw new BusinessRuleException("payroll.settings", "Set the salaries payable and employee advances ledgers in payroll settings first.");
        return (p, a);
    }

    private static decimal EmployedDays(Employee e, DateOnly exit)
    {
        var first = MonthOf(exit);
        var start = e.DateOfJoining > first ? e.DateOfJoining : first;
        return exit.DayNumber - start.DayNumber + 1;
    }

    private Task<bool> PayrollCoversAsync(Guid employeeId, DateOnly month, CancellationToken ct) =>
        (from p in db.Payslips join r in db.PayrollRuns on p.PayrollRunId equals r.Id
         where p.EmployeeId == employeeId && r.Month == month && r.Status != PayrollRunStatus.Cancelled select p.Id).AnyAsync(ct);

    // ------------------------------------------------------------------ reading

    public async Task<List<SettlementListItem>> ListAsync(Actor actor, SettlementStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var q = from s in db.FinalSettlements.AsNoTracking()
                join e in db.Employees.AsNoTracking() on s.EmployeeId equals e.Id
                where s.CompanyId == actor.CompanyId
                select new { s, e };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.s.BranchId));
        if (status is { } st) q = q.Where(x => x.s.Status == st);
        return await q.OrderByDescending(x => x.s.CreatedAt).Take(500)
            .Select(x => new SettlementListItem(x.s.Id, x.e.Id, x.e.Code, x.e.Name, x.s.ExitDate, x.s.SettlementDate, x.s.Net, x.s.Status, x.s.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<SettlementView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var s = await db.FinalSettlements.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Settlement not found.");
        if (!actor.CanAccessBranch(s.BranchId)) throw new NotFoundException("Settlement not found.");
        var e = await db.Employees.AsNoTracking().FirstAsync(x => x.Id == s.EmployeeId, ct);
        var branch = await db.Branches.AsNoTracking().Where(b => b.Id == s.BranchId).Select(b => b.Name).FirstAsync(ct);
        return new SettlementView(s.Id, e.Id, e.Code, e.Name, s.BranchId, branch, e.DateOfJoining, s.ExitDate, e.ExitReason?.ToString(), s.SettlementDate,
            s.SalaryDays, s.ServiceYears, s.LeaveDays, s.GratuityOverride, s.LeaveEncashmentOverride, s.OverrideNote,
            s.Lines.OrderBy(l => l.LineNo).Select(l => new SettlementLineView(l.LineNo, l.Kind, l.Description, l.Amount, l.AccountId, l.ProvisionAccountId,
                l.ProvisionUsed, l.Basis)).ToList(),
            s.TotalEarnings, s.TotalDeductions, s.Net, s.Status, s.Notes, s.CreatedBy, s.CreatedAt, s.SubmittedBy, s.SubmittedAt, s.ApprovedBy, s.ApprovedAt,
            s.RejectionReason, s.JournalId, s.PaymentDate, s.PaidFromAccountId, s.PaymentReference, s.PaymentJournalId, s.CancelReason, ProvisionService.ReviewNotice);
    }

    /// <summary>Defaults for a new settlement: the exit-month days payroll does not already pay.</summary>
    public async Task<SettlementSuggestion> SuggestAsync(Actor actor, Guid employeeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var e = await EmployeeAsync(actor, employeeId, ct);
        if (e.Status != EmployeeStatus.Exited || e.ExitDate is not { } exit)
            throw new BusinessRuleException("settlement.not_exited", $"{e.Name} has not exited; record the exit first.");
        var covered = await PayrollCoversAsync(e.Id, MonthOf(exit), ct);
        var days = EmployedDays(e, exit);
        var g = await provisions.RuleAsync(actor.CompanyId, ProvisionKind.Gratuity, ct);
        var l = await provisions.RuleAsync(actor.CompanyId, ProvisionKind.LeaveEncashment, ct);
        return new SettlementSuggestion(e.Id, exit, days, covered, covered ? 0 : days, g is { IsActive: true }, l is { IsActive: true },
            covered ? $"Payroll for {exit:MMMM yyyy} already includes {e.Code}; the settlement pays no salary days."
                    : $"No payroll for {exit:MMMM yyyy} includes {e.Code}; the settlement pays the {days:0.#} day(s) employed that month (reduce for loss of pay).");
    }

    // ------------------------------------------------------------------ building

    private async Task ValidateOtherAccountAsync(Actor actor, SettlementOtherLineInput o, int i, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == o.AccountId && x.CompanyId == actor.CompanyId, ct);
        var ok = a is { IsGroup: false, IsActive: true, Subtype: AccountSubtype.None } && (o.Kind == SettlementLineKind.OtherEarning
            ? a.Type == AccountType.Expense
            : a.Type is AccountType.Income or AccountType.Liability or AccountType.Expense);
        if (!ok) throw new BusinessRuleException("settlement.other_account", o.Kind == SettlementLineKind.OtherEarning
            ? $"Other line {i}: an earning is charged to an active expense ledger."
            : $"Other line {i}: a deduction is credited to an active income, liability or expense ledger (not a control, tax, cash or bank account).");
    }

    /// <summary>Works out the lines of a draft from its inputs, the salary structure, provision rules, leave and advances.</summary>
    private async Task BuildAsync(Actor actor, FinalSettlement s, Employee e, SettlementInput input, CancellationToken ct)
    {
        if (e.Status != EmployeeStatus.Exited || e.ExitDate is not { } exit)
            throw new BusinessRuleException("settlement.not_exited", $"{e.Name} has not exited; record the exit first.");
        if (input.SettlementDate < exit) throw new BusinessRuleException("settlement.date", "The settlement date cannot be before the exit date.");
        var employed = EmployedDays(e, exit);
        if (input.SalaryDays < 0 || input.SalaryDays > employed || decimal.Round(input.SalaryDays * 2) != input.SalaryDays * 2)
            throw new BusinessRuleException("settlement.salary_days", $"Salary days must be between 0 and {employed:0.#} (the days employed in {exit:MMMM yyyy}), in half days.");
        if (input.GratuityOverride is { } go && (go < 0 || decimal.Round(go, 2) != go)) throw new BusinessRuleException("settlement.override", "Enter the gratuity as an amount with up to 2 decimals.");
        if (input.LeaveEncashmentOverride is { } lo && (lo < 0 || decimal.Round(lo, 2) != lo)) throw new BusinessRuleException("settlement.override", "Enter the leave encashment as an amount with up to 2 decimals.");
        var overrideNote = Clean(input.OverrideNote, 500);
        if ((input.GratuityOverride is not null || input.LeaveEncashmentOverride is not null) && overrideNote is null)
            throw new BusinessRuleException("settlement.override_note", "Say why the calculated amount is replaced (for example, the advice relied on).");
        var others = input.OtherLines ?? [];
        if (others.Count > 20) throw new BusinessRuleException("settlement.other_lines", "At most 20 other earnings and deductions.");
        var settings = await SettingsAsync(actor, ct);

        var lines = new List<FinalSettlementLine>();
        void Add(SettlementLineKind kind, string desc, decimal amount, Guid account, Guid? contra = null, Guid? provision = null, Guid? component = null,
            Guid? advance = null, string? basis = null)
        {
            if (amount <= 0) return;
            lines.Add(new FinalSettlementLine
            {
                FinalSettlementId = s.Id, LineNo = lines.Count + 1, Kind = kind, Description = desc.Truncate(200), Amount = amount, AccountId = account,
                ContraAccountId = contra, ProvisionAccountId = provision, PayComponentId = component, EmployeeAdvanceId = advance, Basis = basis?.Truncate(300),
            });
        }

        // Salary for the days of the exit month not paid by payroll.
        var month = MonthOf(exit);
        if (input.SalaryDays > 0)
        {
            if (await PayrollCoversAsync(e.Id, month, ct))
                throw new BusinessRuleException("settlement.salary_in_payroll", $"Payroll for {month:MMMM yyyy} already includes {e.Code}; set salary days to 0.");
            var rev = await db.SalaryRevisions.AsNoTracking().Include(r => r.Lines).Where(r => r.EmployeeId == e.Id && r.EffectiveFrom <= month)
                .OrderByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync(ct)
                ?? throw new BusinessRuleException("settlement.no_structure", $"{e.Code} has no salary structure in force for {month:MMMM yyyy}.");
            var compIds = rev.Lines.Select(l => l.PayComponentId).ToList();
            var comps = await db.PayComponents.AsNoTracking().Include(c => c.Bases).Include(c => c.Rates).Include(c => c.Slabs)
                .Where(c => compIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
            var state = await db.Branches.AsNoTracking().Where(b => b.Id == e.BranchId).Select(b => b.StateCode).FirstOrDefaultAsync(ct)
                ?? await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.StateCode).FirstAsync(ct);
            var pay = PayCalculator.Calculate(comps.Values.ToList(), rev.Lines.ToDictionary(l => l.PayComponentId, l => l.Amount), month, state, input.SalaryDays);
            foreach (var l in pay.Lines)
            {
                var c = comps[l.ComponentId];
                var basis = $"{input.SalaryDays:0.#} day(s) of {month:MMM yyyy}" + (l.Basis is null ? "" : $"; {l.Basis}");
                switch (l.Kind)
                {
                    case PayComponentKind.Earning: Add(SettlementLineKind.Earning, l.Name, l.Amount, c.ExpenseAccountId!.Value, component: c.Id, basis: basis); break;
                    case PayComponentKind.Deduction: Add(SettlementLineKind.Deduction, l.Name, l.Amount, c.PayableAccountId!.Value, component: c.Id, basis: basis); break;
                    default: Add(SettlementLineKind.EmployerContribution, l.Name, l.Amount, c.ExpenseAccountId!.Value, c.PayableAccountId, component: c.Id, basis: basis); break;
                }
            }
        }

        // Leave encashment and gratuity under the company's rules, on the exit date.
        var dates = new Dictionary<Guid, DateOnly> { [e.Id] = exit };
        decimal leaveDays = 0, years = ProvisionCalculator.ServiceYears(e.DateOfJoining, exit, ServiceYearsBasis.Exact, 0);
        foreach (var kind in new[] { ProvisionKind.LeaveEncashment, ProvisionKind.Gratuity })
        {
            var overrideAmount = kind == ProvisionKind.Gratuity ? input.GratuityOverride : input.LeaveEncashmentOverride;
            var rule = await provisions.RuleAsync(actor.CompanyId, kind, ct);
            var label = kind == ProvisionKind.Gratuity ? "Gratuity" : "Leave encashment";
            if (rule is not { IsActive: true })
            {
                if (overrideAmount > 0)
                    throw new BusinessRuleException("settlement.no_rule", $"Set up an active {label.ToLowerInvariant()} rule (it names the ledgers) before paying {label.ToLowerInvariant()}.");
                continue;
            }
            var f = (await provisions.FiguresAsync(actor, rule, dates, forPayment: true, ct))[0];
            if (kind == ProvisionKind.Gratuity) years = f.Amount.Years;
            else leaveDays = f.Amount.Days;
            var amount = overrideAmount ?? f.Amount.Amount;
            var kindLine = kind == ProvisionKind.Gratuity ? SettlementLineKind.Gratuity : SettlementLineKind.LeaveEncashment;
            Add(kindLine, label, amount, rule.ExpenseAccountId, provision: rule.ProvisionAccountId,
                basis: overrideAmount is not null ? $"Entered amount (calculated {f.Amount.Amount:0.00}: {f.Amount.Basis})" : f.Amount.Basis);
        }

        // Other earnings first, so recoveries can use them.
        var i = 0;
        foreach (var o in others.Where(o => o.Kind == SettlementLineKind.OtherEarning).Concat(others.Where(o => o.Kind != SettlementLineKind.OtherEarning)))
        {
            i++;
            if (o.Kind is not (SettlementLineKind.OtherEarning or SettlementLineKind.OtherDeduction))
                throw new BusinessRuleException("settlement.other_kind", $"Other line {i}: choose an other earning or an other deduction.");
            var desc = Clean(o.Description, 200) ?? throw new BusinessRuleException("settlement.other_description", $"Other line {i}: describe it.");
            if (!Money(o.Amount)) throw new BusinessRuleException("settlement.other_amount", $"Other line {i}: enter a positive amount with up to 2 decimals.");
            await ValidateOtherAccountAsync(actor, o, i, ct);
            Add(o.Kind, desc, o.Amount, o.AccountId);
        }

        // Outstanding advances, as far as the settlement can cover them.
        var advances = await db.EmployeeAdvances.AsNoTracking().Where(a => a.EmployeeId == e.Id && a.Status == AdvanceStatus.Approved)
            .OrderBy(a => a.AdvanceDate).ToListAsync(ct);
        var recovered = await RecoveredAsync(advances.Select(a => a.Id).ToList(), s.Id, ct);
        foreach (var a in advances)
        {
            var outstanding = a.Amount - recovered.GetValueOrDefault(a.Id);
            var room = Earnings(lines) - Deductions(lines);
            var take = Math.Min(outstanding, Math.Max(0, room));
            Add(SettlementLineKind.AdvanceRecovery, $"Advance of {a.AdvanceDate:dd MMM yyyy}", take, settings.Advance, advance: a.Id,
                basis: $"outstanding {outstanding:0.00}" + (take < outstanding ? $"; {outstanding - take:0.00} remains outstanding" : ""));
        }

        if (lines.Count == 0) throw new BusinessRuleException("settlement.empty", "Nothing to settle: there are no salary days, rule amounts, advances or other lines.");
        s.Lines = lines;
        s.EmployeeId = e.Id; s.BranchId = e.BranchId; s.ExitDate = exit; s.SettlementDate = input.SettlementDate; s.SalaryDays = input.SalaryDays;
        s.ServiceYears = years; s.LeaveDays = leaveDays; s.GratuityOverride = input.GratuityOverride; s.LeaveEncashmentOverride = input.LeaveEncashmentOverride;
        s.OverrideNote = overrideNote; s.Notes = Clean(input.Notes, 500);
        s.TotalEarnings = Earnings(lines); s.TotalDeductions = Deductions(lines); s.Net = s.TotalEarnings - s.TotalDeductions;
        if (s.Net < 0) throw new BusinessRuleException("settlement.negative", $"Deductions exceed earnings by {-s.Net:0.00}; reduce the other deductions.");
    }

    private static decimal Earnings(IEnumerable<FinalSettlementLine> l) =>
        l.Where(x => x.Kind is SettlementLineKind.Earning or SettlementLineKind.Gratuity or SettlementLineKind.LeaveEncashment or SettlementLineKind.OtherEarning).Sum(x => x.Amount);
    private static decimal Deductions(IEnumerable<FinalSettlementLine> l) =>
        l.Where(x => x.Kind is SettlementLineKind.Deduction or SettlementLineKind.OtherDeduction or SettlementLineKind.AdvanceRecovery).Sum(x => x.Amount);

    /// <summary>Recovered so far per advance by payroll runs and settlements that are not cancelled (this settlement excepted).</summary>
    private async Task<Dictionary<Guid, decimal>> RecoveredAsync(List<Guid> advanceIds, Guid exceptSettlement, CancellationToken ct)
    {
        var byPayroll = await (from l in db.PayslipLines
                               join p in db.Payslips on l.PayslipId equals p.Id
                               join r in db.PayrollRuns on p.PayrollRunId equals r.Id
                               where l.EmployeeAdvanceId != null && advanceIds.Contains(l.EmployeeAdvanceId.Value) && r.Status != PayrollRunStatus.Cancelled
                               group l by l.EmployeeAdvanceId!.Value into g
                               select new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var bySettlement = await (from l in db.FinalSettlementLines
                                  join s in db.FinalSettlements on l.FinalSettlementId equals s.Id
                                  where l.EmployeeAdvanceId != null && advanceIds.Contains(l.EmployeeAdvanceId.Value) && s.Status != SettlementStatus.Cancelled
                                        && s.Id != exceptSettlement
                                  group l by l.EmployeeAdvanceId!.Value into g
                                  select new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        foreach (var (k, v) in bySettlement) byPayroll[k] = byPayroll.GetValueOrDefault(k) + v;
        return byPayroll;
    }

    // ------------------------------------------------------------------ workflow

    public async Task<(SettlementView View, bool Replayed)> CreateAsync(Actor actor, SettlementInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        if (key is not null && await db.FinalSettlements.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        var e = await EmployeeAsync(actor, input.EmployeeId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM employees WHERE id = {e.Id} FOR UPDATE", ct);
        if (e.ExitDate is { } x && await db.FinalSettlements.AnyAsync(s => s.EmployeeId == e.Id && s.ExitDate == x && s.Status != SettlementStatus.Cancelled, ct))
            throw new ConflictException("settlement.exists", $"A full-and-final settlement for {e.Name}'s exit on {x:dd MMM yyyy} already exists.");
        var s = new FinalSettlement { CompanyId = actor.CompanyId, Status = SettlementStatus.Draft, IdempotencyKey = key };
        await BuildAsync(actor, s, e, input, ct);
        db.FinalSettlements.Add(s);
        audit.Add(actor.CompanyId, "settlement.created", nameof(FinalSettlement), s.Id, new { EmployeeCode = e.Code, s.ExitDate });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.FinalSettlements.AsNoTracking().FirstOrDefaultAsync(z => z.CompanyId == actor.CompanyId && z.IdempotencyKey == key, ct) is { } w)
                return (await GetAsync(actor, w.Id, ct), true);
            throw new ConflictException("settlement.exists", $"A full-and-final settlement for {e.Name}'s exit already exists.");
        }
        return (await GetAsync(actor, s.Id, ct), false);
    }

    private async Task<FinalSettlement> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM final_settlements WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var s = await db.FinalSettlements.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Settlement not found.");
        if (!actor.CanAccessBranch(s.BranchId)) throw new NotFoundException("Settlement not found.");
        return s;
    }

    public async Task<SettlementView> UpdateAsync(Actor actor, Guid id, SettlementInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status != SettlementStatus.Draft) throw new BusinessRuleException("settlement.state", $"Only a draft can be changed (it is {s.Status}).");
        if (input.EmployeeId != s.EmployeeId) throw new BusinessRuleException("settlement.employee", "The employee of a settlement cannot be changed.");
        var e = await EmployeeAsync(actor, s.EmployeeId, ct);
        if (e.ExitDate != s.ExitDate) throw new BusinessRuleException("settlement.exit_changed", "The employee's exit has changed; cancel this settlement and start a new one.");
        db.FinalSettlementLines.RemoveRange(s.Lines);
        s.Lines = [];
        await db.SaveChangesAsync(ct);
        await BuildAsync(actor, s, e, input, ct);
        foreach (var l in s.Lines) db.FinalSettlementLines.Add(l);
        audit.Add(actor.CompanyId, "settlement.updated", nameof(FinalSettlement), s.Id, new { s.Net });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<SettlementView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == SettlementStatus.PendingApproval) return await GetAsync(actor, id, ct);
        if (s.Status != SettlementStatus.Draft) throw new BusinessRuleException("settlement.state", $"The settlement is {s.Status}.");
        s.Status = SettlementStatus.PendingApproval; s.SubmittedBy = actor.UserId; s.SubmittedAt = DateTimeOffset.UtcNow; s.RejectionReason = null;
        audit.Add(actor.CompanyId, "settlement.submitted", nameof(FinalSettlement), s.Id, new { s.Net });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<SettlementView> RejectAsync(Actor actor, Guid id, SettlementReasonInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("settlement.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status != SettlementStatus.PendingApproval) throw new BusinessRuleException("settlement.state", $"The settlement is {s.Status}.");
        s.Status = SettlementStatus.Draft; s.RejectionReason = reason;
        audit.Add(actor.CompanyId, "settlement.rejected", nameof(FinalSettlement), s.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Approves and posts the settlement. A repeated request returns the approved settlement without posting again.</summary>
    public async Task<SettlementView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        var settings = await SettingsAsync(actor, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Serialises with provision runs and payroll calculation, which read the same provision and advance balances.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status is SettlementStatus.Approved or SettlementStatus.Paid) return await GetAsync(actor, id, ct);
        if (s.Status != SettlementStatus.PendingApproval) throw new BusinessRuleException("settlement.state", $"Submit the settlement for approval first (it is {s.Status}).");
        if (s.CreatedBy == actor.UserId || s.SubmittedBy == actor.UserId)
            throw new BusinessRuleException("settlement.self_approval", "A settlement must be approved by someone other than the person who prepared it.");
        var e = await db.Employees.AsNoTracking().FirstAsync(x => x.Id == s.EmployeeId, ct);
        if (e.Status != EmployeeStatus.Exited || e.ExitDate != s.ExitDate)
            throw new BusinessRuleException("settlement.exit_changed", "The employee's exit has changed; cancel this settlement and start a new one.");
        if (s.SalaryDays > 0 && await PayrollCoversAsync(e.Id, MonthOf(s.ExitDate), ct))
            throw new BusinessRuleException("settlement.salary_in_payroll", $"Payroll for {s.ExitDate:MMMM yyyy} now includes {e.Code}; return the settlement and set salary days to 0.");
        var advanceLines = s.Lines.Where(l => l.EmployeeAdvanceId is not null).ToList();
        if (advanceLines.Count > 0)
        {
            var amounts = await db.EmployeeAdvances.AsNoTracking().Where(a => advanceLines.Select(l => l.EmployeeAdvanceId!.Value).Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, ct);
            var recovered = await RecoveredAsync(amounts.Keys.ToList(), s.Id, ct);
            foreach (var l in advanceLines)
                if (amounts[l.EmployeeAdvanceId!.Value] is not { Status: AdvanceStatus.Approved } a || a.Amount - recovered.GetValueOrDefault(a.Id) < l.Amount)
                    throw new BusinessRuleException("settlement.recalculate", "Advances have changed since the settlement was prepared; return it to draft and save it again.");
        }

        var journalLines = new List<JournalLineInput>();
        foreach (var l in s.Lines.OrderBy(l => l.LineNo))
        {
            var d = $"{l.Description} - {e.Code}";
            switch (l.Kind)
            {
                case SettlementLineKind.Earning or SettlementLineKind.OtherEarning:
                    journalLines.Add(new JournalLineInput(l.AccountId, l.Amount, 0, d)); break;
                case SettlementLineKind.EmployerContribution:
                    journalLines.Add(new JournalLineInput(l.AccountId, l.Amount, 0, d));
                    journalLines.Add(new JournalLineInput(l.ContraAccountId!.Value, 0, l.Amount, d)); break;
                case SettlementLineKind.Deduction or SettlementLineKind.OtherDeduction:
                    journalLines.Add(new JournalLineInput(l.AccountId, 0, l.Amount, d)); break;
                case SettlementLineKind.AdvanceRecovery:
                    journalLines.Add(new JournalLineInput(l.AccountId, 0, l.Amount, d, null, PartyType.Employee, e.Id)); break;
                case SettlementLineKind.Gratuity or SettlementLineKind.LeaveEncashment:
                    var balance = Math.Max(0, (await provisions.HeldAsync(actor.CompanyId, l.ProvisionAccountId!.Value, null, [e.Id], ct)).GetValueOrDefault(e.Id));
                    l.ProvisionUsed = balance;
                    if (balance > 0) journalLines.Add(new JournalLineInput(l.ProvisionAccountId!.Value, balance, 0, $"{d}: provision used", null, PartyType.Employee, e.Id));
                    var rest = l.Amount - balance;
                    if (rest > 0) journalLines.Add(new JournalLineInput(l.AccountId, rest, 0, $"{d}: above provision"));
                    else if (rest < 0) journalLines.Add(new JournalLineInput(l.AccountId, 0, -rest, $"{d}: surplus provision released"));
                    break;
            }
        }
        if (s.Net > 0) journalLines.Add(new JournalLineInput(settings.Payable, 0, s.Net, $"Full and final settlement payable to {e.Code}", null, PartyType.Employee, e.Id));
        var j = await journals.PostSystemJournalAsync(actor, s.BranchId, s.SettlementDate, $"Full and final settlement of {e.Name} ({e.Code})", null, Source, s.Id,
            journalLines, ct);

        // Encashed leave leaves the balance.
        if (s.LeaveDays > 0 && s.Lines.Any(l => l.Kind == SettlementLineKind.LeaveEncashment))
            await DebitLeaveAsync(actor, s, e, ct);

        s.JournalId = j.Id; s.Status = SettlementStatus.Approved; s.ApprovedBy = actor.UserId; s.ApprovedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "settlement.approved", nameof(FinalSettlement), s.Id, new { journal = j.Number, s.Net });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    private static string EncashNote(Guid settlementId) => $"Encashed in full and final settlement {settlementId:N}";

    private async Task DebitLeaveAsync(Actor actor, FinalSettlement s, Employee e, CancellationToken ct)
    {
        var rule = await provisions.RuleAsync(actor.CompanyId, ProvisionKind.LeaveEncashment, ct)
            ?? throw new BusinessRuleException("settlement.no_rule", "The leave encashment rule is missing.");
        var balances = (await provisions.LeaveBalancesAsync(actor, rule, new Dictionary<Guid, DateOnly> { [e.Id] = s.ExitDate }, ct))[e.Id];
        var codes = await db.LeaveTypes.AsNoTracking().Where(t => balances.Keys.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Code, ct);
        var left = s.LeaveDays;
        foreach (var (type, bal) in balances.Where(b => b.Value > 0).OrderBy(b => codes[b.Key]))
        {
            if (left <= 0) break;
            var take = Math.Min(bal, left);
            db.LeaveLedger.Add(new LeaveLedgerEntry
            {
                CompanyId = actor.CompanyId, EmployeeId = e.Id, LeaveTypeId = type, Date = s.ExitDate, Kind = LeaveLedgerKind.Adjustment, Days = -take,
                Notes = EncashNote(s.Id),
            });
            left -= take;
        }
        if (left > 0) throw new BusinessRuleException("settlement.recalculate", "Leave balances have changed since the settlement was prepared; return it to draft and save it again.");
    }

    public async Task<(SettlementView View, bool Replayed)> PayAsync(Actor actor, Guid id, SettlementPaymentInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        if (key is not null && await db.FinalSettlements.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.PaymentIdempotencyKey == key, ct) is { } prior)
            return (await GetAsync(actor, prior.Id, ct), true);
        var settings = await SettingsAsync(actor, ct);
        var bank = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == input.PaidFromAccountId && x.CompanyId == actor.CompanyId, ct);
        if (bank is null || bank.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || bank.IsGroup || !bank.IsActive)
            throw new BusinessRuleException("payroll.paid_from", "Pay from an active bank or cash ledger.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == SettlementStatus.Paid) throw new BusinessRuleException("settlement.paid", "The settlement has already been paid.");
        if (s.Status != SettlementStatus.Approved) throw new BusinessRuleException("settlement.state", "Only an approved settlement can be paid.");
        if (s.Net <= 0) throw new BusinessRuleException("payment.nothing", "There is nothing to pay.");
        if (input.PaymentDate < s.SettlementDate) throw new BusinessRuleException("payment.date", "Pay on or after the settlement date.");
        var e = await db.Employees.AsNoTracking().FirstAsync(x => x.Id == s.EmployeeId, ct);
        var reference = Clean(input.Reference, 100);
        var j = await journals.PostSystemJournalAsync(actor, s.BranchId, input.PaymentDate, $"Full and final settlement paid to {e.Name} ({e.Code})", reference,
            PaymentSource, s.Id,
            [
                new JournalLineInput(settings.Payable, s.Net, 0, $"Settlement paid {e.Code}", null, PartyType.Employee, e.Id),
                new JournalLineInput(input.PaidFromAccountId, 0, s.Net, $"Settlement paid {e.Code}"),
            ], ct);
        s.Status = SettlementStatus.Paid; s.PaymentDate = input.PaymentDate; s.PaidFromAccountId = input.PaidFromAccountId; s.PaymentReference = reference;
        s.PaymentJournalId = j.Id; s.PaymentIdempotencyKey = key;
        audit.Add(actor.CompanyId, "settlement.paid", nameof(FinalSettlement), s.Id, new { s.Net, journal = j.Number });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var w = await db.FinalSettlements.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.PaymentIdempotencyKey == key, ct);
            return (await GetAsync(actor, w.Id, ct), true);
        }
        return (await GetAsync(actor, id, ct), false);
    }

    public async Task<SettlementView> CancelPaymentAsync(Actor actor, Guid id, SettlementReasonInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("settlement.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status != SettlementStatus.Paid) throw new BusinessRuleException("settlement.state", "The settlement has no payment to cancel.");
        await journals.ReverseSystemJournalAsync(actor, s.PaymentJournalId!.Value, s.PaymentDate!.Value, $"Settlement payment cancelled: {reason}", ct);
        audit.Add(actor.CompanyId, "settlement.payment_cancelled", nameof(FinalSettlement), s.Id, new { reason, journal = s.PaymentJournalId });
        s.Status = SettlementStatus.Approved; s.PaymentDate = null; s.PaidFromAccountId = null; s.PaymentReference = null; s.PaymentJournalId = null;
        s.PaymentIdempotencyKey = null;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Withdraws a draft or pending settlement (payroll.manage) or cancels an approved, unpaid one by reversal (payroll.approve).</summary>
    public async Task<SettlementView> CancelAsync(Actor actor, Guid id, SettlementReasonInput input, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.PayrollManage) && !actor.Has(Permissions.PayrollApprove))
            throw new ForbiddenException("You do not have permission to cancel settlements.");
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("settlement.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == SettlementStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (s.Status == SettlementStatus.Paid) throw new BusinessRuleException("settlement.paid", "Cancel the payment first.");
        actor.Require(s.Status == SettlementStatus.Approved ? Permissions.PayrollApprove : Permissions.PayrollManage);
        if (s.Status == SettlementStatus.Approved)
        {
            await journals.ReverseSystemJournalAsync(actor, s.JournalId!.Value, s.SettlementDate, $"Full and final settlement cancelled: {reason}", ct);
            var debits = await db.LeaveLedger.AsNoTracking()
                .Where(l => l.EmployeeId == s.EmployeeId && l.Kind == LeaveLedgerKind.Adjustment && l.Notes == EncashNote(s.Id))
                .ToListAsync(ct);
            foreach (var d in debits)
                db.LeaveLedger.Add(new LeaveLedgerEntry
                {
                    CompanyId = d.CompanyId, EmployeeId = d.EmployeeId, LeaveTypeId = d.LeaveTypeId, Date = d.Date, Kind = LeaveLedgerKind.Reversal, Days = -d.Days,
                    Notes = $"Settlement cancelled {s.Id:N}",
                });
        }
        var was = s.Status;
        s.Status = SettlementStatus.Cancelled; s.CancelledBy = actor.UserId; s.CancelledAt = DateTimeOffset.UtcNow; s.CancelReason = reason;
        audit.Add(actor.CompanyId, "settlement.cancelled", nameof(FinalSettlement), s.Id, new { was, reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }
}
