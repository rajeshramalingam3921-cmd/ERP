using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record CustomerAgingRow(Guid CustomerId, string Code, string Name, decimal? CreditLimit, decimal NotDue, decimal Days1To30, decimal Days31To60,
    decimal Days61To90, decimal Over90, decimal OpenInvoices, decimal LedgerBalance, decimal Unapplied);
public record CustomerAging(DateOnly AsOf, IReadOnlyList<CustomerAgingRow> Rows, decimal TotalNotDue, decimal TotalDays1To30, decimal TotalDays31To60,
    decimal TotalDays61To90, decimal TotalOver90, decimal TotalOpenInvoices, decimal TotalLedgerBalance, decimal TotalUnapplied,
    decimal ControlAccountBalance, bool IsReconciled);

public record CustomerLedgerEntry(Guid JournalId, string? Number, DateOnly Date, string Narration, string? Description, string SourceType, Guid? SourceId,
    decimal Debit, decimal Credit, decimal Balance);
public record CustomerLedger(Guid CustomerId, string Code, string Name, DateOnly From, DateOnly To, decimal OpeningBalance,
    IReadOnlyList<CustomerLedgerEntry> Entries, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance);

public record SalesRegisterRow(string DocumentType, Guid Id, string? Number, DateOnly Date, Guid BranchId, string BranchName, Guid CustomerId,
    string CustomerName, string? CustomerGstin, Guid? SalespersonId, string? SalespersonName, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst,
    decimal TotalAmount);
public record SalesRegisterGroup(Guid? Key, [property: ServerText] string Name, int Documents, decimal TaxableAmount, decimal TaxAmount, decimal TotalAmount);
public record SalesRegister(DateOnly From, DateOnly To, string GroupBy, IReadOnlyList<SalesRegisterRow> Rows, IReadOnlyList<SalesRegisterGroup> Groups,
    decimal TotalTaxable, decimal TotalCgst, decimal TotalSgst, decimal TotalIgst, decimal TotalAmount);

public record PendingOrderRow(Guid SalesOrderId, string? OrderNumber, DateOnly OrderDate, DateOnly? ExpectedDeliveryDate, SalesOrderStatus Status,
    string CustomerName, int LineNo, string Description, string Uom, decimal OrderedQuantity, decimal DeliveredQuantity, decimal InvoicedQuantity,
    decimal PendingDelivery, decimal DeliveredNotInvoiced, decimal PendingDeliveryValue, decimal PendingInvoiceValue);
public record PendingOrders(IReadOnlyList<PendingOrderRow> Rows, decimal TotalPendingDeliveryValue, decimal TotalPendingInvoiceValue);

/// <summary>Receivables and sales reports. Ledger figures come from posted journal lines, so they reconcile to the GL.</summary>
public class SalesReportService(RajexDbContext db)
{
    private sealed class Row
    {
        public Guid JournalId { get; init; }
        public string? Number { get; init; }
        public DateOnly Date { get; init; }
        public string Narration { get; init; } = "";
        public string? Description { get; init; }
        public string SourceType { get; init; } = "";
        public Guid? SourceId { get; init; }
        public int LineNo { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public PartyType? PartyType { get; init; }
        public Guid? PartyId { get; init; }
        public decimal Debit { get; init; }
        public decimal Credit { get; init; }
    }

