using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Crm;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Overview;

public record QuotationRow(Guid Id, string? Number, string Customer, decimal Value, DateOnly? ValidUntil, QuotationStatus Status);
/// <summary>State: PartiallyDelivered or Open. Late when the expected delivery date has passed.</summary>
public record OpenOrderRow(Guid Id, string? Number, string Customer, decimal Value, DateOnly? ExpectedDeliveryDate, string State, bool Late);
public record DispatchBoard(int ToPick, int ToDispatch, int InTransit, int DeliveredInMonth);
/// <summary>The month's posted invoices: total with tax, what receipts and credit notes have settled, and the open part.</summary>
public record InvoiceStatus(int Invoices, decimal Invoiced, decimal Settled, decimal Open, decimal Overdue, int Paid, int PartlyPaid, int Unpaid);
public record ReturnsSummary(int Notes, decimal Value, int Posted, int Pending);
public record MarginPoint(string Month, decimal Revenue, decimal Margin, decimal? MarginPercent);
public record CustomerSales(Guid CustomerId, string Name, decimal Sales, decimal? SharePercent, decimal Previous);
public record SalesOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, bool CrmOn, IReadOnlyList<QuotationRow> Quotations, int OpenOrderCount,
    IReadOnlyList<OpenOrderRow> OpenOrders, DispatchBoard Dispatch, InvoiceStatus Invoices, ReturnsSummary Returns, IReadOnlyList<MarginPoint>? Margin,
    IReadOnlyList<CustomerSales> TopCustomers);

