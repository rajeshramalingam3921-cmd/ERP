using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Hr;

public record StatutoryReturnSettingsInput(List<Guid>? EpfWageComponentIds, Guid? EpfEmployeeComponentId, Guid? EpsComponentId, Guid? EpfEmployerComponentId,
    decimal? PensionWageCeiling, List<Guid>? EsiWageComponentIds, Guid? EsiEmployeeComponentId, Guid? EsiEmployerComponentId);
public record StatutoryReturnSettingsView(IReadOnlyList<Guid> EpfWageComponentIds, Guid? EpfEmployeeComponentId, Guid? EpsComponentId,
    Guid? EpfEmployerComponentId, decimal? PensionWageCeiling, IReadOnlyList<Guid> EsiWageComponentIds, Guid? EsiEmployeeComponentId,
    Guid? EsiEmployerComponentId, bool PfConfigured, bool EsiConfigured);

public record ReturnException(string EmployeeCode, string EmployeeName, string Code, [property: ServerText] string Message);
public record EcrRow(Guid EmployeeId, string EmployeeCode, string Uan, string Name, long GrossWages, long EpfWages, long EpsWages, long EdliWages,
    long EpfContribution, long EpsContribution, long EpfEpsDifference, long NcpDays, long RefundOfAdvances);
public record EcrReturn(Guid PayrollRunId, DateOnly Month, IReadOnlyList<EcrRow> Rows, IReadOnlyList<ReturnException> Exceptions, long TotalEpfWages,
    long TotalEpfContribution, long TotalEpsContribution, long TotalEpfEpsDifference, string FileName);
public record EsiRow(Guid EmployeeId, string EmployeeCode, string IpNumber, string Name, int Days, long Wages, string? ReasonCode, DateOnly? LastWorkingDay,
    decimal EmployeeContribution, decimal EmployerContribution);
public record EsiReturn(Guid PayrollRunId, DateOnly Month, IReadOnlyList<EsiRow> Rows, IReadOnlyList<ReturnException> Exceptions, long TotalWages,
    decimal TotalEmployeeContribution, decimal TotalEmployerContribution, string FileName);

/// <summary>
/// Monthly provident-fund ECR text file and ESI contribution file from an approved payroll run. Every figure comes from the run's frozen
/// payslip lines through the company's own component mapping; no statutory rate is computed here. Employees whose statutory number is missing
/// or malformed are listed as exceptions and left out of the file, never sent with a blank. The files carry UAN/IP numbers, so they need
/// hr.personal as well as payroll.view, and each download is audited.
/// </summary>
public partial class StatutoryReturnService(RajexDbContext db, AuditWriter audit)
{
    public const string EcrSeparator = "#~#";

    [GeneratedRegex(@"^\d{12}$")] private static partial Regex UanPattern();
    [GeneratedRegex(@"^\d{10}$")] private static partial Regex IpPattern();
    [GeneratedRegex(@"[#~\r\n\t,""]")] private static partial Regex Unsafe();

    // ------------------------------------------------------------------ settings

