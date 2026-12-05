using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Hr;

public record PayRateInput(DateOnly EffectiveFrom, decimal Rate, decimal? BaseCeiling, decimal? MaxAmount, decimal? EligibleGrossLimit);
public record PaySlabInput(DateOnly EffectiveFrom, [MaxLength(2)] string? StateCode, decimal MinGross, decimal? MaxGross, decimal Amount);
public record PayComponentInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, PayComponentKind Kind, PayCalculation Calculation,
    bool Prorate, bool RoundToRupee, Guid? ExpenseAccountId, Guid? PayableAccountId, int DisplayOrder, bool IsActive,
    IReadOnlyList<Guid>? BaseComponentIds, IReadOnlyList<PayRateInput>? Rates, IReadOnlyList<PaySlabInput>? Slabs);
public record PayComponentView(Guid Id, string Code, string Name, PayComponentKind Kind, PayCalculation Calculation, bool Prorate, bool RoundToRupee,
    Guid? ExpenseAccountId, Guid? PayableAccountId, int DisplayOrder, bool IsActive, IReadOnlyList<Guid> BaseComponentIds,
    IReadOnlyList<PayRateInput> Rates, IReadOnlyList<PaySlabInput> Slabs);

public record SalaryLineInput(Guid ComponentId, decimal? Amount);
public record SalaryRevisionInput(DateOnly EffectiveFrom, [MaxLength(500)] string? Notes, [Required] IReadOnlyList<SalaryLineInput> Lines);
public record SalaryLineView(Guid ComponentId, string Code, string Name, PayComponentKind Kind, PayCalculation Calculation, decimal? Amount);
public record SalaryRevisionView(Guid Id, DateOnly EffectiveFrom, string? Notes, IReadOnlyList<SalaryLineView> Lines, Guid? CreatedBy, DateTimeOffset CreatedAt);
public record SalaryPreviewView(Guid EmployeeId, DateOnly Month, Guid RevisionId, DateOnly RevisionFrom, string? StateCode, int DaysInMonth, decimal PayableDays,
    IReadOnlyList<PayLine> Lines, decimal FullGross, decimal Gross, decimal Deductions, decimal Net, decimal EmployerContributions, decimal CostToCompany);

