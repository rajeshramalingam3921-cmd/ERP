using Rajex.Domain.Common;
using Rajex.Domain.Tax;

namespace Rajex.Tests.Unit;

// Rates and thresholds here are arbitrary test values, not statutory figures.
public class TaxRulesTests
{
    private static TdsSectionRate Rate(decimal ind = 1, decimal other = 2, decimal noPan = 20, decimal? single = null, decimal? aggregate = null) =>
        new() { EffectiveFrom = new DateOnly(2026, 4, 1), RateIndividual = ind, RateOther = other, RateNoPan = noPan, SingleThreshold = single, AggregateThreshold = aggregate };

    [Fact]
    public void A_printed_place_of_supply_names_the_state() =>
        Assert.Equal(["33-Tamil Nadu", "07-Delhi", "28", null], new[] { "33", "07", "28", null }.Select(TaxRules.State));

    [Theory]
    [InlineData("33", true)]
    [InlineData("96", true)]
    [InlineData("28", false)] // not an allotted code
    [InlineData("00", false)]
    public void State_codes_come_from_the_gst_list(string code, bool ok)
    {
        if (ok) TaxRules.ValidateStateCode(code, "State");
        else Assert.Equal("gst.state_code", Assert.Throws<BusinessRuleException>(() => TaxRules.ValidateStateCode(code, "State")).Code);
    }

    [Fact]
    public void Hsn_must_be_4_6_or_8_digits_and_meet_the_company_minimum()
    {
        Assert.Null(TaxRules.ValidateHsn(null, 0, "L1"));
        Assert.Equal("9401", TaxRules.ValidateHsn(" 9401 ", 4, "L1"));
        Assert.Equal("gst.hsn_required", Assert.Throws<BusinessRuleException>(() => TaxRules.ValidateHsn("", 4, "L1")).Code);
        Assert.Equal("gst.hsn", Assert.Throws<BusinessRuleException>(() => TaxRules.ValidateHsn("94011", 0, "L1")).Code);
        Assert.Equal("gst.hsn", Assert.Throws<BusinessRuleException>(() => TaxRules.ValidateHsn("94A1", 0, "L1")).Code);
        Assert.Equal("gst.hsn_digits", Assert.Throws<BusinessRuleException>(() => TaxRules.ValidateHsn("9401", 6, "L1")).Code);
    }

    [Fact]
    public void Sez_and_overseas_sales_are_always_inter_state()
    {
        Assert.False(TaxRules.IsInterStateSale(CustomerGstTreatment.Registered, "33", "33"));
        Assert.True(TaxRules.IsInterStateSale(CustomerGstTreatment.Registered, "29", "33"));
        Assert.True(TaxRules.IsInterStateSale(CustomerGstTreatment.Sez, "33", "33"));
        Assert.True(TaxRules.IsInterStateSale(CustomerGstTreatment.Overseas, "96", "33"));
        Assert.False(TaxRules.IsInterStateSale(CustomerGstTreatment.Unregistered, null, "33"));
    }

    [Fact]
    public void Only_registered_suppliers_may_charge_gst()
    {
        Assert.True(TaxRules.SupplierMayChargeGst(SupplierGstTreatment.Registered));
        Assert.False(TaxRules.SupplierMayChargeGst(SupplierGstTreatment.Composition));
        Assert.False(TaxRules.SupplierMayChargeGst(SupplierGstTreatment.Unregistered));
        Assert.False(TaxRules.SupplierMayChargeGst(SupplierGstTreatment.Overseas));
    }

    [Fact]
    public void Dated_rates_pick_the_latest_active_period()
    {
        var a = new TdsSectionRate { EffectiveFrom = new(2025, 4, 1), EffectiveTo = new(2026, 3, 31), RateOther = 1 };
        var b = new TdsSectionRate { EffectiveFrom = new(2026, 4, 1), RateOther = 2 };
        Assert.Same(a, TaxRules.RateOn([a, b], new(2026, 3, 31)));
        Assert.Same(b, TaxRules.RateOn([a, b], new(2026, 4, 1)));
        Assert.Null(TaxRules.RateOn([a, b], new(2025, 3, 31)));
        Assert.True(TaxRules.Overlaps(new(2026, 1, 1), null, new(2027, 1, 1), null));
        Assert.False(TaxRules.Overlaps(new(2025, 4, 1), new(2026, 3, 31), new(2026, 4, 1), null));
    }

    [Fact]
    public void Rate_depends_on_deductee_type_and_pan()
    {
        var r = Rate();
        Assert.Equal(1m, TaxRules.ApplicableRate(r, DeducteeType.IndividualOrHuf, hasPan: true));
        Assert.Equal(2m, TaxRules.ApplicableRate(r, DeducteeType.Other, hasPan: true));
        Assert.Equal(20m, TaxRules.ApplicableRate(r, DeducteeType.IndividualOrHuf, hasPan: false));
    }

    [Fact]
    public void Full_amount_mode_uses_single_and_yearly_thresholds_with_catch_up()
    {
        var r = Rate(single: 30000, aggregate: 100000);
        // Below both thresholds: nothing.
        Assert.Equal(0m, TaxRules.Compute(TdsThresholdMode.FullAmountOnceExceeded, r, DeducteeType.Other, true, 20000, 0, 0, true).Amount);
        // Single bill above the single threshold: TDS on that bill only.
        var single = TaxRules.Compute(TdsThresholdMode.FullAmountOnceExceeded, r, DeducteeType.Other, true, 40000, 20000, 20000, true);
        Assert.Equal(40000m, single.Base); Assert.Equal(800m, single.Amount);
        // Yearly threshold crossed: earlier undeducted bills (20000 + 25000) are caught up.
        var catchUp = TaxRules.Compute(TdsThresholdMode.FullAmountOnceExceeded, r, DeducteeType.Other, true, 25000, 85000, 45000, true);
        Assert.Equal(70000m, catchUp.Base); Assert.Equal(1400m, catchUp.Amount);
    }

    [Fact]
    public void Excess_mode_deducts_only_above_the_yearly_threshold()
    {
        var r = Rate(aggregate: 50000);
        Assert.Equal(0m, TaxRules.Compute(TdsThresholdMode.ExcessOverThreshold, r, DeducteeType.Other, true, 40000, 0, 0, true).Amount);
        var crossing = TaxRules.Compute(TdsThresholdMode.ExcessOverThreshold, r, DeducteeType.Other, true, 30000, 40000, 40000, true);
        Assert.Equal(20000m, crossing.Base); Assert.Equal(400m, crossing.Amount);
        Assert.Equal(10000m, TaxRules.Compute(TdsThresholdMode.ExcessOverThreshold, r, DeducteeType.Other, true, 10000, 70000, 0, true).Base);
    }

    [Fact]
    public void Rounding_to_rupee_or_paise_is_half_away_from_zero()
    {
        var r = Rate(other: 2);
        Assert.Equal(25m, TaxRules.Compute(TdsThresholdMode.FullAmountOnceExceeded, r, DeducteeType.Other, true, 1225, 0, 0, true).Amount); // 24.50 → 25
        Assert.Equal(24.50m, TaxRules.Compute(TdsThresholdMode.FullAmountOnceExceeded, r, DeducteeType.Other, true, 1225, 0, 0, false).Amount);
        Assert.Equal(245m, TaxRules.Compute(TdsThresholdMode.FullAmountOnceExceeded, r, DeducteeType.Other, false, 1225, 0, 0, true).Amount); // no PAN 20%
    }
}
