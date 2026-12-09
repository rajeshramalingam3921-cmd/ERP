using Rajex.Domain.Assets;

namespace Rajex.Infrastructure.Services.Assets;

/// <summary>The figures depreciation works from. Accumulated includes impairment.</summary>
public record DepreciationState(decimal Cost, decimal Accumulated, decimal Residual, DepreciationMethod Method, int? UsefulLifeMonths, decimal? WdvRate,
    int MonthsDepreciated)
{
    public decimal Nbv => Cost - Accumulated;
}

public record ScheduleMonth(DateOnly Month, decimal OpeningNbv, decimal Amount, decimal ClosingNbv);

/// <summary>
/// Book depreciation, month by month and prospective: each month is worked out from the net book value at its start, so impairments and
/// revised estimates flow into later months without restating earlier ones. Straight line spreads (NBV − residual) over the remaining
/// months of life (a part month uses up a month of life); written-down value applies a twelfth of the annual rate to the NBV. A part
/// month (the month put to use, or of disposal) is charged for its days. Amounts round to paise; the book value never goes below residual.
/// </summary>
public static class DepreciationCalculator
{
    public static decimal Month(DepreciationState s, decimal fraction)
    {
        var depreciable = s.Nbv - s.Residual;
        if (depreciable <= 0 || fraction <= 0) return 0;
        decimal amount;
        if (s.Method == DepreciationMethod.StraightLine)
        {
            var remaining = (s.UsefulLifeMonths ?? 0) - s.MonthsDepreciated;
            amount = remaining <= 0 ? depreciable : depreciable / remaining * fraction;
        }
        else amount = s.Nbv * (s.WdvRate ?? 0) / 100m / 12m * fraction;
        amount = decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
        return Math.Min(amount, depreciable);
    }

    /// <summary>Share of a month the asset was held: from <paramref name="from"/> (put to use) to <paramref name="to"/> (disposal), inclusive.</summary>
    public static decimal Fraction(DateOnly month, DateOnly? from, DateOnly? to)
    {
        var days = DateTime.DaysInMonth(month.Year, month.Month);
        var start = from is { } f && f.Year == month.Year && f.Month == month.Month ? f.Day : 1;
        var end = to is { } t && t.Year == month.Year && t.Month == month.Month ? t.Day : days;
        return end < start ? 0 : (decimal)(end - start + 1) / days;
    }

    /// <summary>Depreciation for the months from..to (inclusive, first days of months), updating the state as it goes.</summary>
    public static (decimal Amount, int Months, DepreciationState State) Range(DepreciationState s, DateOnly from, DateOnly to, DateOnly putToUse, DateOnly? disposal)
    {
        decimal total = 0;
        var months = 0;
        for (var m = from; m <= to; m = m.AddMonths(1))
        {
            var a = Month(s, Fraction(m, putToUse, disposal));
            total += a;
            months++;
            s = s with { Accumulated = s.Accumulated + a, MonthsDepreciated = s.MonthsDepreciated + 1 };
        }
        return (total, months, s);
    }

    /// <summary>Projected schedule from the month after <paramref name="lastDone"/> (or the month put to use) for up to <paramref name="maxMonths"/> months.</summary>
    public static List<ScheduleMonth> Project(DepreciationState s, DateOnly putToUse, DateOnly? lastDone, int maxMonths)
    {
        var list = new List<ScheduleMonth>();
        var m = lastDone?.AddMonths(1) ?? new DateOnly(putToUse.Year, putToUse.Month, 1);
        for (var i = 0; i < maxMonths && s.Nbv - s.Residual > 0; i++, m = m.AddMonths(1))
        {
            var a = Month(s, Fraction(m, putToUse, null));
            list.Add(new ScheduleMonth(m, s.Nbv, a, s.Nbv - a));
            s = s with { Accumulated = s.Accumulated + a, MonthsDepreciated = s.MonthsDepreciated + 1 };
            if (a == 0 && s.Method == DepreciationMethod.WrittenDownValue) break;
        }
        return list;
    }
}