/// <summary>
/// Pay components and employees' salary structures. Everything here needs payroll.view or payroll.manage — hr permissions alone do not
/// reveal pay — and branch-scoped users reach only their branches' employees. Salary amounts are not written to the audit log.
/// </summary>
public class SalaryService(RajexDbContext db, AuditWriter audit)
{
    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);

    // ------------------------------------------------------------------ components

    public async Task<List<PayComponentView>> ComponentsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var list = await db.PayComponents.AsNoTracking().Include(c => c.Bases).Include(c => c.Rates).Include(c => c.Slabs)
            .Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Kind).ThenBy(c => c.DisplayOrder).ThenBy(c => c.Code).ToListAsync(ct);
        return list.Select(View).ToList();
    }

    private static PayComponentView View(PayComponent c) => new(c.Id, c.Code, c.Name, c.Kind, c.Calculation, c.Prorate, c.RoundToRupee, c.ExpenseAccountId,
        c.PayableAccountId, c.DisplayOrder, c.IsActive, c.Bases.Select(b => b.BaseComponentId).ToList(),
        c.Rates.OrderBy(r => r.EffectiveFrom).Select(r => new PayRateInput(r.EffectiveFrom, r.Rate, r.BaseCeiling, r.MaxAmount, r.EligibleGrossLimit)).ToList(),
        c.Slabs.OrderBy(s => s.EffectiveFrom).ThenBy(s => s.StateCode).ThenBy(s => s.MinGross)
            .Select(s => new PaySlabInput(s.EffectiveFrom, s.StateCode, s.MinGross, s.MaxGross, s.Amount)).ToList());

    public async Task<PayComponentView> SaveComponentAsync(Actor actor, Guid? id, PayComponentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        var code = Clean(input.Code, 20)?.ToUpperInvariant() ?? throw new BusinessRuleException("pay_component.required", "Code is required.");
        var name = Clean(input.Name, 200) ?? throw new BusinessRuleException("pay_component.required", "Name is required.");
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Calculation)) throw new BusinessRuleException("pay_component.type", "Unknown kind or calculation.");
        if (input.Kind == PayComponentKind.Earning && input.Calculation == PayCalculation.Slab)
            throw new BusinessRuleException("pay_component.calculation", "Slab amounts are for deductions and employer contributions.");

        await AccountAsync(actor, input.ExpenseAccountId, input.Kind is PayComponentKind.Earning or PayComponentKind.EmployerContribution, AccountType.Expense, "expense", ct);
        await AccountAsync(actor, input.PayableAccountId, input.Kind is PayComponentKind.Deduction or PayComponentKind.EmployerContribution, AccountType.Liability, "payable", ct);

        var bases = (input.BaseComponentIds ?? []).Distinct().ToList();
        var rates = input.Rates ?? [];
        var slabs = input.Slabs ?? [];
        switch (input.Calculation)
        {
            case PayCalculation.Fixed:
                if (bases.Count > 0 || rates.Count > 0 || slabs.Count > 0)
                    throw new BusinessRuleException("pay_component.calculation", "A fixed component takes its amount from each salary structure; it has no base, rates or slabs.");
                break;
            case PayCalculation.PercentOfBase:
                if (slabs.Count > 0) throw new BusinessRuleException("pay_component.calculation", "A percentage component has rates, not slabs.");
                if (bases.Count == 0) throw new BusinessRuleException("pay_component.base", "Choose the fixed earnings the percentage applies to.");
                if (rates.Count == 0) throw new BusinessRuleException("pay_component.rates", "Add at least one dated rate.");
                if (id is { } self && bases.Contains(self)) throw new BusinessRuleException("pay_component.base", "A component cannot be part of its own base.");
                var found = await db.PayComponents.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && bases.Contains(c.Id)).ToListAsync(ct);
                if (found.Count != bases.Count || found.Any(c => c.Kind != PayComponentKind.Earning || c.Calculation != PayCalculation.Fixed))
                    throw new BusinessRuleException("pay_component.base", "The base must be made of fixed earning components.");
                ValidateRates(input.Kind, rates);
                break;
            case PayCalculation.Slab:
                if (bases.Count > 0 || rates.Count > 0) throw new BusinessRuleException("pay_component.calculation", "A slab component has slabs, not a base or rates.");
                if (slabs.Count == 0) throw new BusinessRuleException("pay_component.slabs", "Add at least one slab.");
                ValidateSlabs(slabs);
                break;
        }

        PayComponent c;
        if (id is null)
        {
            c = new PayComponent { CompanyId = actor.CompanyId };
            db.PayComponents.Add(c);
        }
        else
        {
            c = await db.PayComponents.Include(x => x.Bases).Include(x => x.Rates).Include(x => x.Slabs)
                .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Pay component not found.");
            if ((c.Kind != input.Kind || c.Calculation != input.Calculation) && await db.SalaryRevisionLines.AnyAsync(l => l.PayComponentId == c.Id, ct))
                throw new BusinessRuleException("pay_component.in_use", "The component is used in salary structures; its kind and calculation cannot change.");
            if (input.Calculation != PayCalculation.Fixed || input.Kind != PayComponentKind.Earning)
                if (await db.PayComponentBases.AnyAsync(b => b.BaseComponentId == c.Id, ct))
                    throw new BusinessRuleException("pay_component.in_use", "Other components use this one as their base; it must stay a fixed earning.");
            db.PayComponentBases.RemoveRange(c.Bases);
            db.PayComponentRates.RemoveRange(c.Rates);
            db.PayComponentSlabs.RemoveRange(c.Slabs);
            c.Bases = []; c.Rates = []; c.Slabs = [];
        }
        c.Code = code; c.Name = name; c.Kind = input.Kind; c.Calculation = input.Calculation;
        c.Prorate = input.Calculation == PayCalculation.Fixed && input.Prorate;
        c.RoundToRupee = input.RoundToRupee; c.DisplayOrder = input.DisplayOrder; c.IsActive = input.IsActive;
        c.ExpenseAccountId = input.Kind is PayComponentKind.Earning or PayComponentKind.EmployerContribution ? input.ExpenseAccountId : null;
        c.PayableAccountId = input.Kind is PayComponentKind.Deduction or PayComponentKind.EmployerContribution ? input.PayableAccountId : null;
        // Children are added explicitly: their keys are client-generated, so EF would otherwise treat them as existing rows.
        foreach (var b in bases) { var x = new PayComponentBase { PayComponentId = c.Id, BaseComponentId = b }; c.Bases.Add(x); db.PayComponentBases.Add(x); }
        foreach (var r in rates)
        {
            var x = new PayComponentRate
            {
                PayComponentId = c.Id, EffectiveFrom = r.EffectiveFrom, Rate = r.Rate, BaseCeiling = r.BaseCeiling, MaxAmount = r.MaxAmount,
                EligibleGrossLimit = r.EligibleGrossLimit,
            };
            c.Rates.Add(x); db.PayComponentRates.Add(x);
        }
        foreach (var s in slabs)
        {
            var x = new PayComponentSlab
            {
                PayComponentId = c.Id, EffectiveFrom = s.EffectiveFrom, StateCode = Clean(s.StateCode, 2), MinGross = s.MinGross, MaxGross = s.MaxGross, Amount = s.Amount,
            };
            c.Slabs.Add(x); db.PayComponentSlabs.Add(x);
        }
        audit.Add(actor.CompanyId, id is null ? "pay_component.created" : "pay_component.updated", nameof(PayComponent), c.Id, input);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        { throw new ConflictException("pay_component.duplicate", $"Pay component code '{code}' is already used."); }
        return View(c);
    }

    private async Task AccountAsync(Actor actor, Guid? id, bool required, AccountType type, string label, CancellationToken ct)
    {
        if (!required) return;
        if (id is null) throw new BusinessRuleException($"pay_component.{label}_account", $"Choose the {label} ledger.");
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || a.IsGroup || !a.IsActive || a.Type != type)
            throw new BusinessRuleException($"pay_component.{label}_account", $"The {label} ledger must be an active {type.ToString().ToLowerInvariant()} ledger (not a group).");
    }

    private static bool Money(decimal v) => v >= 0 && decimal.Round(v, 2) == v;

    private static void ValidateRates(PayComponentKind kind, IReadOnlyList<PayRateInput> rates)
    {
        if (rates.GroupBy(r => r.EffectiveFrom).Any(g => g.Count() > 1)) throw new BusinessRuleException("pay_component.rates", "Two rates have the same effective date.");
        foreach (var r in rates)
        {
            if (r.Rate <= 0 || r.Rate > 100 || decimal.Round(r.Rate, 3) != r.Rate)
                throw new BusinessRuleException("pay_component.rates", "Rates must be above 0 and at most 100%, with up to 3 decimals.");
            if (r.BaseCeiling is { } bc && (!Money(bc) || bc == 0) || r.MaxAmount is { } m && (!Money(m) || m == 0)
                || r.EligibleGrossLimit is { } g && (!Money(g) || g == 0))
                throw new BusinessRuleException("pay_component.rates", "Ceilings and limits must be positive amounts.");
            if (r.EligibleGrossLimit is not null && kind == PayComponentKind.Earning)
                throw new BusinessRuleException("pay_component.rates", "A gross eligibility limit applies to deductions and contributions only.");
        }
    }

    private static void ValidateSlabs(IReadOnlyList<PaySlabInput> slabs)
    {
        foreach (var set in slabs.GroupBy(s => (s.EffectiveFrom, State: string.IsNullOrWhiteSpace(s.StateCode) ? null : s.StateCode.Trim())))
        {
            if (set.Key.State is { } st && (st.Length != 2 || !st.All(char.IsDigit)))
                throw new BusinessRuleException("pay_component.slabs", "State codes are the two-digit GST state codes.");
            decimal? prevMax = null;
            var first = true;
            foreach (var s in set.OrderBy(s => s.MinGross))
            {
                if (!Money(s.MinGross) || !Money(s.Amount) || s.MaxGross is { } mx && (!Money(mx) || mx < s.MinGross))
                    throw new BusinessRuleException("pay_component.slabs", "Slab bounds and amounts must be amounts, with the upper bound not below the lower.");
                if (!first && (prevMax is null || s.MinGross <= prevMax))
                    throw new BusinessRuleException("pay_component.slabs", $"Slabs from {set.Key.EffectiveFrom:yyyy-MM-dd}{(set.Key.State is null ? "" : $" for state {set.Key.State}")} overlap.");
                prevMax = s.MaxGross;
                first = false;
            }
        }
    }

    // ------------------------------------------------------------------ salary structures

    public async Task<List<SalaryRevisionView>> RevisionsAsync(Actor actor, Guid employeeId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        await EmployeeAsync(actor, employeeId, ct);
        var revs = await db.SalaryRevisions.AsNoTracking().Include(r => r.Lines).Where(r => r.EmployeeId == employeeId)
            .OrderByDescending(r => r.EffectiveFrom).ToListAsync(ct);
        var comps = await db.PayComponents.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).ToDictionaryAsync(c => c.Id, ct);
        return revs.Select(r => RevisionView(r, comps)).ToList();
    }

    private static SalaryRevisionView RevisionView(SalaryRevision r, IReadOnlyDictionary<Guid, PayComponent> comps) => new(r.Id, r.EffectiveFrom, r.Notes,
        r.Lines.Select(l => comps[l.PayComponentId]).Zip(r.Lines)
            .OrderBy(x => x.First.Kind).ThenBy(x => x.First.DisplayOrder).ThenBy(x => x.First.Code)
            .Select(x => new SalaryLineView(x.First.Id, x.First.Code, x.First.Name, x.First.Kind, x.First.Calculation, x.Second.Amount)).ToList(),
        r.CreatedBy, r.CreatedAt);

    public async Task<SalaryRevisionView> ReviseAsync(Actor actor, Guid employeeId, SalaryRevisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        var emp = await EmployeeAsync(actor, employeeId, ct);
        if (input.EffectiveFrom.Day != 1) throw new BusinessRuleException("salary.effective_from", "A salary revision takes effect from the first day of a month.");
        if (input.EffectiveFrom < new DateOnly(emp.DateOfJoining.Year, emp.DateOfJoining.Month, 1))
            throw new BusinessRuleException("salary.effective_from", "A salary revision cannot take effect before the month the employee joined.");
        if (emp.ExitDate is { } x && input.EffectiveFrom > x) throw new BusinessRuleException("salary.effective_from", "The employee has exited by then.");
        var lines = input.Lines ?? [];
        if (lines.Count == 0) throw new BusinessRuleException("salary.lines", "Add the components of the salary.");
        if (lines.GroupBy(l => l.ComponentId).Any(g => g.Count() > 1)) throw new BusinessRuleException("salary.lines", "A component appears more than once.");
        var ids = lines.Select(l => l.ComponentId).ToList();
        var comps = await db.PayComponents.AsNoTracking().Include(c => c.Bases).Include(c => c.Rates).Include(c => c.Slabs)
            .Where(c => c.CompanyId == actor.CompanyId && ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        if (comps.Count != ids.Count) throw new BusinessRuleException("salary.component", "A component was not found.");
        foreach (var l in lines)
        {
            var c = comps[l.ComponentId];
            if (!c.IsActive) throw new BusinessRuleException("salary.component", $"{c.Code} is inactive.");
            if (c.Calculation == PayCalculation.Fixed && (l.Amount is not { } a || !Money(a)))
                throw new BusinessRuleException("salary.amount", $"{c.Code}: enter a monthly amount (0 or more, up to 2 decimals).");
            if (c.Calculation != PayCalculation.Fixed && l.Amount is not null)
                throw new BusinessRuleException("salary.amount", $"{c.Code} is calculated; it takes no amount.");
        }
        if (!comps.Values.Any(c => c.Kind == PayComponentKind.Earning))
            throw new BusinessRuleException("salary.lines", "A salary needs at least one earning.");
        // Prove the structure calculates for its first month (rates and slabs in force), so payroll will not fail later.
        PayCalculator.Calculate(comps.Values, lines.ToDictionary(l => l.ComponentId, l => l.Amount), input.EffectiveFrom, await StateAsync(emp, ct),
            DateTime.DaysInMonth(input.EffectiveFrom.Year, input.EffectiveFrom.Month));

        var rev = new SalaryRevision { CompanyId = actor.CompanyId, EmployeeId = emp.Id, EffectiveFrom = input.EffectiveFrom, Notes = Clean(input.Notes, 500) };
        foreach (var l in lines) rev.Lines.Add(new SalaryRevisionLine { SalaryRevisionId = rev.Id, PayComponentId = l.ComponentId, Amount = l.Amount });
        db.SalaryRevisions.Add(rev);
        // Amounts are deliberately left out of the audit entry.
        audit.Add(actor.CompanyId, "salary.revised", nameof(Employee), emp.Id,
            new { EmployeeCode = emp.Code, input.EffectiveFrom, Components = comps.Values.Select(c => c.Code).OrderBy(c => c).ToList() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        { throw new ConflictException("salary.duplicate", $"A salary revision from {input.EffectiveFrom:yyyy-MM-dd} already exists; delete it first to replace it."); }
        return RevisionView(rev, comps);
    }

    public async Task DeleteRevisionAsync(Actor actor, Guid employeeId, Guid revisionId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        var emp = await EmployeeAsync(actor, employeeId, ct);
        var rev = await db.SalaryRevisions.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == revisionId && r.EmployeeId == emp.Id, ct)
            ?? throw new NotFoundException("Salary revision not found.");
        if (await db.Payslips.AnyAsync(p => p.SalaryRevisionId == rev.Id && db.PayrollRuns.Any(r => r.Id == p.PayrollRunId && r.Status != PayrollRunStatus.Cancelled), ct))
            throw new BusinessRuleException("salary.in_use", "Payroll has been calculated with this revision; add a new revision instead.");
        db.SalaryRevisionLines.RemoveRange(rev.Lines);
        db.SalaryRevisions.Remove(rev);
        audit.Add(actor.CompanyId, "salary.revision_deleted", nameof(Employee), emp.Id, new { EmployeeCode = emp.Code, rev.EffectiveFrom });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>One month's pay under the revision in force at the start of the month; payableDays defaults to the whole month.</summary>
    public async Task<SalaryPreviewView> PreviewAsync(Actor actor, Guid employeeId, DateOnly month, decimal? payableDays, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var emp = await EmployeeAsync(actor, employeeId, ct);
        var start = new DateOnly(month.Year, month.Month, 1);
        var rev = await db.SalaryRevisions.AsNoTracking().Include(r => r.Lines).Where(r => r.EmployeeId == emp.Id && r.EffectiveFrom <= start)
            .OrderByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync(ct)
            ?? throw new BusinessRuleException("salary.none", $"{emp.Name} has no salary structure in force for {start:MMMM yyyy}.");
        var ids = rev.Lines.Select(l => l.PayComponentId).ToList();
        var comps = await db.PayComponents.AsNoTracking().Include(c => c.Bases).Include(c => c.Rates).Include(c => c.Slabs)
            .Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        var days = DateTime.DaysInMonth(start.Year, start.Month);
        var state = await StateAsync(emp, ct);
        var r = PayCalculator.Calculate(comps, rev.Lines.ToDictionary(l => l.PayComponentId, l => l.Amount), start, state, payableDays ?? days);
        return new(emp.Id, start, rev.Id, rev.EffectiveFrom, state, days, payableDays ?? days, r.Lines, r.FullGross, r.Gross, r.Deductions, r.Net,
            r.EmployerContributions, r.CostToCompany);
    }

    private async Task<string?> StateAsync(Employee e, CancellationToken ct) =>
        await db.Branches.AsNoTracking().Where(b => b.Id == e.BranchId).Select(b => b.StateCode).FirstOrDefaultAsync(ct)
        ?? await db.Companies.AsNoTracking().Where(c => c.Id == e.CompanyId).Select(c => c.StateCode).FirstOrDefaultAsync(ct);

    private async Task<Employee> EmployeeAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var e = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (e is null || !actor.CanAccessBranch(e.BranchId)) throw new NotFoundException("Employee not found.");
        return e;
    }
}
