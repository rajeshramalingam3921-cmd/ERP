using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record SalesReturnRow(Guid NoteId, string? NoteNumber, DateOnly NoteDate, NoteStatus Status, Guid CustomerId, string CustomerCode, string CustomerName,
    Guid InvoiceId, string? InvoiceNumber, Guid? ItemId, string? ItemCode, string Description, decimal Quantity, decimal TaxableAmount, decimal TaxAmount,
    decimal TotalAmount, string? Reason, string? WarehouseCode, bool StockReturned);
public record SalesReturnGroup(Guid Id, string Code, string Name, int Notes, decimal Quantity, decimal TaxableAmount);
public record SalesReturnSummary(int Notes, int Posted, int Pending, decimal TaxableAmount, decimal TotalAmount);
/// <summary><see cref="Truncated"/>: more lines matched than are listed; the summary and groupings still cover all of them.</summary>
public record SalesReturnRegister(DateOnly From, DateOnly To, SalesReturnSummary Summary, IReadOnlyList<SalesReturnRow> Rows,
    IReadOnlyList<SalesReturnGroup> ByItem, IReadOnlyList<SalesReturnGroup> ByCustomer, bool Truncated);

/// <summary>
/// Customer returns register (5.8): sales returns are credit notes with reason Sales return. This lists their lines for a period —
/// posted ones (stock back in the named warehouse, ledger credited) and ones still in draft or waiting for approval; cancelled notes
/// are left out. Read-only; nothing here changes stock or the ledger.
/// </summary>
public class SalesReturnRegisterService(RajexDbContext db)
{
    private const int MaxRows = 2000;

    public async Task<SalesReturnRegister> GetAsync(Actor actor, DateOnly? from, DateOnly? to, Guid? customerId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end) throw new BusinessRuleException("report.range", "The start date is after the end date.");
        var br = actor.BranchScope;

        var q = from n in db.CustomerNotes.AsNoTracking()
                join l in db.CustomerNoteLines.AsNoTracking() on n.Id equals l.NoteId
                join cu in db.Customers.AsNoTracking() on n.CustomerId equals cu.Id
                join inv in db.SalesInvoices.AsNoTracking() on n.SalesInvoiceId equals inv.Id
                join it in db.Items.AsNoTracking() on l.ItemId equals it.Id into items
                from it in items.DefaultIfEmpty()
                join wh in db.Warehouses.AsNoTracking() on n.WarehouseId equals wh.Id into whs
                from wh in whs.DefaultIfEmpty()
                where n.CompanyId == actor.CompanyId && n.Kind == NoteKind.CreditNote && n.Reason == NoteReason.SalesReturn
                      && n.Status != NoteStatus.Cancelled && n.NoteDate >= start && n.NoteDate <= end
                      && (br == null || br.Contains(n.BranchId)) && (customerId == null || n.CustomerId == customerId)
                orderby n.NoteDate descending, n.Number, l.LineNo
                select new
                {
                    n.Id, n.Number, n.NoteDate, n.Status, n.CustomerId, CustomerCode = cu.Code, CustomerName = cu.Name, InvoiceId = inv.Id, InvoiceNumber = inv.Number,
                    l.ItemId, ItemCode = it == null ? null : it.Code, ItemName = it == null ? null : it.Name, l.Description, l.Quantity, l.TaxableAmount,
                    Tax = l.Cgst + l.Sgst + l.Igst, Reason = n.ReasonText, WarehouseCode = wh == null ? null : wh.Code,
                };
        var all = await q.ToListAsync(ct);

        var rows = all.Take(MaxRows).Select(r => new SalesReturnRow(r.Id, r.Number, r.NoteDate, r.Status, r.CustomerId, r.CustomerCode, r.CustomerName,
            r.InvoiceId, r.InvoiceNumber, r.ItemId, r.ItemCode, r.Description, r.Quantity, r.TaxableAmount, r.Tax, r.TaxableAmount + r.Tax, r.Reason,
            r.WarehouseCode, r.Status == NoteStatus.Posted && r.ItemId != null && r.WarehouseCode != null)).ToList();
        var notes = all.GroupBy(r => r.Id).Select(g => g.First()).ToList();
        var summary = new SalesReturnSummary(notes.Count, notes.Count(n => n.Status == NoteStatus.Posted), notes.Count(n => n.Status != NoteStatus.Posted),
            all.Sum(r => r.TaxableAmount), all.Sum(r => r.TaxableAmount + r.Tax));
        var byItem = all.Where(r => r.ItemId != null).GroupBy(r => r.ItemId!.Value)
            .Select(g => new SalesReturnGroup(g.Key, g.First().ItemCode!, g.First().ItemName!, g.Select(x => x.Id).Distinct().Count(), g.Sum(x => x.Quantity), g.Sum(x => x.TaxableAmount)))
            .OrderByDescending(g => g.TaxableAmount).ToList();
        var byCustomer = all.GroupBy(r => r.CustomerId)
            .Select(g => new SalesReturnGroup(g.Key, g.First().CustomerCode, g.First().CustomerName, g.Select(x => x.Id).Distinct().Count(), g.Sum(x => x.Quantity), g.Sum(x => x.TaxableAmount)))
            .OrderByDescending(g => g.TaxableAmount).ToList();
        return new SalesReturnRegister(start, end, summary, rows, byItem, byCustomer, all.Count > MaxRows);
    }
}
