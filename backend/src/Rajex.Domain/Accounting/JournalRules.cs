using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

public record JournalLineInput(Guid AccountId, decimal Debit, decimal Credit, string? Description = null, Guid? CostCentreId = null,
    Purchasing.PartyType? PartyType = null, Guid? PartyId = null, Guid? InternalOrderId = null);

/// <summary>Pure double-entry validation rules, independent of persistence.</summary>
public static class JournalRules
{
    public const int MoneyScale = 2;
    public const decimal MaxLineAmount = 9_999_999_999_999.99m;

    public static void ValidateLines(IReadOnlyList<JournalLineInput> lines)
    {
        if (lines.Count < 2)
            throw new BusinessRuleException("journal.too_few_lines", "A journal needs at least two lines.");

        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var n = i + 1;
            if (l.Debit < 0 || l.Credit < 0)
                throw new BusinessRuleException("journal.negative_amount", $"Line {n}: amounts cannot be negative.");
            if ((l.Debit == 0) == (l.Credit == 0))
                throw new BusinessRuleException("journal.line_side", $"Line {n}: enter either a debit or a credit amount, not both or neither.");
            if (decimal.Round(l.Debit, MoneyScale) != l.Debit || decimal.Round(l.Credit, MoneyScale) != l.Credit)
                throw new BusinessRuleException("journal.precision", $"Line {n}: amounts may have at most {MoneyScale} decimal places.");
            if (l.Debit > MaxLineAmount || l.Credit > MaxLineAmount)
                throw new BusinessRuleException("journal.amount_too_large", $"Line {n}: amount is too large.");
        }

        var (dr, cr) = Totals(lines);
        if (dr != cr)
            throw new BusinessRuleException("journal.unbalanced", $"Total debits ({dr:0.00}) must equal total credits ({cr:0.00}).");
    }

    public static (decimal Debit, decimal Credit) Totals(IEnumerable<JournalLineInput> lines)
    {
        decimal dr = 0, cr = 0;
        foreach (var l in lines) { dr += l.Debit; cr += l.Credit; }
        return (dr, cr);
    }

    /// <summary>Lines of the reversing entry: every debit becomes a credit and vice versa.</summary>
    public static List<JournalLineInput> ReversalOf(IEnumerable<JournalLine> lines) =>
        lines.OrderBy(l => l.LineNo)
             .Select(l => new JournalLineInput(l.AccountId, l.Credit, l.Debit, l.Description, l.CostCentreId, l.PartyType, l.PartyId, l.InternalOrderId))
             .ToList();
}
