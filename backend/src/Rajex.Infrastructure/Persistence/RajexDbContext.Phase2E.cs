using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Reporting;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<ServiceEntrySheet> ServiceEntrySheets => Set<ServiceEntrySheet>();
    public DbSet<ServiceEntryLine> ServiceEntryLines => Set<ServiceEntryLine>();
    public DbSet<OperationClock> OperationClocks => Set<OperationClock>();
    public DbSet<KpiBoard> KpiBoards => Set<KpiBoard>();
}

/// <summary>Model configuration for service entry sheets (3.8), operation clocks (7.3) and KPI dashboards (1.12).</summary>
internal static class Phase2EModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<ServiceEntrySheet>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => x.PurchaseOrderId);
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<GoodsReceipt>().WithMany().HasForeignKey(x => x.GoodsReceiptId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.WorkDone).HasMaxLength(2000);
            e.Property(x => x.SupplierReference).HasMaxLength(100);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.TotalAmount).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.SheetId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ServiceEntryLine>(e =>
        {
            e.HasIndex(x => new { x.SheetId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.PurchaseOrderLineId);
            e.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Remarks).HasMaxLength(500);
        });
        m.Entity<OperationClock>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => x.ProductionOrderId);
            // One running clock per order operation (or work centre, for orders without a routing) and activity.
            e.HasIndex(x => new { x.ProductionOrderId, x.RoutingOperationId, x.WorkCentreId, x.Activity }).IsUnique()
                .HasFilter("status = 'Running'").AreNullsDistinct(false);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RoutingOperation>().WithMany().HasForeignKey(x => x.RoutingOperationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkCentre>().WithMany().HasForeignKey(x => x.WorkCentreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductionConfirmation>().WithMany().HasForeignKey(x => x.ConfirmationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Operator).HasMaxLength(100);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Minutes).HasPrecision(10, 2);
            e.Property(x => x.Activity).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.DowntimeReason).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<KpiBoard>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.UserId }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
