using System.Text.RegularExpressions;
using Rajex.Domain.Accounting;
using Rajex.Domain.Inventory;
using Rajex.Domain.Tax;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>Something in Tally the ERP does not take as it is. <see cref="Kind"/> says what: Gstin, SameGstin, State, Pan or GstRate.</summary>
public sealed record TallyImportNote(string Name, string Kind, string Value);

/// <summary>
/// How a Tally company is entered in the ERP. Each record keeps its Tally number in its code (group G12, account T34, customer C56, supplier S78, item I90), so a
/// voucher finds its accounts and records brought over earlier are recognised. Ledgers under Sundry Debtors and Sundry Creditors become customers and suppliers.
/// </summary>
internal sealed partial class TallyImportPlan
{
    public sealed record Account(string Code, string Name, AccountType Type, AccountSubtype Subtype, string ParentCode, bool IsGroup, string? Description);
    public sealed record Party(string Code, string Name, string? Gstin, string? Pan, string? State, string? Address, int Days);
    public sealed record Product(string Code, string Name, string Unit, bool IsService, string? Hsn, decimal GstRate);

    public List<Account> Accounts { get; } = [];
    public List<Party> Customers { get; } = [];
    public List<Party> Suppliers { get; } = [];
    public List<Product> Items { get; } = [];
    public List<TallyImportNote> Notes { get; } = [];
    /// <summary>Code of the account, customer or supplier of each Tally ledger.</summary>
    public Dictionary<int, string> CodeOfLedger { get; } = [];

