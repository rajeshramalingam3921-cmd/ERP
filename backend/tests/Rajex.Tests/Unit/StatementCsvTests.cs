using Rajex.Domain.Common;
using Rajex.Infrastructure.Services.Banking;

namespace Rajex.Tests.Unit;

public class StatementCsvTests
{
    [Theory]
    [InlineData("1,23,456.78", 123456.78)]
    [InlineData("₹ 500", 500)]
    [InlineData("(250.50)", -250.50)]
    [InlineData("-75", -75)]
    [InlineData("1,000.00 Dr", -1000)]
    [InlineData("1,000.00 Cr", 1000)]
    [InlineData("", 0)]
    public void Amounts_in_bank_formats_are_read(string text, decimal expected)
    {
        Assert.True(StatementCsv.TryAmount(text, out var v));
        Assert.Equal(expected, v);
    }

    [Fact]
    public void Quoted_fields_with_commas_and_line_breaks_are_read()
    {
        var rows = StatementCsv.Rows("a,\"b, c\",\"say \"\"hi\"\"\"\r\n1,\"two\nlines\",3\n");
        Assert.Equal(2, rows.Count);
        Assert.Equal("b, c", rows[0][1]);
        Assert.Equal("say \"hi\"", rows[0][2]);
        Assert.Equal("two\nlines", rows[1][1]);
    }

    private static readonly StatementMapping Split = new(0, 1, 2, 3, 4, null, 5, "dd/MM/yyyy");

    [Fact]
    public void Newest_first_statements_are_put_in_date_order_and_footers_skipped()
    {
        var csv = "Date,Narration,Ref,Withdrawal,Deposit,Balance\n" +
                  "05/04/2026,Rent,CHQ1,\"15,000.00\",,\"85,000.00\"\n" +
                  "01/04/2026,Capital,,,\"1,00,000.00\",\"1,00,000.00\"\n" +
                  ",Closing balance,,,,\"85,000.00\"\n";
        var p = StatementCsv.Parse(csv, Split);
        Assert.Empty(p.Errors);
        Assert.True(p.Reversed);
        Assert.Equal(1, p.SkippedRows);
        Assert.Equal(new[] { 100000m, -15000m }, p.Lines.Select(l => l.Amount));
        Assert.Equal(new DateOnly(2026, 4, 1), p.Lines[0].Date);
    }

    [Fact]
    public void Unreadable_rows_are_reported_not_skipped()
    {
        var csv = "Date,Narration,Ref,Withdrawal,Deposit,Balance\n31/02/2026,X,,10,,5\n01/04/2026,Y,,abc,,5\n02/04/2026,Z,,10,20,5\n";
        var p = StatementCsv.Parse(csv, Split);
        Assert.Equal(3, p.Errors.Count);
        Assert.Empty(p.Lines);
    }

    [Fact]
    public void Mapping_must_name_one_kind_of_amount_column() =>
        Assert.Equal("statement.mapping", Assert.Throws<BusinessRuleException>(() =>
            StatementCsv.Parse("x", new StatementMapping(0, 1, null, 2, null, 3, null, "dd/MM/yyyy"))).Code);
}