/// <summary>
/// The sales overview: the month's enquiry → quotation → order → dispatch → invoice values (before tax), open documents, the dispatch
/// board, how much of the month's invoicing has been settled, returns, margin and top customers. Enquiries are CRM leads.
/// </summary>
public class SalesOverviewService(RajexDbContext db, SalesMarginService margins)
{
    public async Task<SalesOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);
        var c = actor.CompanyId;
        var br = actor.BranchScope;
        var start = p.MonthStarts[0];

        var disabled = ModuleSwitches.Parse(await db.Companies.Where(x => x.Id == c).Select(x => x.DisabledModules).FirstAsync(ct));
        var crmOn = !disabled.Contains("CRM");
        Kpi enquiries;
        if (crmOn)
        {
            var since = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var until = new DateTimeOffset(p.To.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var leads = await db.Leads.AsNoTracking().Where(l => l.CompanyId == c && l.CreatedAt >= since && l.CreatedAt < until)
                .Select(l => new { l.CreatedAt, l.ExpectedValue }).ToListAsync(ct);
            enquiries = OverviewSupport.FromTrend("enquiries", "Sales enquiries", "inr",
                OverviewSupport.Monthly(p, leads.Select(l => (DateOnly.FromDateTime(l.CreatedAt.UtcDateTime), l.ExpectedValue))), "Expected value of CRM leads created");
        }
        else enquiries = new Kpi("enquiries", "Sales enquiries", null, null, "inr", [], "CRM is switched off");

        var quotes = await db.SalesQuotations.AsNoTracking().Where(q => q.CompanyId == c && q.QuoteDate >= start && q.QuoteDate <= p.To && (br == null || br.Contains(q.BranchId))
            && q.Status != QuotationStatus.Draft && q.Status != QuotationStatus.Cancelled).Select(q => new { q.QuoteDate, q.TaxableAmount }).ToListAsync(ct);
        var orders = await db.SalesOrders.AsNoTracking().Where(o => o.CompanyId == c && o.OrderDate >= start && o.OrderDate <= p.To && (br == null || br.Contains(o.BranchId))
            && (o.Status == SalesOrderStatus.Approved || o.Status == SalesOrderStatus.Closed)).Select(o => new { o.OrderDate, o.TaxableAmount }).ToListAsync(ct);
        var dispatched = await (from dl in db.DeliveryLines
                                join d in db.Deliveries on dl.DeliveryId equals d.Id
                                join sl in db.SalesOrderLines on dl.SalesOrderLineId equals sl.Id
                                where d.CompanyId == c && d.DeliveryDate >= start && d.DeliveryDate <= p.To && (br == null || br.Contains(d.BranchId))
                                      && (d.Status == DeliveryStatus.Dispatched || d.Status == DeliveryStatus.Delivered) && sl.Quantity != 0
                                select new { d.DeliveryDate, Value = dl.Quantity * sl.TaxableAmount / sl.Quantity }).ToListAsync(ct);
        var invoices = await db.SalesInvoices.AsNoTracking().Where(i => i.CompanyId == c && i.InvoiceDate >= start && i.InvoiceDate <= p.To && (br == null || br.Contains(i.BranchId))
            && i.Status == SalesInvoiceStatus.Posted).Select(i => new { i.Id, i.InvoiceDate, i.DueDate, i.CustomerId, i.TaxableAmount, i.TotalAmount }).ToListAsync(ct);

        var kpis = new List<Kpi>
        {
            enquiries,
            OverviewSupport.FromTrend("quotations", "Quotations", "inr", OverviewSupport.Monthly(p, quotes.Select(q => (q.QuoteDate, q.TaxableAmount))), "Sent, accepted or lost; before tax"),
            OverviewSupport.FromTrend("orders", "Sales orders", "inr", OverviewSupport.Monthly(p, orders.Select(o => (o.OrderDate, o.TaxableAmount))), "Approved orders, before tax"),
            OverviewSupport.FromTrend("dispatch", "Dispatch value", "inr", OverviewSupport.Monthly(p, dispatched.Select(d => (d.DeliveryDate, d.Value))), "Dispatched quantity at order rates"),
            OverviewSupport.FromTrend("invoices", "Invoice value", "inr", OverviewSupport.Monthly(p, invoices.Select(i => (i.InvoiceDate, i.TaxableAmount))), "Posted invoices, before tax"),
        };

        var recentQuotes = await db.SalesQuotations.AsNoTracking().Where(q => q.CompanyId == c && (br == null || br.Contains(q.BranchId)))
            .OrderByDescending(q => q.QuoteDate).ThenByDescending(q => q.CreatedAt).Take(5)
            .Select(q => new { q.Id, q.Number, q.CustomerId, q.TaxableAmount, q.ValidUntil, q.Status }).ToListAsync(ct);
        var open = await db.SalesOrders.AsNoTracking().Where(o => o.CompanyId == c && o.Status == SalesOrderStatus.Approved && (br == null || br.Contains(o.BranchId))
                && o.Lines.Any(l => l.ItemId != null && l.DeliveredQuantity < l.Quantity))
            .Select(o => new { o.Id, o.Number, o.CustomerId, o.TaxableAmount, o.ExpectedDeliveryDate, Partly = o.Lines.Any(l => l.DeliveredQuantity > 0) }).ToListAsync(ct);
        var topOpen = open.OrderByDescending(o => o.TaxableAmount).Take(5).ToList();

        var toPick = await db.PickLists.CountAsync(x => x.CompanyId == c && x.Status == PickListStatus.Open && (br == null || br.Contains(x.BranchId)), ct);
        var toDispatch = await db.Deliveries.CountAsync(d => d.CompanyId == c && d.Status == DeliveryStatus.Draft && (br == null || br.Contains(d.BranchId)), ct);
        var inTransit = await db.Deliveries.CountAsync(d => d.CompanyId == c && d.Status == DeliveryStatus.Dispatched && (br == null || br.Contains(d.BranchId)), ct);
        var delivered = await db.Deliveries.CountAsync(d => d.CompanyId == c && d.Status == DeliveryStatus.Delivered && d.DeliveredOn >= p.From && d.DeliveredOn <= p.To
            && (br == null || br.Contains(d.BranchId)), ct);

        // Settlement of the month's invoices by posted receipts and posted credit notes.
        var monthInvoices = invoices.Where(i => i.InvoiceDate >= p.From).ToList();
        var ids = monthInvoices.Select(i => i.Id).ToList();
        var received = await (from a in db.ReceiptAllocations join r in db.CustomerReceipts on a.ReceiptId equals r.Id
                              where ids.Contains(a.SalesInvoiceId) && r.Status == CustomerReceiptStatus.Posted
                              group a by a.SalesInvoiceId into g select new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var credited = await db.CustomerNotes.Where(n => ids.Contains(n.SalesInvoiceId) && n.Kind == NoteKind.CreditNote && n.Status == NoteStatus.Posted)
            .GroupBy(n => n.SalesInvoiceId).Select(g => new { g.Key, Amount = g.Sum(x => x.TotalAmount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var settle = monthInvoices.Select(i => new { i, Settled = Math.Min(i.TotalAmount, received.GetValueOrDefault(i.Id) + credited.GetValueOrDefault(i.Id)) }).ToList();
        var status = new InvoiceStatus(settle.Count, settle.Sum(x => x.i.TotalAmount), settle.Sum(x => x.Settled), settle.Sum(x => x.i.TotalAmount - x.Settled),
            settle.Where(x => x.i.DueDate < today).Sum(x => x.i.TotalAmount - x.Settled),
            settle.Count(x => x.Settled >= x.i.TotalAmount), settle.Count(x => x.Settled > 0 && x.Settled < x.i.TotalAmount), settle.Count(x => x.Settled <= 0));

        var returns = await db.CustomerNotes.AsNoTracking().Where(n => n.CompanyId == c && n.Kind == NoteKind.CreditNote && n.Reason == NoteReason.SalesReturn
                && n.NoteDate >= p.From && n.NoteDate <= p.To && n.Status != NoteStatus.Cancelled && (br == null || br.Contains(n.BranchId)))
            .Select(n => new { n.Status, n.TotalAmount }).ToListAsync(ct);

        List<MarginPoint>? margin = null;
        if (actor.Has(Permissions.ReportsView) && actor.Has(Permissions.InventoryView))
        {
            margin = [];
            for (var i = 0; i < p.MonthStarts.Count; i++)
            {
                var m = p.MonthStarts[i];
                var r = await margins.MarginAsync(actor, m, OverviewSupport.End(m), null, MarginGroupBy.Customer, ct);
                margin.Add(new MarginPoint(p.Months[i], r.Revenue, r.Margin, r.MarginPercent));
            }
        }

        // Top customers by the month's net sales (posted invoices before tax), with the month before for comparison.
        var monthTotal = monthInvoices.Sum(i => i.TaxableAmount);
        var prevByCustomer = invoices.Where(i => i.InvoiceDate >= p.PreviousFrom && i.InvoiceDate <= p.PreviousTo)
            .GroupBy(i => i.CustomerId).ToDictionary(g => g.Key, g => g.Sum(i => i.TaxableAmount));
        var top = monthInvoices.GroupBy(i => i.CustomerId).Select(g => new { g.Key, Sales = g.Sum(i => i.TaxableAmount) })
            .OrderByDescending(x => x.Sales).Take(5).ToList();

        var customerIds = recentQuotes.Select(q => q.CustomerId).Concat(topOpen.Select(o => o.CustomerId)).Concat(top.Select(t => t.Key)).Distinct().ToList();
        var names = await db.Customers.AsNoTracking().Where(x => customerIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        return new SalesOverview(p, kpis, crmOn,
            recentQuotes.Select(q => new QuotationRow(q.Id, q.Number, names.GetValueOrDefault(q.CustomerId, ""), q.TaxableAmount, q.ValidUntil, q.Status)).ToList(),
            open.Count,
            topOpen.Select(o => new OpenOrderRow(o.Id, o.Number, names.GetValueOrDefault(o.CustomerId, ""), o.TaxableAmount, o.ExpectedDeliveryDate,
                o.Partly ? "PartiallyDelivered" : "Open", o.ExpectedDeliveryDate < today)).ToList(),
            new DispatchBoard(toPick, toDispatch, inTransit, delivered), status,
            new ReturnsSummary(returns.Count, returns.Sum(r => r.TotalAmount), returns.Count(r => r.Status == NoteStatus.Posted), returns.Count(r => r.Status != NoteStatus.Posted)),
            margin,
            top.Select(t => new CustomerSales(t.Key, names.GetValueOrDefault(t.Key, ""), t.Sales, OverviewSupport.Percent(t.Sales, monthTotal), prevByCustomer.GetValueOrDefault(t.Key))).ToList());
    }
}
