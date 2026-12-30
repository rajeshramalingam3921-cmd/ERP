using Rajex.Infrastructure.Services.Admin;

namespace Rajex.Tests.Unit;

public class CompanyClockTests
{
    private static DateTimeOffset Utc(string s) => DateTimeOffset.Parse(s + "Z", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void In_india_the_day_changes_at_half_past_six_in_the_evening_of_the_server()
    {
        CompanyClock.Use("Asia/Kolkata");
        Assert.Equal(new DateOnly(2026, 12, 30), CompanyClock.DateOf(Utc("2026-12-30T18:29:59")));
        Assert.Equal(new DateOnly(2026, 12, 31), CompanyClock.DateOf(Utc("2026-12-30T18:30:00")));
        Assert.Equal(Utc("2026-12-30T18:30:00"), CompanyClock.StartOf(new DateOnly(2026, 12, 31)));
        Assert.Equal(TimeSpan.Zero, CompanyClock.StartOf(new DateOnly(2026, 12, 31)).Offset);   // the database takes only UTC
        Assert.Equal("31 Dec 2026 00:03", $"{CompanyClock.Local(Utc("2026-12-30T18:33:00")):dd MMM yyyy HH:mm}");
    }

    [Fact]
    public void India_counts_when_the_company_is_not_known_or_its_zone_does_not_exist()
    {
        Assert.Equal(new DateOnly(2026, 12, 31), CompanyClock.DateOf(Utc("2026-12-30T18:30:00")));
        CompanyClock.Use("Mars/Olympus");
        Assert.Equal(new DateOnly(2026, 12, 31), CompanyClock.DateOf(Utc("2026-12-30T18:30:00")));
    }

    [Fact]
    public async Task A_company_set_deep_in_a_request_counts_for_the_whole_request_and_for_no_other()
    {
        var at = Utc("2026-12-30T21:00:00");
        async Task<(DateOnly, DateOnly)> Request(string zone)
        {
            CompanyClock.Begin();
            var before = CompanyClock.DateOf(at);
            await Task.Run(async () => { await Task.Yield(); CompanyClock.Use(zone); });
            return (before, CompanyClock.DateOf(at));
        }
        var results = await Task.WhenAll(Request("UTC"), Request("Asia/Dubai"), Request("America/New_York"));
        Assert.Equal([(new(2026, 12, 31), new(2026, 12, 30)), (new(2026, 12, 31), new(2026, 12, 31)), (new(2026, 12, 31), new(2026, 12, 30))], results);
    }

    /// <summary>Also on the days on which summer time begins or ends.</summary>
    [Fact]
    public void Every_day_begins_where_the_day_before_ends_in_each_zone_offered()
    {
        foreach (var zone in LocalizationService.TimeZones)
        {
            CompanyClock.Use(zone);
            for (var day = new DateOnly(2025, 1, 1); day < new DateOnly(2029, 1, 1); day = day.AddDays(1))
            {
                var start = CompanyClock.StartOf(day);
                Assert.True(CompanyClock.DateOf(start) == day && CompanyClock.DateOf(start.AddTicks(-1)) == day.AddDays(-1), $"{zone}, {day:yyyy-MM-dd}");
            }
        }
    }
}
