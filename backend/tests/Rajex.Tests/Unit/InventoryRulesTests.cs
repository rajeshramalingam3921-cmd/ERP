using Rajex.Domain.Common;
using Rajex.Domain.Inventory;

namespace Rajex.Tests.Unit;

public class InventoryRulesTests
{
    [Fact]
    public void Weighted_average_issue_is_proportional_and_a_full_issue_takes_the_remaining_value()
    {
        // 3 units worth 100.00: one unit = 33.33, the last of three takes exactly what is left.
        Assert.Equal(33.33m, InventoryRules.WeightedAverageIssueValue(3, 100m, 1));
        Assert.Equal(66.67m, InventoryRules.WeightedAverageIssueValue(3, 100m, 2));
        Assert.Equal(100m, InventoryRules.WeightedAverageIssueValue(3, 100m, 3));
        Assert.Equal(33.34m, InventoryRules.WeightedAverageIssueValue(2, 66.67m, 1)); // half of 66.67 rounds half away from zero
        Assert.Equal("stock.insufficient", Assert.Throws<BusinessRuleException>(() => InventoryRules.WeightedAverageIssueValue(3, 100m, 3.001m)).Code);
    }

    [Fact]
    public void Fifo_consumes_oldest_layers_first()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var takes = InventoryRules.FifoTake([new(a, 10, 1000m), new(b, 0, 0), new(c, 10, 1300m)], 15);
        Assert.Equal(2, takes.Count);
        Assert.Equal(new LayerTake(a, 10, 1000m), takes[0]); // whole layer: whole value
        Assert.Equal(new LayerTake(c, 5, 650m), takes[1]);
        Assert.Equal("stock.insufficient", Assert.Throws<BusinessRuleException>(() => InventoryRules.FifoTake([new(a, 2, 10m)], 3)).Code);
    }

    [Fact]
    public void Fifo_partial_layer_value_is_rounded_and_the_remainder_kept_exact()
    {
        var a = Guid.NewGuid();
        var first = InventoryRules.FifoTake([new(a, 3, 100m)], 1).Single();
        Assert.Equal(33.33m, first.Value);
        var rest = InventoryRules.FifoTake([new(a, 2, 100m - first.Value)], 2).Single();
        Assert.Equal(66.67m, rest.Value);
        Assert.Equal(100m, first.Value + rest.Value);
    }

    [Fact]
    public void Removing_stock_must_leave_a_coherent_balance()
    {
        Assert.True(InventoryRules.IsCoherent(0, 0));
        Assert.True(InventoryRules.IsCoherent(5, 500));
        Assert.False(InventoryRules.IsCoherent(0, -500)); // value left without quantity
        Assert.False(InventoryRules.IsCoherent(0, 10));
        Assert.False(InventoryRules.IsCoherent(-1, 0));
    }

    [Fact]
    public void Batches_are_picked_first_expiry_first_out()
    {
        StockBatch B(string no, string? exp, decimal q) => new() { BatchNo = no, ExpiryDate = exp is null ? null : DateOnly.Parse(exp), Quantity = q };
        var order = InventoryRules.Fefo([B("N1", null, 5), B("E2", "2026-12-31", 5), B("E1", "2026-06-30", 5), B("Z", "2026-01-01", 0)])
            .Select(b => b.BatchNo).ToList();
        Assert.Equal(["E1", "E2", "N1"], order);
    }

    [Fact]
    public void Quantities_respect_the_unit()
    {
        InventoryRules.ValidateQuantity(2.5m, allowsFraction: true, 1);
        InventoryRules.ValidateQuantity(3m, allowsFraction: false, 1);
        Assert.Throws<BusinessRuleException>(() => InventoryRules.ValidateQuantity(2.5m, allowsFraction: false, 1));
        Assert.Throws<BusinessRuleException>(() => InventoryRules.ValidateQuantity(0.0001m, allowsFraction: true, 1));
        Assert.Throws<BusinessRuleException>(() => InventoryRules.ValidateQuantity(0, allowsFraction: true, 1));
        Assert.Equal(115m, InventoryRules.UnitCost(-2300m, -20m));
        Assert.Equal(33.3333m, InventoryRules.UnitCost(100m, 3m));
    }
}
