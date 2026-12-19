using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Crm;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Inventory;
using Rajex.Domain.Logistics;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Planning;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Enterprise upgrade, Phase 5: workforce (shifts, timesheets, training), project WBS, supply chain, PLM, transport and service contracts.</summary>
public partial class RajexDbContext
{
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<ShiftAssignment> ShiftAssignments => Set<ShiftAssignment>();
    public DbSet<EmployeeCostRate> EmployeeCostRates => Set<EmployeeCostRate>();
    public DbSet<Timesheet> Timesheets => Set<Timesheet>();
    public DbSet<TimesheetEntry> TimesheetEntries => Set<TimesheetEntry>();
    public DbSet<TrainingCourse> TrainingCourses => Set<TrainingCourse>();
    public DbSet<TrainingRecord> TrainingRecords => Set<TrainingRecord>();
    public DbSet<WbsElement> WbsElements => Set<WbsElement>();
    public DbSet<ItemPlanningProfile> ItemPlanningProfiles => Set<ItemPlanningProfile>();
    public DbSet<BomRevision> BomRevisions => Set<BomRevision>();
    public DbSet<BomRevisionLine> BomRevisionLines => Set<BomRevisionLine>();
    public DbSet<EngineeringChange> EngineeringChanges => Set<EngineeringChange>();
    public DbSet<EngineeringChangeLine> EngineeringChangeLines => Set<EngineeringChangeLine>();
    public DbSet<Carrier> Carriers => Set<Carrier>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentDelivery> ShipmentDeliveries => Set<ShipmentDelivery>();
    public DbSet<ServiceContract> ServiceContracts => Set<ServiceContract>();
    public DbSet<ServiceContractItem> ServiceContractItems => Set<ServiceContractItem>();

    private static void ConfigureEnterpriseP5(ModelBuilder m)
    {
        m.Entity<Shift>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_shifts_break", "break_minutes >= 0 AND break_minutes < 720"));
        });
        m.Entity<ShiftAssignment>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.FromDate }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_shift_assignments_dates", "to_date IS NULL OR to_date >= from_date"));
        });
        m.Entity<EmployeeCostRate>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.EffectiveFrom }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.RatePerHour).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_employee_cost_rates", "rate_per_hour >= 0"));
        });
        m.Entity<Timesheet>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.WeekStart }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Entries).WithOne().HasForeignKey(x => x.TimesheetId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<TimesheetEntry>(e =>
        {
            e.HasIndex(x => x.ProjectId);
            e.HasIndex(x => x.WbsElementId);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WbsElement>().WithMany().HasForeignKey(x => x.WbsElementId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Hours).HasPrecision(5, 2);
            e.Property(x => x.Description).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_timesheet_entries_hours", "hours > 0 AND hours <= 24 AND (wbs_element_id IS NULL OR project_id IS NOT NULL)"));
        });
        m.Entity<TrainingCourse>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_training_courses_validity", "validity_months IS NULL OR validity_months BETWEEN 1 AND 240"));
        });
        m.Entity<TrainingRecord>(e =>
        {
            e.HasIndex(x => new { x.EmployeeId, x.CourseId });
            e.HasIndex(x => new { x.CompanyId, x.ExpiresOn });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TrainingCourse>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Trainer).HasMaxLength(100);
            e.Property(x => x.CertificateNo).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.VoidReason).HasMaxLength(500);
        });
        m.Entity<WbsElement>(e =>
        {
            e.HasIndex(x => new { x.ProjectId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WbsElement>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(30);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.BudgetHours).HasPrecision(10, 2);
            e.Property(x => x.BudgetCost).HasPrecision(18, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_wbs_elements_budget", "budget_hours >= 0 AND budget_cost >= 0"));
        });
        m.Entity<ItemPlanningProfile>(e =>
        {
            e.HasIndex(x => x.ItemId).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SafetyMethod).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SafetyQuantity).HasPrecision(18, 3);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_item_planning_profiles", "lead_time_days BETWEEN 0 AND 730 AND safety_quantity >= 0 AND safety_days BETWEEN 0 AND 365"));
        });
        m.Entity<BomRevision>(e =>
        {
            e.HasIndex(x => new { x.BomId, x.Revision }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bom>().WithMany().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EngineeringChange>().WithMany().HasForeignKey(x => x.EngineeringChangeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.BomRevisionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.OutputQuantity).HasPrecision(18, 3);
            e.Property(x => x.SupersededBy).HasMaxLength(60);
        });
        m.Entity<BomRevisionLine>(e =>
        {
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.ScrapPercent).HasPrecision(6, 2);
        });
        m.Entity<EngineeringChange>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.BomId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bom>().WithMany().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.EngineeringChangeId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ProposedOutputQuantity).HasPrecision(18, 3);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_engineering_changes_output", "proposed_output_quantity > 0"));
        });
        m.Entity<EngineeringChangeLine>(e =>
        {
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.ScrapPercent).HasPrecision(6, 2);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_engineering_change_lines", "quantity > 0 AND scrap_percent >= 0 AND scrap_percent < 100"));
        });
        m.Entity<Carrier>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.Phone).HasMaxLength(30);
        });
        m.Entity<Shipment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Carrier>().WithMany().HasForeignKey(x => x.CarrierId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Deliveries).WithOne().HasForeignKey(x => x.ShipmentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FreightTerms).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FreightAmount).HasPrecision(18, 2);
            e.Property(x => x.VehicleNumber).HasMaxLength(20);
            e.Property(x => x.DriverName).HasMaxLength(100);
            e.Property(x => x.DriverPhone).HasMaxLength(30);
            e.Property(x => x.LrNumber).HasMaxLength(50);
            e.Property(x => x.PodReceivedBy).HasMaxLength(100);
            e.Property(x => x.PodNote).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_shipments", "freight_amount >= 0 AND expected_delivery_date >= planned_date"));
        });
        m.Entity<ShipmentDelivery>(e =>
        {
            e.ToTable("shipment_deliveries");
            // A delivery rides on at most one planned, moving or delivered shipment.
            e.HasIndex(x => x.DeliveryId).IsUnique().HasFilter("active");
            e.HasIndex(x => x.ShipmentId);
            e.HasOne<Rajex.Domain.Sales.Delivery>().WithMany().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<ServiceContract>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.EndDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Rajex.Domain.Sales.Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ServiceContract>().WithMany().HasForeignKey(x => x.RenewedFromId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.ServiceContractId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ContractValue).HasPrecision(18, 2);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_service_contracts", "end_date >= start_date AND contract_value >= 0"));
        });
        m.Entity<ServiceContractItem>(e =>
        {
            e.ToTable("service_contract_items");
            e.HasIndex(x => x.ServiceContractId);
            e.HasOne<Rajex.Domain.Inventory.Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
        });
        m.Entity<ServiceTicket>(e =>
        {
            e.HasOne<ServiceContract>().WithMany().HasForeignKey(x => x.ServiceContractId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ServiceContractId);
        });
    }
}
