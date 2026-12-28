using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record SupplierAgingRow(Guid SupplierId, string Code, string Name, decimal NotDue, decimal Days1To30, decimal Days31To60, decimal Days61To90,
    decimal Over90, decimal OpenInvoices, decimal LedgerBalance, decimal Unallocated);
public record SupplierAging(DateOnly AsOf, IReadOnlyList<SupplierAgingRow> Rows, decimal TotalNotDue, decimal TotalDays1To30, decimal TotalDays31To60,
    decimal TotalDays61To90, decimal TotalOver90, decimal TotalOpenInvoices, decimal TotalLedgerBalance, decimal TotalUnallocated,
    decimal ControlAccountBalance, bool IsReconciled);

public record SupplierLedgerEntry(Guid JournalId, string? Number, DateOnly Date, string Narration, string? Description, string SourceType, Guid? SourceId,
    decimal Debit, decimal Credit, decimal Balance);
public record SupplierLedger(Guid SupplierId, string Code, string Name, DateOnly From, DateOnly To, decimal OpeningBalance,
    IReadOnlyList<SupplierLedgerEntry> Entries, decimal TotalDebit, decimal TotalCredit, decimal ClosingBalance);

public record PoVarianceRow(Guid PurchaseOrderId, string? PoNumber, DateOnly OrderDate, PurchaseOrderStatus Status, string SupplierName, int LineNo,
    string Description, string Uom, decimal OrderedQuantity, decimal ReceivedQuantity, decimal InvoicedQuantity, decimal PoRate,
    decimal ReceivedValue, decimal InvoicedValue, decimal ClearedValue, decimal PriceVariance, decimal PendingReceipt, decimal PendingInvoice);
public record PoVariance(DateOnly From, DateOnly To, IReadOnlyList<PoVarianceRow> Rows, decimal TotalPriceVariance);

public record GrniRow(Guid GoodsReceiptId, string? GrnNumber, DateOnly ReceiptDate, string SupplierName, string? PoNumber, int LineNo, string Description,
    decimal UninvoicedQuantity, decimal UninvoicedAmount, int AgeDays);
public record GrniReport(DateOnly AsOf, IReadOnlyList<GrniRow> Rows, decimal TotalUninvoiced, decimal LedgerBalance, decimal Difference);

public record SupplierScoreRow(Guid SupplierId, string Code, string Name, int Orders, decimal OrderedValue, int Receipts, int ReceiptsWithDueDate,
    int OnTimeReceipts, decimal? OnTimePercent, decimal? AverageLeadDays, decimal ReceivedValue, decimal ReturnedValue, decimal? ReturnPercent,
    int IssueNotes, decimal? Score, string Grade);
public record SupplierScorecard(DateOnly From, DateOnly To, IReadOnlyList<SupplierScoreRow> Rows, string Method);

public record PurchaseRegisterRow(string DocumentType, Guid Id, string? Number, string? SupplierBillNumber, DateOnly Date, Guid BranchId, string BranchName,
    Guid SupplierId, string SupplierName, string? SupplierGstin, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst, decimal TdsAmount,
    decimal TotalAmount, decimal NetPayable);
public record PurchaseRegisterGroup(Guid? Key, string Name, int Documents, decimal TaxableAmount, decimal TaxAmount, decimal TdsAmount, decimal TotalAmount,
    decimal NetPayable);
public record PurchaseRegister(DateOnly From, DateOnly To, string GroupBy, IReadOnlyList<PurchaseRegisterRow> Rows, IReadOnlyList<PurchaseRegisterGroup> Groups,
    decimal TotalTaxable, decimal TotalCgst, decimal TotalSgst, decimal TotalIgst, decimal TotalTds, decimal TotalAmount, decimal TotalNetPayable);

