using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Ehs;
using Rajex.Domain.Hr;
using Rajex.Domain.Maintenance;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<EhsIncident> EhsIncidents => Set<EhsIncident>();
    public DbSet<EhsAction> EhsActions => Set<EhsAction>();
    public DbSet<EhsPermit> EhsPermits => Set<EhsPermit>();
    public DbSet<EhsChecklist> EhsChecklists => Set<EhsChecklist>();
    public DbSet<EhsChecklistItem> EhsChecklistItems => Set<EhsChecklistItem>();
    public DbSet<EhsInspection> EhsInspections => Set<EhsInspection>();
    public DbSet<EhsInspectionItem> EhsInspectionItems => Set<EhsInspectionItem>();
    public DbSet<EhsParameter> EhsParameters => Set<EhsParameter>();
    public DbSet<EhsReading> EhsReadings => Set<EhsReading>();
}

/// <summary>Model configuration for environment, health and safety (EHS).</summary>
internal static class EhsModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<EhsIncident>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.ReportedDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.ImmediateAction).HasMaxLength(2000);
            e.Property(x => x.InjuryNature).HasMaxLength(200);
            e.Property(x => x.BodyPart).HasMaxLength(100);
            e.Property(x => x.AuthorityReference).HasMaxLength(100);
            e.Property(x => x.RootCause).HasMaxLength(4000);
            e.Property(x => x.ClosureNote).HasMaxLength(2000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_ehs_incidents",
                "lost_days >= 0 AND (lost_days = 0 OR lost_time) AND (NOT lost_time OR kind = 'Injury')"
                + " AND (status <> 'Closed' OR (root_cause IS NOT NULL AND closed_at IS NOT NULL))"
                + " AND (status <> 'Cancelled' OR cancel_reason IS NOT NULL)"));
        });
        m.Entity<EhsAction>(e =>
        {
            e.HasIndex(x => new { x.Source, x.SourceId });
            e.HasIndex(x => new { x.CompanyId, x.Status, x.DueDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Owner).HasMaxLength(100);
            e.Property(x => x.Outcome).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_ehs_actions", "status = 'Open' OR (outcome IS NOT NULL AND completed_at IS NOT NULL)"));
        });
        m.Entity<EhsPermit>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter("number IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status, x.ValidTo });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<MaintenanceWorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Hazards).HasMaxLength(2000);
            e.Property(x => x.Precautions).HasMaxLength(2000);
            e.Property(x => x.Workers).HasMaxLength(500);
            e.Property(x => x.ApprovalNote).HasMaxLength(500);
            e.Property(x => x.RejectReason).HasMaxLength(500);
            e.Property(x => x.ClosureNote).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_ehs_permits",
                "valid_to > valid_from"
                + " AND (status = 'Draft' OR status = 'Cancelled' OR (number IS NOT NULL AND requested_at IS NOT NULL))"
                + " AND (status NOT IN ('Approved', 'Closed') OR (approved_by IS NOT NULL AND approved_by IS DISTINCT FROM requested_by))"
                + " AND (status <> 'Closed' OR closed_at IS NOT NULL)"));
        });
        m.Entity<EhsChecklist>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.ChecklistId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<EhsChecklistItem>(e =>
        {
            e.HasIndex(x => new { x.ChecklistId, x.LineNo }).IsUnique();
            e.Property(x => x.Text).HasMaxLength(500);
        });
        m.Entity<EhsInspection>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.InspectionDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EhsChecklist>().WithMany().HasForeignKey(x => x.ChecklistId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Area).HasMaxLength(200);
            e.Property(x => x.Inspector).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.InspectionId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_ehs_inspections", "status <> 'Completed' OR completed_at IS NOT NULL"));
        });
        m.Entity<EhsInspectionItem>(e =>
        {
            e.HasIndex(x => new { x.InspectionId, x.LineNo }).IsUnique();
            e.HasOne<EhsAction>().WithMany().HasForeignKey(x => x.ActionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Text).HasMaxLength(500);
            e.Property(x => x.Result).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Remarks).HasMaxLength(1000);
        });
        m.Entity<EhsParameter>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.LowerLimit).HasPrecision(18, 4);
            e.Property(x => x.UpperLimit).HasPrecision(18, 4);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_ehs_parameters", "lower_limit IS NULL OR upper_limit IS NULL OR lower_limit <= upper_limit"));
        });
        m.Entity<EhsReading>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.ParameterId, x.ReadingDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EhsParameter>().WithMany().HasForeignKey(x => x.ParameterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EhsAction>().WithMany().HasForeignKey(x => x.ActionId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Value).HasPrecision(18, 4);
            e.Property(x => x.LowerLimit).HasPrecision(18, 4);
            e.Property(x => x.UpperLimit).HasPrecision(18, 4);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.ToTable(t => t.HasCheckConstraint("ck_ehs_readings",
                "exceeded = ((lower_limit IS NOT NULL AND value < lower_limit) OR (upper_limit IS NOT NULL AND value > upper_limit))"
                + " AND (NOT cancelled OR cancel_reason IS NOT NULL)"));
        });
    }
}
