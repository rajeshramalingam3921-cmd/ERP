using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Workflows;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<PriceList> PriceLists => Set<PriceList>();
    public DbSet<PriceListItem> PriceListItems => Set<PriceListItem>();
    public DbSet<CompanyCurrency> CompanyCurrencies => Set<CompanyCurrency>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<Bom> Boms => Set<Bom>();
    public DbSet<BomLine> BomLines => Set<BomLine>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionOrderComponent> ProductionOrderComponents => Set<ProductionOrderComponent>();
    public DbSet<WarehouseBin> WarehouseBins => Set<WarehouseBin>();
    public DbSet<BinStockBalance> BinStockBalances => Set<BinStockBalance>();
    public DbSet<BinStockMovement> BinStockMovements => Set<BinStockMovement>();
    public DbSet<ApprovalWorkflow> ApprovalWorkflows => Set<ApprovalWorkflow>();
    public DbSet<ApprovalWorkflowStep> ApprovalWorkflowSteps => Set<ApprovalWorkflowStep>();
    public DbSet<DocumentApprovalRecord> DocumentApprovalRecords => Set<DocumentApprovalRecord>();
    public DbSet<ApprovalDelegation> ApprovalDelegations => Set<ApprovalDelegation>();
}

/// <summary>Model configuration for Phase 10 (Tally + SAP enterprise upgrades).</summary>
internal static class Phase10Model
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<SupplierInvoice>(e =>
        {
            e.Property(x => x.CurrencyCode).HasMaxLength(10);
            e.Property(x => x.ExchangeRate).HasPrecision(18, 6).HasDefaultValue(1m);
        });
        m.Entity<SalesInvoice>(e =>
        {
            e.Property(x => x.TcsSection).HasMaxLength(40);
            e.Property(x => x.TcsRate).HasPrecision(6, 3);
            e.Property(x => x.TcsAmount).HasPrecision(18, 2);
            e.Property(x => x.CurrencyCode).HasMaxLength(10);
            e.Property(x => x.ExchangeRate).HasPrecision(18, 6).HasDefaultValue(1m);
        });
        m.Entity<Customer>(e =>
        {
            e.HasOne<PriceList>().WithMany().HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<Item>(e =>
        {
            e.HasOne<WarehouseBin>().WithMany().HasForeignKey(x => x.DefaultBinId).OnDelete(DeleteBehavior.SetNull);
        });

        m.Entity<PriceList>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.PriceListId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(500);
        });
        m.Entity<PriceListItem>(e =>
        {
            e.HasIndex(x => new { x.PriceListId, x.ItemId, x.MinQuantity }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.MinQuantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.DiscountPercent).HasPrecision(6, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_price_list_items", "min_quantity >= 0 AND rate >= 0 AND discount_percent >= 0 AND discount_percent <= 100"));
        });

        m.Entity<CompanyCurrency>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Symbol).HasMaxLength(10);
            e.ToTable(t => t.HasCheckConstraint("ck_company_currencies", "decimal_places BETWEEN 0 AND 4"));
        });
        m.Entity<ExchangeRate>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CurrencyCode, x.EffectiveDate }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CurrencyCode).HasMaxLength(10);
            e.Property(x => x.RateToBase).HasPrecision(18, 6);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_exchange_rates", "rate_to_base > 0"));
        });

        m.Entity<Bom>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.FinishedItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.BomId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.OutputQuantity).HasPrecision(18, 3);
            e.Property(x => x.StandardOverhead).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Revision).HasDefaultValue(1);
            e.ToTable(t => t.HasCheckConstraint("ck_boms", "output_quantity > 0 AND standard_overhead >= 0"));
        });
        m.Entity<BomLine>(e =>
        {
            e.HasIndex(x => new { x.BomId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.ScrapPercent).HasPrecision(6, 2);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_bom_lines", "quantity > 0 AND scrap_percent >= 0 AND scrap_percent < 100"));
        });
        m.Entity<ProductionOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status, x.OrderDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bom>().WithMany().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.FinishedItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.SourceWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.TargetWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.OverheadAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Components).WithOne().HasForeignKey(c => c.ProductionOrderId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PlannedQuantity).HasPrecision(18, 3);
            e.Property(x => x.CompletedQuantity).HasPrecision(18, 3);
            e.Property(x => x.ScrapQuantity).HasPrecision(18, 3);
            e.Property(x => x.OverheadCost).HasPrecision(18, 2);
            e.Property(x => x.ActualMaterialCost).HasPrecision(18, 2);
            e.Property(x => x.TotalProductionCost).HasPrecision(18, 2);
            e.Property(x => x.HoldReason).HasMaxLength(500);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.PlannedCost).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_production_orders_hold",
                "NOT on_hold OR (status IN ('Released', 'InProgress') AND hold_reason IS NOT NULL AND held_at IS NOT NULL)"));
            e.Property(x => x.FinishedBatchNo).HasMaxLength(40);
            e.Property(x => x.FinishedSerialNos).HasColumnType("text[]");
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_production_orders",
                "planned_quantity > 0 AND completed_quantity >= 0 AND scrap_quantity >= 0 AND overhead_cost >= 0 AND actual_material_cost >= 0 AND total_production_cost >= 0"));
        });
        m.Entity<ProductionOrderComponent>(e =>
        {
            e.HasIndex(x => new { x.ProductionOrderId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PlannedQuantity).HasPrecision(18, 3);
            e.Property(x => x.IssuedQuantity).HasPrecision(18, 3);
            e.Property(x => x.BatchNo).HasMaxLength(40);
            e.Property(x => x.SerialNos).HasColumnType("text[]");
            e.Property(x => x.ActualCost).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_production_order_components", "planned_quantity > 0 AND issued_quantity >= 0 AND actual_cost >= 0"));
        });

        m.Entity<WarehouseBin>(e =>
        {
            e.HasIndex(x => new { x.WarehouseId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Zone).HasMaxLength(40);
            e.Property(x => x.Aisle).HasMaxLength(40);
            e.Property(x => x.Rack).HasMaxLength(40);
            e.Property(x => x.Bin).HasMaxLength(40);
            e.Property(x => x.MaxCapacity).HasPrecision(18, 3);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_warehouse_bins", "max_capacity IS NULL OR max_capacity > 0"));
        });
        m.Entity<BinStockBalance>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BinId, x.ItemId }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.ItemId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WarehouseBin>().WithMany().HasForeignKey(x => x.BinId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_bin_stock_balances", "quantity >= 0"));
        });
        m.Entity<BinStockMovement>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.MovementDate });
            e.HasIndex(x => new { x.CompanyId, x.ItemId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WarehouseBin>().WithMany().HasForeignKey(x => x.FromBinId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WarehouseBin>().WithMany().HasForeignKey(x => x.ToBinId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_bin_stock_movements", "quantity > 0"));
        });

        m.Entity<ApprovalWorkflow>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DocumentType, x.Name }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(s => s.WorkflowId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.DocumentType).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.MinAmount).HasPrecision(18, 2);
            e.Property(x => x.MaxAmount).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_approval_workflows", "min_amount >= 0 AND (max_amount IS NULL OR max_amount >= min_amount)"));
        });
        m.Entity<ApprovalWorkflowStep>(e =>
        {
            e.HasIndex(x => new { x.WorkflowId, x.StepOrder }).IsUnique();
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Label).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_approval_workflow_steps", "step_order > 0"));
        });
        m.Entity<DocumentApprovalRecord>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EntityType, x.EntityId, x.StepOrder });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ApprovalWorkflow>().WithMany().HasForeignKey(x => x.WorkflowId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.EntityType).HasMaxLength(40);
            e.Property(x => x.Label).HasMaxLength(100);
            e.Property(x => x.Decision).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Comment).HasMaxLength(500);
        });
        m.Entity<ApprovalDelegation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.DelegateUserId, x.IsActive });
            e.HasIndex(x => new { x.CompanyId, x.DelegatorUserId, x.IsActive });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DelegatorUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DelegateUserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DocumentType).HasMaxLength(40);
            e.Property(x => x.Reason).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_approval_delegations", "delegator_user_id <> delegate_user_id AND valid_to >= valid_from"));
        });
    }
}
