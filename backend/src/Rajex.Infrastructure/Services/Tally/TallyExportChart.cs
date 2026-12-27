using System.Text;
using System.Xml;
using Rajex.Domain.Accounting;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>
/// The ledgers and groups a company has in Tally once its books are exported. Customers and suppliers are ledgers of their own there, under Sundry Debtors and Sundry
/// Creditors, and take the place of the receivables and payables accounts. Tally knows a ledger by its name alone, whatever its case, so of several with one name the
/// one used first keeps it and the others get their code behind it: the names stay the same from one export to the next.
/// </summary>
internal sealed class TallyExportChart
{
    /// <summary>A group Tally does not have by itself.</summary>
    public sealed record Group(string Name, string Parent);
    /// <summary><see cref="Group"/> is null for Tally's own profit and loss account. <see cref="IsCash"/>: Tally takes it in receipts, payments and contra entries, and in no journal.</summary>
    public sealed record Ledger(string Name, string? Group, bool IsCash) { public string? Alias { get; set; } }

    public const string ProfitAndLoss = "Profit & Loss A/c", Debtors = "Sundry Debtors", Creditors = "Sundry Creditors";
    private const string Cash = "Cash", CashInHand = "Cash-in-Hand", BankAccounts = "Bank Accounts", BankOd = "Bank OD A/c", DutiesAndTaxes = "Duties & Taxes";

