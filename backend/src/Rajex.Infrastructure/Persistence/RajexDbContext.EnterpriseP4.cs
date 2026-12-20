using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Assets;
using Rajex.Domain.Inventory;
using Rajex.Domain.Maintenance;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Quality;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Enterprise upgrade, Phase 4: shop floor, quality and maintenance.</summary>
public partial class RajexDbContext
{
    public DbSet<WorkCentre> WorkCentres => Set<WorkCentre>();
    public DbSet<RoutingOperation> RoutingOperations => Set<RoutingOperation>();
    public DbSet<ProductionConfirmation> ProductionConfirmations => Set<ProductionConfirmation>();
    public DbSet<InspectionPlanCharacteristic> InspectionPlanCharacteristics => Set<InspectionPlanCharacteristic>();
    public DbSet<InspectionLot> InspectionLots => Set<InspectionLot>();
    public DbSet<InspectionCharacteristic> InspectionCharacteristics => Set<InspectionCharacteristic>();
    public DbSet<NonConformance> NonConformances => Set<NonConformance>();
    public DbSet<CapaAction> CapaActions => Set<CapaAction>();
    public DbSet<Gauge> Gauges => Set<Gauge>();
    public DbSet<CalibrationRecord> CalibrationRecords => Set<CalibrationRecord>();
    public DbSet<Equipment> Equipment => Set<Equipment>();
    public DbSet<MaintenancePlan> MaintenancePlans => Set<MaintenancePlan>();
    public DbSet<MaintenanceWorkOrder> MaintenanceWorkOrders => Set<MaintenanceWorkOrder>();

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
        ConfigureQuality(m);
        ConfigureMaintenance(m);
    }

    private static void ConfigureQuality(ModelBuilder m)
    {
        m.Entity<InspectionPlanCharacteristic>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.Sequence }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.LowerLimit).HasPrecision(18, 4);
            e.Property(x => x.UpperLimit).HasPrecision(18, 4);
        });
        m.Entity<InspectionLot>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<GoodsReceipt>().WithMany().HasForeignKey(x => x.GoodsReceiptId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProductionOrder>().WithMany().HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Origin).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.SampleSize).HasPrecision(18, 3);
            e.Property(x => x.HeldQuantity).HasPrecision(18, 3);
            e.Property(x => x.ReleasedFromBlocked).HasPrecision(18, 3);
            e.Property(x => x.BlockedQuantity).HasPrecision(18, 3);
            e.ToTable(t => t.HasCheckConstraint("ck_inspection_lots_stock", "held_quantity >= 0 AND held_quantity <= quantity AND blocked_quantity >= 0 AND blocked_quantity <= rejected_quantity AND released_from_blocked >= 0 AND released_from_blocked <= blocked_quantity"));
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.WarehouseId, x.Status });
            e.Property(x => x.AcceptedQuantity).HasPrecision(18, 3);
            e.Property(x => x.RejectedQuantity).HasPrecision(18, 3);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.HasMany(x => x.Characteristics).WithOne().HasForeignKey(c => c.LotId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_inspection_lots",
                "quantity > 0 AND sample_size > 0 AND sample_size <= quantity AND accepted_quantity >= 0 AND rejected_quantity >= 0 " +
                "AND (status IN ('Open', 'Cancelled') OR accepted_quantity + rejected_quantity = quantity)"));
        });
        m.Entity<InspectionCharacteristic>(e =>
        {
            e.HasIndex(x => new { x.LotId, x.LineNo }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Remarks).HasMaxLength(500);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Result).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.LowerLimit).HasPrecision(18, 4);
            e.Property(x => x.UpperLimit).HasPrecision(18, 4);
            e.Property(x => x.MeasuredValue).HasPrecision(18, 4);
        });
        m.Entity<NonConformance>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => x.InspectionLotId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<InspectionLot>().WithMany().HasForeignKey(x => x.InspectionLotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.RootCause).HasMaxLength(2000);
            e.Property(x => x.ClosureNote).HasMaxLength(1000);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Disposition).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Actions).WithOne().HasForeignKey(a => a.NcrId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<CapaAction>(e =>
        {
            e.HasIndex(x => new { x.NcrId, x.LineNo }).IsUnique();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Owner).HasMaxLength(100);
            e.Property(x => x.Outcome).HasMaxLength(1000);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        });
        m.Entity<Gauge>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_gauges_interval", "interval_days BETWEEN 1 AND 3650"));
        });
        m.Entity<CalibrationRecord>(e =>
        {
            e.HasIndex(x => new { x.GaugeId, x.CalibrationDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Gauge>().WithMany().HasForeignKey(x => x.GaugeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.CertificateNo).HasMaxLength(60);
            e.Property(x => x.PerformedBy).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
        });
    }

    private static void ConfigureMaintenance(ModelBuilder m)
    {
        m.Entity<Equipment>(e =>
        {
            e.ToTable("equipment");
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkCentre>().WithMany().HasForeignKey(x => x.WorkCentreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FixedAsset>().WithMany().HasForeignKey(x => x.FixedAssetId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(100);
            e.Property(x => x.Manufacturer).HasMaxLength(100);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.SerialNo).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Criticality).HasConversion<string>().HasMaxLength(10);
        });
        m.Entity<MaintenancePlan>(e =>
        {
            e.HasIndex(x => x.EquipmentId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Tasks).HasMaxLength(2000);
            e.ToTable(t => t.HasCheckConstraint("ck_maintenance_plans_interval", "interval_days BETWEEN 1 AND 3650"));
        });
        m.Entity<MaintenanceWorkOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => x.EquipmentId);
            e.HasIndex(x => x.PlanId);
            e.HasIndex(x => x.CostJournalId);
            e.HasOne<Rajex.Domain.Accounting.Journal>().WithMany().HasForeignKey(x => x.CostJournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<MaintenancePlan>().WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.WorkDone).HasMaxLength(2000);
            e.Property(x => x.AssignedTo).HasMaxLength(100);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DowntimeMinutes).HasPrecision(10, 2);
            e.Property(x => x.LabourHours).HasPrecision(8, 2);
            e.Property(x => x.PartsCost).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_maintenance_work_orders", "downtime_minutes >= 0 AND labour_hours >= 0 AND parts_cost >= 0"));
        });
    }
}
