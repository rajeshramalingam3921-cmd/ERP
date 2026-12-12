using Rajex.Domain.Common;
using Rajex.Domain.Inventory;

namespace Rajex.Tests.Unit;

public class InventoryPhase9RulesTests
{
    [Theory]
    [InlineData(5, 12, 60)]
    [InlineData(0.5, 12, 6)]
    [InlineData(1, 0.3333333, 0.333)]
    [InlineData(2, 0.0005, 0.001)] // 0.001 exactly; half away from zero
    [InlineData(3, 2.54, 7.62)]
    public void Stock_quantity_is_quantity_times_factor_to_three_decimals(decimal qty, decimal factor, decimal expected) =>
        Assert.Equal(expected, InventoryRules.StockQuantity(qty, factor));

    [Fact]
    public void Stock_rate_is_rate_divided_by_factor_to_four_decimals()
    {
        Assert.Equal(50m, InventoryRules.StockRate(600m, 12m));
        Assert.Equal(33.3333m, InventoryRules.StockRate(100m, 3m));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000001)]
    [InlineData(1.0000001)]
    public void Invalid_unit_factors_are_refused(decimal factor) =>
        Assert.Equal("item.unit_factor", Assert.Throws<BusinessRuleException>(() => InventoryRules.ValidateFactor(factor, "BOX")).Code);

    [Fact]
    public void Apportion_adds_up_exactly_and_gives_left_over_paise_to_the_largest_remainders()
    {
        Assert.Equal([100m, 200m], InventoryRules.Apportion(300m, [1000m, 2000m]));
        // 100 over three equal bases: 33.34 + 33.33 + 33.33 (tie → earliest line gets the paisa).
        Assert.Equal([33.34m, 33.33m, 33.33m], InventoryRules.Apportion(100m, [1m, 1m, 1m]));
        // 10 over 1:2 → 3.333.. and 6.666..; the larger remainder (6.66 + 0.0066) gets the paisa.
        Assert.Equal([3.33m, 6.67m], InventoryRules.Apportion(10m, [1m, 2m]));
        var parts = InventoryRules.Apportion(1234.57m, [7m, 13m, 0m, 29.5m]);
        Assert.Equal(1234.57m, parts.Sum());
        Assert.Equal(0m, parts[2]);
        Assert.Equal("landed_cost.basis", Assert.Throws<BusinessRuleException>(() => InventoryRules.Apportion(10m, [0m, 0m])).Code);
    }

    [Fact]
    public void Landed_cost_split_capitalises_the_on_hand_share_and_expenses_the_rest()
    {
        Assert.Equal((60m, 40m), InventoryRules.LandedCostSplit(100m, 6m, 10m));
        Assert.Equal((100m, 0m), InventoryRules.LandedCostSplit(100m, 10m, 10m));
        Assert.Equal((100m, 0m), InventoryRules.LandedCostSplit(100m, 15m, 10m)); // more on hand than received: capped at received
        Assert.Equal((0m, 100m), InventoryRules.LandedCostSplit(100m, 0m, 10m));
        Assert.Equal((33.33m, 66.67m), InventoryRules.LandedCostSplit(100m, 1m, 3m));
    }

    [Fact]
    public void Serials_are_normalised_and_counted_per_stock_unit()
    {
        Assert.Equal(["SN-1", "AB/2"], InventoryRules.NormalizeSerials([" sn-1 ", "ab/2", ""], "PHONE", 1));
        Assert.Equal("serial.duplicate", Assert.Throws<BusinessRuleException>(() => InventoryRules.NormalizeSerials(["a1", "A1"], "PHONE", 1)).Code);
        Assert.Equal("serial.format", Assert.Throws<BusinessRuleException>(() => InventoryRules.NormalizeSerials(["A 1"], "PHONE", 1)).Code);
        InventoryRules.RequireSerialCount(["A", "B"], 2m, "PHONE", 1);
        Assert.Equal("serial.count", Assert.Throws<BusinessRuleException>(() => InventoryRules.RequireSerialCount(["A"], 2m, "PHONE", 1)).Code);
        Assert.Equal("serial.count", Assert.Throws<BusinessRuleException>(() => InventoryRules.RequireSerialCount(["A"], 1.5m, "PHONE", 1)).Code);
    }
}
