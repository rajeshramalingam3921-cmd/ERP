using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;

namespace Rajex.Tests.Unit;

public class PurchaseRulesTests
{
    [Theory]
    [InlineData("INV-0042", "INV42")]
    [InlineData("inv 42", "INV42")]
    [InlineData("INV/042/A", "INV42A")]
    [InlineData("0007", "7")]
    [InlineData("000", "0")]
    [InlineData("A-100", "A100")]
    [InlineData("2026/01", "2026/1")]
    [InlineData("202601", "202601")]
    [InlineData("1/23", "1/23")]
    [InlineData("12/3", "12/3")]
    [InlineData("INV-1-A", "INV1A")]
    public void Invoice_numbers_normalise_formatting_and_leading_zeros(string raw, string expected) =>
        Assert.Equal(expected, PurchaseRules.NormalizeInvoiceNumber(raw));

    [Fact]
    public void Intra_state_gst_splits_in_half_and_rounds_each_component()
    {
        var g = PurchaseRules.Gst(333.33m, 18m, interState: false);
        Assert.Equal(30.00m, g.Cgst); // 333.33 * 9% = 29.9997
        Assert.Equal(30.00m, g.Sgst);
        Assert.Equal(0m, g.Igst);
        Assert.Equal(60.00m, g.Total);
    }

    [Fact]
    public void Inter_state_gst_is_igst_only()
    {
        var g = PurchaseRules.Gst(1000m, 28m, interState: true);
        Assert.Equal(new GstSplit(0, 0, 280m), g);
    }

    [Fact]
    public void Gst_rate_out_of_range_is_rejected() =>
        Assert.Throws<BusinessRuleException>(() => PurchaseRules.Gst(100m, 101m, false));

    [Theory]
    [InlineData(102, 100, 2, true)]
    [InlineData(102.01, 100, 2, false)]
    [InlineData(98, 100, 2, true)]
    [InlineData(100, 100, 0, true)]
    [InlineData(100.0001, 100, 0, false)]
    public void Rate_tolerance(decimal invoice, decimal po, decimal tol, bool ok) =>
        Assert.Equal(ok, PurchaseRules.WithinTolerance(invoice, po, tol));

    [Theory]
    [InlineData("33", "33", false)]
    [InlineData("29", "33", true)]
    [InlineData(null, "33", false)]
    [InlineData("29", null, false)]
    public void Inter_state_needs_both_states_and_a_difference(string? supplier, string? ours, bool expected) =>
        Assert.Equal(expected, PurchaseRules.IsInterState(supplier, ours));

    [Fact]
    public void Quantity_and_rate_precision_are_enforced()
    {
        Assert.Throws<BusinessRuleException>(() => PurchaseRules.ValidateQuantity(0m, 1));
        Assert.Throws<BusinessRuleException>(() => PurchaseRules.ValidateQuantity(1.0001m, 1));
        PurchaseRules.ValidateQuantity(1.001m, 1);
        Assert.Throws<BusinessRuleException>(() => PurchaseRules.ValidateRate(-1m, 1));
        Assert.Throws<BusinessRuleException>(() => PurchaseRules.ValidateRate(1.00001m, 1));
        PurchaseRules.ValidateRate(1.0001m, 1);
        Assert.Equal(11.11m, PurchaseRules.LineAmount(3.333m, 3.3333m)); // 11.1098889 → 11.11
    }
}
