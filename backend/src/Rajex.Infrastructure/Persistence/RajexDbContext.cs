using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Audit;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Provides the acting user for audit columns. Implemented by the API layer.</summary>
public interface ICurrentUserAccessor
{
    Guid? UserId { get; }
    string? CorrelationId { get; }
    string? IpAddress { get; }
}

public class RajexDbContext(DbContextOptions<RajexDbContext> options, ICurrentUserAccessor? currentUser = null) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<FinancialYear> FinancialYears => Set<FinancialYear>();
    public DbSet<AccountingPeriod> AccountingPeriods => Set<AccountingPeriod>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserCompanyRole> UserCompanyRoles => Set<UserCompanyRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<CostCentre> CostCentres => Set<CostCentre>();
    public DbSet<Journal> Journals => Set<Journal>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        // Money is always exact decimal. Never floating point.
        b.Properties<decimal>().HavePrecision(18, 2);
        b.Properties<string>().HaveMaxLength(200);
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Company>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.Pan).HasMaxLength(10);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.BaseCurrency).HasMaxLength(3);
            e.Property(x => x.Address).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_companies_fy_month", "financial_year_start_month BETWEEN 1 AND 12"));
        });

        m.Entity<Branch>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.Address).HasMaxLength(1000);
        });

        m.Entity<Department>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<FinancialYear>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Periods).WithOne().HasForeignKey(p => p.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_financial_years_dates", "end_date >= start_date"));
        });

        m.Entity<AccountingPeriod>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.StartDate }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.ToTable(t => t.HasCheckConstraint("ck_accounting_periods_dates", "end_date >= start_date"));
        });

        m.Entity<DocumentSequence>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.BranchId, x.FinancialYearId, x.DocumentType }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DocumentType).HasMaxLength(40);
            e.Property(x => x.Prefix).HasMaxLength(20);
        });

        m.Entity<User>(e =>
        {
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254);
            e.Property(x => x.NormalizedEmail).HasMaxLength(254);
            e.Property(x => x.PasswordHash).HasMaxLength(500);
        });

        m.Entity<Role>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Name }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(p => p.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Description).HasMaxLength(500);
        });

        m.Entity<RolePermission>(e =>
        {
            e.HasKey(x => new { x.RoleId, x.Permission });
            e.Property(x => x.Permission).HasMaxLength(60);
        });

        m.Entity<UserCompanyRole>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CompanyId, x.RoleId, x.BranchId }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => new { x.CompanyId, x.UserId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Role>().WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<RefreshToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.FamilyId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.CreatedByIp).HasMaxLength(64);
        });

        m.Entity<Account>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Subtype).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Description).HasMaxLength(500);
        });

        m.Entity<CostCentre>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Code).HasMaxLength(20);
        });

        m.Entity<Journal>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.JournalDate });
            e.HasIndex(x => new { x.CompanyId, x.Status });
            e.HasIndex(x => new { x.CompanyId, x.SourceType, x.SourceId });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FinancialYear>().WithMany().HasForeignKey(x => x.FinancialYearId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AccountingPeriod>().WithMany().HasForeignKey(x => x.PeriodId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.ReversedById).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Narration).HasMaxLength(1000);
            e.Property(x => x.SourceType).HasMaxLength(40);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_journals_totals_nonneg", "total_debit >= 0 AND total_credit >= 0");
                t.HasCheckConstraint("ck_journals_posted_balanced",
                    "status NOT IN ('Posted','Reversed') OR (total_debit = total_credit AND total_debit > 0 AND number IS NOT NULL AND period_id IS NOT NULL)");
            });
        });

        m.Entity<JournalLine>(e =>
        {
            e.HasIndex(x => new { x.JournalId, x.LineNo }).IsUnique();
            e.HasIndex(x => new { x.CompanyId, x.AccountId });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostCentre>().WithMany().HasForeignKey(x => x.CostCentreId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Description).HasMaxLength(500);
            e.ToTable(t => t.HasCheckConstraint("ck_journal_lines_one_side",
                "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))"));
        });

        m.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Timestamp });
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.Property(x => x.Action).HasMaxLength(80);
            e.Property(x => x.EntityType).HasMaxLength(60);
            e.Property(x => x.EntityId).HasMaxLength(60);
            e.Property(x => x.Data).HasColumnType("jsonb");
            e.Property(x => x.CorrelationId).HasMaxLength(100);
            e.Property(x => x.IpAddress).HasMaxLength(64);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var uid = currentUser?.UserId;
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.CreatedBy ??= uid;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
                entry.Entity.UpdatedBy = uid;
            }
        }
        return base.SaveChangesAsync(ct);
    }
}
