using Rajex.Domain.Common;
using Rajex.Domain.Hr;

namespace Rajex.Infrastructure.Services.Hr;

public record PayLine(Guid ComponentId, string Code, string Name, PayComponentKind Kind, PayCalculation Calculation, decimal FullAmount, decimal Amount, [property: ServerText] string? Basis);

public record PayResult(IReadOnlyList<PayLine> Lines, decimal FullGross, decimal Gross, decimal Deductions, decimal Net, decimal EmployerContributions)
{
    public decimal CostToCompany => Gross + EmployerContributions;
}

/// <summary>
/// Works out one month's pay from a salary structure. Order: fixed earnings (prorated by payable days / calendar days when the component
/// prorates), then percentage earnings on those, giving gross; then deductions and employer contributions — percentages of earned base
/// amounts, or slab amounts chosen by earned gross. "Full" figures are the same calculation for a full month without loss of pay.
/// </summary>
public static class PayCalculator
{
    /// <param name="components">Every component referenced by the structure, with bases, rates and slabs loaded.</param>
    /// <param name="structure">Component id → monthly amount (Fixed) or null.</param>
    /// <param name="month">First day of the month.</param>
    /// <param name="stateCode">State of the employee's branch (or the company), used to pick slabs.</param>
    /// <param name="payableDays">Days paid in the month (employed days less loss of pay).</param>
    public static PayResult Calculate(IReadOnlyCollection<PayComponent> components, IReadOnlyDictionary<Guid, decimal?> structure, DateOnly month,
        string? stateCode, decimal payableDays)
    {
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
        if (payableDays < 0 || payableDays > daysInMonth) throw new BusinessRuleException("payroll.payable_days", $"Payable days must be between 0 and {daysInMonth}.");
        var factor = payableDays / daysInMonth;
        var byId = components.ToDictionary(c => c.Id);
        var applied = structure.Keys.Select(id => byId[id]).OrderBy(c => c.DisplayOrder).ThenBy(c => c.Code).ToList();
        var full = new Dictionary<Guid, decimal>();
        var earned = new Dictionary<Guid, decimal>();
        var lines = new List<PayLine>();

        void Add(PayComponent c, decimal f, decimal e, string? basis)
        {
            full[c.Id] = f; earned[c.Id] = e;
            lines.Add(new PayLine(c.Id, c.Code, c.Name, c.Kind, c.Calculation, f, e, basis));
        }

        foreach (var c in applied.Where(c => c.Calculation == PayCalculation.Fixed))
        {
            var amount = structure[c.Id] ?? 0m;
            var e = c.Prorate ? Round(c, amount * factor) : amount;
            Add(c, amount, e, c.Prorate && payableDays < daysInMonth ? $"{amount:0.00} × {payableDays:0.#}/{daysInMonth} days" : null);
        }
        foreach (var c in applied.Where(c => c.Kind == PayComponentKind.Earning && c.Calculation == PayCalculation.PercentOfBase))
            Percent(c, null);

        var fullGross = lines.Where(l => l.Kind == PayComponentKind.Earning).Sum(l => l.FullAmount);
        var gross = lines.Where(l => l.Kind == PayComponentKind.Earning).Sum(l => l.Amount);

        foreach (var c in applied.Where(c => c.Kind != PayComponentKind.Earning && c.Calculation == PayCalculation.PercentOfBase))
            Percent(c, fullGross);
        foreach (var c in applied.Where(c => c.Calculation == PayCalculation.Slab))
        {
            var slabs = SlabSet(c, month, stateCode);
            decimal Pick(decimal g) => slabs.FirstOrDefault(s => g >= s.MinGross && (s.MaxGross is null || g <= s.MaxGross))?.Amount ?? 0m;
            Add(c, Pick(fullGross), Pick(gross), $"slab for gross {gross:0.00}");
        }

        var deductions = lines.Where(l => l.Kind == PayComponentKind.Deduction).Sum(l => l.Amount);
        var employer = lines.Where(l => l.Kind == PayComponentKind.EmployerContribution).Sum(l => l.Amount);
        var ordered = lines.OrderBy(l => l.Kind).ThenBy(l => byId[l.ComponentId].DisplayOrder).ThenBy(l => l.Code).ToList();
        return new PayResult(ordered, fullGross, gross, deductions, gross - deductions, employer);

        void Percent(PayComponent c, decimal? grossForEligibility)
        {
            var rate = RateFor(c, month);
            if (grossForEligibility is { } g && rate.EligibleGrossLimit is { } limit && g > limit)
            {
                Add(c, 0, 0, $"not applicable: gross {g:0.00} above {limit:0.00}");
                return;
            }
            var baseFull = c.Bases.Sum(b => full.GetValueOrDefault(b.BaseComponentId));
            var baseEarned = c.Bases.Sum(b => earned.GetValueOrDefault(b.BaseComponentId));
            decimal Of(decimal b)
            {
                if (rate.BaseCeiling is { } ceil && b > ceil) b = ceil;
                var v = Round(c, b * rate.Rate / 100m);
                return rate.MaxAmount is { } max && v > max ? max : v;
            }
            var basis = $"{rate.Rate:0.###}% of {Math.Min(baseEarned, rate.BaseCeiling ?? decimal.MaxValue):0.00}";
            Add(c, Of(baseFull), Of(baseEarned), basis);
        }
    }

    public static PayComponentRate RateFor(PayComponent c, DateOnly month) =>
        c.Rates.Where(r => r.EffectiveFrom <= month).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault()
            ?? throw new BusinessRuleException("payroll.no_rate", $"{c.Code} has no rate effective for {month:MMMM yyyy}.");

    /// <summary>The slab set in force for the month: the latest effective date at or before it, the employee's state preferred over the general set.</summary>
    public static List<PayComponentSlab> SlabSet(PayComponent c, DateOnly month, string? stateCode)
    {
        foreach (var state in new[] { stateCode, null }.Distinct())
        {
            var rows = c.Slabs.Where(s => s.EffectiveFrom <= month && s.StateCode == state).ToList();
            if (rows.Count == 0) continue;
            var from = rows.Max(s => s.EffectiveFrom);
            return rows.Where(s => s.EffectiveFrom == from).OrderBy(s => s.MinGross).ToList();
        }
        throw new BusinessRuleException("payroll.no_slab", $"{c.Code} has no slabs effective for {month:MMMM yyyy}{(stateCode is null ? "" : $" in state {stateCode}")}.");
    }

    private static decimal Round(PayComponent c, decimal v) =>
        c.RoundToRupee ? decimal.Round(v, 0, MidpointRounding.AwayFromZero) : decimal.Round(v, 2, MidpointRounding.AwayFromZero);
}