    /// <summary>The groups every Tally company has, also under their second names. Ledgers under Stock-in-Hand cannot be used in vouchers, so they go under Current Assets.</summary>
    private static readonly Dictionary<string, (string Name, AccountType Type)> Predefined = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Branch / Divisions"] = ("Branch / Divisions", AccountType.Liability), ["Capital Account"] = ("Capital Account", AccountType.Equity),
        ["Current Assets"] = ("Current Assets", AccountType.Asset), ["Current Liabilities"] = ("Current Liabilities", AccountType.Liability),
        ["Direct Expenses"] = ("Direct Expenses", AccountType.Expense), ["Expenses (Direct)"] = ("Direct Expenses", AccountType.Expense),
        ["Direct Incomes"] = ("Direct Incomes", AccountType.Income), ["Income (Direct)"] = ("Direct Incomes", AccountType.Income),
        ["Fixed Assets"] = ("Fixed Assets", AccountType.Asset), ["Investments"] = ("Investments", AccountType.Asset),
        ["Indirect Expenses"] = ("Indirect Expenses", AccountType.Expense), ["Expenses (Indirect)"] = ("Indirect Expenses", AccountType.Expense),
        ["Indirect Incomes"] = ("Indirect Incomes", AccountType.Income), ["Income (Indirect)"] = ("Indirect Incomes", AccountType.Income),
        ["Loans (Liability)"] = ("Loans (Liability)", AccountType.Liability), ["Misc. Expenses (ASSET)"] = ("Misc. Expenses (ASSET)", AccountType.Asset),
        ["Purchase Accounts"] = ("Purchase Accounts", AccountType.Expense), ["Sales Accounts"] = ("Sales Accounts", AccountType.Income),
        ["Suspense A/c"] = ("Suspense A/c", AccountType.Liability),
        [BankAccounts] = (BankAccounts, AccountType.Asset), [CashInHand] = (CashInHand, AccountType.Asset),
        [BankOd] = (BankOd, AccountType.Liability), ["Bank OCC A/c"] = (BankOd, AccountType.Liability),
        ["Deposits (Asset)"] = ("Deposits (Asset)", AccountType.Asset), ["Loans & Advances (Asset)"] = ("Loans & Advances (Asset)", AccountType.Asset),
        [DutiesAndTaxes] = (DutiesAndTaxes, AccountType.Liability), ["Provisions"] = ("Provisions", AccountType.Liability),
        ["Reserves & Surplus"] = ("Reserves & Surplus", AccountType.Equity), ["Retained Earnings"] = ("Reserves & Surplus", AccountType.Equity),
        ["Secured Loans"] = ("Secured Loans", AccountType.Liability), ["Unsecured Loans"] = ("Unsecured Loans", AccountType.Liability),
        [Debtors] = (Debtors, AccountType.Asset), [Creditors] = (Creditors, AccountType.Liability),
        ["Stock-in-Hand"] = ("Current Assets", AccountType.Asset),
    };

    /// <summary>Groups of the standard chart of accounts that Tally has under another name.</summary>
    private static readonly Dictionary<string, string> Standard = new() { ["1200"] = "Fixed Assets", ["2120"] = DutiesAndTaxes, ["2200"] = "Loans (Liability)" };

    /// <summary>Parents first; only those with ledgers below them.</summary>
    public IReadOnlyList<Group> Groups { get; }
    public Dictionary<Guid, Ledger> Accounts { get; } = [];
    public Dictionary<Guid, Ledger> Parties { get; } = [];

    private readonly Dictionary<Guid, Account> _accounts;
    private readonly Dictionary<Guid, (string Name, bool IsCash)> _groups = [];
    private readonly HashSet<string> _groupNames = new([.. Predefined.Keys, "Primary"], StringComparer.OrdinalIgnoreCase), _names = new([Cash, ProfitAndLoss], StringComparer.OrdinalIgnoreCase);
    private readonly List<Group> _own = [];

    /// <param name="firstUsed">When each account, customer and supplier first had an entry of its own; those without an entry are absent.</param>
    public TallyExportChart(IReadOnlyCollection<Account> accounts, IReadOnlyCollection<Customer> customers, IReadOnlyCollection<Supplier> suppliers,
        IReadOnlyDictionary<Guid, DateTimeOffset> firstUsed)
    {
        _accounts = accounts.ToDictionary(a => a.Id);
        foreach (var g in accounts.Where(a => a.IsGroup).OrderBy(a => a.Code, StringComparer.Ordinal)) GroupOf(g);

        var all = accounts.Where(a => !a.IsGroup && (firstUsed.ContainsKey(a.Id) || (a.IsActive && a.Subtype is not (AccountSubtype.Receivable or AccountSubtype.Payable))))
                .Select(a => (a.Id, a.Code, Add: new Action(() => Accounts[a.Id] = LedgerOf(a))))
            .Concat(customers.Where(c => c.IsActive || firstUsed.ContainsKey(c.Id)).Select(c => (c.Id, c.Code, Add: new Action(() => Parties[c.Id] = new(Unique(_names, c.Name, c.Code), Debtors, false)))))
            .Concat(suppliers.Where(s => s.IsActive || firstUsed.ContainsKey(s.Id)).Select(s => (s.Id, s.Code, Add: new Action(() => Parties[s.Id] = new(Unique(_names, s.Name, s.Code), Creditors, false)))))
            .OrderBy(x => firstUsed.GetValueOrDefault(x.Id, DateTimeOffset.MaxValue)).ThenBy(x => x.Code, StringComparer.Ordinal).ToList();
        foreach (var x in all) x.Add();
        // A code is a second name in Tally and must not be another ledger's name or code.
        foreach (var x in all)
            if (Clean(x.Code) is { Length: > 0 } code && _names.Add(code)) (Accounts.GetValueOrDefault(x.Id) ?? Parties[x.Id]).Alias = code;

        var used = new HashSet<string>(Accounts.Values.Select(l => l.Group).OfType<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var g in Enumerable.Reverse(_own)) if (used.Contains(g.Name)) used.Add(g.Parent);
        Groups = _own.Where(g => used.Contains(g.Name)).ToList();
    }

    /// <summary>The ledger an entry goes to: the customer or supplier of a receivables or payables line, otherwise the account.</summary>
    public Ledger LedgerOf(Guid accountId, Guid? partyId) =>
        IsPartyLine(_accounts[accountId].Subtype, partyId) && Parties.TryGetValue(partyId!.Value, out var party) ? party : Accounts[accountId];

    public static bool IsPartyLine(AccountSubtype subtype, Guid? partyId) => partyId is not null && subtype is AccountSubtype.Receivable or AccountSubtype.Payable;

    public bool IsProfitOrLoss(Guid accountId) => _accounts[accountId].Type is AccountType.Income or AccountType.Expense;

    private Ledger LedgerOf(Account a)
    {
        var name = Clean(a.Name);
        if (a.Type == AccountType.Equity && name.Equals(ProfitAndLoss, StringComparison.OrdinalIgnoreCase) && Accounts.Values.All(l => l.Group is not null)) return new(ProfitAndLoss, null, false);
        var (group, isCash) = a.ParentId is { } id && _accounts.TryGetValue(id, out var parent) && (parent.ParentId is not null || Own(parent) is not null) ? GroupOf(parent) : (Top(a), false);
        (group, isCash) = a.Subtype switch
        {
            AccountSubtype.Cash when !isCash => (CashInHand, true),
            AccountSubtype.Bank when !isCash => (BankAccounts, true),
            AccountSubtype.Receivable => (Debtors, false),
            AccountSubtype.Payable => (Creditors, false),
            AccountSubtype.TdsPayable or AccountSubtype.TcsPayable => (DutiesAndTaxes, false),
            _ => (group, isCash),
        };
        // Tally has a ledger Cash from the start; only a cash account may be that one.
        if (isCash && name.Equals(Cash, StringComparison.OrdinalIgnoreCase) && Accounts.Values.All(l => l.Name != Cash)) return new(Cash, group, true);
        return new(Unique(_names, name, a.Code), group, isCash);
    }

    private (string Name, bool IsCash) GroupOf(Account g)
    {
        if (_groups.TryGetValue(g.Id, out var known)) return known;
        if (Own(g) is { } tally) return _groups[g.Id] = (tally, tally is CashInHand or BankAccounts or BankOd);
        if (g.ParentId is not { } id || !_accounts.TryGetValue(id, out var parent)) return _groups[g.Id] = (Top(g), false);
        if (g.IsSystem && Standard.TryGetValue(g.Code, out var standard)) return _groups[g.Id] = (standard, false);
        var above = GroupOf(parent);
        var name = Unique(_groupNames, g.Name, g.Code);
        _own.Add(new(name, above.Name));
        return _groups[g.Id] = (name, above.IsCash);
    }

    /// <summary>The group of the same name Tally has by itself, if it is of the same kind.</summary>
    private static string? Own(Account g) => Predefined.TryGetValue(Clean(g.Name), out var p) && p.Type == g.Type ? p.Name : null;

    /// <summary>The group of Tally for what stands directly under assets, liabilities, equity, income or expenses. Codes are those of the standard chart of accounts.</summary>
    private static string Top(Account a) => a.Type switch
    {
        AccountType.Asset => "Current Assets",
        AccountType.Liability => "Current Liabilities",
        AccountType.Equity => "Capital Account",
        AccountType.Income => a.Code.StartsWith("41", StringComparison.Ordinal) || a.Code.StartsWith("42", StringComparison.Ordinal) ? "Sales Accounts" : "Indirect Incomes",
        _ when a.Subtype is AccountSubtype.CostOfGoodsSold or AccountSubtype.InventoryAdjustment or AccountSubtype.PurchasePriceVariance => "Direct Expenses",
        _ => a.Code.StartsWith("52", StringComparison.Ordinal) ? "Purchase Accounts" : "Indirect Expenses",
    };

    public static string Unique(HashSet<string> taken, string name, string code)
    {
        name = Clean(name);
        var unique = name.Length == 0 ? Clean(code) : name;
        for (var i = 1; !taken.Add(unique); i++) unique = i == 1 ? $"{name} ({Clean(code)})" : $"{name} ({Clean(code)}-{i})";
        return unique;
    }

    /// <summary>On one line, with single spaces, and without characters an XML file cannot hold.</summary>
    public static string Clean(string? s)
    {
        var b = new StringBuilder();
        foreach (var rune in (s ?? "").EnumerateRunes())
        {
            if (rune.Value > 0xFFFF || (XmlConvert.IsXmlChar((char)rune.Value) && !Rune.IsWhiteSpace(rune) && !Rune.IsControl(rune))) b.Append(rune);
            else if (b.Length > 0 && b[^1] != ' ') b.Append(' ');
        }
        return b.ToString().TrimEnd();
    }
}