/// <summary>Payables and purchasing reports. Ledger figures come from posted journal lines, so they reconcile to the GL.</summary>
public class PurchaseReportService(RajexDbContext db)
{
    private IQueryable<LedgerRow> LedgerRows(Actor actor)
    {
        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status));
        if (actor.BranchScope is { } scope) journals = journals.Where(j => scope.Contains(j.BranchId));
        return from l in db.JournalLines
               join j in journals on l.JournalId equals j.Id
               join a in db.Accounts on l.AccountId equals a.Id
               select new LedgerRow
               {
                   JournalId = j.Id, Number = j.Number, Date = j.JournalDate, Narration = j.Narration, Description = l.Description, SourceType = j.SourceType,
                   SourceId = j.SourceId, LineNo = l.LineNo, CreatedAt = j.CreatedAt, AccountSubtype = a.Subtype, PartyType = l.PartyType, PartyId = l.PartyId,
                   Debit = l.Debit, Credit = l.Credit,
               };
    }

    private sealed class LedgerRow
    {
        public Guid JournalId { get; set; }
        public string? Number { get; set; }
        public DateOnly Date { get; set; }
        public string Narration { get; set; } = "";
        public string? Description { get; set; }
        public string SourceType { get; set; } = "";
        public Guid? SourceId { get; set; }
        public int LineNo { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
        public AccountSubtype AccountSubtype { get; set; }
        public PartyType? PartyType { get; set; }
        public Guid? PartyId { get; set; }
        public decimal Debit { get; set; }
        public decimal Credit { get; set; }
    }

    public async Task<SupplierAging> SupplierAgingAsync(Actor actor, DateOnly asOf, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var payables = LedgerRows(actor).Where(r => r.AccountSubtype == AccountSubtype.Payable && r.Date <= asOf);
        var control = await payables.SumAsync(r => r.Credit - r.Debit, ct);
        var bySupplier = await payables.Where(r => r.PartyType == PartyType.Supplier)
            .GroupBy(r => r.PartyId!.Value).Select(g => new { Id = g.Key, Balance = g.Sum(r => r.Credit - r.Debit) }).ToDictionaryAsync(x => x.Id, x => x.Balance, ct);

        var invQ = db.SupplierInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.Status == SupplierInvoiceStatus.Posted && i.PostingDate <= asOf);
        if (actor.BranchScope is { } scope) invQ = invQ.Where(i => scope.Contains(i.BranchId));
        var invoices = await invQ.Select(i => new
        {
            i.SupplierId, i.DueDate, Payable = i.TotalAmount - i.TdsAmount,
            Paid = (db.PaymentAllocations.Where(a => a.SupplierInvoiceId == i.Id &&
                db.SupplierPayments.Any(p => p.Id == a.PaymentId && p.Status == PaymentStatus.Posted && p.PaymentDate <= asOf)).Sum(a => (decimal?)a.Amount) ?? 0m)
                + (db.SupplierDebitNotes.Where(n => n.SupplierInvoiceId == i.Id && n.Status == DebitNoteStatus.Posted && n.NoteDate <= asOf)
                    .Sum(n => (decimal?)(n.TotalAmount - n.TdsAmount)) ?? 0m)
                + (db.SupplierAdvanceAdjustments.Where(a => a.SupplierInvoiceId == i.Id && a.Status == AdvanceAdjustmentStatus.Active && a.AdjustmentDate <= asOf)
                    .Sum(a => (decimal?)a.Amount) ?? 0m),
        }).ToListAsync(ct);

        var supplierIds = bySupplier.Keys.Union(invoices.Select(i => i.SupplierId)).ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var rows = new List<SupplierAgingRow>();
        foreach (var id in supplierIds)
        {
            decimal nd = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0;
            foreach (var i in invoices.Where(i => i.SupplierId == id))
            {
                var open = i.Payable - i.Paid;
                if (open <= 0) continue;
                var overdue = asOf.DayNumber - i.DueDate.DayNumber;
                if (overdue <= 0) nd += open; else if (overdue <= 30) b1 += open; else if (overdue <= 60) b2 += open; else if (overdue <= 90) b3 += open; else b4 += open;
            }
            var openTotal = nd + b1 + b2 + b3 + b4;
            var ledger = bySupplier.GetValueOrDefault(id);
            if (openTotal == 0 && ledger == 0) continue;
            var s = suppliers[id];
            rows.Add(new SupplierAgingRow(id, s.Code, s.Name, nd, b1, b2, b3, b4, openTotal, ledger, ledger - openTotal));
        }
        rows = rows.OrderBy(r => r.Name).ToList();
        var totalLedger = rows.Sum(r => r.LedgerBalance);
        return new SupplierAging(asOf, rows, rows.Sum(r => r.NotDue), rows.Sum(r => r.Days1To30), rows.Sum(r => r.Days31To60), rows.Sum(r => r.Days61To90),
            rows.Sum(r => r.Over90), rows.Sum(r => r.OpenInvoices), totalLedger, rows.Sum(r => r.Unallocated), control, control == totalLedger);
    }

    /// <summary>Supplier statement: balances are credit-positive (amount owed to the supplier).</summary>
    public async Task<SupplierLedger> SupplierLedgerAsync(Actor actor, Guid supplierId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var s = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == supplierId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Supplier not found.");
        var rows = LedgerRows(actor).Where(r => r.PartyType == PartyType.Supplier && r.PartyId == supplierId && r.AccountSubtype == AccountSubtype.Payable);
        var opening = await rows.Where(r => r.Date < from).SumAsync(r => r.Credit - r.Debit, ct);
        var lines = await rows.Where(r => r.Date >= from && r.Date <= to).OrderBy(r => r.Date).ThenBy(r => r.CreatedAt).ThenBy(r => r.LineNo).ToListAsync(ct);
        var bal = opening;
        var entries = lines.Select(r =>
        {
            bal += r.Credit - r.Debit;
            return new SupplierLedgerEntry(r.JournalId, r.Number, r.Date, r.Narration, r.Description, r.SourceType, r.SourceId, r.Debit, r.Credit, bal);
        }).ToList();
        return new SupplierLedger(s.Id, s.Code, s.Name, from, to, opening, entries, lines.Sum(l => l.Debit), lines.Sum(l => l.Credit), bal);
    }

    /// <summary>Ordered vs received vs invoiced per PO line, with price variance (invoiced value minus GRNI cleared at PO rate).</summary>
    public async Task<PoVariance> PoVarianceAsync(Actor actor, DateOnly from, DateOnly to, Guid? supplierId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var poQ = db.PurchaseOrders.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId && p.OrderDate >= from && p.OrderDate <= to &&
            (p.Status == PurchaseOrderStatus.Approved || p.Status == PurchaseOrderStatus.Closed));
        if (actor.BranchScope is { } scope) poQ = poQ.Where(p => scope.Contains(p.BranchId));
        if (supplierId is { } sid) poQ = poQ.Where(p => p.SupplierId == sid);
        var data = await (from p in poQ
                          join l in db.PurchaseOrderLines on p.Id equals l.PurchaseOrderId
                          join s in db.Suppliers on p.SupplierId equals s.Id
                          select new
                          {
                              p.Id, p.Number, p.OrderDate, p.Status, Supplier = s.Name, l.LineNo, l.Description, l.Uom, l.Quantity, l.ReceivedQuantity,
                              l.InvoicedQuantity, l.Rate,
                              Received = db.GoodsReceiptLines.Where(g => g.PurchaseOrderLineId == l.Id &&
                                  db.GoodsReceipts.Any(r => r.Id == g.GoodsReceiptId && r.Status == ReceiptStatus.Posted)).Sum(g => (decimal?)g.Amount) ?? 0m,
                              Invoiced = db.SupplierInvoiceLines.Where(i => i.PurchaseOrderLineId == l.Id &&
                                  db.SupplierInvoices.Any(v => v.Id == i.SupplierInvoiceId && v.Status == SupplierInvoiceStatus.Posted)).Sum(i => (decimal?)i.TaxableAmount) ?? 0m,
                              Cleared = db.SupplierInvoiceLines.Where(i => i.PurchaseOrderLineId == l.Id &&
                                  db.SupplierInvoices.Any(v => v.Id == i.SupplierInvoiceId && v.Status == SupplierInvoiceStatus.Posted)).Sum(i => (decimal?)i.ClearedAmount) ?? 0m,
                          }).ToListAsync(ct);
        var rows = data.OrderBy(d => d.OrderDate).ThenBy(d => d.Number).ThenBy(d => d.LineNo)
            .Select(d => new PoVarianceRow(d.Id, d.Number, d.OrderDate, d.Status, d.Supplier, d.LineNo, d.Description, d.Uom, d.Quantity, d.ReceivedQuantity,
                d.InvoicedQuantity, d.Rate, d.Received, d.Invoiced, d.Cleared, d.Invoiced - d.Cleared,
                d.Status == PurchaseOrderStatus.Closed ? 0 : d.Quantity - d.ReceivedQuantity, d.ReceivedQuantity - d.InvoicedQuantity)).ToList();
        return new PoVariance(from, to, rows, rows.Sum(r => r.PriceVariance));
    }

    /// <summary>Goods received but not yet invoiced, reconciled to the GRNI clearing ledger.</summary>
    public async Task<GrniReport> GrniAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var gQ = db.GoodsReceipts.AsNoTracking().Where(g => g.CompanyId == actor.CompanyId && g.Status == ReceiptStatus.Posted);
        if (actor.BranchScope is { } scope) gQ = gQ.Where(g => scope.Contains(g.BranchId));
        var data = await (from g in gQ
                          join l in db.GoodsReceiptLines on g.Id equals l.GoodsReceiptId
                          join pl in db.PurchaseOrderLines on l.PurchaseOrderLineId equals pl.Id
                          join p in db.PurchaseOrders on g.PurchaseOrderId equals p.Id
                          join s in db.Suppliers on g.SupplierId equals s.Id
                          where l.Amount - l.InvoicedAmount != 0
                          select new { g.Id, g.Number, g.ReceiptDate, Supplier = s.Name, Po = p.Number, l.LineNo, pl.Description,
                              Qty = l.Quantity - l.InvoicedQuantity, Amount = l.Amount - l.InvoicedAmount }).ToListAsync(ct);
        var rows = data.OrderBy(d => d.ReceiptDate).ThenBy(d => d.Number).ThenBy(d => d.LineNo)
            .Select(d => new GrniRow(d.Id, d.Number, d.ReceiptDate, d.Supplier, d.Po, d.LineNo, d.Description, d.Qty, d.Amount, today.DayNumber - d.ReceiptDate.DayNumber)).ToList();
        var ledger = await LedgerRows(actor).Where(r => r.AccountSubtype == AccountSubtype.GrniClearing).SumAsync(r => r.Credit - r.Debit, ct);
        var total = rows.Sum(r => r.UninvoicedAmount);
        return new GrniReport(today, rows, total, ledger, ledger - total);
    }

    public const string ScorecardMethod =
        "Score = 50% on-time delivery (receipts on or before the PO expected date) + 30% of (100% − returned value ÷ received value) + " +
        "20% of (100% − price/shortage debit notes ÷ receipts). Receipts without an expected date count for lead time but not for on-time delivery. " +
        "A supplier needs at least one posted receipt in the period to be scored. Grades: A ≥ 90, B ≥ 75, C ≥ 60, otherwise D.";

    /// <summary>
    /// Supplier evaluation from posted documents in the period: orders placed, goods receipts against their orders' expected dates,
    /// purchase returns and price/shortage debit notes. Nothing is entered by hand, so the score can be traced to documents.
    /// </summary>
    public async Task<SupplierScorecard> SupplierScorecardAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var scope = actor.BranchScope;

        var poQ = db.PurchaseOrders.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId && p.OrderDate >= from && p.OrderDate <= to
            && (p.Status == PurchaseOrderStatus.Approved || p.Status == PurchaseOrderStatus.Closed));
        if (scope is not null) poQ = poQ.Where(p => scope.Contains(p.BranchId));
        var orders = await poQ.GroupBy(p => p.SupplierId).Select(g => new { g.Key, Count = g.Count(), Value = g.Sum(p => p.TaxableAmount) })
            .ToDictionaryAsync(x => x.Key, ct);

        var grQ = db.GoodsReceipts.AsNoTracking().Where(g => g.CompanyId == actor.CompanyId && g.Status == ReceiptStatus.Posted
            && g.ReceiptDate >= from && g.ReceiptDate <= to);
        if (scope is not null) grQ = grQ.Where(g => scope.Contains(g.BranchId));
        var receipts = await (from g in grQ
                              join p in db.PurchaseOrders on g.PurchaseOrderId equals p.Id
                              select new { g.SupplierId, g.ReceiptDate, p.OrderDate, p.ExpectedDate, g.TotalAmount }).ToListAsync(ct);

        var dnQ = db.SupplierDebitNotes.AsNoTracking().Where(n => n.CompanyId == actor.CompanyId && n.Status == DebitNoteStatus.Posted
            && n.NoteDate >= from && n.NoteDate <= to);
        if (scope is not null) dnQ = dnQ.Where(n => scope.Contains(n.BranchId));
        var notes = await dnQ.Select(n => new { n.SupplierId, n.Reason, n.TaxableAmount }).ToListAsync(ct);

        var ids = orders.Keys.Concat(receipts.Select(r => r.SupplierId)).Concat(notes.Select(n => n.SupplierId)).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Code, s.Name }).ToListAsync(ct);

        var rows = new List<SupplierScoreRow>();
        foreach (var s in suppliers)
        {
            var o = orders.GetValueOrDefault(s.Id);
            var rs = receipts.Where(r => r.SupplierId == s.Id).ToList();
            var dated = rs.Where(r => r.ExpectedDate is not null).ToList();
            var onTime = dated.Count(r => r.ReceiptDate <= r.ExpectedDate!.Value);
            decimal? onTimePct = dated.Count == 0 ? null : Math.Round(100m * onTime / dated.Count, 1);
            decimal? lead = rs.Count == 0 ? null : Math.Round((decimal)rs.Average(r => r.ReceiptDate.DayNumber - r.OrderDate.DayNumber), 1);
            var received = rs.Sum(r => r.TotalAmount);
            var returned = notes.Where(n => n.SupplierId == s.Id && n.Reason == DebitNoteReason.PurchaseReturn).Sum(n => n.TaxableAmount);
            var issues = notes.Count(n => n.SupplierId == s.Id && (n.Reason == DebitNoteReason.PriceAdjustment || n.Reason == DebitNoteReason.Shortage));
            decimal? returnPct = received == 0 ? null : Math.Round(100m * returned / received, 1);

            decimal? score = null;
            var grade = "Not rated";
            if (rs.Count > 0)
            {
                var delivery = onTimePct ?? 100m; // no expected dates given: delivery cannot be late
                var quality = 100m - Math.Clamp(returnPct ?? 0m, 0m, 100m);
                var accuracy = 100m - Math.Clamp(100m * issues / rs.Count, 0m, 100m);
                score = Math.Round(0.5m * delivery + 0.3m * quality + 0.2m * accuracy, 1);
                grade = score >= 90 ? "A" : score >= 75 ? "B" : score >= 60 ? "C" : "D";
            }
            rows.Add(new SupplierScoreRow(s.Id, s.Code, s.Name, o?.Count ?? 0, o?.Value ?? 0, rs.Count, dated.Count, onTime, onTimePct, lead,
                received, returned, returnPct, issues, score, grade));
        }
        return new SupplierScorecard(from, to, rows.OrderByDescending(r => r.Score ?? -1).ThenBy(r => r.Code).ToList(), ScorecardMethod);
    }

    /// <summary>Posted supplier invoices minus posted supplier debit notes in the period, grouped by supplier or branch.</summary>
    public async Task<PurchaseRegister> PurchaseRegisterAsync(Actor actor, DateOnly from, DateOnly to, string? groupBy, Guid? supplierId,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        var group = (groupBy ?? "supplier").ToLowerInvariant();
        if (group is not ("supplier" or "branch")) throw new BusinessRuleException("report.group", "Group by supplier or branch.");

        var invQ = db.SupplierInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.Status == SupplierInvoiceStatus.Posted && i.PostingDate >= from && i.PostingDate <= to);
        var dnQ = db.SupplierDebitNotes.AsNoTracking()
            .Where(n => n.CompanyId == actor.CompanyId && n.Status == DebitNoteStatus.Posted && n.NoteDate >= from && n.NoteDate <= to);
        if (actor.BranchScope is { } scope)
        {
            invQ = invQ.Where(i => scope.Contains(i.BranchId));
            dnQ = dnQ.Where(n => scope.Contains(n.BranchId));
        }
        if (supplierId is { } sid)
        {
            invQ = invQ.Where(i => i.SupplierId == sid);
            dnQ = dnQ.Where(n => n.SupplierId == sid);
        }

        var invs = await invQ.Select(i => new
        {
            i.Id, i.Number, i.SupplierInvoiceNumber, Date = i.PostingDate, i.BranchId, i.SupplierId, i.SupplierGstin,
            i.TaxableAmount, i.Cgst, i.Sgst, i.Igst, i.TdsAmount, i.TotalAmount,
        }).ToListAsync(ct);

        var notes = await (from n in dnQ
                           join i in db.SupplierInvoices on n.SupplierInvoiceId equals i.Id
                           select new
                           {
                               n.Id, n.Number, SupplierInvoiceNumber = i.SupplierInvoiceNumber, Date = n.NoteDate, n.BranchId, n.SupplierId,
                               SupplierGstin = i.SupplierGstin, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst, n.TdsAmount, n.TotalAmount,
                           }).ToListAsync(ct);

        var supIds = invs.Select(i => i.SupplierId).Concat(notes.Select(n => n.SupplierId)).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var branches = await db.Branches.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId).ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        PurchaseRegisterRow Make(string type, Guid id, string? number, string? billNo, DateOnly date, Guid branch, Guid supplier, string? gstin,
            decimal sign, decimal tx, decimal c, decimal s, decimal ig, decimal tds, decimal tot) =>
            new(type, id, number, billNo, date, branch, branches.GetValueOrDefault(branch, ""), supplier, suppliers[supplier].Name,
                gstin ?? suppliers[supplier].Gstin, sign * tx, sign * c, sign * s, sign * ig, sign * tds, sign * tot, sign * (tot - tds));

        var rows = invs.Select(i => Make("Invoice", i.Id, i.Number, i.SupplierInvoiceNumber, i.Date, i.BranchId, i.SupplierId, i.SupplierGstin,
                1m, i.TaxableAmount, i.Cgst, i.Sgst, i.Igst, i.TdsAmount, i.TotalAmount))
            .Concat(notes.Select(n => Make("DebitNote", n.Id, n.Number, n.SupplierInvoiceNumber, n.Date, n.BranchId, n.SupplierId, n.SupplierGstin,
                -1m, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst, n.TdsAmount, n.TotalAmount)))
            .OrderBy(r => r.Date).ThenBy(r => r.Number).ToList();

        var groups = rows.GroupBy(r => group == "branch" ? (Guid?)r.BranchId : r.SupplierId)
            .Select(g => new PurchaseRegisterGroup(g.Key,
                group == "branch" ? g.First().BranchName : g.First().SupplierName,
                g.Count(), g.Sum(r => r.TaxableAmount), g.Sum(r => r.Cgst + r.Sgst + r.Igst), g.Sum(r => r.TdsAmount),
                g.Sum(r => r.TotalAmount), g.Sum(r => r.NetPayable)))
            .OrderByDescending(g => g.TotalAmount).ToList();

        return new PurchaseRegister(from, to, group, rows, groups,
            rows.Sum(r => r.TaxableAmount), rows.Sum(r => r.Cgst), rows.Sum(r => r.Sgst), rows.Sum(r => r.Igst),
            rows.Sum(r => r.TdsAmount), rows.Sum(r => r.TotalAmount), rows.Sum(r => r.NetPayable));
    }
}
