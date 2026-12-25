using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services;

public enum MarginGroupBy { Item, Customer, Invoice }

public record MarginRow(string Key, string Code, string Name, decimal Quantity, decimal Revenue, decimal Cost, decimal Margin, decimal? MarginPercent,
    decimal UncostedRevenue, int Lines);
public record MarginReport(DateOnly From, DateOnly To, Guid? BranchId, MarginGroupBy GroupBy, IReadOnlyList<MarginRow> Rows, decimal Revenue, decimal Cost,
    decimal Margin, decimal? MarginPercent, decimal UncostedRevenue, decimal CreditNoteRevenue, decimal ReturnedCost);

/// <summary>
/// Gross margin on sales: taxable value of posted invoices (excluding GST, as booked to income) against the cost of the goods that left stock
/// for them. A line billed from a delivery challan carries the challan line's dispatch cost, pro rata to the quantity billed; a retail POS
/// line, which has no challan, carries the cost of the stock issued at the counter. Posted credit notes (by note date) reduce revenue, and
/// sales returns put their returned cost back; debit notes add revenue. Lines with no stock cost (services, non-stock items) are shown
/// separately as uncosted revenue so a 100% margin is never mistaken for a costed one.
/// </summary>
public class SalesMarginService(RajexDbContext db)
{
    public const int MaxLines = 100_000;

    private sealed record Fact(Guid InvoiceId, string? InvoiceNumber, Guid CustomerId, Guid? ItemId, string Description, decimal Quantity, decimal Revenue,
        decimal Cost, bool Costed);

    public async Task<MarginReport> MarginAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, MarginGroupBy groupBy, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        actor.Require(Permissions.InventoryView); // stock cost is shown
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a period of up to a year.");
        if (!Enum.IsDefined(groupBy)) throw new BusinessRuleException("report.group", "Unknown grouping.");
        if (branchId is { } b && !actor.CanAccessBranch(b)) throw new ForbiddenException("You do not have access to this branch.");

