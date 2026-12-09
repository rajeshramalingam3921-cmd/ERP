using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;

namespace Rajex.Tests.Unit;

public class JournalRulesTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid();

    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    [Fact]
    public void Balanced_journal_is_valid() =>
        JournalRules.ValidateLines([new(A, 100.50m, 0), new(B, 0, 60.25m), new(B, 0, 40.25m)]);

    [Fact]
    public void Unbalanced_journal_is_rejected() =>
        Assert.Equal("journal.unbalanced", Code(() => JournalRules.ValidateLines([new(A, 100, 0), new(B, 0, 99.99m)])));

    [Fact]
    public void Single_line_is_rejected() =>
        Assert.Equal("journal.too_few_lines", Code(() => JournalRules.ValidateLines([new(A, 0, 0)])));

    [Theory]
    [InlineData(10, 10)]
    [InlineData(0, 0)]
    public void Line_must_have_exactly_one_side(decimal dr, decimal cr) =>
        Assert.Equal("journal.line_side", Code(() => JournalRules.ValidateLines([new(A, dr, cr), new(B, 0, 10)])));

    [Fact]
    public void Negative_amounts_are_rejected() =>
        Assert.Equal("journal.negative_amount", Code(() => JournalRules.ValidateLines([new(A, -10, 0), new(B, 0, -10)])));

    [Fact]
    public void More_than_two_decimals_are_rejected() =>
        Assert.Equal("journal.precision", Code(() => JournalRules.ValidateLines([new(A, 10.001m, 0), new(B, 0, 10.001m)])));

    [Fact]
    public void Decimal_arithmetic_has_no_floating_point_drift()
    {
        // 0.1 + 0.2 == 0.3 must hold exactly for money.
        JournalRules.ValidateLines([new(A, 0.1m, 0), new(A, 0.2m, 0), new(B, 0, 0.3m)]);
    }

    [Fact]
    public void Reversal_swaps_debits_and_credits()
    {
        var lines = new List<JournalLine>
        {
            new() { LineNo = 1, AccountId = A, Debit = 500, Credit = 0 },
            new() { LineNo = 2, AccountId = B, Debit = 0, Credit = 500 },
        };
        var rev = JournalRules.ReversalOf(lines);
        Assert.Equal((A, 0m, 500m), (rev[0].AccountId, rev[0].Debit, rev[0].Credit));
        Assert.Equal((B, 500m, 0m), (rev[1].AccountId, rev[1].Debit, rev[1].Credit));
        JournalRules.ValidateLines(rev);
    }
}

public class FinancialCalendarTests
{
    [Fact]
    public void Indian_financial_year_has_twelve_monthly_periods()
    {
        var p = FinancialCalendar.MonthlyPeriods(new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31));
        Assert.Equal(12, p.Count);
        Assert.Equal(new DateOnly(2026, 4, 30), p[0].End);
        Assert.Equal(new DateOnly(2027, 2, 28), p[10].End);
        Assert.Equal("Mar 2027", p[11].Name);
        for (var i = 1; i < p.Count; i++) Assert.Equal(p[i - 1].End.AddDays(1), p[i].Start);
    }

    [Fact]
    public void Leap_year_february_is_handled()
    {
        var p = FinancialCalendar.MonthlyPeriods(new DateOnly(2027, 4, 1), new DateOnly(2028, 3, 31));
        Assert.Equal(new DateOnly(2028, 2, 29), p[10].End);
    }

    [Theory]
    [InlineData(2026, 4, 2027, 3, "2026-27")]
    [InlineData(2026, 1, 2026, 12, "2026")]
    [InlineData(2099, 4, 2100, 3, "2099-00")]
    public void Year_code(int sy, int sm, int ey, int em, string expected) =>
        Assert.Equal(expected, FinancialCalendar.YearCode(new DateOnly(sy, sm, 1), new DateOnly(ey, em, 28)));

    [Theory]
    [InlineData("2026-12-04", 4, "2026-04-01")]
    [InlineData("2027-02-10", 4, "2026-04-01")]
    [InlineData("2026-12-04", 1, "2026-01-01")]
    public void Default_year_start(string today, int month, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), CompanyService.DefaultYearStart(DateOnly.Parse(today), month));
}

public class PasswordPolicyTests
{
    [Theory]
    [InlineData("short1!A")]
    [InlineData("alllowercaseletters")]
    [InlineData("ALLUPPER12345")]
    public void Weak_passwords_are_rejected(string pw) => Assert.Throws<BusinessRuleException>(() => PasswordService.EnsureStrong(pw));

    [Fact]
    public void Strong_password_is_accepted() => PasswordService.EnsureStrong("Correct-Horse-9");

    [Fact]
    public void Hash_verifies_and_is_salted()
    {
        var svc = new PasswordService();
        var u = new Rajex.Domain.Identity.User();
        var h1 = svc.Hash(u, "Correct-Horse-9");
        var h2 = svc.Hash(u, "Correct-Horse-9");
        Assert.NotEqual(h1, h2);
        u.PasswordHash = h1;
        Assert.True(svc.Verify(u, "Correct-Horse-9").Valid);
        Assert.False(svc.Verify(u, "wrong-Horse-9").Valid);
    }
}
