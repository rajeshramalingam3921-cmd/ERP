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

public record ProvisionRuleInput(bool IsActive, decimal DaysPerYear, decimal Divisor, decimal EligibilityYears, bool ProvideBeforeEligibility,
    ServiceYearsBasis YearsBasis, int RoundUpMonths, decimal? MaxAmount, Guid? LeaveTypeId, decimal? MaxDays, Guid ExpenseAccountId,
    Guid ProvisionAccountId, IReadOnlyList<Guid> ComponentIds, [MaxLength(1000)] string? Notes);
public record ProvisionRuleView(Guid Id, ProvisionKind Kind, bool IsActive, decimal DaysPerYear, decimal Divisor, decimal EligibilityYears,
    bool ProvideBeforeEligibility, ServiceYearsBasis YearsBasis, int RoundUpMonths, decimal? MaxAmount, Guid? LeaveTypeId, decimal? MaxDays,
    Guid ExpenseAccountId, Guid ProvisionAccountId, IReadOnlyList<Guid> ComponentIds, string? Notes, [property: ServerText] string Summary, string ReviewNotice);

public record ProvisionLineView(Guid EmployeeId, string EmployeeCode, string EmployeeName, Guid BranchId, decimal Wage, decimal ServiceYears, decimal Days,
    bool Eligible, decimal Required, decimal Previous, decimal Change, [property: ServerText] string? Basis);
public record ProvisionRunInput(ProvisionKind Kind, DateOnly AsOf);
public record ProvisionReverseInput([Required, MaxLength(500)] string Reason);
public record ProvisionRunView(Guid Id, ProvisionKind Kind, DateOnly AsOf, ProvisionRunStatus Status, [property: ServerText] string RuleSummary, decimal Required, decimal Previous,
    decimal Change, IReadOnlyList<Guid> JournalIds, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? PostedBy, DateTimeOffset? PostedAt, string? ReverseReason,
    IReadOnlyList<ProvisionLineView> Lines, string ReviewNotice);
public record ProvisionRunListItem(Guid Id, ProvisionKind Kind, DateOnly AsOf, ProvisionRunStatus Status, int Employees, decimal Required, decimal Change,
    DateTimeOffset CreatedAt);
public record ProvisionReportView(ProvisionKind Kind, DateOnly AsOf, [property: ServerText] string RuleSummary, IReadOnlyList<ProvisionLineView> Lines, decimal Required,
    decimal Previous, decimal Change, string ReviewNotice);

