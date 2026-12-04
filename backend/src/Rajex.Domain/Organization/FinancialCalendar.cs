namespace Rajex.Domain.Organization;

public static class FinancialCalendar
{
    /// <summary>Builds monthly periods covering [start, end]. Partial first/last months are allowed.</summary>
    public static List<(string Name, DateOnly Start, DateOnly End)> MonthlyPeriods(DateOnly start, DateOnly end)
    {
        if (end < start) throw new ArgumentException("End date must be on or after start date.");
        var result = new List<(string, DateOnly, DateOnly)>();
        var cursor = start;
        while (cursor <= end)
        {
            var monthEnd = new DateOnly(cursor.Year, cursor.Month, DateTime.DaysInMonth(cursor.Year, cursor.Month));
            var pEnd = monthEnd < end ? monthEnd : end;
            result.Add((cursor.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), cursor, pEnd));
            cursor = pEnd.AddDays(1);
        }
        return result;
    }

    /// <summary>Code like "2026-27" for a year starting in 2026; "2026" when the year is a calendar year.</summary>
    public static string YearCode(DateOnly start, DateOnly end) =>
        start.Year == end.Year ? start.Year.ToString() : $"{start.Year}-{end.Year % 100:00}";
}
