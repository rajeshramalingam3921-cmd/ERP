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

    // ------------------------------------------------------------------ Phase 9: units, serials, transit and landed cost

    /// <summary>Alternate-unit factors: positive, at most 6 decimals, at most 1,000,000 stock units per alternate unit.</summary>
    public static void ValidateFactor(decimal factor, string unitCode)
    {
        if (factor <= 0 || factor > 1_000_000 || decimal.Round(factor, 6) != factor)
            throw new BusinessRuleException("item.unit_factor", $"The factor of {unitCode} must be greater than 0 and at most 1,000,000, with up to 6 decimals.");
    }

    /// <summary>
    /// Quantity in the stock unit for a document quantity in a unit with the given factor: quantity × factor rounded half away from
    /// zero to 3 decimals (the scale of every stock quantity).
    /// </summary>
    public static decimal StockQuantity(decimal quantity, decimal factor) => decimal.Round(quantity * factor, 3, MidpointRounding.AwayFromZero);

    /// <summary>Rate per stock unit for a rate per document unit: rate ÷ factor to 4 decimals (display only; stock is valued at the line amount).</summary>
    public static decimal StockRate(decimal rate, decimal factor) => factor == 0 ? 0 : decimal.Round(rate / factor, 4, MidpointRounding.AwayFromZero);

    /// <summary>Serial numbers: trimmed, upper-case, 1–60 characters of letters, digits and - _ / . ; no duplicates in one list.</summary>
    public static List<string> NormalizeSerials(IEnumerable<string>? serials, string itemCode, int lineNo)
    {
        var list = new List<string>();
        foreach (var raw in serials ?? [])
        {
            var s = raw?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(s)) continue;
            if (s.Length > 60 || !s.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '/' or '.'))
                throw new BusinessRuleException("serial.format", $"Line {lineNo}: serial '{raw}' of {itemCode} is not valid (up to 60 letters, digits, '-', '_', '/' or '.').");
            if (list.Contains(s)) throw new BusinessRuleException("serial.duplicate", $"Line {lineNo}: serial {s} of {itemCode} is entered twice.");
            list.Add(s);
        }
        return list;
    }

    /// <summary>A serial-tracked line must name exactly one serial per stock unit moved.</summary>
    public static void RequireSerialCount(IReadOnlyCollection<string> serials, decimal stockQuantity, string itemCode, int lineNo)
    {
        if (decimal.Truncate(stockQuantity) != stockQuantity || serials.Count != stockQuantity)
            throw new BusinessRuleException("serial.count", $"Line {lineNo}: {itemCode} is serial-tracked; enter exactly one serial per unit ({stockQuantity:0.###} needed, {serials.Count} given).");
    }

    /// <summary>Value of part of a quantity carried at a value: proportional to paise; taking all of it takes the whole value.</summary>
    public static decimal ProportionalValue(decimal quantity, decimal value, decimal take)
    {
        if (take <= 0 || take > quantity) throw new ArgumentOutOfRangeException(nameof(take));
        return take == quantity ? value : PurchaseRules.Money(value * take / quantity);
    }

    /// <summary>
    /// Splits <paramref name="total"/> (rupees) over the bases in proportion, to the paisa, so the parts add up exactly: each part is
    /// rounded down to the paisa and the paise left over go one each to the parts with the largest remainders (earlier parts first on ties).
    /// </summary>
    public static List<decimal> Apportion(decimal total, IReadOnlyList<decimal> bases)
    {
        if (total < 0) throw new ArgumentOutOfRangeException(nameof(total));
        var sum = bases.Sum();
        if (bases.Count == 0 || sum <= 0 || bases.Any(b => b < 0)) throw new BusinessRuleException("landed_cost.basis", "There is nothing to apportion the charges over (the basis adds up to zero).");
        var paise = decimal.Round(total * 100, 0);
        var exact = bases.Select(b => paise * b / sum).ToList();
        var floor = exact.Select(decimal.Floor).ToList();
        var left = (int)(paise - floor.Sum());
        foreach (var i in exact.Select((e, i) => (Rem: e - floor[i], i)).OrderByDescending(x => x.Rem).ThenBy(x => x.i).Take(left).Select(x => x.i).ToList())
            floor[i] += 1;
        return floor.Select(p => p / 100m).ToList();
    }

    /// <summary>
    /// Landed cost on one receipt line: the share of the quantity still on hand is capitalised into stock, the rest (already issued)
    /// is expensed. Capitalised = amount × on hand ÷ received, to the paisa (all of it when everything is on hand).
    /// </summary>
    public static (decimal Capitalised, decimal Expensed) LandedCostSplit(decimal amount, decimal onHand, decimal received)
    {
        if (received <= 0) throw new ArgumentOutOfRangeException(nameof(received));
        var q = Math.Clamp(onHand, 0, received);
        var cap = q == received ? amount : PurchaseRules.Money(amount * q / received);
        return (cap, amount - cap);
    }
}

