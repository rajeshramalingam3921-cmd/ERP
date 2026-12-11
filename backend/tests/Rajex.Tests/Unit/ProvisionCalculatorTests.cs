using Rajex.Domain.Hr;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Tests.Unit;

// Rule values are arbitrary test configuration, not statutory values.
public class ProvisionCalculatorTests
{
    private static ProvisionRule Rule(ServiceYearsBasis basis = ServiceYearsBasis.Completed, int roundUp = 0, decimal eligibility = 5, bool before = false,
        decimal? cap = null, decimal? maxDays = null) => new()
    {
        Kind = ProvisionKind.Gratuity, DaysPerYear = 15, Divisor = 26, EligibilityYears = eligibility, ProvideBeforeEligibility = before, YearsBasis = basis,
        RoundUpMonths = roundUp, MaxAmount = cap, MaxDays = maxDays,
    };

    [Theory]
    [InlineData("2020-04-01", "2025-03-31", 5, 0)]
    [InlineData("2020-04-01", "2025-03-30", 4, 11)]
    // A month runs to the same day next month, clamped to month end (31 Jan + 1 month = 29 Feb 2020).
    [InlineData("2020-01-31", "2020-02-27", 0, 0)]
    [InlineData("2020-01-31", "2020-02-28", 0, 1)]
    [InlineData("2020-01-31", "2020-02-29", 0, 1)]
    [InlineData("2020-04-01", "2019-04-01", 0, 0)]
    public void Service_counts_whole_years_and_months_including_the_last_day(string joining, string asOf, int years, int months) =>
        Assert.Equal((years, months), ProvisionCalculator.Service(DateOnly.Parse(joining), DateOnly.Parse(asOf)));

    [Fact]
    public void Years_follow_the_rule_basis()
    {
        var j = new DateOnly(2020, 4, 1);
        var asOf = new DateOnly(2026, 11, 15); // 6 years 7 months
        Assert.Equal(6m, ProvisionCalculator.ServiceYears(j, asOf, ServiceYearsBasis.Completed, 0));
        Assert.Equal(7m, ProvisionCalculator.ServiceYears(j, asOf, ServiceYearsBasis.RoundUpFromMonths, 6));
        Assert.Equal(6m, ProvisionCalculator.ServiceYears(j, asOf, ServiceYearsBasis.RoundUpFromMonths, 8));
        Assert.Equal(6.5833m, ProvisionCalculator.ServiceYears(j, asOf, ServiceYearsBasis.Exact, 0));
    }

    [Fact]
    public void Gratuity_applies_eligibility_cap_and_advance_provision()
    {
        var j = new DateOnly(2020, 4, 1);
        Assert.Equal(103846.15m, ProvisionCalculator.Gratuity(Rule(), 30000, j, new DateOnly(2026, 5, 31), forPayment: true).Amount);
        Assert.Equal(50000m, ProvisionCalculator.Gratuity(Rule(cap: 50000), 30000, j, new DateOnly(2026, 5, 31), forPayment: true).Amount);
        var young = new DateOnly(2024, 4, 1);
        Assert.Equal(0m, ProvisionCalculator.Gratuity(Rule(), 26000, young, new DateOnly(2026, 5, 31), forPayment: false).Amount);
        var advance = ProvisionCalculator.Gratuity(Rule(before: true), 26000, young, new DateOnly(2026, 5, 31), forPayment: false);
        Assert.Equal(30000m, advance.Amount); // 26000 × 15 / 26 × 2
        Assert.False(advance.Eligible);
        Assert.Equal(0m, ProvisionCalculator.Gratuity(Rule(before: true), 26000, young, new DateOnly(2026, 5, 31), forPayment: true).Amount);
    }

    [Fact]
    public void Leave_encashment_caps_days_and_ignores_negative_balances()
    {
        var r = Rule(eligibility: 0, maxDays: 8);
        r.Kind = ProvisionKind.LeaveEncashment; r.Divisor = 30;
        var j = new DateOnly(2020, 4, 1);
        var a = ProvisionCalculator.LeaveEncashment(r, 30000, j, new DateOnly(2026, 6, 15), 10, forPayment: true);
        Assert.Equal(8m, a.Days);
        Assert.Equal(8000m, a.Amount);
        Assert.Equal(0m, ProvisionCalculator.LeaveEncashment(r, 30000, j, new DateOnly(2026, 6, 15), -2, forPayment: true).Amount);
    }
}
