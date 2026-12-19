using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Inventory;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Enterprise upgrade, Phase 3: purchase contracts.</summary>
public partial class RajexDbContext
{
    public DbSet<PurchaseContract> PurchaseContracts => Set<PurchaseContract>();
    public DbSet<PurchaseContractLine> PurchaseContractLines => Set<PurchaseContractLine>();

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
    }
}
