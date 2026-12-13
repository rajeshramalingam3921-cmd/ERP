using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Inventory;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<JobWorkOrder> JobWorkOrders => Set<JobWorkOrder>();
    public DbSet<JobWorkIssueLine> JobWorkIssueLines => Set<JobWorkIssueLine>();
    public DbSet<JobWorkReceipt> JobWorkReceipts => Set<JobWorkReceipt>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectMilestone> ProjectMilestones => Set<ProjectMilestone>();
}

/// <summary>Model configuration for Phase 12 (Job Work / Subcontracting ITC-04 &amp; Project/Job Costing).</summary>
internal static class Phase12Model
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<JobWorkOrder>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status, x.DispatchDate });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.SourceWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Warehouse>().WithMany().HasForeignKey(x => x.TargetWarehouseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.FinishedItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ProcessingExpenseAccountId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.JobWorkOrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Receipts).WithOne().HasForeignKey(r => r.JobWorkOrderId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.MaterialKind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.PlannedOutputQty).HasPrecision(18, 4);
            e.Property(x => x.ReceivedOutputQty).HasPrecision(18, 4);
            e.Property(x => x.TotalDispatchedCost).HasPrecision(18, 2);
            e.Property(x => x.TotalReceivedCost).HasPrecision(18, 2);
            e.Property(x => x.TotalProcessingCharges).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.ToTable(t => t.HasCheckConstraint("ck_job_work_orders", "planned_output_qty > 0 AND received_output_qty >= 0"));
        });
        m.Entity<JobWorkIssueLine>(e =>
        {
            e.HasIndex(x => new { x.JobWorkOrderId, x.LineNo }).IsUnique();
            e.HasOne<Item>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Quantity).HasPrecision(18, 4);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.TotalCost).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_job_work_issue_lines", "quantity > 0"));
        });
        m.Entity<JobWorkReceipt>(e =>
        {
            e.HasIndex(x => new { x.JobWorkOrderId, x.ReceiptNumber }).IsUnique();
            e.Property(x => x.ReceiptNumber).HasMaxLength(40);
            e.Property(x => x.ReceivedQuantity).HasPrecision(18, 4);
            e.Property(x => x.ScrapQuantity).HasPrecision(18, 4);
            e.Property(x => x.ProcessingCharges).HasPrecision(18, 2);
            e.Property(x => x.UnitCost).HasPrecision(18, 4);
            e.Property(x => x.TotalCost).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_job_work_receipts", "received_quantity > 0 AND scrap_quantity >= 0 AND processing_charges >= 0"));
        });
        m.Entity<Project>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<CostCentre>().WithMany().HasForeignKey(x => x.CostCentreId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Milestones).WithOne().HasForeignKey(ms => ms.ProjectId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ContractValue).HasPrecision(18, 2);
            e.Property(x => x.BudgetCost).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.ToTable(t => t.HasCheckConstraint("ck_projects", "contract_value >= 0 AND budget_cost >= 0"));
        });
        m.Entity<ProjectMilestone>(e =>
        {
            e.HasIndex(x => new { x.ProjectId, x.DueDate });
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.BillingAmount).HasPrecision(18, 2);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_project_milestones", "billing_amount >= 0"));
        });
    }
}
