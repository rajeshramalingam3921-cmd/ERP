using Rajex.Domain.Common;
using Rajex.Domain.Purchasing;

namespace Rajex.Domain.Inventory;

/// <summary>A FIFO layer as seen by the cost calculation.</summary>
public record LayerState(Guid Id, decimal RemainingQuantity, decimal RemainingValue);

/// <summary>Quantity and value taken from one layer.</summary>
public record LayerTake(Guid LayerId, decimal Quantity, decimal Value);

/// <summary>Pure inventory costing rules: weighted average, FIFO and quantity checks. Values are rupees rounded to paise.</summary>
public static class InventoryRules
{
    /// <summary>Unit cost shown on a movement: value ÷ quantity to 4 decimals (zero for zero quantity).</summary>
    public static decimal UnitCost(decimal value, decimal quantity) => quantity == 0 ? 0 : decimal.Round(Math.Abs(value / quantity), 4, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Weighted-average cost of issuing <paramref name="issue"/> units from a balance of <paramref name="onHand"/> units worth
    /// <paramref name="value"/>. Issuing everything takes the whole remaining value, so no rounding residue is ever left behind.
    /// </summary>
    public static decimal WeightedAverageIssueValue(decimal onHand, decimal value, decimal issue)
    {
        if (issue <= 0) throw new ArgumentOutOfRangeException(nameof(issue));
        if (issue > onHand) throw new BusinessRuleException("stock.insufficient", $"Only {onHand:0.###} available.");
        return issue == onHand ? value : PurchaseRules.Money(value * issue / onHand);
    }

    /// <summary>FIFO: consume layers in the given (oldest-first) order. A fully consumed layer gives up its whole remaining value.</summary>
    public static List<LayerTake> FifoTake(IEnumerable<LayerState> oldestFirst, decimal issue)
    {
        if (issue <= 0) throw new ArgumentOutOfRangeException(nameof(issue));
        var takes = new List<LayerTake>();
        var left = issue;
        foreach (var l in oldestFirst)
        {
            if (left == 0) break;
            if (l.RemainingQuantity <= 0) continue;
            var q = Math.Min(left, l.RemainingQuantity);
            var v = q == l.RemainingQuantity ? l.RemainingValue : PurchaseRules.Money(l.RemainingValue * q / l.RemainingQuantity);
            takes.Add(new LayerTake(l.Id, q, v));
            left -= q;
        }
        if (left > 0) throw new BusinessRuleException("stock.insufficient", $"Only {issue - left:0.###} available.");
        return takes;
    }

    /// <summary>Quantities must be positive with at most 3 decimals, and whole numbers for units that do not allow fractions.</summary>
    public static void ValidateQuantity(decimal qty, bool allowsFraction, int lineNo)
    {
        if (qty <= 0) throw new BusinessRuleException("stock.quantity", $"Line {lineNo}: quantity must be greater than zero.");
        if (decimal.Round(qty, 3) != qty) throw new BusinessRuleException("stock.quantity", $"Line {lineNo}: quantity can have at most 3 decimals.");
        if (!allowsFraction && decimal.Truncate(qty) != qty) throw new BusinessRuleException("stock.quantity", $"Line {lineNo}: this unit takes whole numbers only.");
    }

    /// <summary>
    /// After removing stock at a fixed value (cancelling a receipt), the balance must stay coherent: no negative quantity or value,
    /// and no value left without quantity. Otherwise the stock has moved on and an adjustment is needed instead.
    /// </summary>
    public static bool IsCoherent(decimal quantity, decimal value) => quantity >= 0 && value >= 0 && (quantity != 0 || value == 0);

    /// <summary>First-expiry-first-out batch order: batches with an expiry date first (earliest first), then the rest by batch number.</summary>
    public static IEnumerable<StockBatch> Fefo(IEnumerable<StockBatch> batches) =>
        batches.Where(b => b.Quantity > 0).OrderBy(b => b.ExpiryDate is null).ThenBy(b => b.ExpiryDate).ThenBy(b => b.BatchNo, StringComparer.Ordinal);

    /// <summary>Count variance: positive = surplus found, negative = shortage.</summary>
    public static decimal CountDifference(decimal counted, decimal book) => counted - book;
}
