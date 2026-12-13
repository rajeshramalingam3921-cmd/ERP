using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Crm;
using Rajex.Domain.Inventory;
using Rajex.Domain.Organization;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<LeadActivity> LeadActivities => Set<LeadActivity>();
    public DbSet<ServiceTicket> ServiceTickets => Set<ServiceTicket>();
}

/// <summary>Model configuration for Phase 11 (CRM Leads, Pipeline &amp; Service/AMC Tickets).</summary>
internal static class Phase11Model
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<Lead>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Stage });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Salesperson>().WithMany().HasForeignKey(x => x.SalespersonId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.ConvertedCustomerId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Activities).WithOne().HasForeignKey(a => a.LeadId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.CompanyName).HasMaxLength(200);
            e.Property(x => x.ContactName).HasMaxLength(150);
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.Source).HasMaxLength(60);
            e.Property(x => x.Stage).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ExpectedValue).HasPrecision(18, 2);
            e.Property(x => x.LostReason).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.ToTable(t => t.HasCheckConstraint("ck_leads", "expected_value >= 0 AND probability_percent BETWEEN 0 AND 100"));
        });
        m.Entity<LeadActivity>(e =>
        {
            e.HasIndex(x => new { x.LeadId, x.ActivityAt });
            e.Property(x => x.Kind).HasMaxLength(30);
            e.Property(x => x.Summary).HasMaxLength(1000);
        });
        m.Entity<ServiceTicket>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.Priority });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.ContractRef).HasMaxLength(100);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ResolutionNotes).HasMaxLength(2000);
        });
    }
}
