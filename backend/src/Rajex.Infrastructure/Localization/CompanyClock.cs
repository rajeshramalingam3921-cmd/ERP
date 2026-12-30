using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Localization;

/// <summary>
/// The calendar of the company that a request, or a piece of background work, is for. The server's clock runs in UTC: for a company in India its day changes only
/// at 05:30 in the morning. So a day that people or the books see (today, the day something was created, the first moment of a period) is taken from here.
/// </summary>
public sealed class CompanyClock
{
    public const string DefaultZone = "Asia/Kolkata";
    private static readonly AsyncLocal<CompanyClock?> Flow = new();
    private static readonly TimeZoneInfo Home = Find(DefaultZone) ?? TimeZoneInfo.CreateCustomTimeZone(DefaultZone, new TimeSpan(5, 30, 0), DefaultZone, DefaultZone);

    private TimeZoneInfo zone = Home;
    private CompanyClock() { }

    private static TimeZoneInfo Zone => Flow.Value?.zone ?? Home;

    /// <summary>Starts a request: from here on everything that runs for it sees the zone set by <see cref="Use"/>.</summary>
    public static void Begin() => Flow.Value = new CompanyClock();
    /// <summary>The company is known: its time zone (Administration → Localization) counts from now on, for the caller and everything it starts.</summary>
    public static void Use(string zoneId) => (Flow.Value ??= new CompanyClock()).zone = Find(zoneId) ?? Home;

    public static DateOnly Today => DateOf(DateTimeOffset.UtcNow);
    /// <summary>The moment as the company's own clock shows it.</summary>
    public static DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Zone);
    public static DateOnly DateOf(DateTimeOffset at) => DateOnly.FromDateTime(Local(at).DateTime);
    /// <summary>The moment at which this day begins, in UTC (what the database compares with).</summary>
    public static DateTimeOffset StartOf(DateOnly day) => At(day, TimeOnly.MinValue);
    public static DateTimeOffset At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static TimeZoneInfo? Find(string id) => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : null;
}

/// <summary>A company's time zone, kept for a minute, because every request asks for it.</summary>
public class CompanyTimeZones(RajexDbContext db, IMemoryCache cache)
{
    /// <summary>Another API instance sees a changed zone within this time.</summary>
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(1);
    private static string Key(Guid companyId) => $"company-time-zone:{companyId}";

    public async Task<string> GetAsync(Guid companyId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(companyId), out string? known)) return known!;
        var zone = await db.CompanyLocalizations.AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => x.TimeZone).FirstOrDefaultAsync(ct) ?? CompanyClock.DefaultZone;
        return cache.Set(Key(companyId), zone, Keep);
    }

    public void Changed(Guid companyId) => cache.Remove(Key(companyId));
}