    /// <summary>The primary groups of Tally: the account group of the ERP they are placed under, and their type.</summary>
    private static readonly Dictionary<string, (string Parent, AccountType Type)> Primary = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Capital Account"] = ("3000", AccountType.Equity), ["Loans (Liability)"] = ("2200", AccountType.Liability), ["Current Liabilities"] = ("2100", AccountType.Liability),
        ["Fixed Assets"] = ("1200", AccountType.Asset), ["Investments"] = ("1200", AccountType.Asset), ["Current Assets"] = ("1100", AccountType.Asset),
        ["Branch / Divisions"] = ("2000", AccountType.Liability), ["Misc. Expenses (ASSET)"] = ("1000", AccountType.Asset), ["Suspense A/c"] = ("2000", AccountType.Liability),
        ["Sales Accounts"] = ("4000", AccountType.Income), ["Direct Incomes"] = ("4000", AccountType.Income), ["Indirect Incomes"] = ("4000", AccountType.Income),
        ["Purchase Accounts"] = ("5000", AccountType.Expense), ["Direct Expenses"] = ("5000", AccountType.Expense), ["Indirect Expenses"] = ("5000", AccountType.Expense),
    };
    private const string Equity = "3000";
    private static readonly Dictionary<string, string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["KGS"] = "KG", ["bot"] = "BTL", ["ROL"] = "ROLL", ["lit"] = "LTR", ["grams"] = "GM", ["gms"] = "GM", ["boxes"] = "BOX", ["mtrs"] = "MTR", ["no"] = "NOS",
    };

    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")] private static partial Regex Gstin();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex Pan();

    public static string CustomerCode(int ledger) => $"C{ledger}";
    public static string SupplierCode(int ledger) => $"S{ledger}";

    public TallyImportPlan(TallyBackup backup)
    {
        var groups = backup.Groups.ToDictionary(g => g.Id);
        (string Parent, AccountType Type) Top(IReadOnlyList<int> path) =>
            Primary.TryGetValue(groups[path[^1]].Name, out var top) ? top : throw TallyPages.Unknown($"GROUP {groups[path[^1]].Name}");
        bool Under(TallyLedger l, string group) => l.Groups.Any(g => groups[g].Name.Equals(group, StringComparison.OrdinalIgnoreCase));

        var used = new HashSet<int>();
        var accounts = new List<Account>();
        var gstins = (Customers: new HashSet<string>(), Suppliers: new HashSet<string>());
        foreach (var l in backup.Ledgers)
        {
            if (Under(l, "Sundry Debtors")) { CodeOfLedger[l.Id] = CustomerCode(l.Id); Customers.Add(Of(l, CustomerCode(l.Id), gstins.Customers)); continue; }
            if (Under(l, "Sundry Creditors")) { CodeOfLedger[l.Id] = SupplierCode(l.Id); Suppliers.Add(Of(l, SupplierCode(l.Id), gstins.Suppliers)); continue; }
            var code = CodeOfLedger[l.Id] = $"T{l.Id}";
            // Only the profit and loss account stands under no group.
            if (l.Groups.Count == 0) { accounts.Add(new(code, Short(l.Name), AccountType.Equity, AccountSubtype.None, Equity, false, null)); continue; }
            var type = Top(l.Groups).Type;
            var subtype = groups[l.Groups[0]].Name switch
            {
                "Cash-in-hand" or "Cash-in-Hand" when type == AccountType.Asset => AccountSubtype.Cash,
                "Bank Accounts" when type == AccountType.Asset => AccountSubtype.Bank,
                _ => AccountSubtype.None,
            };
            accounts.Add(new(code, Short(l.Name), type, subtype, $"G{l.Groups[0]}", false, $"Tally group: {string.Join(" > ", l.Groups.Reverse().Select(g => groups[g].Name))}".Truncate(500)));
            used.UnionWith(l.Groups);
        }
        // Parents first; a group without accounts is left out.
        foreach (var g in backup.Groups.Where(g => used.Contains(g.Id)).OrderBy(g => g.Path.Count).ThenBy(g => g.Id))
            Accounts.Add(new($"G{g.Id}", Short(g.Name), Top(g.Path).Type, AccountSubtype.None, g.ParentId is { } p ? $"G{p}" : Top(g.Path).Parent, true, null));
        Accounts.AddRange(accounts);

        foreach (var i in backup.Items)
        {
            var rate = i.GstRate is >= 0 and <= 100 ? decimal.Round(i.GstRate.Value, 2) : 0;
            if (i.GstRate is { } r && !Rajex.Domain.Purchasing.PurchaseRules.StandardGstRates.Contains(r)) Notes.Add(new(Short(i.Name), "GstRate", $"{r:0.###}%"));
            // Services have a service code (99…); an item without a stock group is not kept in stock either.
            Items.Add(new($"I{i.Id}", Short(i.Name), Unit(i.Unit), i.Hsn?.StartsWith("99", StringComparison.Ordinal) == true || i.StockGroup is null, i.Hsn, rate));
        }
    }

    private static string Unit(string? tally) => tally is null ? "NOS" : (Units.TryGetValue(tally, out var u) ? u : tally.ToUpperInvariant()).Truncate(20);
    private static string Short(string name) => name.Truncate(200);

    private Party Of(TallyLedger l, string code, HashSet<string> gstins)
    {
        var name = Short(l.Name);
        string? gstin = Clean(l.Gstin), pan = Clean(l.Pan);
        var state = l.State is null ? null : TaxRules.StateCodes.FirstOrDefault(s => s.Value.Equals(l.State.Trim(), StringComparison.OrdinalIgnoreCase)).Key;
        if (gstin is not null && (!Gstin().IsMatch(gstin) || !TaxRules.StateCodes.ContainsKey(gstin[..2]))) { Notes.Add(new(name, "Gstin", gstin)); gstin = null; }
        if (gstin is not null && !gstins.Add(gstin)) { Notes.Add(new(name, "SameGstin", gstin)); gstin = null; }
        if (pan is not null && !Pan().IsMatch(pan)) { Notes.Add(new(name, "Pan", pan)); pan = null; }
        if (gstin is not null)
        {
            if (pan is not null && pan != gstin.Substring(2, 10)) Notes.Add(new(name, "Pan", pan));
            if (state is not null && state != gstin[..2]) Notes.Add(new(name, "State", l.State!.Trim()));
            (pan, state) = (gstin.Substring(2, 10), gstin[..2]);
        }
        return new(code, name, gstin, pan, state, l.Address?.Truncate(1000), Math.Clamp(l.CreditDays ?? 0, 0, 365));
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToUpperInvariant();
}
