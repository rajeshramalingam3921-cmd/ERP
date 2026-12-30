using System.Text.RegularExpressions;

namespace Rajex.Domain.Common;

/// <summary>
/// Names from the program as people read them, for what is posted, printed or downloaded (all in English): BankTransfer → "Bank transfer".
/// The screens have labels of their own.
/// </summary>
public static partial class Wording
{
    private static readonly Dictionary<string, string> Abbreviations = new() { ["Upi"] = "UPI", ["Tds"] = "TDS", ["Pos"] = "POS", ["Cogs"] = "cost of goods sold" };

    public static string Words(Enum name) => Words(name.ToString());
    public static string Words(string name) =>
        string.Join(' ', Joints().Split(name).Select((w, i) => Abbreviations.GetValueOrDefault(w) ?? (i == 0 ? w : w.ToLowerInvariant())));

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex Joints();
}
