using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Tests.Unit;

// All rates, ceilings and slabs here are arbitrary test configuration, not statutory values.
public class PayCalculatorTests
{
    private static readonly DateOnly June = new(2026, 6, 1); // 30 days

    private static PayComponent Comp(string code, PayComponentKind kind, PayCalculation calc, bool prorate = true, int order = 0) =>
        new() { Code = code, Name = code, Kind = kind, Calculation = calc, Prorate = prorate, DisplayOrder = order };

    private readonly PayComponent _basic = Comp("BASIC", PayComponentKind.Earning, PayCalculation.Fixed, order: 1);
    private readonly PayComponent _special = Comp("SPL", PayComponentKind.Earning, PayCalculation.Fixed, prorate: false, order: 3);
    private readonly PayComponent _hra = Comp("HRA", PayComponentKind.Earning, PayCalculation.PercentOfBase, order: 2);
    private readonly PayComponent _fund = Comp("FUND", PayComponentKind.Deduction, PayCalculation.PercentOfBase);
    private readonly PayComponent _employerFund = Comp("EFUND", PayComponentKind.EmployerContribution, PayCalculation.PercentOfBase);
    private readonly PayComponent _insurance = Comp("INS", PayComponentKind.Deduction, PayCalculation.PercentOfBase);
    private readonly PayComponent _ptax = Comp("PTAX", PayComponentKind.Deduction, PayCalculation.Slab);

    public PayCalculatorTests()
    {
        _hra.Bases.Add(new() { BaseComponentId = _basic.Id });
        _hra.Rates.Add(new() { EffectiveFrom = new(2026, 4, 1), Rate = 40 });
        foreach (var f in new[] { _fund, _employerFund })
        {
            f.Bases.Add(new() { BaseComponentId = _basic.Id });
            f.Rates.Add(new() { EffectiveFrom = new(2026, 4, 1), Rate = 12, BaseCeiling = 15000 });
        }
        _fund.Rates.Add(new() { EffectiveFrom = new(2026, 7, 1), Rate = 10, BaseCeiling = 15000 });
        _insurance.Bases.Add(new() { BaseComponentId = _basic.Id });
        _insurance.Bases.Add(new() { BaseComponentId = _special.Id });
        _insurance.Rates.Add(new() { EffectiveFrom = new(2026, 4, 1), Rate = 0.75m, EligibleGrossLimit = 21000 });
        _ptax.Slabs.AddRange([
            new() { EffectiveFrom = new(2026, 4, 1), StateCode = "33", MinGross = 0, MaxGross = 9999.99m, Amount = 0 },
            new() { EffectiveFrom = new(2026, 4, 1), StateCode = "33", MinGross = 10000, MaxGross = 14999.99m, Amount = 150 },
            new() { EffectiveFrom = new(2026, 4, 1), StateCode = "33", MinGross = 15000, Amount = 200 },
            new() { EffectiveFrom = new(2026, 4, 1), StateCode = null, MinGross = 0, Amount = 100 },
        ]);
    }

    private PayComponent[] All => [_basic, _special, _hra, _fund, _employerFund, _insurance, _ptax];

    private PayResult Calc(decimal basic, decimal special, decimal payable, DateOnly? month = null, string? state = "33") =>
        PayCalculator.Calculate(All, new Dictionary<Guid, decimal?>
        {
            [_basic.Id] = basic, [_special.Id] = special, [_hra.Id] = null, [_fund.Id] = null, [_employerFund.Id] = null, [_insurance.Id] = null, [_ptax.Id] = null,
        }, month ?? June, state, payable);

    private static decimal Amt(PayResult r, string code) => r.Lines.Single(l => l.Code == code).Amount;

    [Fact]
    public void Full_month_applies_percentages_ceilings_eligibility_and_state_slabs()
    {
        var r = Calc(20000, 5000, 30);
        Assert.Equal(8000m, Amt(r, "HRA"));
        Assert.Equal(33000m, r.Gross);
        Assert.Equal(1800m, Amt(r, "FUND"));      // 12% of the 15000 ceiling
        Assert.Equal(1800m, Amt(r, "EFUND"));
        Assert.Equal(0m, Amt(r, "INS"));          // gross above the 21000 eligibility limit
        Assert.Equal(200m, Amt(r, "PTAX"));
        Assert.Equal(2000m, r.Deductions);
        Assert.Equal(31000m, r.Net);
        Assert.Equal(34800m, r.CostToCompany);
        Assert.Equal(["BASIC", "HRA", "SPL"], r.Lines.Where(l => l.Kind == PayComponentKind.Earning).Select(l => l.Code));
    }

    [Fact]
    public void Loss_of_pay_prorates_only_prorating_components_and_bases_follow_earned_amounts()
    {
        var r = Calc(20000, 5000, 15);
        Assert.Equal(10000m, Amt(r, "BASIC"));
        Assert.Equal(4000m, Amt(r, "HRA"));
        Assert.Equal(5000m, Amt(r, "SPL"));       // not prorated
        Assert.Equal(19000m, r.Gross);
        Assert.Equal(33000m, r.FullGross);
        Assert.Equal(1200m, Amt(r, "FUND"));      // 12% of earned basic, under the ceiling
        Assert.Equal(0m, Amt(r, "INS"));          // eligibility judged on the full-month gross
        Assert.Equal(200m, Amt(r, "PTAX"));       // slab chosen by earned gross
    }

    [Fact]
    public void Eligible_employees_get_the_limited_component_and_amounts_round_to_rupees()
    {
        var r = Calc(9000, 1001, 30);
        Assert.Equal(75m, Amt(r, "INS"));         // 0.75% of 10001 = 75.0075
        Assert.Equal(13601m, r.Gross);            // 9000 + 3600 + 1001
        Assert.Equal(150m, Amt(r, "PTAX"));
        var odd = Calc(10000, 0, 10.5m);
        Assert.Equal(3500m, Amt(odd, "BASIC"));   // 10000 × 10.5 / 30
    }

    [Fact]
    public void Dated_rates_and_slab_state_fallback_apply()
    {
        Assert.Equal(1500m, Amt(Calc(20000, 0, 31, new DateOnly(2026, 7, 1)), "FUND"));   // 10% from July
        Assert.Equal(100m, Amt(Calc(20000, 0, 30, state: "29"), "PTAX"));                  // no slabs for state 29: general set
        Assert.Equal(100m, Amt(Calc(20000, 0, 30, state: null), "PTAX"));
        var ex = Assert.Throws<BusinessRuleException>(() => Calc(20000, 0, 31, new DateOnly(2026, 3, 1)));
        Assert.Equal("payroll.no_rate", ex.Code);
        Assert.Equal("payroll.payable_days", Assert.Throws<BusinessRuleException>(() => Calc(20000, 0, 31)).Code);
    }
}
