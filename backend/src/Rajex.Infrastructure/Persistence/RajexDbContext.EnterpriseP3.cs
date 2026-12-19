using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Inventory;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Enterprise upgrade, Phase 3: purchase contracts, profit centres, internal orders, sales contracts and cycle counting.</summary>
public partial class RajexDbContext
{
    public DbSet<PurchaseContract> PurchaseContracts => Set<PurchaseContract>();
    public DbSet<PurchaseContractLine> PurchaseContractLines => Set<PurchaseContractLine>();
    public DbSet<ProfitCentre> ProfitCentres => Set<ProfitCentre>();
    public DbSet<InternalOrder> InternalOrders => Set<InternalOrder>();
    public DbSet<SalesContract> SalesContracts => Set<SalesContract>();
    public DbSet<SalesContractLine> SalesContractLines => Set<SalesContractLine>();
    public DbSet<CycleCountPlan> CycleCountPlans => Set<CycleCountPlan>();
    public DbSet<CycleCount> CycleCounts => Set<CycleCount>();
    public DbSet<CycleCountLine> CycleCountLines => Set<CycleCountLine>();

    private static void ConfigureEnterpriseP3(ModelBuilder m)
    {
        m.Entity<PurchaseContract>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.SupplierId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.Property(x => x.SupplierReference).HasMaxLength(100);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ContractId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_purchase_contracts_validity", "valid_to >= valid_from AND total_value >= 0"));
        });
        m.Entity<PurchaseContractLine>(e =>
        {
            e.HasIndex(x => new { x.ContractId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.ReleasedQuantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_purchase_contract_lines",
                "quantity > 0 AND rate >= 0 AND gst_rate BETWEEN 0 AND 100 AND released_quantity >= 0 AND released_quantity <= quantity"));
        });
        m.Entity<PurchaseOrderLine>(e =>
        {
            e.HasIndex(x => x.ContractLineId);
            e.HasOne<PurchaseContractLine>().WithMany().HasForeignKey(x => x.ContractLineId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<ProfitCentre>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ResponsiblePerson).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
        });
        m.Entity<CostCentre>(e =>
        {
            e.HasIndex(x => x.ProfitCentreId);
            e.HasOne<ProfitCentre>().WithMany().HasForeignKey(x => x.ProfitCentreId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<InternalOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCentre>().WithMany().HasForeignKey(x => x.CostCentreId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Budget).HasPrecision(18, 2);
            e.Property(x => x.OrderType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.ToTable(t => t.HasCheckConstraint("ck_internal_orders", "budget >= 0 AND (end_date IS NULL OR start_date IS NULL OR end_date >= start_date)"));
        });
        m.Entity<SalesContract>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Salesperson>().WithMany().HasForeignKey(x => x.SalespersonId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.PlaceOfSupply).HasMaxLength(2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Terms).HasMaxLength(2000);
            e.Property(x => x.CustomerReference).HasMaxLength(100);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.ContractId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_contracts_validity", "valid_to >= valid_from"));
        });
        m.Entity<SalesContractLine>(e =>
        {
            e.HasIndex(x => new { x.ContractId, x.LineNo }).IsUnique();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.HsnCode).HasMaxLength(10);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.ReleasedQuantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.Property(x => x.UnitFactor).HasPrecision(18, 6).HasDefaultValue(1m);
            e.ToTable(t => t.HasCheckConstraint("ck_sales_contract_lines",
                "quantity > 0 AND rate >= 0 AND discount_percent BETWEEN 0 AND 100 AND gst_rate BETWEEN 0 AND 100 AND taxable_amount >= 0 " +
                "AND unit_factor > 0 AND released_quantity >= 0 AND released_quantity <= quantity"));
        });
        m.Entity<SalesOrderLine>(e =>
        {
            e.HasIndex(x => x.ContractLineId);
            e.HasOne<SalesContractLine>().WithMany().HasForeignKey(x => x.ContractLineId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<CycleCountPlan>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_cycle_count_plans_days", "days_a BETWEEN 1 AND 3650 AND days_b BETWEEN days_a AND 3650 AND days_c BETWEEN days_b AND 3650"));
        });
        m.Entity<CycleCount>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.WarehouseId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockAdjustment>().WithMany().HasForeignKey(x => x.AdjustmentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.CountId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<CycleCountLine>(e =>
        {
            e.HasIndex(x => new { x.CountId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.CountId, x.ItemId }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.AbcClass).HasConversion<string>().HasMaxLength(1);
            e.Property(x => x.BookQuantity).HasPrecision(18, 3);
            e.Property(x => x.CountedQuantity).HasPrecision(18, 3);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.Note).HasMaxLength(200);
            e.ToTable(t => t.HasCheckConstraint("ck_cycle_count_lines", "(counted_quantity IS NULL OR counted_quantity >= 0) AND (unit_cost IS NULL OR unit_cost >= 0)"));
        });
        m.Entity<JournalLine>(e =>
        {
            e.HasIndex(x => x.InternalOrderId);
            e.HasOne<InternalOrder>().WithMany().HasForeignKey(x => x.InternalOrderId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
