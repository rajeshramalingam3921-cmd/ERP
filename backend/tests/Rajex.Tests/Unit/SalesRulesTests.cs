using Rajex.Domain.Common;
using Rajex.Domain.Sales;

namespace Rajex.Tests.Unit;

public class SalesRulesTests
{
    [Fact]
    public void Discount_is_taken_before_tax()
    {
        var a = SalesRules.Price(10, 1000, 10, 18, interState: false);
        Assert.Equal(10000m, a.Gross);
        Assert.Equal(1000m, a.Discount);
        Assert.Equal(9000m, a.Taxable);
        Assert.Equal(810m, a.Gst.Cgst);
        Assert.Equal(810m, a.Gst.Sgst);
        Assert.Equal(10620m, a.Total);
    }

    [Fact]
    public void Rounding_is_per_component_and_half_away_from_zero()
    {
        // 3 × 33.335 = 100.005 → 100.01; 2.5% of it = 2.50025 → 2.50; 9% halves → 4.50045 → 4.50 each.
        var a = SalesRules.Price(3, 33.335m, 2.5m, 18, interState: false);
        Assert.Equal(100.01m, a.Gross);
        Assert.Equal(2.50m, a.Discount);
        Assert.Equal(97.51m, a.Taxable);
        Assert.Equal(8.78m, a.Gst.Cgst); // 97.51 × 9% = 8.7759
        Assert.Equal(17.55m, SalesRules.Price(3, 33.335m, 2.5m, 18, interState: true).Gst.Igst);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100.01)]
    [InlineData(10.555)]
    public void Invalid_discounts_are_rejected(decimal discount) =>
        Assert.Throws<BusinessRuleException>(() => SalesRules.Price(1, 100, discount, 18, false));

    [Theory]
    [InlineData(null, "1000000", "1", false)]
    [InlineData("10000", "5000", "5000", false)]
    [InlineData("10000", "5000", "5000.01", true)]
    [InlineData("0", "0", "0.01", true)]
    public void Credit_limit(string? limit, string exposure, string amount, bool exceeds) =>
        Assert.Equal(exceeds, SalesRules.ExceedsCreditLimit(limit is null ? null : decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(exposure, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("0", "Rupees Zero Only")]
    [InlineData("6372", "Rupees Six Thousand Three Hundred Seventy Two Only")]
    [InlineData("123456.50", "Rupees One Lakh Twenty Three Thousand Four Hundred Fifty Six and Fifty Paise Only")]
    [InlineData("10000000", "Rupees One Crore Only")]
    [InlineData("1505000019.07", "Rupees One Hundred Fifty Crore Fifty Lakh Nineteen and Seven Paise Only")]
    public void Amounts_in_words_use_indian_numbering(string amount, string words) =>
        Assert.Equal(words, SalesRules.AmountInWords(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
}
