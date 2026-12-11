using System.Globalization;
using Rajex.Domain.Hr;

namespace Rajex.Infrastructure.Services.Hr;

public record ProvisionAmount(decimal Amount, bool Eligible, decimal Years, decimal Days, string Basis);

/// <summary>
/// Pure arithmetic of the company's gratuity and leave-encashment rules. Every input comes from the rule the company entered;
/// nothing here encodes a statutory rate, divisor, threshold or cap.
/// </summary>
public static class ProvisionCalculator
{
    private static string N(decimal v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Whole years and remaining whole months of service from the joining date to the end of <paramref name="asOf"/>.</summary>
    public static (int Years, int Months) Service(DateOnly joining, DateOnly asOf)
    {
        if (asOf < joining) return (0, 0);
        var end = asOf.AddDays(1); // service includes the as-of day
        var months = (end.Year - joining.Year) * 12 + end.Month - joining.Month;
        if (joining.AddMonths(months) > end) months--;
        return (months / 12, months % 12);
    }

    /// <summary>Years of service counted under the rule's basis.</summary>
    public static decimal ServiceYears(DateOnly joining, DateOnly asOf, ServiceYearsBasis basis, int roundUpMonths)
    {
        var (y, m) = Service(joining, asOf);
        return basis switch
        {
            ServiceYearsBasis.Completed => y,
            ServiceYearsBasis.RoundUpFromMonths => y + (roundUpMonths > 0 && m >= roundUpMonths ? 1 : 0),
            _ => decimal.Round(y + m / 12m, 4),
        };
    }

    private static decimal Cap(decimal amount, decimal? max) => max is { } c && amount > c ? c : amount;

    /// <summary>
    /// Gratuity: wage × days per year ÷ divisor × years. <paramref name="forPayment"/> applies the eligibility period strictly (an
    /// amount payable on exit); a provision also accrues before eligibility when the rule says so.
    /// </summary>
    public static ProvisionAmount Gratuity(ProvisionRule rule, decimal wage, DateOnly joining, DateOnly asOf, bool forPayment)
    {
        var years = ServiceYears(joining, asOf, rule.YearsBasis, rule.RoundUpMonths);
        var eligible = years >= rule.EligibilityYears;
        var raw = decimal.Round(wage * rule.DaysPerYear / rule.Divisor * years, 2, MidpointRounding.AwayFromZero);
        var amount = Cap(raw, rule.MaxAmount);
        if (!eligible && (forPayment || !rule.ProvideBeforeEligibility)) amount = 0;
        var basis = $"{N(wage)} × {N(rule.DaysPerYear)} ÷ {N(rule.Divisor)} × {N(years)} yr" +
                    (amount != raw && eligible ? $", capped at {N(rule.MaxAmount ?? 0)}" : "") +
                    (!eligible ? $"; below {N(rule.EligibilityYears)} yr eligibility" + (amount > 0 ? " (provided in advance)" : "") : "");
        return new ProvisionAmount(amount, eligible, years, 0, basis);
    }

    /// <summary>Leave encashment: wage ÷ divisor × unused days (days and amount capped as the rule says).</summary>
    public static ProvisionAmount LeaveEncashment(ProvisionRule rule, decimal wage, DateOnly joining, DateOnly asOf, decimal balanceDays, bool forPayment)
    {
        var years = ServiceYears(joining, asOf, rule.YearsBasis, rule.RoundUpMonths);
        var eligible = years >= rule.EligibilityYears;
        var days = Math.Max(0, balanceDays);
        if (rule.MaxDays is { } md && days > md) days = md;
        var raw = decimal.Round(wage / rule.Divisor * days, 2, MidpointRounding.AwayFromZero);
        var amount = Cap(raw, rule.MaxAmount);
        if (!eligible && (forPayment || !rule.ProvideBeforeEligibility)) amount = 0;
        var basis = $"{N(wage)} ÷ {N(rule.Divisor)} × {N(days)} day(s)" + (days != Math.Max(0, balanceDays) ? $" (balance {N(balanceDays)}, capped)" : "") +
                    (amount != raw && eligible ? $", capped at {N(rule.MaxAmount ?? 0)}" : "") +
                    (!eligible ? $"; below {N(rule.EligibilityYears)} yr eligibility" : "");
        return new ProvisionAmount(amount, eligible, years, days, basis);
    }

    public static string Summary(ProvisionRule r) => r.Kind == ProvisionKind.Gratuity
        ? $"Gratuity: wage × {N(r.DaysPerYear)} ÷ {N(r.Divisor)} × years ({r.YearsBasis}{(r.YearsBasis == ServiceYearsBasis.RoundUpFromMonths ? $" ≥{r.RoundUpMonths} months" : "")}); " +
          $"eligibility {N(r.EligibilityYears)} yr{(r.ProvideBeforeEligibility ? ", provided before eligibility" : "")}; cap {(r.MaxAmount is { } c ? N(c) : "none")}"
        : $"Leave encashment: wage ÷ {N(r.Divisor)} × unused days; max days {(r.MaxDays is { } d ? N(d) : "none")}; eligibility {N(r.EligibilityYears)} yr; " +
          $"cap {(r.MaxAmount is { } m ? N(m) : "none")}";
}
