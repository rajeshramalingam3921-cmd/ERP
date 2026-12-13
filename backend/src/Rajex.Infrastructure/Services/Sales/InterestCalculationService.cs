using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record OverdueInterestRow(Guid InvoiceId, string InvoiceNumber, Guid CustomerId, string CustomerName,
    DateOnly InvoiceDate, DateOnly DueDate, decimal InvoiceTotal, decimal Outstanding, int OverdueDays, decimal AnnualRatePercent, decimal InterestAmount);
public record OverdueInterestReport(DateOnly AsOf, decimal AnnualRatePercent, int GraceDays,
    decimal TotalOutstanding, decimal TotalInterest, IReadOnlyList<OverdueInterestRow> Rows);

/// <summary>Tally-style bill-by-bill overdue interest calculation on open posted sales invoices.</summary>
public class InterestCalculationService(RajexDbContext db, SalesInvoiceService invoices)
{
    public async Task<OverdueInterestReport> CalculateAsync(Actor actor, DateOnly asOf, decimal annualRatePercent,
        int graceDays = 0, Guid? customerId = null, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        if (annualRatePercent < 0 || annualRatePercent > 100)
            throw new BusinessRuleException("interest.rate", "Annual interest rate must be between 0% and 100%.");
        if (graceDays < 0 || graceDays > 365)
            throw new BusinessRuleException("interest.grace", "Grace days must be between 0 and 365.");

        var q = db.SalesInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.Status == SalesInvoiceStatus.Posted && i.DueDate < asOf);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        if (customerId is { } cid) q = q.Where(i => i.CustomerId == cid);
        var list = await q.OrderBy(i => i.DueDate).ThenBy(i => i.Number).ToListAsync(ct);

        if (list.Count == 0) return new(asOf, annualRatePercent, graceDays, 0m, 0m, []);

        var settlements = await invoices.SettlementsAsync(list.Select(i => i.Id).ToList(), ct);
        var custIds = list.Select(i => i.CustomerId).Distinct().ToList();
        var custNames = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = new List<OverdueInterestRow>();
        foreach (var inv in list)
        {
            var outstanding = SalesInvoiceService.Outstanding(inv, settlements[inv.Id]);
            if (outstanding <= 0) continue;
            var rawDays = asOf.DayNumber - inv.DueDate.DayNumber;
            var chargeableDays = rawDays - graceDays;
            if (chargeableDays <= 0) continue;
            var interest = Math.Round(outstanding * (annualRatePercent / 100m) * (chargeableDays / 365m), 2, MidpointRounding.AwayFromZero);
            rows.Add(new(inv.Id, inv.Number ?? "", inv.CustomerId, custNames.GetValueOrDefault(inv.CustomerId, ""),
                inv.InvoiceDate, inv.DueDate, inv.TotalAmount, outstanding, chargeableDays, annualRatePercent, interest));
        }

        return new(asOf, annualRatePercent, graceDays, rows.Sum(r => r.Outstanding), rows.Sum(r => r.InterestAmount), rows);
    }
}