        var invoices = db.SalesInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SalesInvoiceStatus.Posted);
        if (branchId is { } br) invoices = invoices.Where(i => i.BranchId == br);
        else if (actor.BranchScope is { } scope) invoices = invoices.Where(i => scope.Contains(i.BranchId));

        var count = await (from l in db.SalesInvoiceLines join i in invoices on l.SalesInvoiceId equals i.Id
                           where i.InvoiceDate >= @from && i.InvoiceDate <= to select l.Id).CountAsync(ct);
        if (count > MaxLines) throw new BusinessRuleException("report.too_large", $"{count:N0} invoice lines in the period; the limit is {MaxLines:N0}. Choose a shorter period.");

        var lines = await (from l in db.SalesInvoiceLines.AsNoTracking()
                           join i in invoices on l.SalesInvoiceId equals i.Id
                           where i.InvoiceDate >= @from && i.InvoiceDate <= to
                           join dl in db.DeliveryLines.AsNoTracking() on l.DeliveryLineId equals dl.Id into dls
                           from dl in dls.DefaultIfEmpty()
                           select new
                           {
                               i.Id, i.Number, i.CustomerId, LineId = l.Id, l.ItemId, l.Description, l.Quantity, l.UnitFactor, l.TaxableAmount,
                               DeliveryQty = dl == null ? (decimal?)null : dl.Quantity, DeliveryCost = dl == null ? 0m : dl.CostValue,
                           }).ToListAsync(ct);
        // Counter sales issue stock straight from the invoice line, one movement for each cost layer or batch.
        var posCosts = await (from m in db.StockMovements.AsNoTracking()
                              join i in invoices on m.SourceId equals i.Id
                              where m.CompanyId == actor.CompanyId && m.SourceType == PosService.CogsSource && m.SourceLineId != null
                                    && i.InvoiceDate >= @from && i.InvoiceDate <= to
                              group m.Value by m.SourceLineId!.Value into g
                              select new { LineId = g.Key, Cost = -g.Sum() }).ToDictionaryAsync(x => x.LineId, x => x.Cost, ct);
        var facts = lines.Select(x =>
        {
            var cost = x.DeliveryQty is > 0 && x.DeliveryCost > 0
                ? Math.Round(x.DeliveryCost * x.Quantity / x.DeliveryQty.Value, 2, MidpointRounding.AwayFromZero)
                : posCosts.GetValueOrDefault(x.LineId);
            var costed = x.DeliveryQty is > 0 ? x.DeliveryCost > 0 : cost > 0;
            return new Fact(x.Id, x.Number, x.CustomerId, x.ItemId, x.Description, x.Quantity * x.UnitFactor, x.TaxableAmount, cost, costed);
        }).ToList();

        // Credit and debit notes posted in the period, against invoices of the same branch scope.
        var notes = await (from nl in db.CustomerNoteLines.AsNoTracking()
                           join n in db.CustomerNotes.AsNoTracking() on nl.NoteId equals n.Id
                           join i in invoices on n.SalesInvoiceId equals i.Id
                           where n.Status == NoteStatus.Posted && n.NoteDate >= @from && n.NoteDate <= to
                           join il in db.SalesInvoiceLines.AsNoTracking() on nl.SalesInvoiceLineId equals il.Id
                           select new { n.Kind, n.Reason, i.Id, i.Number, i.CustomerId, nl.ItemId, nl.Description, nl.Quantity, il.UnitFactor, nl.TaxableAmount, nl.CostValue,
                               Costed = il.DeliveryLineId != null || db.StockMovements.Any(m => m.CompanyId == actor.CompanyId && m.SourceType == PosService.CogsSource
                                                                                               && m.SourceId == i.Id && m.SourceLineId == il.Id && m.Value < 0) })
            .ToListAsync(ct);
        decimal creditRevenue = 0, returnedCost = 0;
        foreach (var n in notes)
        {
            var sign = n.Kind == NoteKind.CreditNote ? -1m : 1m;
            var returned = n.Kind == NoteKind.CreditNote && n.Reason == NoteReason.SalesReturn;
            if (n.Kind == NoteKind.CreditNote) creditRevenue += n.TaxableAmount;
            if (returned) returnedCost += n.CostValue;
            facts.Add(new Fact(n.Id, n.Number, n.CustomerId, n.ItemId, n.Description, returned ? -n.Quantity * n.UnitFactor : 0m, sign * n.TaxableAmount,
                returned ? -n.CostValue : 0m, n.Costed));
        }

        var itemIds = facts.Where(f => f.ItemId != null).Select(f => f.ItemId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        var custIds = facts.Select(f => f.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), ct);

        IEnumerable<IGrouping<string, Fact>> groups = groupBy switch
        {
            MarginGroupBy.Customer => facts.GroupBy(f => f.CustomerId.ToString()),
            MarginGroupBy.Invoice => facts.GroupBy(f => f.InvoiceId.ToString()),
            _ => facts.GroupBy(f => f.ItemId?.ToString() ?? "desc:" + f.Description.Trim().ToLowerInvariant()),
        };
        var rows = groups.Select(g =>
        {
            var first = g.First();
            var cust = customers.TryGetValue(first.CustomerId, out var cn) ? cn : (Code: "", Name: "");
            (string code, string name) = groupBy switch
            {
                MarginGroupBy.Customer => (cust.Code, cust.Name),
                MarginGroupBy.Invoice => (first.InvoiceNumber ?? "", cust.Name),
                _ => first.ItemId is { } iid && items.TryGetValue(iid, out var it) ? (it.Code, it.Name) : ("", first.Description),
            };
            var revenue = g.Sum(f => f.Revenue);
            var cost = g.Sum(f => f.Cost);
            var costedRevenue = g.Where(f => f.Costed).Sum(f => f.Revenue);
            return new MarginRow(g.Key, code, name, groupBy == MarginGroupBy.Item ? g.Sum(f => f.Quantity) : 0m, revenue, cost, revenue - cost,
                Percent(costedRevenue - cost, costedRevenue), revenue - costedRevenue, g.Count());
        }).OrderByDescending(r => r.Margin).ThenBy(r => r.Code).ToList();

        var totRevenue = facts.Sum(f => f.Revenue);
        var totCost = facts.Sum(f => f.Cost);
        var totCosted = facts.Where(f => f.Costed).Sum(f => f.Revenue);
        return new MarginReport(from, to, branchId, groupBy, rows, totRevenue, totCost, totRevenue - totCost, Percent(totCosted - totCost, totCosted),
            totRevenue - totCosted, creditRevenue, returnedCost);
    }

    /// <summary>Margin % on costed revenue only; null when there is none (a percentage of nothing would mislead).</summary>
    private static decimal? Percent(decimal margin, decimal revenue) =>
        revenue == 0 ? null : Math.Round(margin * 100m / revenue, 2, MidpointRounding.AwayFromZero);
}
