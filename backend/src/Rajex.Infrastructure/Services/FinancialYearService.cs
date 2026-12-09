using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public class FinancialYearService(RajexDbContext db, AuditWriter audit)
{
    public Task<List<FinancialYear>> ListAsync(Guid companyId, CancellationToken ct = default) =>
        db.FinancialYears.Where(f => f.CompanyId == companyId).Include(f => f.Periods.OrderBy(p => p.StartDate))
          .OrderByDescending(f => f.StartDate).AsNoTracking().ToListAsync(ct);

    public async Task<FinancialYear> CreateAsync(Actor actor, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        actor.Require(Permissions.FinancialYearManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var fy = await CreateInternalAsync(actor.CompanyId, start, end, ct);
        audit.Add(actor.CompanyId, "fy.created", nameof(FinancialYear), fy.Id, new { fy.Code, start, end });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return fy;
    }

    internal async Task<FinancialYear> CreateInternalAsync(Guid companyId, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (end < start) throw new BusinessRuleException("fy.dates", "End date must be after start date.");
        if (end > start.AddMonths(18)) throw new BusinessRuleException("fy.too_long", "A financial year cannot exceed 18 months.");
        if (await db.FinancialYears.AnyAsync(f => f.CompanyId == companyId && f.StartDate <= end && f.EndDate >= start, ct))
            throw new ConflictException("fy.overlap", "The financial year overlaps an existing financial year.");

        var fy = new FinancialYear { CompanyId = companyId, StartDate = start, EndDate = end, Code = FinancialCalendar.YearCode(start, end) };
        foreach (var (name, s, e) in FinancialCalendar.MonthlyPeriods(start, end))
            fy.Periods.Add(new AccountingPeriod { CompanyId = companyId, FinancialYearId = fy.Id, Name = name, StartDate = s, EndDate = e });
        db.FinancialYears.Add(fy);
        await db.SaveChangesAsync(ct);
        return fy;
    }

    public async Task<AccountingPeriod> SetPeriodStatusAsync(Actor actor, Guid periodId, PeriodStatus status, CancellationToken ct = default)
    {
        actor.Require(Permissions.PeriodClose);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Lock the period row so a concurrent posting (which takes FOR SHARE) cannot slip in.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM accounting_periods WHERE id = {periodId} FOR UPDATE", ct);
        var p = await db.AccountingPeriods.FirstOrDefaultAsync(x => x.Id == periodId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Period not found.");
        if (p.Status == status) return p;

        var fy = await db.FinancialYears.FirstAsync(f => f.Id == p.FinancialYearId, ct);
        if (fy.Status == FinancialYearStatus.Closed)
            throw new BusinessRuleException("period.fy_closed", "The financial year is closed; its periods cannot be changed.");

        if (status == PeriodStatus.Closed)
        {
            var pending = await db.Journals.CountAsync(j => j.CompanyId == actor.CompanyId && j.Status == JournalStatus.PendingApproval
                && j.JournalDate >= p.StartDate && j.JournalDate <= p.EndDate, ct);
            if (pending > 0)
                throw new BusinessRuleException("period.pending_journals", $"{pending} journal(s) dated in this period are awaiting approval. Approve or reject them first.");
            p.ClosedAt = DateTimeOffset.UtcNow; p.ClosedBy = actor.UserId;
        }
        else { p.ClosedAt = null; p.ClosedBy = null; }

        p.Status = status;
        audit.Add(actor.CompanyId, status == PeriodStatus.Closed ? "period.closed" : "period.reopened", nameof(AccountingPeriod), p.Id, new { p.Name });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return p;
    }

    /// <summary>Closes a financial year once all of its periods are closed. Closed years cannot be reopened through the API.</summary>
    public async Task<FinancialYear> CloseYearAsync(Actor actor, Guid yearId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PeriodClose);
        actor.Require(Permissions.FinancialYearManage);
        var fy = await db.FinancialYears.Include(f => f.Periods).FirstOrDefaultAsync(f => f.Id == yearId && f.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Financial year not found.");
        if (fy.Periods.Any(p => p.Status != PeriodStatus.Closed))
            throw new BusinessRuleException("fy.open_periods", "Close every period before closing the financial year.");
        if (await YearEndService.HasUnclosedProfitAsync(db, actor.CompanyId, fy, ct))
            throw new BusinessRuleException("fy.unclosed_profit", "Income and expense ledgers still carry balances for this year. Post the year-end closing to retained earnings first.");
        fy.Status = FinancialYearStatus.Closed;
        audit.Add(actor.CompanyId, "fy.closed", nameof(FinancialYear), fy.Id, new { fy.Code });
        await db.SaveChangesAsync(ct);
        return fy;
    }
}
