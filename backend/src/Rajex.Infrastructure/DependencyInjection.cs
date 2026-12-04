using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;

namespace Rajex.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddRajexInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<RajexDbContext>(o => DesignTimeFactory.Configure(o, connectionString));
        services.AddSingleton<PasswordService>();
        services.AddScoped<AuditWriter>();
        services.AddScoped<PermissionService>();
        services.AddScoped<SequenceService>();
        services.AddScoped<CompanyService>();
        services.AddScoped<FinancialYearService>();
        services.AddScoped<MasterDataService>();
        services.AddScoped<JournalService>();
        services.AddScoped<ReportService>();
        services.AddScoped<UserAdminService>();
        return services;
    }
}
