using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Localization;

/// <summary>A company's default language (Administration → Localization): for readers who have not chosen one, and for e-mail.</summary>
public class CompanyLanguages(RajexDbContext db, IMemoryCache cache)
{
    /// <summary>Another API instance sees a changed default within this time.</summary>
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(1);
    private static string Key(Guid companyId) => $"company-language:{companyId}";

    public async Task<string> GetAsync(Guid companyId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(companyId), out string? known)) return known!;
        var code = await db.CompanyLocalizations.AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => x.Language).FirstOrDefaultAsync(ct) ?? ServerText.English;
        return cache.Set(Key(companyId), code, Keep);
    }

    public void Changed(Guid companyId) => cache.Remove(Key(companyId));
}
