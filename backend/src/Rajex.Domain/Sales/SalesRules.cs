using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;

namespace Rajex.Domain.Sales;

public record LineAmounts(decimal Gross, decimal Discount, decimal Taxable, GstSplit Gst)
{
    public decimal Total => Taxable + Gst.Total;
}

/// <summary>Pure sales calculations: line pricing with discount, credit exposure and Indian amount-in-words.</summary>
public static class SalesRules
{
    /// <summary>
    /// Tax-exclusive: gross = qty × rate; discount = gross × % (rounded); taxable = gross − discount; GST per component on taxable.
    /// Tax-inclusive (<paramref name="priceIncludesTax"/>): the rate includes GST. The net inclusive amount (gross − discount) is kept
    /// exactly: tax = net − net × 100 / (100 + rate), split into equal CGST and SGST halves (or IGST), and taxable = net − tax, so
    /// any odd paisa sits in the taxable value. Gross and discount are returned tax-exclusive so totals mean the same in both modes.
    /// </summary>
    public static LineAmounts Price(decimal qty, decimal rate, decimal discountPercent, decimal gstRate, bool interState, bool priceIncludesTax = false)
    {
        if (discountPercent < 0 || discountPercent > 100 || decimal.Round(discountPercent, 2) != discountPercent)
            throw new BusinessRuleException("sales.discount", "Discount must be between 0 and 100% with at most 2 decimals.");
        var gross = PurchaseRules.LineAmount(qty, rate);
        var discount = PurchaseRules.Money(gross * discountPercent / 100m);
        if (!priceIncludesTax)
        {
            var taxable = gross - discount;
            return new LineAmounts(gross, discount, taxable, PurchaseRules.Gst(taxable, gstRate, interState));
        }
        if (gstRate < 0 || gstRate > 100) throw new BusinessRuleException("gst.rate", "GST rate must be between 0 and 100.");
        var net = gross - discount;
        var tax = net - PurchaseRules.Money(net * 100m / (100m + gstRate));
        GstSplit gst;
        if (interState) gst = new GstSplit(0, 0, tax);
        else { var half = PurchaseRules.Money(tax / 2m); gst = new GstSplit(half, half, 0); }
        var taxableIncl = net - gst.Total;
        var discountExcl = PurchaseRules.Money(discount * 100m / (100m + gstRate));
        return new LineAmounts(taxableIncl + discountExcl, discountExcl, taxableIncl, gst);
    }

    /// <summary>True when the exposure after this document would exceed a (non-null) credit limit.</summary>
    public static bool ExceedsCreditLimit(decimal? limit, decimal currentExposure, decimal additional) =>
        limit is { } l && currentExposure + additional > l;

    private static readonly string[] Ones = ["", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"];
    private static readonly string[] Tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    /// <summary>Indian numbering (crore, lakh, thousand): 123456.50 → "Rupees One Lakh Twenty Three Thousand Four Hundred Fifty Six and Fifty Paise Only".</summary>
    public static string AmountInWords(decimal amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        amount = PurchaseRules.Money(amount);
        var rupees = (long)decimal.Truncate(amount);
        var paise = (int)((amount - rupees) * 100);
        var words = rupees == 0 ? "Zero" : Words(rupees);
        var result = $"Rupees {words}";
        if (paise > 0) result += $" and {TwoDigits(paise)} Paise";
        return result + " Only";
    }

    private static string Words(long n)
    {
        var parts = new List<string>();
        void Add(long value, string unit) { if (value > 0) parts.Add(Words(value) + " " + unit); }
        if (n >= 10_000_000) { Add(n / 10_000_000, "Crore"); n %= 10_000_000; }
        if (n >= 100_000) { Add(n / 100_000, "Lakh"); n %= 100_000; }
        if (n >= 1000) { Add(n / 1000, "Thousand"); n %= 1000; }
        if (n >= 100) { parts.Add(Ones[n / 100] + " Hundred"); n %= 100; }
        if (n > 0) parts.Add(TwoDigits((int)n));
        return string.Join(" ", parts);
    }

    private static string TwoDigits(int n) => n < 20 ? Ones[n] : (Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : ""));
}