    public async Task<StatutoryReturnSettingsView> SettingsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        return View(await db.StatutoryReturnSettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId, ct) ?? new StatutoryReturnSettings());
    }

    public async Task<StatutoryReturnSettingsView> SaveSettingsAsync(Actor actor, StatutoryReturnSettingsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        var epfWages = (input.EpfWageComponentIds ?? []).Distinct().ToList();
        var esiWages = (input.EsiWageComponentIds ?? []).Distinct().ToList();
        var ids = epfWages.Concat(esiWages)
            .Concat(new[] { input.EpfEmployeeComponentId, input.EpsComponentId, input.EpfEmployerComponentId, input.EsiEmployeeComponentId, input.EsiEmployerComponentId }
                .Where(x => x is not null).Select(x => x!.Value)).Distinct().ToList();
        var comps = await db.PayComponents.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        void Need(Guid? id, PayComponentKind kind, string label)
        {
            if (id is not { } v) return;
            if (!comps.TryGetValue(v, out var c)) throw new BusinessRuleException("statutory.component", $"The {label} component was not found.");
            if (c.Kind != kind) throw new BusinessRuleException("statutory.component_kind", $"{c.Code} cannot be the {label}: it must be a {kind} component.");
        }
        foreach (var w in epfWages) Need(w, PayComponentKind.Earning, "PF wage");
        foreach (var w in esiWages) Need(w, PayComponentKind.Earning, "ESI wage");
        Need(input.EpfEmployeeComponentId, PayComponentKind.Deduction, "employee PF deduction");
        Need(input.EsiEmployeeComponentId, PayComponentKind.Deduction, "employee ESI deduction");
        Need(input.EpsComponentId, PayComponentKind.EmployerContribution, "pension contribution");
        Need(input.EpfEmployerComponentId, PayComponentKind.EmployerContribution, "employer PF contribution");
        Need(input.EsiEmployerComponentId, PayComponentKind.EmployerContribution, "employer ESI contribution");
        if (input.EpsComponentId is { } e && e == input.EpfEmployerComponentId)
            throw new BusinessRuleException("statutory.component", "Pension and employer PF must be different components.");
        if (input.PensionWageCeiling is { } cap && (cap <= 0 || decimal.Round(cap, 2) != cap))
            throw new BusinessRuleException("statutory.ceiling", "The pension wage ceiling must be a positive amount.");

        var s = await db.StatutoryReturnSettings.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId, ct);
        var before = s is null ? null : View(s);
        if (s is null) { s = new StatutoryReturnSettings { CompanyId = actor.CompanyId }; db.StatutoryReturnSettings.Add(s); }
        s.EpfWageComponentIds = epfWages; s.EpfEmployeeComponentId = input.EpfEmployeeComponentId; s.EpsComponentId = input.EpsComponentId;
        s.EpfEmployerComponentId = input.EpfEmployerComponentId; s.PensionWageCeiling = input.PensionWageCeiling;
        s.EsiWageComponentIds = esiWages; s.EsiEmployeeComponentId = input.EsiEmployeeComponentId; s.EsiEmployerComponentId = input.EsiEmployerComponentId;
        audit.Add(actor.CompanyId, "payroll.statutory_settings_updated", nameof(StatutoryReturnSettings), s.Id, new { before, after = input });
        await db.SaveChangesAsync(ct);
        return View(s);
    }

    private static StatutoryReturnSettingsView View(StatutoryReturnSettings s) => new(s.EpfWageComponentIds, s.EpfEmployeeComponentId, s.EpsComponentId,
        s.EpfEmployerComponentId, s.PensionWageCeiling, s.EsiWageComponentIds, s.EsiEmployeeComponentId, s.EsiEmployerComponentId,
        s.EpfWageComponentIds.Count > 0 && s.EpfEmployeeComponentId is not null, s.EsiEmployeeComponentId is not null || s.EsiEmployerComponentId is not null);

    // ------------------------------------------------------------------ returns

    private sealed record Slip(Payslip P, Employee E);

    private async Task<(PayrollRun Run, StatutoryReturnSettings S, List<Slip> Slips)> LoadAsync(Actor actor, Guid runId, CancellationToken ct)
    {
        actor.Require(Permissions.PayrollView);
        actor.Require(Permissions.HrPersonal);
        var run = await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Payroll run not found.");
        if (run.Status != PayrollRunStatus.Approved)
            throw new BusinessRuleException("statutory.run_state", $"Return files are produced from an approved payroll (this one is {run.Status}).");
        var s = await db.StatutoryReturnSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("statutory.settings", "Map the PF and ESI components in statutory return settings first.");
        var q = from p in db.Payslips.AsNoTracking().Include(p => p.Lines)
                join e in db.Employees.AsNoTracking() on p.EmployeeId equals e.Id
                where p.PayrollRunId == runId
                select new { p, e };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.p.BranchId));
        var slips = (await q.ToListAsync(ct)).Select(x => new Slip(x.p, x.e)).OrderBy(x => x.E.Code).ToList();
        return (run, s, slips);
    }

    private static decimal Sum(Payslip p, PayslipLineKind kind, IEnumerable<Guid> components)
    {
        var set = components.ToHashSet();
        return p.Lines.Where(l => l.Kind == kind && l.PayComponentId is { } c && set.Contains(c)).Sum(l => l.Amount);
    }
    private static decimal Sum(Payslip p, PayslipLineKind kind, Guid? component) => component is { } c ? Sum(p, kind, [c]) : 0m;
    private static long Rupees(decimal v) => (long)Math.Round(v, 0, MidpointRounding.AwayFromZero);
    private static string Safe(string s) => Unsafe().Replace(s, " ").Trim();

    public async Task<EcrReturn> EcrAsync(Actor actor, Guid runId, CancellationToken ct = default)
    {
        var (run, s, slips) = await LoadAsync(actor, runId, ct);
        if (s.EpfWageComponentIds.Count == 0 || s.EpfEmployeeComponentId is null)
            throw new BusinessRuleException("statutory.settings", "Map the PF wage components and the employee PF deduction in statutory return settings first.");
        var rows = new List<EcrRow>();
        var exceptions = new List<ReturnException>();
        foreach (var (p, e) in slips)
        {
            var epfContribution = Sum(p, PayslipLineKind.Deduction, s.EpfEmployeeComponentId);
            if (epfContribution <= 0) continue;   // not a PF member this month
            var uan = (e.Uan ?? "").Trim();
            if (!UanPattern().IsMatch(uan))
            {
                exceptions.Add(new(e.Code, e.Name, uan.Length == 0 ? "uan_missing" : "uan_invalid",
                    uan.Length == 0 ? "No UAN on the employee record." : "The UAN must be 12 digits."));
                continue;
            }
            var epfWages = Sum(p, PayslipLineKind.Earning, s.EpfWageComponentIds);
            var eps = Sum(p, PayslipLineKind.EmployerContribution, s.EpsComponentId);
            var capped = s.PensionWageCeiling is { } cap ? Math.Min(epfWages, cap) : epfWages;
            rows.Add(new EcrRow(e.Id, e.Code, uan, Safe(e.Name), Rupees(p.Gross), Rupees(epfWages), eps > 0 ? Rupees(capped) : 0, Rupees(capped),
                Rupees(epfContribution), Rupees(eps), Rupees(Sum(p, PayslipLineKind.EmployerContribution, s.EpfEmployerComponentId)),
                Rupees(p.LopDays), 0));
        }
        return new EcrReturn(run.Id, run.Month, rows, exceptions, rows.Sum(r => r.EpfWages), rows.Sum(r => r.EpfContribution), rows.Sum(r => r.EpsContribution),
            rows.Sum(r => r.EpfEpsDifference), $"ECR_{run.Month:yyyyMM}.txt");
    }

    public async Task<EsiReturn> EsiAsync(Actor actor, Guid runId, CancellationToken ct = default)
    {
        var (run, s, slips) = await LoadAsync(actor, runId, ct);
        if (s.EsiEmployeeComponentId is null && s.EsiEmployerComponentId is null)
            throw new BusinessRuleException("statutory.settings", "Map the ESI contribution components in statutory return settings first.");
        var monthEnd = run.Month.AddMonths(1).AddDays(-1);
        var rows = new List<EsiRow>();
        var exceptions = new List<ReturnException>();
        foreach (var (p, e) in slips)
        {
            var ee = Sum(p, PayslipLineKind.Deduction, s.EsiEmployeeComponentId);
            var er = Sum(p, PayslipLineKind.EmployerContribution, s.EsiEmployerComponentId);
            if (ee <= 0 && er <= 0) continue;   // not covered this month
            var ip = (e.EsiNumber ?? "").Trim();
            if (!IpPattern().IsMatch(ip))
            {
                exceptions.Add(new(e.Code, e.Name, ip.Length == 0 ? "ip_missing" : "ip_invalid",
                    ip.Length == 0 ? "No ESI (IP) number on the employee record." : "The ESI (IP) number must be 10 digits."));
                continue;
            }
            var wages = s.EsiWageComponentIds.Count > 0 ? Sum(p, PayslipLineKind.Earning, s.EsiWageComponentIds) : p.Gross;
            var days = (int)Math.Round(p.PayableDays, 0, MidpointRounding.AwayFromZero);
            DateOnly? lwd = e.ExitDate is { } x && x >= run.Month && x <= monthEnd ? x : null;
            if (days == 0)
                exceptions.Add(new(e.Code, e.Name, "esi_reason", "Zero days: enter the reason code for this employee on the portal."));
            rows.Add(new EsiRow(e.Id, e.Code, ip, Safe(e.Name), days, Rupees(wages), null, lwd, ee, er));
        }
        return new EsiReturn(run.Id, run.Month, rows, exceptions, rows.Sum(r => r.Wages), rows.Sum(r => r.EmployeeContribution),
            rows.Sum(r => r.EmployerContribution), $"ESI_{run.Month:yyyyMM}.csv");
    }

    /// <summary>The ECR text: one member per line, fields joined by <see cref="EcrSeparator"/>, whole rupees.</summary>
    public async Task<(byte[] Bytes, string FileName)> EcrFileAsync(Actor actor, Guid runId, CancellationToken ct = default)
    {
        var r = await EcrAsync(actor, runId, ct);
        if (r.Rows.Count == 0) throw new BusinessRuleException("statutory.empty", "No PF members with a valid UAN in this payroll.");
        var sb = new StringBuilder();
        foreach (var x in r.Rows)
            sb.Append(string.Join(EcrSeparator, x.Uan, x.Name, x.GrossWages, x.EpfWages, x.EpsWages, x.EdliWages, x.EpfContribution, x.EpsContribution,
                x.EpfEpsDifference, x.NcpDays, x.RefundOfAdvances)).Append('\n');
        audit.Add(actor.CompanyId, "payroll.pf_ecr_exported", nameof(PayrollRun), runId, new { r.Month, members = r.Rows.Count, exceptions = r.Exceptions.Count });
        await db.SaveChangesAsync(ct);
        return (Encoding.UTF8.GetBytes(sb.ToString()), r.FileName);
    }

    /// <summary>The ESI contribution file as CSV: IP number, IP name, days, total monthly wages, reason code, last working day.</summary>
    public async Task<(byte[] Bytes, string FileName)> EsiFileAsync(Actor actor, Guid runId, CancellationToken ct = default)
    {
        var r = await EsiAsync(actor, runId, ct);
        if (r.Rows.Count == 0) throw new BusinessRuleException("statutory.empty", "No ESI-covered employees with a valid IP number in this payroll.");
        var sb = new StringBuilder("IP Number,IP Name,No of Days for which wages paid/payable during the month,Total Monthly Wages,Reason Code for Zero workings days,Last Working Day\n");
        foreach (var x in r.Rows)
            sb.Append(CultureInfo.InvariantCulture, $"{x.IpNumber},{x.Name},{x.Days},{x.Wages},{x.ReasonCode},{x.LastWorkingDay?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}\n");
        audit.Add(actor.CompanyId, "payroll.esi_return_exported", nameof(PayrollRun), runId, new { r.Month, employees = r.Rows.Count, exceptions = r.Exceptions.Count });
        await db.SaveChangesAsync(ct);
        return (Encoding.UTF8.GetBytes(sb.ToString()), r.FileName);
    }
}
