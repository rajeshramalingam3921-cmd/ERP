using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Crm;
using Rajex.Domain.Ehs;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Organization;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<CustomerContact> CustomerContacts => Set<CustomerContact>();
    public DbSet<CustomerActivity> CustomerActivities => Set<CustomerActivity>();
    public DbSet<ProjectAllocation> ProjectAllocations => Set<ProjectAllocation>();
    public DbSet<EngineeringChangeRequest> EngineeringChangeRequests => Set<EngineeringChangeRequest>();
    public DbSet<ProductDesign> ProductDesigns => Set<ProductDesign>();
    public DbSet<RiskAssessment> RiskAssessments => Set<RiskAssessment>();
    public DbSet<RiskAssessmentLine> RiskAssessmentLines => Set<RiskAssessmentLine>();
}

/// <summary>Model configuration for Ph3-B: CRM contacts and activities (13), project allocations (14), ECRs and product designs (15), HIRA (16).</summary>
internal static class Phase3Model
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<CustomerContact>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CustomerId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.Designation).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<CustomerActivity>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.CustomerId, x.ActivityAt });
            e.HasIndex(x => new { x.CompanyId, x.FollowUpOn }).HasFilter("follow_up_on IS NOT NULL AND NOT follow_up_done");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CustomerContact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.FollowUpOutcome).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<ProjectAllocation>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.EmployeeId, x.FromDate });
            e.HasIndex(x => x.ProjectId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Role).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<EngineeringChangeRequest>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter("number IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Bom>().WithMany().HasForeignKey(x => x.BomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EngineeringChange>().WithMany().HasForeignKey(x => x.EngineeringChangeId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Problem).HasMaxLength(2000);
            e.Property(x => x.ProposedChange).HasMaxLength(2000);
            e.Property(x => x.DecisionNote).HasMaxLength(500);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<ProductDesign>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ItemId, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Specification).HasMaxLength(4000);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<RiskAssessment>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique().HasFilter("number IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Activity).HasMaxLength(200);
            e.Property(x => x.Area).HasMaxLength(200);
            e.Property(x => x.Team).HasMaxLength(200);
            e.Property(x => x.ReturnReason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            e.Property(x => x.Version).IsRowVersion();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.AssessmentId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<RiskAssessmentLine>(e =>
        {
            e.HasIndex(x => new { x.AssessmentId, x.LineNo }).IsUnique();
            e.Ignore(x => x.Rating);
            e.Ignore(x => x.ResidualRating);
            e.Property(x => x.Hazard).HasMaxLength(300);
            e.Property(x => x.Consequence).HasMaxLength(500);
            e.Property(x => x.ExistingControls).HasMaxLength(1000);
            e.Property(x => x.AdditionalControls).HasMaxLength(1000);
            e.Property(x => x.Owner).HasMaxLength(100);
        });
    }
}
