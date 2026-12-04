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

    [Fact]
    public void Tax_inclusive_price_is_split_back_exactly()
    {
        var a = SalesRules.Price(1, 1180, 0, 18, interState: false, priceIncludesTax: true);
        Assert.Equal(1000m, a.Taxable);
        Assert.Equal(90m, a.Gst.Cgst);
        Assert.Equal(90m, a.Gst.Sgst);
        Assert.Equal(1180m, a.Total);

        // 100 incl. 18%: tax 15.25 → CGST = SGST = 7.63, so the taxable value takes the odd paisa (84.74) and the total stays 100.
        var b = SalesRules.Price(1, 100, 0, 18, interState: false, priceIncludesTax: true);
        Assert.Equal(7.63m, b.Gst.Cgst);
        Assert.Equal(b.Gst.Cgst, b.Gst.Sgst);
        Assert.Equal(84.74m, b.Taxable);
        Assert.Equal(100m, b.Total);
        var c = SalesRules.Price(1, 100, 0, 18, interState: true, priceIncludesTax: true);
        Assert.Equal(84.75m, c.Taxable);
        Assert.Equal(15.25m, c.Gst.Igst);
    }

    [Fact]
    public void Tax_inclusive_discount_is_reported_tax_exclusive()
    {
        // 2 × 590 = 1,180 incl.; 10% off = 118 → net 1,062 = 900 + 162 GST; discount shown ex-tax as 100 on a gross of 1,000.
        var a = SalesRules.Price(2, 590, 10, 18, interState: false, priceIncludesTax: true);
        Assert.Equal(900m, a.Taxable);
        Assert.Equal(162m, a.Gst.Total);
        Assert.Equal(100m, a.Discount);
        Assert.Equal(1000m, a.Gross);
        Assert.Equal(1062m, a.Total);
    }

    [Theory]
    [InlineData(3, 33.335, 2.5, 18)]
    [InlineData(7, 99.99, 0, 5)]
    [InlineData(1.5, 1234.567, 12.5, 28)]
    [InlineData(10, 0.07, 0, 12)]
    [InlineData(1, 500, 0, 0)]
    public void Tax_inclusive_total_always_equals_the_net_inclusive_amount(decimal qty, decimal rate, decimal disc, decimal gst)
    {
        foreach (var inter in new[] { false, true })
        {
            var a = SalesRules.Price(qty, rate, disc, gst, inter, priceIncludesTax: true);
            var gross = decimal.Round(qty * rate, 2, MidpointRounding.AwayFromZero);
            var net = gross - decimal.Round(gross * disc / 100m, 2, MidpointRounding.AwayFromZero);
            Assert.Equal(net, a.Total);
            Assert.Equal(a.Gst.Cgst, a.Gst.Sgst);
            Assert.True(Math.Abs(a.Gst.Total - a.Taxable * gst / 100m) <= 0.02m, $"tax {a.Gst.Total} vs {a.Taxable} × {gst}%");
        }
    }
}