/// <summary>
/// Gratuity and leave-encashment provisions under the company's own rules: rule set-up (payroll.manage), a report of what each
/// employee's liability would be on a date against what the provision ledger holds, and provision runs — prepared with
/// payroll.manage and posted by a different user with payroll.approve — that book the change. Runs cover every employee, so they
/// need a user without a branch restriction.
/// </summary>
public class ProvisionService(RajexDbContext db, JournalService journals, AuditWriter audit)
{
    public const string RunSource = "ProvisionRun";
    public const string ReviewNotice =
        "Calculated from the rule your company entered; no statutory rate, divisor, eligibility period or ceiling is built in. " +
        "Have the rule and the amounts reviewed by a qualified professional (actuary, accountant or labour-law adviser) before relying on them.";

    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);

    private static void RequireCompanyWide(Actor actor)
    {
        if (actor.BranchScope is not null) throw new ForbiddenException("Provisions cover every branch; they need a user without a branch restriction.");
    }

    // ------------------------------------------------------------------ rules

    private static ProvisionRuleView RuleView(ProvisionRule r) => new(r.Id, r.Kind, r.IsActive, r.DaysPerYear, r.Divisor, r.EligibilityYears,
        r.ProvideBeforeEligibility, r.YearsBasis, r.RoundUpMonths, r.MaxAmount, r.LeaveTypeId, r.MaxDays, r.ExpenseAccountId, r.ProvisionAccountId,
        r.Components.Select(c => c.PayComponentId).ToList(), r.Notes, ProvisionCalculator.Summary(r), ReviewNotice);

    public async Task<List<ProvisionRuleView>> RulesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        var rules = await db.ProvisionRules.AsNoTracking().Include(r => r.Components).Where(r => r.CompanyId == actor.CompanyId).OrderBy(r => r.Kind).ToListAsync(ct);
        return rules.Select(RuleView).ToList();
    }

    internal Task<ProvisionRule?> RuleAsync(Guid companyId, ProvisionKind kind, CancellationToken ct) =>
        db.ProvisionRules.AsNoTracking().Include(r => r.Components).FirstOrDefaultAsync(r => r.CompanyId == companyId && r.Kind == kind, ct);

    public async Task<ProvisionRuleView> SaveRuleAsync(Actor actor, ProvisionKind kind, ProvisionRuleInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        if (!Enum.IsDefined(kind)) throw new BusinessRuleException("provision.kind", "Unknown provision kind.");
        if (!Enum.IsDefined(input.YearsBasis)) throw new BusinessRuleException("provision.years_basis", "Unknown basis for counting years of service.");
        static bool Dec(decimal v, int places) => decimal.Round(v, places) == v;
        if (input.Divisor <= 0 || input.Divisor > 366 || !Dec(input.Divisor, 4))
            throw new BusinessRuleException("provision.divisor", "The divisor must be a number of days above 0 and at most 366.");
        if (kind == ProvisionKind.Gratuity && (input.DaysPerYear <= 0 || input.DaysPerYear > 366 || !Dec(input.DaysPerYear, 4)))
            throw new BusinessRuleException("provision.days_per_year", "Enter the days of wages per year of service (above 0, at most 366).");
        if (input.EligibilityYears < 0 || input.EligibilityYears > 60 || !Dec(input.EligibilityYears, 2))
            throw new BusinessRuleException("provision.eligibility", "Eligibility must be between 0 and 60 years.");
        if (input.YearsBasis == ServiceYearsBasis.RoundUpFromMonths ? input.RoundUpMonths is < 1 or > 11 : input.RoundUpMonths != 0)
            throw new BusinessRuleException("provision.round_up_months",
                "Give the months (1–11) of a part year that count as a full year, only when rounding part years up.");
        if (input.MaxAmount is { } max && (max <= 0 || !Dec(max, 2) || max > JournalRules.MaxLineAmount))
            throw new BusinessRuleException("provision.max_amount", "The cap must be a positive amount with up to 2 decimals.");
        if (kind == ProvisionKind.Gratuity && (input.LeaveTypeId is not null || input.MaxDays is not null))
            throw new BusinessRuleException("provision.leave_fields", "Leave type and maximum days apply only to leave encashment.");
        if (input.MaxDays is { } md && (md < 0 || md > 10000 || decimal.Round(md * 2) != md * 2))
            throw new BusinessRuleException("provision.max_days", "Maximum days must be 0 or more, in half days.");
        if (input.LeaveTypeId is { } lt && !await db.LeaveTypes.AnyAsync(t => t.Id == lt && t.CompanyId == actor.CompanyId && t.IsPaid, ct))
            throw new BusinessRuleException("provision.leave_type", "Choose a paid leave type of this company.");
        var componentIds = (input.ComponentIds ?? []).Distinct().ToList();
        if (componentIds.Count == 0) throw new BusinessRuleException("provision.components", "Choose at least one earning component that makes up the wage.");
        var earnings = await db.PayComponents.CountAsync(c => componentIds.Contains(c.Id) && c.CompanyId == actor.CompanyId && c.Kind == PayComponentKind.Earning, ct);
        if (earnings != componentIds.Count) throw new BusinessRuleException("provision.components", "Wage components must be earning components of this company.");
        await LedgerAsync(actor, input.ExpenseAccountId, AccountType.Expense, "provision.expense_account", "expense", ct);
        await LedgerAsync(actor, input.ProvisionAccountId, AccountType.Liability, "provision.provision_account", "provision", ct);
        if (input.ExpenseAccountId == input.ProvisionAccountId) throw new BusinessRuleException("provision.accounts", "Use different expense and provision ledgers.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var r = await db.ProvisionRules.Include(x => x.Components).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.Kind == kind, ct);
        var created = r is null;
        if (r is null) db.ProvisionRules.Add(r = new ProvisionRule { CompanyId = actor.CompanyId, Kind = kind });
        else if (r.ProvisionAccountId != input.ProvisionAccountId &&
                 await db.ProvisionRuns.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Kind == kind && x.Status == ProvisionRunStatus.Posted, ct))
            throw new BusinessRuleException("provision.provision_account_in_use",
                "Provisions have been posted to the current provision ledger; it cannot be changed (reverse the runs first).");
        r.IsActive = input.IsActive; r.DaysPerYear = kind == ProvisionKind.Gratuity ? input.DaysPerYear : 0; r.Divisor = input.Divisor;
        r.EligibilityYears = input.EligibilityYears; r.ProvideBeforeEligibility = input.ProvideBeforeEligibility; r.YearsBasis = input.YearsBasis;
        r.RoundUpMonths = input.RoundUpMonths; r.MaxAmount = input.MaxAmount; r.LeaveTypeId = input.LeaveTypeId; r.MaxDays = input.MaxDays;
        r.ExpenseAccountId = input.ExpenseAccountId; r.ProvisionAccountId = input.ProvisionAccountId; r.Notes = Clean(input.Notes, 1000);
        foreach (var c in r.Components.Where(c => !componentIds.Contains(c.PayComponentId)).ToList()) { r.Components.Remove(c); db.Remove(c); }
        foreach (var id in componentIds.Where(id => r.Components.All(c => c.PayComponentId != id)))
        {
            var c = new ProvisionRuleComponent { ProvisionRuleId = r.Id, PayComponentId = id };
            r.Components.Add(c);
            if (!created) db.Add(c);
        }
        audit.Add(actor.CompanyId, created ? "provision_rule.created" : "provision_rule.updated", nameof(ProvisionRule), r.Id,
            new { kind, summary = ProvisionCalculator.Summary(r) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return RuleView(r);
    }

    private async Task LedgerAsync(Actor actor, Guid id, AccountType type, string code, string label, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || a.IsGroup || !a.IsActive || a.Type != type || a.Subtype != AccountSubtype.None)
            throw new BusinessRuleException(code, $"The {label} ledger must be an active {type.ToString().ToLowerInvariant()} ledger, not a group or a control, tax, cash or bank account.");
    }

    // ------------------------------------------------------------------ calculation

    /// <summary>What one employee's rule amount is on a date: wage from the salary structure, years of service, unused leave days.</summary>
    internal sealed record EmployeeFigure(Employee Employee, ProvisionAmount Amount, decimal Wage, DateOnly On);

    /// <summary>Monthly wage under the rule: full-month amounts of its earning components in the structure in force on the date.</summary>
    internal async Task<Dictionary<Guid, decimal>> WagesAsync(Actor actor, ProvisionRule rule, IReadOnlyDictionary<Guid, DateOnly> dates, CancellationToken ct)
    {
        var ids = dates.Keys.ToList();
        var revisions = await db.SalaryRevisions.AsNoTracking().Include(r => r.Lines).Where(r => ids.Contains(r.EmployeeId)).ToListAsync(ct);
        var compIds = revisions.SelectMany(r => r.Lines).Select(l => l.PayComponentId).Distinct().ToList();
        var comps = await db.PayComponents.AsNoTracking().Include(c => c.Bases).Include(c => c.Rates).Include(c => c.Slabs)
            .Where(c => compIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var states = await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).ToDictionaryAsync(b => b.Id, b => b.StateCode, ct);
        var companyState = await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.StateCode).FirstAsync(ct);
        var wanted = rule.Components.Select(c => c.PayComponentId).ToHashSet();
        var wages = new Dictionary<Guid, decimal>();
        var problems = new List<string>();
        foreach (var (empId, on) in dates)
        {
            var month = new DateOnly(on.Year, on.Month, 1);
            var rev = revisions.Where(r => r.EmployeeId == empId && r.EffectiveFrom <= month).MaxBy(r => r.EffectiveFrom);
            if (rev is null) { wages[empId] = 0; continue; }
            try
            {
                var pay = PayCalculator.Calculate(rev.Lines.Select(l => comps[l.PayComponentId]).ToList(), rev.Lines.ToDictionary(l => l.PayComponentId, l => l.Amount),
                    month, states.GetValueOrDefault(emps[empId].BranchId) ?? companyState, DateTime.DaysInMonth(month.Year, month.Month));
                wages[empId] = pay.Lines.Where(l => l.Kind == PayComponentKind.Earning && wanted.Contains(l.ComponentId)).Sum(l => l.FullAmount);
            }
            catch (BusinessRuleException ex) { problems.Add($"{emps[empId].Code}: {ex.Message}"); }
        }
        if (problems.Count > 0) throw new BusinessRuleException("provision.wage", "The wage cannot be worked out: " + string.Join(" ", problems.Take(20)));
        return wages;
    }

    /// <summary>Unused paid leave on a date: the leave ledger up to that day, for the rule's leave type or every paid type.</summary>
    internal async Task<Dictionary<Guid, Dictionary<Guid, decimal>>> LeaveBalancesAsync(Actor actor, ProvisionRule rule, IReadOnlyDictionary<Guid, DateOnly> dates,
        CancellationToken ct)
    {
        var ids = dates.Keys.ToList();
        var types = rule.LeaveTypeId is { } lt ? [lt]
            : await db.LeaveTypes.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId && t.IsPaid).Select(t => t.Id).ToListAsync(ct);
        var max = dates.Count == 0 ? DateOnly.MinValue : dates.Values.Max();
        var entries = await db.LeaveLedger.AsNoTracking()
            .Where(l => l.CompanyId == actor.CompanyId && ids.Contains(l.EmployeeId) && types.Contains(l.LeaveTypeId) && l.Date <= max)
            .Select(l => new { l.EmployeeId, l.LeaveTypeId, l.Date, l.Days }).ToListAsync(ct);
        return ids.ToDictionary(id => id, id => entries.Where(e => e.EmployeeId == id && e.Date <= dates[id])
            .GroupBy(e => e.LeaveTypeId).ToDictionary(g => g.Key, g => g.Sum(e => e.Days)));
    }

    internal async Task<List<EmployeeFigure>> FiguresAsync(Actor actor, ProvisionRule rule, IReadOnlyDictionary<Guid, DateOnly> dates, bool forPayment,
        CancellationToken ct)
    {
        var ids = dates.Keys.ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var wages = await WagesAsync(actor, rule, dates, ct);
        var leave = rule.Kind == ProvisionKind.LeaveEncashment ? await LeaveBalancesAsync(actor, rule, dates, ct) : null;
        return dates.Select(d =>
        {
            var e = emps[d.Key];
            var wage = wages.GetValueOrDefault(d.Key);
            var amount = rule.Kind == ProvisionKind.Gratuity
                ? ProvisionCalculator.Gratuity(rule, wage, e.DateOfJoining, d.Value, forPayment)
                : ProvisionCalculator.LeaveEncashment(rule, wage, e.DateOfJoining, d.Value, leave![d.Key].Values.Sum(), forPayment);
            if (wage == 0) amount = amount with { Amount = 0, Basis = "No salary structure in force" };
            return new EmployeeFigure(e, amount, wage, d.Value);
        }).ToList();
    }

    /// <summary>Provision held per employee: credit balance of the provision ledger with the employee as party, up to and including the date.</summary>
    internal async Task<Dictionary<Guid, decimal>> HeldAsync(Guid companyId, Guid provisionAccountId, DateOnly? asOf, IReadOnlyCollection<Guid>? employeeIds,
        CancellationToken ct)
    {
        var q = from l in db.JournalLines
                join j in db.Journals on l.JournalId equals j.Id
                where j.CompanyId == companyId && Journal.LedgerStatuses.Contains(j.Status) && l.AccountId == provisionAccountId
                      && l.PartyType == PartyType.Employee && l.PartyId != null
                select new { l.PartyId, l.Debit, l.Credit, j.JournalDate };
        if (asOf is { } d) q = q.Where(x => x.JournalDate <= d);
        if (employeeIds is not null) q = q.Where(x => employeeIds.Contains(x.PartyId!.Value));
        return await q.GroupBy(x => x.PartyId!.Value).Select(g => new { g.Key, B = g.Sum(x => x.Credit - x.Debit) }).ToDictionaryAsync(x => x.Key, x => x.B, ct);
    }

    /// <summary>
    /// Required provision per employee on the date against what is held. Employees who exited earlier are measured on their exit
    /// date; once a full-and-final settlement dated on or before the as-of date is posted, nothing more is required for them.
    /// </summary>
    private async Task<List<ProvisionLine>> ComputeAsync(Actor actor, ProvisionRule rule, DateOnly asOf, CancellationToken ct)
    {
        var emps = await db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.DateOfJoining <= asOf).ToListAsync(ct);
        var settled = (await db.FinalSettlements.AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId && (s.Status == SettlementStatus.Approved || s.Status == SettlementStatus.Paid) && s.SettlementDate <= asOf)
            .Select(s => s.EmployeeId).ToListAsync(ct)).ToHashSet();
        var dates = emps.Where(e => !settled.Contains(e.Id))
            .ToDictionary(e => e.Id, e => e.ExitDate is { } x && x < asOf ? x : asOf);
        var figures = (await FiguresAsync(actor, rule, dates, forPayment: false, ct)).ToDictionary(f => f.Employee.Id);
        var held = await HeldAsync(actor.CompanyId, rule.ProvisionAccountId, asOf, null, ct);
        var lines = new List<ProvisionLine>();
        foreach (var e in emps.OrderBy(e => e.Code))
        {
            var prev = held.GetValueOrDefault(e.Id);
            var f = figures.GetValueOrDefault(e.Id);
            var required = f?.Amount.Amount ?? 0;
            if (required == 0 && prev == 0) continue;
            lines.Add(new ProvisionLine
            {
                EmployeeId = e.Id, BranchId = e.BranchId, Wage = f?.Wage ?? 0, ServiceYears = f?.Amount.Years ?? 0, Days = f?.Amount.Days ?? 0,
                Eligible = f?.Amount.Eligible ?? false, Required = required, Previous = prev, Change = required - prev,
                Basis = (f is null ? "Settled in full and final" : f.Amount.Basis + (f.On != asOf ? $" (on exit {f.On:dd MMM yyyy})" : "")).Truncate(300),
            });
        }
        return lines;
    }

    private async Task<ProvisionRule> ActiveRuleAsync(Actor actor, ProvisionKind kind, CancellationToken ct) =>
        await RuleAsync(actor.CompanyId, kind, ct) is { IsActive: true } r ? r
            : throw new BusinessRuleException("provision.no_rule", $"Set up an active {Label(kind)} rule first.");

    private static string Label(ProvisionKind k) => k == ProvisionKind.Gratuity ? "gratuity" : "leave encashment";

    private async Task<List<ProvisionLineView>> LineViewsAsync(IEnumerable<ProvisionLine> lines, CancellationToken ct)
    {
        var list = lines.ToList();
        var ids = list.Select(l => l.EmployeeId).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        return list.OrderBy(l => emps[l.EmployeeId].Code).Select(l => new ProvisionLineView(l.EmployeeId, emps[l.EmployeeId].Code, emps[l.EmployeeId].Name,
            l.BranchId, l.Wage, l.ServiceYears, l.Days, l.Eligible, l.Required, l.Previous, l.Change, l.Basis)).ToList();
    }

    /// <summary>Per-employee report on any date (nothing is saved or posted).</summary>
    public async Task<ProvisionReportView> ReportAsync(Actor actor, ProvisionKind kind, DateOnly asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        var rule = await ActiveRuleAsync(actor, kind, ct);
        var lines = await ComputeAsync(actor, rule, asOf, ct);
        return new ProvisionReportView(kind, asOf, ProvisionCalculator.Summary(rule), await LineViewsAsync(lines, ct), lines.Sum(l => l.Required),
            lines.Sum(l => l.Previous), lines.Sum(l => l.Change), ReviewNotice);
    }

    // ------------------------------------------------------------------ runs

    public async Task<List<ProvisionRunListItem>> RunsAsync(Actor actor, ProvisionKind? kind, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        var q = db.ProvisionRuns.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId);
        if (kind is { } k) q = q.Where(r => r.Kind == k);
        return await q.OrderByDescending(r => r.AsOf).ThenByDescending(r => r.CreatedAt).Take(240)
            .Select(r => new ProvisionRunListItem(r.Id, r.Kind, r.AsOf, r.Status, r.Lines.Count, r.Required, r.Change, r.CreatedAt)).ToListAsync(ct);
    }

    public async Task<ProvisionRunView> RunAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        var r = await db.ProvisionRuns.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Provision run not found.");
        return new ProvisionRunView(r.Id, r.Kind, r.AsOf, r.Status, r.RuleSummary, r.Required, r.Previous, r.Change, r.JournalIds, r.CreatedBy, r.CreatedAt,
            r.PostedBy, r.PostedAt, r.ReverseReason, await LineViewsAsync(r.Lines, ct), ReviewNotice);
    }

    private async Task EnsureAfterLatestAsync(Actor actor, ProvisionKind kind, DateOnly asOf, Guid? exceptRun, CancellationToken ct)
    {
        var latest = await db.ProvisionRuns.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.Kind == kind && r.Status == ProvisionRunStatus.Posted && r.Id != exceptRun)
            .OrderByDescending(r => r.AsOf).Select(r => (DateOnly?)r.AsOf).FirstOrDefaultAsync(ct);
        if (latest is { } l && asOf < l)
            throw new BusinessRuleException("provision.before_latest", $"A {Label(kind)} provision is already posted as of {l:dd MMM yyyy}; a new run must be on or after that date.");
    }

    private static void Fill(ProvisionRun run, ProvisionRule rule, List<ProvisionLine> lines)
    {
        run.RuleSummary = ProvisionCalculator.Summary(rule).Truncate(1000);
        foreach (var l in lines) l.ProvisionRunId = run.Id;
        run.Lines = lines;
        run.Required = lines.Sum(l => l.Required);
        run.Previous = lines.Sum(l => l.Previous);
        run.Change = run.Required - run.Previous;
    }

    public async Task<(ProvisionRunView View, bool Replayed)> CreateRunAsync(Actor actor, ProvisionRunInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        if (key is not null && await db.ProvisionRuns.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } prior)
            return (await RunAsync(actor, prior.Id, ct), true);
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("provision.kind", "Unknown provision kind.");
        var rule = await ActiveRuleAsync(actor, input.Kind, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        if (await db.ProvisionRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Kind == input.Kind && r.Status == ProvisionRunStatus.Draft, ct))
            throw new ConflictException("provision.draft_exists", $"A draft {Label(input.Kind)} run already exists; post or discard it first.");
        await EnsureAfterLatestAsync(actor, input.Kind, input.AsOf, null, ct);
        var run = new ProvisionRun { CompanyId = actor.CompanyId, Kind = input.Kind, AsOf = input.AsOf, Status = ProvisionRunStatus.Draft, IdempotencyKey = key };
        Fill(run, rule, await ComputeAsync(actor, rule, input.AsOf, ct));
        db.ProvisionRuns.Add(run);
        audit.Add(actor.CompanyId, "provision_run.created", nameof(ProvisionRun), run.Id, new { run.Kind, run.AsOf, employees = run.Lines.Count });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.ProvisionRuns.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } w)
                return (await RunAsync(actor, w.Id, ct), true);
            throw new ConflictException("provision.draft_exists", $"A draft {Label(input.Kind)} run already exists; post or discard it first.");
        }
        return (await RunAsync(actor, run.Id, ct), false);
    }

    private async Task<ProvisionRun> LockRunAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM provision_runs WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        return await db.ProvisionRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Provision run not found.");
    }

    private async Task ReplaceLinesAsync(ProvisionRun run, ProvisionRule rule, Actor actor, CancellationToken ct)
    {
        db.ProvisionLines.RemoveRange(run.Lines);
        run.Lines = [];
        await db.SaveChangesAsync(ct);
        Fill(run, rule, await ComputeAsync(actor, rule, run.AsOf, ct));
        foreach (var l in run.Lines) db.ProvisionLines.Add(l);
    }

    public async Task<ProvisionRunView> RecalculateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status != ProvisionRunStatus.Draft) throw new BusinessRuleException("provision.state", $"Only a draft run can be recalculated (it is {run.Status}).");
        var rule = await ActiveRuleAsync(actor, run.Kind, ct);
        await ReplaceLinesAsync(run, rule, actor, ct);
        audit.Add(actor.CompanyId, "provision_run.recalculated", nameof(ProvisionRun), run.Id, new { employees = run.Lines.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    public async Task DiscardAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status != ProvisionRunStatus.Draft) throw new BusinessRuleException("provision.state", "Only a draft run can be discarded; reverse a posted run.");
        db.ProvisionLines.RemoveRange(run.Lines);
        db.ProvisionRuns.Remove(run);
        audit.Add(actor.CompanyId, "provision_run.discarded", nameof(ProvisionRun), run.Id, new { run.Kind, run.AsOf });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Posts the run: figures are worked out again on the latest ledger, then one journal per branch dated the as-of date books each
    /// employee's change on the provision ledger (party: the employee) against the expense ledger. A repeated request returns the
    /// posted run. The poster must be someone other than the person who prepared the run.
    /// </summary>
    public async Task<ProvisionRunView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status == ProvisionRunStatus.Posted) return await RunAsync(actor, id, ct);
        if (run.Status != ProvisionRunStatus.Draft) throw new BusinessRuleException("provision.state", $"The run is {run.Status}.");
        if (run.CreatedBy == actor.UserId) throw new BusinessRuleException("provision.self_approval", "A provision run must be posted by someone other than the person who prepared it.");
        await EnsureAfterLatestAsync(actor, run.Kind, run.AsOf, run.Id, ct);
        var rule = await ActiveRuleAsync(actor, run.Kind, ct);
        await ReplaceLinesAsync(run, rule, actor, ct);
        var codes = await db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
        var label = Label(run.Kind);
        foreach (var branch in run.Lines.Where(l => l.Change != 0).GroupBy(l => l.BranchId).OrderBy(g => g.Key))
        {
            var lines = branch.OrderBy(l => codes[l.EmployeeId]).Select(l => new JournalLineInput(rule.ProvisionAccountId, l.Change < 0 ? -l.Change : 0,
                l.Change > 0 ? l.Change : 0, $"{label} provision {codes[l.EmployeeId]}", null, PartyType.Employee, l.EmployeeId)).ToList();
            var net = branch.Sum(l => l.Change);
            if (net != 0) lines.Add(new JournalLineInput(rule.ExpenseAccountId, net > 0 ? net : 0, net < 0 ? -net : 0, $"{label} provision for the period"));
            var j = await journals.PostSystemJournalAsync(actor, branch.Key, run.AsOf, $"{char.ToUpperInvariant(label[0])}{label[1..]} provision as of {run.AsOf:dd MMM yyyy}",
                null, RunSource, run.Id, lines, ct);
            run.JournalIds.Add(j.Id);
        }
        run.Status = ProvisionRunStatus.Posted; run.PostedBy = actor.UserId; run.PostedAt = DateTimeOffset.UtcNow;
        db.Entry(run).Property(r => r.JournalIds).IsModified = true;
        audit.Add(actor.CompanyId, "provision_run.posted", nameof(ProvisionRun), run.Id, new { run.Kind, run.AsOf, run.Change, journals = run.JournalIds.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    /// <summary>Reverses the latest posted run of its kind (its journals are reversed on the as-of date).</summary>
    public async Task<ProvisionRunView> ReverseAsync(Actor actor, Guid id, ProvisionReverseInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollApprove);
        RequireCompanyWide(actor);
        var reason = Clean(input.Reason, 500) ?? throw new BusinessRuleException("provision.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockRunAsync(actor, id, ct);
        if (run.Status == ProvisionRunStatus.Reversed) return await RunAsync(actor, id, ct);
        if (run.Status != ProvisionRunStatus.Posted) throw new BusinessRuleException("provision.state", "Only a posted run can be reversed; discard a draft.");
        if (await db.ProvisionRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Kind == run.Kind && r.Status == ProvisionRunStatus.Posted && r.Id != run.Id
                && (r.AsOf > run.AsOf || (r.AsOf == run.AsOf && r.PostedAt > run.PostedAt)), ct))
            throw new BusinessRuleException("provision.not_latest", "A later run is posted; reverse that one first.");
        foreach (var jid in run.JournalIds)
            await journals.ReverseSystemJournalAsync(actor, jid, run.AsOf, $"Provision run reversed: {reason}", ct);
        run.Status = ProvisionRunStatus.Reversed; run.ReversedBy = actor.UserId; run.ReversedAt = DateTimeOffset.UtcNow; run.ReverseReason = reason;
        audit.Add(actor.CompanyId, "provision_run.reversed", nameof(ProvisionRun), run.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }
}
