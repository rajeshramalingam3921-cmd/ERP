using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Reporting;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<ScheduledReport> ScheduledReports => Set<ScheduledReport>();
    public DbSet<ScheduledReportRun> ScheduledReportRuns => Set<ScheduledReportRun>();
}

internal static class AutomationModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<WebhookSubscription>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IsActive });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.SigningSecret).HasMaxLength(120);
            e.Property(x => x.EventsCsv).HasMaxLength(1000);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
        m.Entity<WebhookDelivery>(e =>
        {
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.CompanyId, x.SubscriptionId, x.CreatedAt });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WebhookSubscription>().WithMany().HasForeignKey(x => x.SubscriptionId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Event).HasMaxLength(80);
            e.Property(x => x.PayloadJson).HasColumnType("text");
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_webhook_deliveries", "attempts >= 0"));
        });
        m.Entity<ScheduledReport>(e =>
        {
            e.HasIndex(x => new { x.IsActive, x.NextRunAt });
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SavedReport>().WithMany().HasForeignKey(x => x.SavedReportId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Frequency).HasMaxLength(20);
            e.Property(x => x.RecipientsCsv).HasMaxLength(1000);
            e.Property(x => x.Format).HasMaxLength(10);
            e.Property(x => x.LastStatus).HasMaxLength(20);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_scheduled_reports", "run_hour_utc BETWEEN 0 AND 23"));
        });
        m.Entity<ScheduledReportRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.ScheduleId, x.RunAt });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ScheduledReport>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Error).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_scheduled_report_runs", "row_count >= 0"));
        });
    }
}
