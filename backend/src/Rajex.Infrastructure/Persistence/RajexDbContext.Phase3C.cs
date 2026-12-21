using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

public partial class RajexDbContext
{
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<CompanyLocalization> CompanyLocalizations => Set<CompanyLocalization>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
}

/// <summary>Model configuration for Ph3-C administration: notification templates, localization, API keys.</summary>
internal static class Phase3CModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<NotificationTemplate>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Key }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Key).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.TitleTemplate).HasMaxLength(300);
            e.Property(x => x.BodyTemplate).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<CompanyLocalization>(e =>
        {
            e.HasIndex(x => x.CompanyId).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.TimeZone).HasMaxLength(64);
            e.Property(x => x.DateFormat).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.NumberGrouping).HasConversion<string>().HasMaxLength(15);
            e.Property(x => x.Language).HasMaxLength(10).HasDefaultValue("en");
            e.Property(x => x.Version).IsRowVersion();
        });
        m.Entity<ApiKey>(e =>
        {
            e.HasIndex(x => x.KeyHash).IsUnique();
            e.HasIndex(x => x.CompanyId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Prefix).HasMaxLength(20);
            e.Property(x => x.KeyHash).HasMaxLength(32);
            e.Property(x => x.Scopes).HasMaxLength(200);
            e.ToTable(t => t.HasCheckConstraint("ck_api_keys_hash_length", "octet_length(key_hash) = 32"));
        });
    }
}
