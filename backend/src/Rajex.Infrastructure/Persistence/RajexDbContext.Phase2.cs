using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Maintenance;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Quality;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<SalesEnquiry> SalesEnquiries => Set<SalesEnquiry>();
    public DbSet<SalesEnquiryLine> SalesEnquiryLines => Set<SalesEnquiryLine>();
    public DbSet<QualityComplaint> QualityComplaints => Set<QualityComplaint>();
    public DbSet<MaintenanceRequest> MaintenanceRequests => Set<MaintenanceRequest>();
}

/// <summary>Model configuration for sales enquiries (5.2), quality complaints (8.9) and maintenance requests (9.2).</summary>
internal static class Phase2Model
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<SalesEnquiry>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.EnquiryDate });
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => x.QuotationId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Salesperson>().WithMany().HasForeignKey(x => x.SalespersonId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SalesQuotation>().WithMany().HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.ProspectName).HasMaxLength(200);
            e.Property(x => x.ContactName).HasMaxLength(100);
            e.Property(x => x.ContactPhone).HasMaxLength(30);
            e.Property(x => x.ContactEmail).HasMaxLength(150);
            e.Property(x => x.Source).HasMaxLength(20);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.CloseReason).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.EnquiryId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<SalesEnquiryLine>(e =>
        {
            e.HasIndex(x => new { x.EnquiryId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Uom).HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.TargetRate).HasPrecision(18, 4);
        });
        m.Entity<QualityComplaint>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.ReceivedDate });
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<NonConformance>().WithMany().HasForeignKey(x => x.NonConformanceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.RootCause).HasMaxLength(2000);
            e.Property(x => x.Resolution).HasMaxLength(2000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.QuantityAffected).HasPrecision(18, 3);
            e.Property(x => x.Party).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(15);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<MaintenanceRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.RequestedDate });
            e.HasIndex(x => new { x.CompanyId, x.CreatedBy, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => x.EquipmentId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Equipment>().WithMany().HasForeignKey(x => x.EquipmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<MaintenanceWorkOrder>().WithMany().HasForeignKey(x => x.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.DecidedBy).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Problem).HasMaxLength(2000);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Version).IsRowVersion();
        });
    }
}
