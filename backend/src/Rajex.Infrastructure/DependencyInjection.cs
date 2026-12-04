using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Purchasing;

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
        services.AddScoped<PurchasingSupport>();
        services.AddScoped<SupplierService>();
        services.AddScoped<RequisitionService>();
        services.AddScoped<PurchaseOrderService>();
        services.AddScoped<GoodsReceiptService>();
        services.AddScoped<SupplierInvoiceService>();
        services.AddScoped<SupplierPaymentService>();
        services.AddScoped<PurchaseReportService>();
        return services;
    }
}
