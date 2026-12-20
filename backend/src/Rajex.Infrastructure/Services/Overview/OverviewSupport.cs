using System.Globalization;
using Rajex.Domain.Common;

namespace Rajex.Infrastructure.Services.Overview;

/// <summary>
/// One headline figure of a module overview: the value for the chosen month (or as at its end), the same figure for the month before,
/// and the last six months ending with the chosen one (oldest first). A null value means the figure cannot be worked out (for example a
/// ratio whose denominator is zero); it is never shown as zero. Unit is one of inr, count, quantity, ratio or percent.
/// </summary>
public record Kpi(string Key, string Label, decimal? Value, decimal? Previous, string Unit, IReadOnlyList<decimal?> Trend, string? Note = null);

/// <summary>The month an overview covers, the month before it, and the labels of the six trend months (oldest first).</summary>
public record OverviewPeriod(DateOnly From, DateOnly To, DateOnly PreviousFrom, DateOnly PreviousTo, IReadOnlyList<DateOnly> MonthStarts,
    IReadOnlyList<string> Months);

public static class OverviewSupport
{
    public const int TrendMonths = 6;

    /// <summary>The calendar month named "yyyy-MM", or the current month when none is given.</summary>
    public static OverviewPeriod Period(string? month, DateOnly today)
    {
        DateOnly start;
        if (string.IsNullOrWhiteSpace(month)) start = new DateOnly(today.Year, today.Month, 1);
        else if (!DateOnly.TryParseExact(month.Trim() + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
            throw new BusinessRuleException("overview.month", "Month must be written as yyyy-MM, for example 2026-01.");
        if (start.Year < 2000 || start > today.AddYears(1))
            throw new BusinessRuleException("overview.month", "Choose a month between 2000 and next year.");
        var starts = Enumerable.Range(0, TrendMonths).Select(i => start.AddMonths(i - (TrendMonths - 1))).ToList();
        return new OverviewPeriod(start, End(start), start.AddMonths(-1), start.AddDays(-1), starts,
            starts.Select(s => s.ToString("MMM yy", CultureInfo.InvariantCulture)).ToList());
    }

    public static DateOnly End(DateOnly monthStart) => monthStart.AddMonths(1).AddDays(-1);

    /// <summary>A KPI whose six monthly values are already known; the current and previous values are the last two of them.</summary>
    public static Kpi FromTrend(string key, string label, string unit, IReadOnlyList<decimal?> trend, string? note = null) =>
        new(key, label, trend[^1], trend.Count > 1 ? trend[^2] : null, unit, trend, note);

    /// <summary>Monthly sums for the trend months from (date, amount) rows.</summary>
    public static List<decimal?> Monthly(OverviewPeriod p, IEnumerable<(DateOnly Date, decimal Amount)> rows)
    {
        var byMonth = rows.GroupBy(r => (r.Date.Year, r.Date.Month)).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        return p.MonthStarts.Select(m => (decimal?)byMonth.GetValueOrDefault((m.Year, m.Month))).ToList();
    }

    public static decimal? Percent(decimal part, decimal whole) => whole == 0 ? null : Math.Round(part * 100m / whole, 1);
}
