using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

/// <summary>Optional modules, for services whose routes belong to no module but that also show or decide on a module's documents.</summary>
internal static class ModuleAccess
{
    /// <summary>The codes of the modules the company has switched off.</summary>
    public static async Task<IReadOnlySet<string>> ModulesOffAsync(this RajexDbContext db, Guid companyId, CancellationToken ct) =>
        ModuleSwitches.Parse(await db.Companies.Where(c => c.Id == companyId).Select(c => c.DisabledModules).FirstAsync(ct));

    /// <summary>Refuses, as the module's own routes do, while the module is switched off.</summary>
    public static async Task RequireModuleAsync(this RajexDbContext db, Guid companyId, string code, CancellationToken ct)
    {
        if ((await db.ModulesOffAsync(companyId, ct)).Contains(code))
            throw new ForbiddenException($"The {ModuleSwitches.Optional.First(m => m.Code == code).Name} module is switched off for this company.");
    }
}
