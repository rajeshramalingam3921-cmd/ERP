using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Hr;
using Rajex.Domain.Organization;

namespace Rajex.Infrastructure.Persistence;

/// <summary>Model configuration for provisions, full-and-final settlements and payslip e-mails (Phase 9).</summary>
internal static class HrSettlementModel
{
    public static void Configure(ModelBuilder m)
    {
        m.Entity<ProvisionRule>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Kind }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ExpenseAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ProvisionAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LeaveType>().WithMany().HasForeignKey(x => x.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Components).WithOne().HasForeignKey(x => x.ProvisionRuleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.YearsBasis).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.DaysPerYear).HasPrecision(9, 4);
            e.Property(x => x.Divisor).HasPrecision(9, 4);
            e.Property(x => x.EligibilityYears).HasPrecision(6, 2);
            e.Property(x => x.MaxDays).HasPrecision(9, 2);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_provision_rules",
                "divisor > 0 AND days_per_year >= 0 AND eligibility_years >= 0 AND round_up_months BETWEEN 0 AND 11 AND (max_amount IS NULL OR max_amount > 0) AND (max_days IS NULL OR max_days >= 0)"));
        });
        m.Entity<ProvisionRuleComponent>(e =>
        {
            e.HasIndex(x => new { x.ProvisionRuleId, x.PayComponentId }).IsUnique();
            e.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<ProvisionRun>(e =>
        {
            e.HasIndex(x => new { x.CompanyId, x.Kind }).IsUnique().HasFilter("status = 'Draft'");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.Kind, x.AsOf });
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ProvisionRunId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RuleSummary).HasMaxLength(1000);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.ReverseReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_provision_runs", "change = required - previous AND ((status = 'Draft') = (posted_at IS NULL))"));
        });
        m.Entity<ProvisionLine>(e =>
        {
            e.HasIndex(x => new { x.ProvisionRunId, x.EmployeeId }).IsUnique();
            e.HasIndex(x => x.EmployeeId);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ServiceYears).HasPrecision(9, 4);
            e.Property(x => x.Days).HasPrecision(9, 2);
            e.Property(x => x.Basis).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_provision_lines", "required >= 0 AND change = required - previous"));
        });

        m.Entity<FinalSettlement>(e =>
        {
            // One settlement per exit; a cancelled one may be redone.
            e.HasIndex(x => new { x.EmployeeId, x.ExitDate }).IsUnique().HasFilter("status <> 'Cancelled'");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL");
            e.HasIndex(x => new { x.CompanyId, x.PaymentIdempotencyKey }).IsUnique().HasFilter("payment_idempotency_key IS NOT NULL");
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.PaymentJournalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PaidFromAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.FinalSettlementId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SalaryDays).HasPrecision(5, 1);
            e.Property(x => x.ServiceYears).HasPrecision(9, 4);
            e.Property(x => x.LeaveDays).HasPrecision(9, 2);
            e.Property(x => x.OverrideNote).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.PaymentIdempotencyKey).HasMaxLength(100);
            e.Property(x => x.PaymentReference).HasMaxLength(100);
            e.Property(x => x.RejectionReason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Version).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("ck_final_settlements",
                "net >= 0 AND net = total_earnings - total_deductions AND settlement_date >= exit_date AND salary_days >= 0 " +
                "AND (gratuity_override IS NULL OR gratuity_override >= 0) AND (leave_encashment_override IS NULL OR leave_encashment_override >= 0) " +
                "AND ((status IN ('Approved', 'Paid')) = (journal_id IS NOT NULL) OR status = 'Cancelled') AND ((status = 'Paid') = (payment_journal_id IS NOT NULL))"));
        });
        m.Entity<FinalSettlementLine>(e =>
        {
            e.HasIndex(x => new { x.FinalSettlementId, x.LineNo }).IsUnique();
            e.HasIndex(x => x.EmployeeAdvanceId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ContraAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.ProvisionAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PayComponent>().WithMany().HasForeignKey(x => x.PayComponentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EmployeeAdvance>().WithMany().HasForeignKey(x => x.EmployeeAdvanceId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Basis).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_final_settlement_lines", "amount > 0 AND provision_used >= 0"));
        });

        m.Entity<PayslipEmail>(e =>
        {
            e.HasIndex(x => x.PayslipId).IsUnique();
            e.HasIndex(x => x.PayrollRunId);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PayrollRun>().WithMany().HasForeignKey(x => x.PayrollRunId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Payslip>().WithMany().HasForeignKey(x => x.PayslipId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Rajex.Domain.Notifications.EmailMessage>().WithMany().HasForeignKey(x => x.EmailMessageId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.MaskedAddress).HasMaxLength(256);
        });
    }
}
