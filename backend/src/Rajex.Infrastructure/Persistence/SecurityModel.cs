using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Tables for password reset and two-factor sign-in.</summary>
internal static class SecurityModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<PasswordResetToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.EndedReason).HasMaxLength(40);
            e.Property(x => x.RequestedIp).HasMaxLength(64);
        });
        m.Entity<UserTwoFactor>(e =>
        {
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.ProtectedSecret).HasMaxLength(1000);
        });
        m.Entity<TwoFactorRecoveryCode>(e =>
        {
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.CodeHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.CodeHash).HasMaxLength(64);
        });
        m.Entity<TwoFactorChallenge>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Client).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.UserAgent).HasMaxLength(400);
            e.Property(x => x.InstallationId).HasMaxLength(64);
            e.Property(x => x.DeviceName).HasMaxLength(100);
            e.Property(x => x.Platform).HasMaxLength(20);
            e.Property(x => x.AppVersion).HasMaxLength(20);
            e.Property(x => x.Ip).HasMaxLength(64);
        });
        m.Entity<CompanySecurityPolicy>(e =>
        {
            e.HasKey(x => x.CompanyId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedBy).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
