using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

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
        services.AddScoped<SalesMarginService>();
        services.AddScoped<FinancialRatiosService>();
        services.AddScoped<MisService>();
        services.AddScoped<BudgetService>();
        services.AddScoped<YearEndService>();
        services.AddScoped<CashFlowService>();
        services.AddScoped<Rajex.Infrastructure.Documents.DocumentPdfService>();
        services.AddScoped<Services.Banking.BankReconciliationService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<SessionService>();
        services.AddScoped<ApprovalInboxService>();
        services.AddMemoryCache();
        services.AddScoped<PurchasingSupport>();
        services.AddScoped<SupplierService>();
        services.AddScoped<Services.Purchasing.SupplierBankService>();
        services.AddScoped<Services.Purchasing.SupplierAdvanceService>();
        services.AddScoped<RequisitionService>();
        services.AddScoped<PurchaseOrderService>();
        services.AddScoped<PurchaseContractService>();
        services.AddScoped<GoodsReceiptService>();
        services.AddScoped<SupplierInvoiceService>();
        services.AddScoped<SupplierPaymentService>();
        services.AddScoped<Services.Purchasing.PaymentProposalService>();
        services.AddScoped<Services.Sales.DunningService>();
        services.AddScoped<Services.Purchasing.PurchaseOrderAmendmentService>();
        services.AddScoped<PurchaseReportService>();
        services.AddScoped<Services.Purchasing.VendorReconciliationService>();
        services.AddScoped<SupplierDebitNoteService>();
        services.AddScoped<SupplierQuotationService>();
        services.AddScoped<Services.Banking.ContraVoucherService>();
        services.AddScoped<CustomerRefundService>();
        services.AddScoped<SalesSupport>();
        services.AddScoped<CustomerService>();
        services.AddScoped<QuotationService>();
        services.AddScoped<SalesOrderService>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<PickingService>();
        services.AddScoped<SalesInvoiceService>();
        services.AddScoped<CustomerReceiptService>();
        services.AddScoped<CustomerNoteService>();
        services.AddScoped<SalesReportService>();
        services.AddScoped<InventorySupport>();
        services.AddScoped<StockEngine>();
        services.AddScoped<ItemService>();
        services.AddScoped<StockAdjustmentService>();
        services.AddScoped<StockTransferService>();
        services.AddScoped<StockReservationService>();
        services.AddScoped<LandedCostService>();
        services.AddScoped<SerialNumberService>();
        services.AddScoped<InventoryReportService>();
        services.AddScoped<Services.Tax.TaxPolicy>();
        services.AddScoped<Services.Tax.TaxConfigService>();
        services.AddScoped<Services.Tax.TdsService>();
        services.AddScoped<Services.Tax.TaxReportService>();
        services.AddScoped<Services.Tax.EInvoiceService>();
        services.AddScoped<Services.Hr.EmployeeService>();
        services.AddScoped<Services.Hr.AttendanceService>();
        services.AddScoped<Services.Hr.SalaryService>();
        services.AddScoped<Services.Hr.PayrollService>();
        services.AddScoped<Services.Hr.StatutoryReturnService>();
        services.AddScoped<Services.Hr.ProvisionService>();
        services.AddScoped<Services.Hr.SettlementService>();
        services.AddScoped<Services.Hr.PayrollDistributionService>();
        services.AddScoped<Documents.SettlementPdfService>();
        services.AddScoped<Services.Assets.AssetService>();
        services.AddScoped<Services.Assets.AssetVerificationService>();
        services.AddScoped<Services.Assets.DepreciationService>();
        // Default: no provider. A real adapter (registered GSP or direct API) replaces this registration; nothing is simulated.
        services.TryAddSingleton<Services.Tax.IGstPortalProvider, Services.Tax.UnconfiguredGstPortalProvider>();
        services.TryAddSingleton<Services.Banking.IBankingProvider, Services.Banking.UnconfiguredBankingProvider>();
        // Default: no e-mail provider. Program registers SmtpEmailSender when Email:Smtp:Host is set; nothing is sent otherwise.
        services.TryAddSingleton<Services.Notifications.IEmailSender, Services.Notifications.UnconfiguredEmailSender>();
        services.AddScoped<Services.Notifications.NotificationProcessor>();
        services.AddScoped<Services.Notifications.NotificationService>();
        services.AddScoped<Services.Notifications.EmailDispatcher>();
        services.TryAddSingleton<Services.Attachments.IFileStorage, Services.Attachments.UnconfiguredFileStorage>();
        services.AddScoped<Services.Attachments.AttachmentService>();
        // Phase 10: Tally + SAP enterprise modules
        services.AddScoped<Documents.ExtraDocumentPdfService>();
        services.AddScoped<PriceListService>();
        services.AddScoped<BulkImportService>();
        services.AddScoped<Services.Tax.GstComplianceService>();
        services.AddScoped<MultiCurrencyService>();
        services.AddScoped<CostCentreReportService>();
        services.AddScoped<ControllingService>();
        services.AddScoped<CycleCountService>();
        services.AddScoped<Services.Sales.SalesContractService>();
        services.AddScoped<Services.Manufacturing.ManufacturingService>();
        services.AddScoped<Services.Manufacturing.StandardCostService>();
        services.AddScoped<Services.Manufacturing.ShopFloorService>();
        services.AddScoped<Services.Quality.QualityService>();
        services.AddScoped<Services.Maintenance.MaintenanceService>();
        services.AddScoped<Services.Hr.WorkforceService>();
        services.AddScoped<Services.ProjectWbsService>();
        services.AddScoped<Services.Inventory.SupplyChainService>();
        services.AddScoped<Services.Manufacturing.EngineeringChangeService>();
        services.AddScoped<Services.Logistics.TransportService>();
        services.AddScoped<Services.Crm.ServiceContractService>();
        services.AddScoped<Services.Assistant.AssistantService>();
        services.AddScoped<WarehouseBinService>();
        services.AddScoped<WorkflowService>();
        // Phase 11: Retail POS, CRM & Service Tickets, CTS-2010 Cheque PDF, Overdue Interest
        services.AddScoped<PosService>();
        services.AddScoped<Services.Crm.CrmService>();
        services.AddScoped<Documents.ChequePdfService>();
        services.AddScoped<InterestCalculationService>();
        // Phase 12: Tally XML Import/Export, Job Work (ITC-04), Project Costing, Multi-Company Consolidation
        services.AddScoped<TallyXmlService>();
        services.AddScoped<Services.Manufacturing.JobWorkService>();
        services.AddScoped<ProjectService>();
        services.AddScoped<ConsolidationService>();
        return services;
    }
}
