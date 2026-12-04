using System.Text;
using Rajex.Domain.Common;

namespace Rajex.Domain.Purchasing;

public record GstSplit(decimal Cgst, decimal Sgst, decimal Igst)
{
    public decimal Total => Cgst + Sgst + Igst;
}

/// <summary>Pure purchase calculations: money rounding, GST split, invoice number normalisation, matching tolerance.</summary>
public static class PurchaseRules
{
    public static readonly decimal[] StandardGstRates = [0m, 0.1m, 0.25m, 1m, 1.5m, 3m, 5m, 6m, 7.5m, 12m, 18m, 28m, 40m];

    public static decimal Money(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);

    public static decimal LineAmount(decimal qty, decimal rate) => Money(qty * rate);

    /// <summary>Intra-state: CGST and SGST at half the rate each; inter-state: IGST at the full rate. Rounded per component.</summary>
    public static GstSplit Gst(decimal taxable, decimal rate, bool interState)
    {
        if (rate < 0 || rate > 100) throw new BusinessRuleException("gst.rate", "GST rate must be between 0 and 100.");
        if (interState) return new GstSplit(0, 0, Money(taxable * rate / 100m));
        var half = Money(taxable * rate / 200m);
        return new GstSplit(half, half, 0);
    }

    public static bool IsInterState(string? supplierState, string? ourState) =>
        !string.IsNullOrEmpty(supplierState) && !string.IsNullOrEmpty(ourState) && supplierState != ourState;

    /// <summary>
    /// Duplicate-detection key: case, punctuation and leading zeros are ignored ("INV/0042-A" == "inv 42a"), but two
    /// numeric groups that were separated stay separated ("2026/01" != "202601", "1/23" != "12/3").
    /// </summary>
    public static string NormalizeInvoiceNumber(string number)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var currentIsDigit = false;
        void Flush()
        {
            if (current.Length == 0) return;
            var t = current.ToString();
            if (currentIsDigit) { t = t.TrimStart('0'); if (t.Length == 0) t = "0"; }
            tokens.Add(t);
            current.Clear();
        }
        var separated = false;
        var result = new StringBuilder();
        foreach (var ch in number.ToUpperInvariant())
        {
            if (!char.IsLetterOrDigit(ch)) { Flush(); separated = true; continue; }
            var isDigit = char.IsDigit(ch);
            if (current.Length > 0 && isDigit != currentIsDigit) Flush();
            if (current.Length == 0)
            {
                // Mark the boundary only where two digit groups meet across a separator.
                if (separated && isDigit && tokens.Count > 0 && char.IsDigit(tokens[^1][^1])) tokens.Add("/");
                separated = false;
                currentIsDigit = isDigit;
            }
            current.Append(ch);
        }
        Flush();
        foreach (var t in tokens) result.Append(t);
        return result.ToString();
    }

    public static bool WithinTolerance(decimal invoiceRate, decimal poRate, decimal tolerancePercent) =>
        Math.Abs(invoiceRate - poRate) <= Math.Abs(poRate) * tolerancePercent / 100m;

    public static void ValidateQuantity(decimal qty, int line)
    {
        if (qty <= 0) throw new BusinessRuleException("purchase.quantity", $"Line {line}: quantity must be greater than zero.");
        if (decimal.Round(qty, 3) != qty) throw new BusinessRuleException("purchase.quantity_precision", $"Line {line}: quantity may have at most 3 decimals.");
    }

    public static void ValidateRate(decimal rate, int line)
    {
        if (rate < 0) throw new BusinessRuleException("purchase.rate", $"Line {line}: rate cannot be negative.");
        if (decimal.Round(rate, 4) != rate) throw new BusinessRuleException("purchase.rate_precision", $"Line {line}: rate may have at most 4 decimals.");
    }
}
