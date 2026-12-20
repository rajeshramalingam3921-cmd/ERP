using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Workflow;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<UserTask> UserTasks => Set<UserTask>();
}

/// <summary>Model configuration for personal tasks (My Tasks).</summary>
internal static class WorkflowModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<UserTask>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.AssignedToUserId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.CreatedBy, x.Status });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedToUserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(2000);
            e.Property(x => x.Link).HasMaxLength(200);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
        });
    }
}