    private IQueryable<Row> Receivables(Actor actor)
    {
        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status));
        if (actor.BranchScope is { } scope) journals = journals.Where(j => scope.Contains(j.BranchId));
        return from l in db.JournalLines
               join j in journals on l.JournalId equals j.Id
               join a in db.Accounts on l.AccountId equals a.Id
               where a.Subtype == AccountSubtype.Receivable
               select new Row
               {
                   JournalId = j.Id, Number = j.Number, Date = j.JournalDate, Narration = j.Narration, Description = l.Description, SourceType = j.SourceType,
                   SourceId = j.SourceId, LineNo = l.LineNo, CreatedAt = j.CreatedAt, PartyType = l.PartyType, PartyId = l.PartyId, Debit = l.Debit, Credit = l.Credit,
               };
    }

    /// <summary>Open invoice balances by due-date bucket; "unapplied" is the ledger balance not explained by open invoices (advances, opening balances).</summary>
    public async Task<CustomerAging> CustomerAgingAsync(Actor actor, DateOnly asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var rec = Receivables(actor).Where(r => r.Date <= asOf);
        var control = await rec.SumAsync(r => r.Debit - r.Credit, ct);
        var byCustomer = await rec.Where(r => r.PartyType == PartyType.Customer).GroupBy(r => r.PartyId!.Value)
            .Select(g => new { Id = g.Key, Balance = g.Sum(r => r.Debit - r.Credit) }).ToDictionaryAsync(x => x.Id, x => x.Balance, ct);

        var invQ = db.SalesInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SalesInvoiceStatus.Posted && i.InvoiceDate <= asOf);
        if (actor.BranchScope is { } scope) invQ = invQ.Where(i => scope.Contains(i.BranchId));
        var invoices = await invQ.Select(i => new
        {
            i.CustomerId, i.DueDate, i.TotalAmount,
            Received = db.ReceiptAllocations.Where(a => a.SalesInvoiceId == i.Id &&
                db.CustomerReceipts.Any(r => r.Id == a.ReceiptId && r.Status == CustomerReceiptStatus.Posted && r.ReceiptDate <= asOf)).Sum(a => (decimal?)a.Amount) ?? 0m,
            Credited = db.CustomerNotes.Where(n => n.SalesInvoiceId == i.Id && n.Status == NoteStatus.Posted && n.Kind == NoteKind.CreditNote && n.NoteDate <= asOf)
                .Sum(n => (decimal?)n.TotalAmount) ?? 0m,
            Debited = db.CustomerNotes.Where(n => n.SalesInvoiceId == i.Id && n.Status == NoteStatus.Posted && n.Kind == NoteKind.DebitNote && n.NoteDate <= asOf)
                .Sum(n => (decimal?)n.TotalAmount) ?? 0m,
        }).ToListAsync(ct);

        var ids = byCustomer.Keys.Union(invoices.Select(i => i.CustomerId)).ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var rows = new List<CustomerAgingRow>();
        foreach (var id in ids)
        {
            decimal nd = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0;
            foreach (var i in invoices.Where(i => i.CustomerId == id))
            {
                var open = i.TotalAmount + i.Debited - i.Credited - i.Received;
                if (open <= 0) continue;
                var overdue = asOf.DayNumber - i.DueDate.DayNumber;
                if (overdue <= 0) nd += open; else if (overdue <= 30) b1 += open; else if (overdue <= 60) b2 += open; else if (overdue <= 90) b3 += open; else b4 += open;
            }
            var openTotal = nd + b1 + b2 + b3 + b4;
            var ledger = byCustomer.GetValueOrDefault(id);
            if (openTotal == 0 && ledger == 0) continue;
            var c = customers[id];
            rows.Add(new CustomerAgingRow(id, c.Code, c.Name, c.CreditLimit, nd, b1, b2, b3, b4, openTotal, ledger, ledger - openTotal));
        }
        rows = rows.OrderBy(r => r.Name).ToList();
        var totalLedger = rows.Sum(r => r.LedgerBalance);
        return new CustomerAging(asOf, rows, rows.Sum(r => r.NotDue), rows.Sum(r => r.Days1To30), rows.Sum(r => r.Days31To60), rows.Sum(r => r.Days61To90),
            rows.Sum(r => r.Over90), rows.Sum(r => r.OpenInvoices), totalLedger, rows.Sum(r => r.Unapplied), control, control == totalLedger);
    }

    /// <summary>Customer statement: balances are debit-positive (amount the customer owes).</summary>
    public async Task<CustomerLedger> CustomerLedgerAsync(Actor actor, Guid customerId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Customer not found.");
        var rows = Receivables(actor).Where(r => r.PartyType == PartyType.Customer && r.PartyId == customerId);
        var opening = await rows.Where(r => r.Date < from).SumAsync(r => r.Debit - r.Credit, ct);
        var lines = await rows.Where(r => r.Date >= from && r.Date <= to).OrderBy(r => r.Date).ThenBy(r => r.CreatedAt).ThenBy(r => r.LineNo).ToListAsync(ct);
        var bal = opening;
        var entries = lines.Select(r =>
        {
            bal += r.Debit - r.Credit;
            return new CustomerLedgerEntry(r.JournalId, r.Number, r.Date, r.Narration, r.Description, r.SourceType, r.SourceId, r.Debit, r.Credit, bal);
        }).ToList();
        return new CustomerLedger(c.Id, c.Code, c.Name, from, to, opening, entries, lines.Sum(l => l.Debit), lines.Sum(l => l.Credit), bal);
    }

    /// <summary>Posted invoices plus debit notes minus credit notes in the period, grouped by salesperson, branch or customer.</summary>
    public async Task<SalesRegister> SalesRegisterAsync(Actor actor, DateOnly from, DateOnly to, string? groupBy, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var group = (groupBy ?? "salesperson").ToLowerInvariant();
        if (group is not ("salesperson" or "branch" or "customer")) throw new BusinessRuleException("report.group", "Group by salesperson, branch or customer.");
        var invQ = db.SalesInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SalesInvoiceStatus.Posted && i.InvoiceDate >= from && i.InvoiceDate <= to);
        var noteQ = db.CustomerNotes.AsNoTracking().Where(n => n.CompanyId == actor.CompanyId && n.Status == NoteStatus.Posted && n.NoteDate >= from && n.NoteDate <= to);
        if (actor.BranchScope is { } scope) { invQ = invQ.Where(i => scope.Contains(i.BranchId)); noteQ = noteQ.Where(n => scope.Contains(n.BranchId)); }
        var invs = await invQ.Select(i => new { i.Id, i.Number, Date = i.InvoiceDate, i.BranchId, i.CustomerId, i.SalespersonId, i.TaxableAmount, i.Cgst, i.Sgst, i.Igst, i.TotalAmount })
            .ToListAsync(ct);
        var notes = await (from n in noteQ
                           join i in db.SalesInvoices on n.SalesInvoiceId equals i.Id
                           select new { n.Id, n.Number, n.Kind, Date = n.NoteDate, n.BranchId, n.CustomerId, i.SalespersonId, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst, n.TotalAmount })
            .ToListAsync(ct);

        var custIds = invs.Select(i => i.CustomerId).Concat(notes.Select(n => n.CustomerId)).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var branches = await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var people = await db.Salespersons.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        SalesRegisterRow Make(string type, Guid id, string? number, DateOnly date, Guid branch, Guid customer, Guid? sp, decimal sign, decimal tx, decimal c, decimal s, decimal ig, decimal tot) =>
            new(type, id, number, date, branch, branches.GetValueOrDefault(branch, ""), customer, customers[customer].Name, customers[customer].Gstin, sp,
                sp is { } p ? people.GetValueOrDefault(p) : null, sign * tx, sign * c, sign * s, sign * ig, sign * tot);
        var rows = invs.Select(i => Make("Invoice", i.Id, i.Number, i.Date, i.BranchId, i.CustomerId, i.SalespersonId, 1, i.TaxableAmount, i.Cgst, i.Sgst, i.Igst, i.TotalAmount))
            .Concat(notes.Select(n => Make(n.Kind == NoteKind.CreditNote ? "CreditNote" : "DebitNote", n.Id, n.Number, n.Date, n.BranchId, n.CustomerId, n.SalespersonId,
                n.Kind == NoteKind.CreditNote ? -1 : 1, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst, n.TotalAmount)))
            .OrderBy(r => r.Date).ThenBy(r => r.Number).ToList();

        var groups = rows.GroupBy(r => group switch { "branch" => (Guid?)r.BranchId, "customer" => r.CustomerId, _ => r.SalespersonId })
            .Select(g => new SalesRegisterGroup(g.Key,
                group switch { "branch" => g.First().BranchName, "customer" => g.First().CustomerName, _ => g.First().SalespersonName ?? "(no salesperson)" },
                g.Count(), g.Sum(r => r.TaxableAmount), g.Sum(r => r.Cgst + r.Sgst + r.Igst), g.Sum(r => r.TotalAmount)))
            .OrderByDescending(g => g.TotalAmount).ToList();
        return new SalesRegister(from, to, group, rows, groups, rows.Sum(r => r.TaxableAmount), rows.Sum(r => r.Cgst), rows.Sum(r => r.Sgst), rows.Sum(r => r.Igst),
            rows.Sum(r => r.TotalAmount));
    }

    /// <summary>Order backlog: quantities still to deliver and to invoice, valued at the order's tax-inclusive line price.</summary>
    public async Task<PendingOrders> PendingOrdersAsync(Actor actor, Guid? customerId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.SalesOrders.AsNoTracking().Where(o => o.CompanyId == actor.CompanyId && (o.Status == SalesOrderStatus.Approved || o.Status == SalesOrderStatus.Closed));
        if (actor.BranchScope is { } scope) q = q.Where(o => scope.Contains(o.BranchId));
        if (customerId is { } cid) q = q.Where(o => o.CustomerId == cid);
        var data = await (from o in q
                          join l in db.SalesOrderLines on o.Id equals l.SalesOrderId
                          join c in db.Customers on o.CustomerId equals c.Id
                          where (o.Status == SalesOrderStatus.Approved && l.InvoicedQuantity < l.Quantity) || l.InvoicedQuantity < l.DeliveredQuantity
                          orderby o.OrderDate, o.Number, l.LineNo
                          select new { o.Id, o.Number, o.OrderDate, o.ExpectedDeliveryDate, o.Status, Customer = c.Name, l.LineNo, l.Description, l.Uom, l.Quantity,
                              l.DeliveredQuantity, l.InvoicedQuantity, Total = l.TaxableAmount + l.Cgst + l.Sgst + l.Igst }).ToListAsync(ct);
        var rows = data.Select(d =>
        {
            var unit = d.Total / d.Quantity;
            var pendingDelivery = d.Status == SalesOrderStatus.Approved ? d.Quantity - d.DeliveredQuantity : 0;
            var pendingInvoice = (d.Status == SalesOrderStatus.Approved ? d.Quantity : d.DeliveredQuantity) - d.InvoicedQuantity;
            return new PendingOrderRow(d.Id, d.Number, d.OrderDate, d.ExpectedDeliveryDate, d.Status, d.Customer, d.LineNo, d.Description, d.Uom, d.Quantity,
                d.DeliveredQuantity, d.InvoicedQuantity, pendingDelivery, Math.Max(0, d.DeliveredQuantity - d.InvoicedQuantity),
                PurchaseRules.Money(unit * pendingDelivery), PurchaseRules.Money(unit * Math.Max(0, pendingInvoice)));
        }).ToList();
        return new PendingOrders(rows, rows.Sum(r => r.PendingDeliveryValue), rows.Sum(r => r.PendingInvoiceValue));
    }
}
