using System.Globalization;
using System.Text;
using Rajex.Domain.Common;

namespace Rajex.Infrastructure.Services.Banking;

/// <summary>
/// Which columns of the bank's CSV file hold what (0-based). Amounts come either from separate withdrawal and deposit columns or
/// from one signed amount column (negative = withdrawal; a "Dr"/"Cr" suffix is understood too).
/// </summary>
public record StatementMapping(int DateColumn, int DescriptionColumn, int? ReferenceColumn, int? WithdrawalColumn, int? DepositColumn, int? AmountColumn,
    int? BalanceColumn, string DateFormat, bool HasHeader = true, int SkipRows = 0);

public record ParsedStatementLine(int Row, DateOnly Date, string Description, string? Reference, decimal Amount, decimal? Balance);
public record ParsedStatement(List<ParsedStatementLine> Lines, List<string> Errors, int SkippedRows, bool Reversed);

/// <summary>Reads a bank statement CSV with a column mapping. Nothing is guessed silently: a row that cannot be read is an error.</summary>
public static class StatementCsv
{
    public const int MaxChars = 2_000_000;
    public const int MaxLines = 5000;
    public static readonly string[] DateFormats = ["dd/MM/yyyy", "dd-MM-yyyy", "dd.MM.yyyy", "yyyy-MM-dd", "MM/dd/yyyy", "dd/MM/yy", "dd-MMM-yyyy", "dd MMM yyyy", "dd-MMM-yy"];

    /// <summary>RFC 4180 style: quoted fields may contain commas, quotes ("") and line breaks.</summary>
    public static List<string[]> Rows(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '"' when cell.Length == 0: quoted = true; break;
                case ',': row.Add(cell.ToString()); cell.Clear(); break;
                case '\r': break;
                case '\n': row.Add(cell.ToString()); cell.Clear(); rows.Add([.. row]); row.Clear(); break;
                default: cell.Append(ch); break;
            }
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add([.. row]); }
        return rows.Select(r => r.Select(c => c.Trim()).ToArray()).ToList();
    }

    public static ParsedStatement Parse(string text, StatementMapping m)
    {
        if (text.Length > MaxChars) throw new BusinessRuleException("statement.too_large", "The file is larger than 2 MB.");
        if (!DateFormats.Contains(m.DateFormat)) throw new BusinessRuleException("statement.date_format", $"Choose one of the date formats: {string.Join(", ", DateFormats)}.");
        if (m.AmountColumn is null && m.WithdrawalColumn is null && m.DepositColumn is null)
            throw new BusinessRuleException("statement.mapping", "Choose an amount column, or withdrawal and deposit columns.");
        if (m.AmountColumn is not null && (m.WithdrawalColumn is not null || m.DepositColumn is not null))
            throw new BusinessRuleException("statement.mapping", "Use either one amount column or withdrawal/deposit columns, not both.");
        if (m.SkipRows is < 0 or > 50) throw new BusinessRuleException("statement.mapping", "Rows to skip must be between 0 and 50.");

        var rows = Rows(text.TrimStart('﻿'));
        var errors = new List<string>();
        var lines = new List<ParsedStatementLine>();
        var skipped = 0;
        var first = m.SkipRows + (m.HasHeader ? 1 : 0);
        for (var r = first; r < rows.Count; r++)
        {
            var cells = rows[r];
            var rowNo = r + 1;
            string Cell(int? i) => i is { } k && k >= 0 && k < cells.Length ? cells[k] : "";
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            var dateText = Cell(m.DateColumn);
            if (string.IsNullOrWhiteSpace(dateText)) { skipped++; continue; } // totals and footer rows carry no date
            if (!DateOnly.TryParseExact(dateText, m.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                errors.Add($"Row {rowNo}: '{dateText}' is not a date in the format {m.DateFormat}.");
                continue;
            }
            decimal amount;
            if (m.AmountColumn is not null)
            {
                if (!TryAmount(Cell(m.AmountColumn), out amount)) { errors.Add($"Row {rowNo}: amount '{Cell(m.AmountColumn)}' is not a number."); continue; }
            }
            else
            {
                if (!TryAmount(Cell(m.WithdrawalColumn), out var w) || !TryAmount(Cell(m.DepositColumn), out var d))
                {
                    errors.Add($"Row {rowNo}: withdrawal '{Cell(m.WithdrawalColumn)}' or deposit '{Cell(m.DepositColumn)}' is not a number.");
                    continue;
                }
                if (w != 0 && d != 0) { errors.Add($"Row {rowNo}: has both a withdrawal and a deposit."); continue; }
                amount = d != 0 ? Math.Abs(d) : -Math.Abs(w);
            }
            if (decimal.Round(amount, 2) != amount) { errors.Add($"Row {rowNo}: amounts may have at most two decimals."); continue; }
            decimal? balance = null;
            if (m.BalanceColumn is not null)
            {
                if (!TryAmount(Cell(m.BalanceColumn), out var b) || string.IsNullOrWhiteSpace(Cell(m.BalanceColumn)))
                {
                    errors.Add($"Row {rowNo}: balance '{Cell(m.BalanceColumn)}' is not a number.");
                    continue;
                }
                balance = b;
            }
            if (amount == 0) { skipped++; continue; }
            var desc = Cell(m.DescriptionColumn);
            var reference = Cell(m.ReferenceColumn);
            lines.Add(new ParsedStatementLine(rowNo, date, desc.Length > 500 ? desc[..500] : desc,
                string.IsNullOrWhiteSpace(reference) ? null : reference.Length > 100 ? reference[..100] : reference, amount, balance));
            if (lines.Count > MaxLines) throw new BusinessRuleException("statement.too_many_lines", $"A statement can have at most {MaxLines} lines.");
        }
        // Many banks list the newest transaction first; keep the order the money moved.
        var reversed = lines.Count > 1 && lines[0].Date > lines[^1].Date;
        if (reversed) lines.Reverse();
        if (lines.Zip(lines.Skip(1)).Any(p => p.Second.Date < p.First.Date)) errors.Add("The transaction dates are not in order.");
        return new ParsedStatement(lines, errors, skipped, reversed);
    }

    /// <summary>Indian and plain number formats: 1,23,456.78, (500.00), -500, 500.00 Dr, ₹ 500, empty = 0.</summary>
    public static bool TryAmount(string? text, out decimal value)
    {
        value = 0;
        var t = (text ?? "").Replace("₹", "").Replace("INR", "", StringComparison.OrdinalIgnoreCase).Replace(",", "").Replace(" ", "").Trim();
        if (t.Length == 0 || t == "-") return true;
        var sign = 1;
        if (t.EndsWith("Dr", StringComparison.OrdinalIgnoreCase)) { sign = -1; t = t[..^2]; }
        else if (t.EndsWith("Cr", StringComparison.OrdinalIgnoreCase)) t = t[..^2];
        if (t.StartsWith('(') && t.EndsWith(')')) { sign = -sign; t = t[1..^1]; }
        if (!decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return false;
        value = sign * v;
        return true;
    }
}
