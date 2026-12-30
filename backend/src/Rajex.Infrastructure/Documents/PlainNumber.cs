using System.Globalization;

namespace Rajex.Infrastructure.Documents;

/// <summary>
/// A number of a downloaded report that is no amount: a quantity, a percentage, years. It has no forced decimals ("12", "12.5"), and in a spreadsheet it is a
/// number that can be added up and sorted.
/// </summary>
public readonly record struct PlainNumber(decimal Value)
{
    public static PlainNumber? Of(decimal? value) => value is { } v ? new PlainNumber(v) : null;
    public override string ToString() => Value.ToString("0.####", CultureInfo.InvariantCulture);
}
