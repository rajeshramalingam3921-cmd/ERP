using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Enterprise upgrade, Phase 4: shop floor, quality and maintenance.</summary>
public partial class RajexDbContext
{
    public DbSet<WorkCentre> WorkCentres => Set<WorkCentre>();
    public DbSet<RoutingOperation> RoutingOperations => Set<RoutingOperation>();
    public DbSet<ProductionConfirmation> ProductionConfirmations => Set<ProductionConfirmation>();

    private static void ConfigureEnterpriseP4(ModelBuilder m)
    {
        m.Entity<WorkCentre>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CostRatePerHour).HasPrecision(18, 2);
            e.Property(x => x.CapacityHoursPerDay).HasPrecision(5, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_work_centres", "cost_rate_per_hour >= 0 AND capacity_hours_per_day > 0 AND capacity_hours_per_day <= 24"));
        });
        m.Entity<RoutingOperation>(e =>
        {
            e.HasIndex(x => new { x.BomId, x.Sequence }).IsUnique();
            e.HasIndex(x => x.WorkCentreId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bom>().WithMany().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WorkCentre>().WithMany().HasForeignKey(x => x.WorkCentreId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.SetupMinutes).HasPrecision(10, 2);
            e.Property(x => x.RunMinutesPerUnit).HasPrecision(12, 4);
            e.ToTable(t => t.HasCheckConstraint("ck_routing_operations", "sequence > 0 AND setup_minutes >= 0 AND run_minutes_per_unit >= 0"));
        });
        m.Entity<ProductionConfirmation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => x.ProductionOrderId);
            e.HasIndex(x => new { x.CompanyId, x.WorkCentreId, x.ConfirmationDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RoutingOperation>().WithMany().HasForeignKey(x => x.RoutingOperationId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<WorkCentre>().WithMany().HasForeignKey(x => x.WorkCentreId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Shift).HasMaxLength(20);
            e.Property(x => x.Operator).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.DowntimeReason).HasConversion<string>().HasMaxLength(30);
            foreach (var p in new[] { nameof(ProductionConfirmation.GoodQuantity), nameof(ProductionConfirmation.ScrapQuantity), nameof(ProductionConfirmation.ReworkQuantity) })
                e.Property(p).HasPrecision(18, 3);
            foreach (var p in new[] { nameof(ProductionConfirmation.SetupMinutes), nameof(ProductionConfirmation.RunMinutes), nameof(ProductionConfirmation.DowntimeMinutes) })
                e.Property(p).HasPrecision(10, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_production_confirmations",
                "good_quantity >= 0 AND scrap_quantity >= 0 AND rework_quantity >= 0 AND setup_minutes >= 0 AND run_minutes >= 0 AND downtime_minutes >= 0 " +
                "AND (downtime_minutes = 0 OR downtime_reason IS NOT NULL)"));
        });
    }
}
