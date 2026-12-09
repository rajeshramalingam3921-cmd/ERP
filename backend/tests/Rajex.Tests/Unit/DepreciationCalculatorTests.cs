using Rajex.Domain.Assets;
using Rajex.Infrastructure.Services.Assets;

namespace Rajex.Tests.Unit;

// Rates and lives here are arbitrary test configuration.
public class DepreciationCalculatorTests
{
    private static DepreciationState Sl(decimal cost, int life, decimal residual = 0, decimal acc = 0, int done = 0) =>
        new(cost, acc, residual, DepreciationMethod.StraightLine, life, null, done);
    private static DepreciationState Wdv(decimal cost, decimal rate, decimal residual = 0, decimal acc = 0) =>
        new(cost, acc, residual, DepreciationMethod.WrittenDownValue, null, rate, 0);

    [Fact]
    public void Straight_line_spreads_cost_less_residual_over_the_remaining_life()
    {
        Assert.Equal(1900m, DepreciationCalculator.Month(Sl(120000, 60, residual: 6000), 1));
        // After an impairment the remaining value is spread over the remaining months.
        Assert.Equal(1824.56m, DepreciationCalculator.Month(Sl(120000, 60, acc: 16000, done: 3), 1));
        // Last month takes whatever is left; past the end of life nothing remains to charge.
        Assert.Equal(1000m, DepreciationCalculator.Month(Sl(12000, 12, acc: 11000, done: 11), 1));
        Assert.Equal(0m, DepreciationCalculator.Month(Sl(12000, 12, acc: 12000, done: 12), 1));
    }

    [Fact]
    public void Written_down_value_applies_a_twelfth_of_the_annual_rate_to_book_value()
    {
        var (amount, months, state) = DepreciationCalculator.Range(Wdv(60000, 40), new(2026, 4, 1), new(2026, 6, 1), new(2026, 4, 1), null);
        Assert.Equal(5802.22m, amount); // 2000 + 1933.33 + 1868.89
        Assert.Equal(3, months);
        Assert.Equal(5802.22m, state.Accumulated);
        // Never below residual.
        Assert.Equal(20m, DepreciationCalculator.Month(Wdv(60000, 40, residual: 1000, acc: 58980), 1));
    }

    [Fact]
    public void Part_months_are_charged_for_the_days_held()
    {
        Assert.Equal(16m / 30m, DepreciationCalculator.Fraction(new(2026, 6, 1), new DateOnly(2026, 6, 15), null));
        Assert.Equal(15m / 31m, DepreciationCalculator.Fraction(new(2026, 8, 1), new DateOnly(2026, 4, 1), new DateOnly(2026, 8, 15)));
        Assert.Equal(1m, DepreciationCalculator.Fraction(new(2026, 7, 1), new DateOnly(2026, 6, 15), null));
        Assert.Equal(0m, DepreciationCalculator.Fraction(new(2026, 6, 1), new DateOnly(2026, 6, 20), new DateOnly(2026, 6, 10)));
        // A part month still uses up a month of life: a 12-month asset put to use mid-month is fully depreciated in its 12th month.
        var (amount, months, state) = DepreciationCalculator.Range(Sl(12000, 12), new(2026, 6, 1), new(2027, 5, 1), new(2026, 6, 16), null);
        Assert.Equal(12000m, amount);
        Assert.Equal(12, months);
        Assert.Equal(0m, state.Nbv);
    }

    [Fact]
    public void The_projection_stops_when_book_value_reaches_residual()
    {
        var schedule = DepreciationCalculator.Project(Sl(12000, 12, residual: 600), new(2026, 4, 10), null, 100);
        Assert.Equal(12, schedule.Count);
        Assert.Equal(new DateOnly(2026, 4, 1), schedule[0].Month);
        Assert.Equal(600m, schedule[^1].ClosingNbv);
        Assert.Equal(11400m, schedule.Sum(s => s.Amount));
        Assert.Equal(new DateOnly(2026, 8, 1), DepreciationCalculator.Project(Sl(12000, 12, acc: 4000, done: 4), new(2026, 4, 1), new(2026, 7, 1), 1)[0].Month);
    }
}
