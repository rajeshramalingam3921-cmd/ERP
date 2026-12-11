using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Tax;

/// <summary>
/// One document at one GST rate. Amounts are signed: credit notes and cancellations of earlier documents are negative.
/// Section follows GSTR-1 table names (B2B, B2CL, B2CS, EXPWP/EXPWOP, SEZWP/SEZWOP, CDNR, CDNUR) as a working aid; it is not a filing.
/// </summary>
public record OutwardRow(string Section, string DocumentType, Guid DocumentId, string? Number, DateOnly Date, string CustomerName, string? Gstin,
    string? PlaceOfSupply, string? OriginalNumber, decimal GstRate, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount);
public record TaxTotals(string Key, int Documents, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst)
{
    public decimal Tax => Cgst + Sgst + Igst;
}
public record OutwardRegister(DateOnly From, DateOnly To, decimal? B2clThreshold, IReadOnlyList<OutwardRow> Rows, IReadOnlyList<TaxTotals> Sections, TaxTotals Total,
    IReadOnlyList<string> Warnings);

public record HsnRow(string HsnCode, string Uom, decimal GstRate, decimal Quantity, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst);
public record HsnSummary(DateOnly From, DateOnly To, IReadOnlyList<HsnRow> Rows, TaxTotals Total, int LinesWithoutHsn);

public record InwardRow(string Section, string DocumentType, Guid DocumentId, string? Number, string SupplierInvoiceNumber, DateOnly InvoiceDate, DateOnly PostingDate,
    string SupplierName, string? Gstin, decimal GstRate, decimal TaxableAmount, decimal Cgst, decimal Sgst, decimal Igst, decimal TotalAmount);
public record InwardRegister(DateOnly From, DateOnly To, IReadOnlyList<InwardRow> Rows, IReadOnlyList<TaxTotals> Sections, TaxTotals Total);

public record GstComponent(string Component, decimal Register, decimal Ledger, decimal Difference);
public record GstSummary(DateOnly From, DateOnly To, IReadOnlyList<GstComponent> Output, IReadOnlyList<GstComponent> Input,
    decimal NetCgst, decimal NetSgst, decimal NetIgst, bool IsReconciled);

public record TdsDeductionRow(string DocumentType, Guid DocumentId, string? Number, string SupplierInvoiceNumber, DateOnly Date, string SupplierName, string? Pan,
    DeducteeType DeducteeType, string SectionCode, decimal Base, decimal Rate, decimal Amount);
public record TdsDepositRow(string DocumentType, Guid ChallanId, string? Number, DateOnly Date, DateOnly PeriodMonth, string? BsrCode, string? ChallanSerial,
    string SectionCode, decimal Amount);
public record TdsSectionSummary(string SectionCode, decimal Deducted, decimal Deposited);
public record TdsRegister(DateOnly From, DateOnly To, IReadOnlyList<TdsDeductionRow> Deductions, IReadOnlyList<TdsDepositRow> Deposits,
    IReadOnlyList<TdsSectionSummary> Sections, decimal TotalDeducted, decimal TotalDeposited, decimal OutstandingAsOfTo, decimal LedgerBalance, bool IsReconciled);

public record TdsReceivableRow(string DocumentType, Guid ReceiptId, string? Number, DateOnly Date, string CustomerName, string? CustomerPan, string? Section, decimal Amount);
public record TdsReceivableRegister(DateOnly From, DateOnly To, IReadOnlyList<TdsReceivableRow> Rows, decimal Total, decimal OutstandingAsOfTo, decimal LedgerBalance, bool IsReconciled);

/// <summary>
/// GST and TDS registers built from posted documents, each reconciled to its ledgers. A document is reported on the date it was
/// posted; if it was later cancelled, a negative "Cancellation" row appears on the reversal date, matching the ledger.
/// </summary>
public class TaxReportService(RajexDbContext db)
{
    public const string Cancellation = "Cancellation";

    private static void Require(Actor actor) => actor.Require(Permissions.TaxView);

    private static void Range(DateOnly from, DateOnly to)
    {
        if (to < from) throw new BusinessRuleException("report.range", "The end date is before the start date.");
        if (to.DayNumber - from.DayNumber > 366 * 2) throw new BusinessRuleException("report.range", "Choose a period of at most two years.");
    }

    /// <summary>Reversal date of each reversed journal among <paramref name="journalIds"/>.</summary>
    private async Task<Dictionary<Guid, DateOnly>> ReversalDatesAsync(IEnumerable<Guid> journalIds, CancellationToken ct)
    {
        var ids = journalIds.Distinct().ToList();
        return await (from j in db.Journals
                      join r in db.Journals on j.ReversedById equals r.Id
                      where ids.Contains(j.Id)
                      select new { j.Id, r.JournalDate }).ToDictionaryAsync(x => x.Id, x => x.JournalDate, ct);
    }

    /// <summary>Movement on ledgers of the given subtypes (or ids) in the period: debit − credit.</summary>
    private async Task<decimal> LedgerMovementAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, IReadOnlyCollection<Guid> accountIds, CancellationToken ct)
    {
        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && j.JournalDate >= from && j.JournalDate <= to);
        if (branchId is { } b) journals = journals.Where(j => j.BranchId == b);
        if (actor.BranchScope is { } scope) journals = journals.Where(j => scope.Contains(j.BranchId));
        return await (from l in db.JournalLines join j in journals on l.JournalId equals j.Id where accountIds.Contains(l.AccountId) select l.Debit - l.Credit)
            .SumAsync(x => (decimal?)x, ct) ?? 0;
    }

    private Task<List<Guid>> AccountsAsync(Guid companyId, AccountSubtype subtype, CancellationToken ct) =>
        db.Accounts.Where(a => a.CompanyId == companyId && a.Subtype == subtype && !a.IsGroup).Select(a => a.Id).ToListAsync(ct);

    private void CheckBranch(Actor actor, Guid? branchId) { if (branchId is { } b) actor.RequireBranch(b); }

    // ------------------------------------------------------------------ outward supplies

    private sealed record SaleDoc(SalesInvoice Invoice, string Section);

    private static string Section(SalesInvoice i, decimal? b2cl)
    {
        var zeroRated = i.Lines.All(l => l.Igst == 0 && l.Cgst == 0);
        return i.BuyerGstTreatment switch
        {
            CustomerGstTreatment.Sez => zeroRated ? "SEZWOP" : "SEZWP",
            CustomerGstTreatment.Overseas => zeroRated ? "EXPWOP" : "EXPWP",
            CustomerGstTreatment.Registered => "B2B",
            _ => i.IsInterState && b2cl is { } t && i.TotalAmount > t ? "B2CL" : "B2CS",
        };
    }

    private static string NoteSection(string invoiceSection) => invoiceSection switch
    {
        "B2B" or "SEZWP" or "SEZWOP" => "CDNR",
        "B2CS" => "B2CS",
        _ => "CDNUR",
    };

    private sealed record OutwardData(List<OutwardRow> Rows, List<(string HsnKey, string Uom, decimal Rate, decimal Qty, PricedLineAmounts A)> HsnLines, List<string> Warnings);
    private sealed record PricedLineAmounts(decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst, string? Hsn);

    private async Task<OutwardData> OutwardAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct)
    {
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var warnings = new List<string>();
        if (company.B2clThreshold is null) warnings.Add("No B2C-large threshold is configured; all unregistered sales are shown as B2CS.");

        var invQ = db.SalesInvoices.AsNoTracking().Include(i => i.Lines).Where(i => i.CompanyId == actor.CompanyId && i.JournalId != null
            && (i.Status == SalesInvoiceStatus.Posted || i.Status == SalesInvoiceStatus.Cancelled));
        if (branchId is { } b) invQ = invQ.Where(i => i.BranchId == b);
        if (actor.BranchScope is { } scope) invQ = invQ.Where(i => scope.Contains(i.BranchId));
        var noteQ = db.CustomerNotes.AsNoTracking().Include(n => n.Lines).Where(n => n.CompanyId == actor.CompanyId && n.JournalId != null
            && (n.Status == NoteStatus.Posted || n.Status == NoteStatus.Cancelled));
        if (branchId is { } nb) noteQ = noteQ.Where(n => n.BranchId == nb);
        if (actor.BranchScope is { } nscope) noteQ = noteQ.Where(n => nscope.Contains(n.BranchId));

        // Candidates: posted in the period, or cancelled (possibly from an earlier period) with a reversal in it.
        var invoices = await invQ.Where(i => (i.InvoiceDate >= from && i.InvoiceDate <= to) || i.Status == SalesInvoiceStatus.Cancelled).ToListAsync(ct);
        var notes = await noteQ.Where(n => (n.NoteDate >= from && n.NoteDate <= to) || n.Status == NoteStatus.Cancelled).ToListAsync(ct);
        var rev = await ReversalDatesAsync(invoices.Select(i => i.JournalId!.Value).Concat(notes.Select(n => n.JournalId!.Value)), ct);

        // Notes need their invoice for the section and place of supply.
        var noteInvIds = notes.Select(n => n.SalesInvoiceId).Except(invoices.Select(i => i.Id)).ToList();
        var allInv = invoices.Concat(await db.SalesInvoices.AsNoTracking().Include(i => i.Lines).Where(i => noteInvIds.Contains(i.Id)).ToListAsync(ct)).ToDictionary(i => i.Id);
        var custIds = allInv.Values.Select(i => i.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var rows = new List<OutwardRow>();
        var hsn = new List<(string, string, decimal, decimal, PricedLineAmounts)>();
        bool In(DateOnly d) => d >= from && d <= to;

        void AddInvoice(SalesInvoice i, string docType, DateOnly date, decimal sign)
        {
            var section = Section(i, company.B2clThreshold);
            foreach (var g in i.Lines.GroupBy(l => l.GstRate).OrderBy(g => g.Key))
            {
                decimal tx = g.Sum(l => l.TaxableAmount) * sign, c = g.Sum(l => l.Cgst) * sign, s = g.Sum(l => l.Sgst) * sign, ig = g.Sum(l => l.Igst) * sign;
                rows.Add(new OutwardRow(section, docType, i.Id, i.Number, date, customers.GetValueOrDefault(i.CustomerId, ""), i.BuyerGstin, i.PlaceOfSupply,
                    docType == Cancellation ? i.Number : null, g.Key, tx, c, s, ig, tx + c + s + ig));
            }
            foreach (var l in i.Lines) hsn.Add((l.HsnCode ?? "", l.Uom, l.GstRate, l.Quantity * sign, new PricedLineAmounts(l.TaxableAmount * sign, l.Cgst * sign, l.Sgst * sign, l.Igst * sign, l.HsnCode)));
        }

        void AddNote(CustomerNote n, string docType, DateOnly date, decimal reversal)
        {
            var inv = allInv[n.SalesInvoiceId];
            var sign = (n.Kind == NoteKind.CreditNote ? -1 : 1) * reversal;
            var section = NoteSection(Section(inv, company.B2clThreshold));
            var invLines = inv.Lines.ToDictionary(l => l.Id);
            foreach (var g in n.Lines.GroupBy(l => l.GstRate).OrderBy(g => g.Key))
            {
                decimal tx = g.Sum(l => l.TaxableAmount) * sign, c = g.Sum(l => l.Cgst) * sign, s = g.Sum(l => l.Sgst) * sign, ig = g.Sum(l => l.Igst) * sign;
                rows.Add(new OutwardRow(section, docType, n.Id, n.Number, date, customers.GetValueOrDefault(inv.CustomerId, ""), inv.BuyerGstin, inv.PlaceOfSupply,
                    docType == Cancellation ? n.Number : inv.Number, g.Key, tx, c, s, ig, tx + c + s + ig));
            }
            foreach (var l in n.Lines)
            {
                var il = invLines.GetValueOrDefault(l.SalesInvoiceLineId);
                // Quantities move only on returns; price adjustments change value, not quantity.
                var qty = n.Reason == NoteReason.SalesReturn ? l.Quantity * sign : 0;
                hsn.Add((il?.HsnCode ?? "", il?.Uom ?? "NOS", l.GstRate, qty, new PricedLineAmounts(l.TaxableAmount * sign, l.Cgst * sign, l.Sgst * sign, l.Igst * sign, il?.HsnCode)));
            }
        }

        foreach (var i in invoices.OrderBy(i => i.InvoiceDate).ThenBy(i => i.Number))
        {
            if (In(i.InvoiceDate)) AddInvoice(i, "Invoice", i.InvoiceDate, 1);
            if (rev.TryGetValue(i.JournalId!.Value, out var rd) && In(rd)) AddInvoice(i, Cancellation, rd, -1);
        }
        foreach (var n in notes.OrderBy(n => n.NoteDate).ThenBy(n => n.Number))
        {
            var type = n.Kind == NoteKind.CreditNote ? "CreditNote" : "DebitNote";
            if (In(n.NoteDate)) AddNote(n, type, n.NoteDate, 1);
            if (rev.TryGetValue(n.JournalId!.Value, out var rd) && In(rd)) AddNote(n, Cancellation, rd, -1);
        }
        return new OutwardData(rows.OrderBy(r => r.Date).ThenBy(r => r.Number).ToList(), hsn, warnings);
    }

    private static TaxTotals Totals(string key, IEnumerable<(Guid Doc, decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst)> rows)
    {
        var list = rows.ToList();
        return new TaxTotals(key, list.Select(r => r.Doc).Distinct().Count(), list.Sum(r => r.Taxable), list.Sum(r => r.Cgst), list.Sum(r => r.Sgst), list.Sum(r => r.Igst));
    }

    public async Task<OutwardRegister> OutwardRegisterAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        Require(actor); Range(from, to); CheckBranch(actor, branchId);
        var data = await OutwardAsync(actor, from, to, branchId, ct);
        var threshold = await db.Companies.Where(c => c.Id == actor.CompanyId).Select(c => c.B2clThreshold).FirstAsync(ct);
        var sections = data.Rows.GroupBy(r => r.Section).OrderBy(g => g.Key)
            .Select(g => Totals(g.Key, g.Select(r => (r.DocumentId, r.TaxableAmount, r.Cgst, r.Sgst, r.Igst)))).ToList();
        return new OutwardRegister(from, to, threshold, data.Rows, sections,
            Totals("Total", data.Rows.Select(r => (r.DocumentId, r.TaxableAmount, r.Cgst, r.Sgst, r.Igst))), data.Warnings);
    }

    public async Task<HsnSummary> HsnSummaryAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        Require(actor); Range(from, to); CheckBranch(actor, branchId);
        var data = await OutwardAsync(actor, from, to, branchId, ct);
        var rows = data.HsnLines.GroupBy(l => (l.HsnKey, l.Uom, l.Rate)).OrderBy(g => g.Key.HsnKey).ThenBy(g => g.Key.Rate)
            .Select(g => new HsnRow(g.Key.HsnKey, g.Key.Uom, g.Key.Rate, g.Sum(x => x.Qty), g.Sum(x => x.A.Taxable), g.Sum(x => x.A.Cgst), g.Sum(x => x.A.Sgst), g.Sum(x => x.A.Igst)))
            .ToList();
        return new HsnSummary(from, to, rows, new TaxTotals("Total", rows.Count, rows.Sum(r => r.TaxableAmount), rows.Sum(r => r.Cgst), rows.Sum(r => r.Sgst), rows.Sum(r => r.Igst)),
            data.HsnLines.Count(l => string.IsNullOrEmpty(l.HsnKey)));
    }

    // ------------------------------------------------------------------ inward supplies

    private async Task<List<InwardRow>> InwardAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct)
    {
        var q = db.SupplierInvoices.AsNoTracking().Include(i => i.Lines).Where(i => i.CompanyId == actor.CompanyId && i.JournalId != null
            && (i.Status == SupplierInvoiceStatus.Posted || i.Status == SupplierInvoiceStatus.Cancelled)
            && ((i.PostingDate >= from && i.PostingDate <= to) || i.Status == SupplierInvoiceStatus.Cancelled));
        if (branchId is { } b) q = q.Where(i => i.BranchId == b);
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        var bills = await q.ToListAsync(ct);
        var rev = await ReversalDatesAsync(bills.Select(i => i.JournalId!.Value), ct);
        var sids = bills.Select(i => i.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var rows = new List<InwardRow>();
        void Add(SupplierInvoice i, string type, DateOnly date, decimal sign)
        {
            foreach (var g in i.Lines.GroupBy(l => l.GstRate).OrderBy(g => g.Key))
            {
                decimal tx = g.Sum(l => l.TaxableAmount) * sign, c = g.Sum(l => l.Cgst) * sign, s = g.Sum(l => l.Sgst) * sign, ig = g.Sum(l => l.Igst) * sign;
                rows.Add(new InwardRow(i.SupplierGstin is null ? "Unregistered" : "B2B", type, i.Id, i.Number, i.SupplierInvoiceNumber, i.InvoiceDate, date,
                    names.GetValueOrDefault(i.SupplierId, ""), i.SupplierGstin, g.Key, tx, c, s, ig, tx + c + s + ig));
            }
        }
        foreach (var i in bills.OrderBy(i => i.PostingDate).ThenBy(i => i.Number))
        {
            if (i.PostingDate >= from && i.PostingDate <= to) Add(i, "Invoice", i.PostingDate, 1);
            if (rev.TryGetValue(i.JournalId!.Value, out var rd) && rd >= from && rd <= to) Add(i, Cancellation, rd, -1);
        }

        // Supplier debit notes reverse input tax on their note date (negative); a cancelled note adds it back on the reversal date.
        var nq = db.SupplierDebitNotes.AsNoTracking().Include(n => n.Lines).Where(n => n.CompanyId == actor.CompanyId && n.JournalId != null
            && (n.Status == DebitNoteStatus.Posted || n.Status == DebitNoteStatus.Cancelled)
            && ((n.NoteDate >= from && n.NoteDate <= to) || n.Status == DebitNoteStatus.Cancelled));
        if (branchId is { } nb) nq = nq.Where(n => n.BranchId == nb);
        if (actor.BranchScope is { } nscope) nq = nq.Where(n => nscope.Contains(n.BranchId));
        var notes = await nq.ToListAsync(ct);
        if (notes.Count > 0)
        {
            var nrev = await ReversalDatesAsync(notes.Select(n => n.JournalId!.Value), ct);
            var billIds = notes.Select(n => n.SupplierInvoiceId).Distinct().ToList();
            var noteBills = await db.SupplierInvoices.AsNoTracking().Where(i => billIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            var nsids = notes.Select(n => n.SupplierId).Where(id => !names.ContainsKey(id)).Distinct().ToList();
            foreach (var x in await db.Suppliers.AsNoTracking().Where(s => nsids.Contains(s.Id)).ToListAsync(ct)) names[x.Id] = x.Name;
            void AddNote(SupplierDebitNote n, string type, DateOnly date, decimal sign)
            {
                var bill = noteBills[n.SupplierInvoiceId];
                foreach (var g in n.Lines.GroupBy(l => l.GstRate).OrderBy(g => g.Key))
                {
                    decimal tx = g.Sum(l => l.TaxableAmount) * sign, c = g.Sum(l => l.Cgst) * sign, s = g.Sum(l => l.Sgst) * sign, ig = g.Sum(l => l.Igst) * sign;
                    rows.Add(new InwardRow(bill.SupplierGstin is null ? "Unregistered" : "B2B", type, n.Id, n.Number, bill.SupplierInvoiceNumber, bill.InvoiceDate, date,
                        names.GetValueOrDefault(n.SupplierId, ""), bill.SupplierGstin, g.Key, tx, c, s, ig, tx + c + s + ig));
                }
            }
            foreach (var n in notes)
            {
                if (n.NoteDate >= from && n.NoteDate <= to) AddNote(n, "Debit note", n.NoteDate, -1);
                if (nrev.TryGetValue(n.JournalId!.Value, out var rd) && rd >= from && rd <= to) AddNote(n, Cancellation, rd, 1);
            }
        }
        return rows.OrderBy(r => r.PostingDate).ThenBy(r => r.Number).ToList();
    }

    public async Task<InwardRegister> InwardRegisterAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        Require(actor); Range(from, to); CheckBranch(actor, branchId);
        var rows = await InwardAsync(actor, from, to, branchId, ct);
        var sections = rows.GroupBy(r => r.Section).OrderBy(g => g.Key).Select(g => Totals(g.Key, g.Select(r => (r.DocumentId, r.TaxableAmount, r.Cgst, r.Sgst, r.Igst)))).ToList();
        return new InwardRegister(from, to, rows, sections, Totals("Total", rows.Select(r => (r.DocumentId, r.TaxableAmount, r.Cgst, r.Sgst, r.Igst))));
    }

    // ------------------------------------------------------------------ GST summary and reconciliation

    /// <summary>
    /// Tax per the registers against the movement on the six GST ledgers in the same period. A difference points to manual
    /// journals on GST ledgers or documents posted outside these registers; it is shown, not adjusted.
    /// </summary>
    public async Task<GstSummary> GstSummaryAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        Require(actor); Range(from, to); CheckBranch(actor, branchId);
        var outward = (await OutwardAsync(actor, from, to, branchId, ct)).Rows;
        var inward = await InwardAsync(actor, from, to, branchId, ct);
        async Task<decimal> Ledger(AccountSubtype st) => await LedgerMovementAsync(actor, from, to, branchId, await AccountsAsync(actor.CompanyId, st, ct), ct);

        GstComponent C(string name, decimal register, decimal ledger) => new(name, register, ledger, register - ledger);
        var output = new List<GstComponent>
        {
            C("CGST", outward.Sum(r => r.Cgst), -await Ledger(AccountSubtype.OutputCgst)),
            C("SGST", outward.Sum(r => r.Sgst), -await Ledger(AccountSubtype.OutputSgst)),
            C("IGST", outward.Sum(r => r.Igst), -await Ledger(AccountSubtype.OutputIgst)),
        };
        var input = new List<GstComponent>
        {
            C("CGST", inward.Sum(r => r.Cgst), await Ledger(AccountSubtype.InputCgst)),
            C("SGST", inward.Sum(r => r.Sgst), await Ledger(AccountSubtype.InputSgst)),
            C("IGST", inward.Sum(r => r.Igst), await Ledger(AccountSubtype.InputIgst)),
        };
        return new GstSummary(from, to, output, input, output[0].Register - input[0].Register, output[1].Register - input[1].Register,
            output[2].Register - input[2].Register, output.Concat(input).All(c => c.Difference == 0));
    }

    // ------------------------------------------------------------------ TDS

    private async Task<(List<TdsDeductionRow> Deductions, List<TdsDepositRow> Deposits)> TdsRowsAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var bq = db.SupplierInvoices.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.JournalId != null && i.TdsAmount > 0
            && (i.Status == SupplierInvoiceStatus.Posted || i.Status == SupplierInvoiceStatus.Cancelled)
            && ((i.PostingDate >= from && i.PostingDate <= to) || i.Status == SupplierInvoiceStatus.Cancelled));
        if (actor.BranchScope is { } scope) bq = bq.Where(i => scope.Contains(i.BranchId));
        var bills = await bq.ToListAsync(ct);
        var cq = db.TdsChallans.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == actor.CompanyId && c.JournalId != null
            && (c.Status == TdsChallanStatus.Posted || c.Status == TdsChallanStatus.Cancelled)
            && ((c.ChallanDate >= from && c.ChallanDate <= to) || c.Status == TdsChallanStatus.Cancelled));
        if (actor.BranchScope is { } cscope) cq = cq.Where(c => cscope.Contains(c.BranchId));
        var challans = await cq.ToListAsync(ct);
        var rev = await ReversalDatesAsync(bills.Select(b => b.JournalId!.Value).Concat(challans.Select(c => c.JournalId!.Value)), ct);
        var sids = bills.Select(b => b.SupplierId).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var codes = await db.TdsSections.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).ToDictionaryAsync(s => s.Id, s => s.Code, ct);
        bool In(DateOnly d) => d >= from && d <= to;

        var deductions = new List<TdsDeductionRow>();
        foreach (var b in bills)
        {
            var s = suppliers[b.SupplierId];
            TdsDeductionRow Row(string type, DateOnly d, decimal sign) => new(type, b.Id, b.Number, b.SupplierInvoiceNumber, d, s.Name, s.Pan, s.DeducteeType,
                codes.GetValueOrDefault(b.TdsSectionId!.Value, ""), b.TdsBase * sign, b.TdsRate, b.TdsAmount * sign);
            if (In(b.PostingDate)) deductions.Add(Row("Bill", b.PostingDate, 1));
            if (rev.TryGetValue(b.JournalId!.Value, out var rd) && In(rd)) deductions.Add(Row(Cancellation, rd, -1));
        }
        // TDS reversed by supplier debit notes: negative on the note date, added back if the note is cancelled.
        var nq = db.SupplierDebitNotes.AsNoTracking().Where(n => n.CompanyId == actor.CompanyId && n.JournalId != null && n.TdsAmount > 0
            && (n.Status == DebitNoteStatus.Posted || n.Status == DebitNoteStatus.Cancelled)
            && ((n.NoteDate >= from && n.NoteDate <= to) || n.Status == DebitNoteStatus.Cancelled));
        if (actor.BranchScope is { } nscope) nq = nq.Where(n => nscope.Contains(n.BranchId));
        var notes = await nq.ToListAsync(ct);
        if (notes.Count > 0)
        {
            var nrev = await ReversalDatesAsync(notes.Select(n => n.JournalId!.Value), ct);
            var billIds = notes.Select(n => n.SupplierInvoiceId).Distinct().ToList();
            var noteBills = await db.SupplierInvoices.AsNoTracking().Where(i => billIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
            var nsids = noteBills.Values.Select(i => i.SupplierId).Where(id => !suppliers.ContainsKey(id)).Distinct().ToList();
            foreach (var x in await db.Suppliers.AsNoTracking().Where(s => nsids.Contains(s.Id)).ToListAsync(ct)) suppliers[x.Id] = x;
            foreach (var n in notes)
            {
                var b = noteBills[n.SupplierInvoiceId];
                var s = suppliers[b.SupplierId];
                TdsDeductionRow Row(string type, DateOnly d, decimal sign) => new(type, n.Id, n.Number, b.SupplierInvoiceNumber, d, s.Name, s.Pan, s.DeducteeType,
                    codes.GetValueOrDefault(b.TdsSectionId!.Value, ""), n.TdsBase * sign, b.TdsRate, n.TdsAmount * sign);
                if (In(n.NoteDate)) deductions.Add(Row("Debit note", n.NoteDate, -1));
                if (nrev.TryGetValue(n.JournalId!.Value, out var rd) && In(rd)) deductions.Add(Row(Cancellation, rd, 1));
            }
        }
        var deposits = new List<TdsDepositRow>();
        foreach (var c in challans)
            foreach (var l in c.Lines.OrderBy(l => l.LineNo))
            {
                if (In(c.ChallanDate)) deposits.Add(new("Challan", c.Id, c.Number, c.ChallanDate, c.PeriodMonth, c.BsrCode, c.ChallanSerial, codes.GetValueOrDefault(l.TdsSectionId, ""), l.Amount));
                if (rev.TryGetValue(c.JournalId!.Value, out var rd) && In(rd))
                    deposits.Add(new(Cancellation, c.Id, c.Number, rd, c.PeriodMonth, c.BsrCode, c.ChallanSerial, codes.GetValueOrDefault(l.TdsSectionId, ""), -l.Amount));
            }
        return (deductions.OrderBy(r => r.Date).ThenBy(r => r.Number).ToList(), deposits.OrderBy(r => r.Date).ThenBy(r => r.Number).ToList());
    }

    /// <summary>
    /// TDS deducted and deposited in the period, plus the outstanding TDS as of the end date (all deductions less all deposits up to
    /// then) against the TDS payable ledgers.
    /// </summary>
    public async Task<TdsRegister> TdsRegisterAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Require(actor); Range(from, to);
        var (ded, dep) = await TdsRowsAsync(actor, from, to, ct);
        var (allDed, allDep) = await TdsRowsAsync(actor, DateOnly.MinValue, to, ct);
        var sections = ded.Select(d => d.SectionCode).Union(dep.Select(d => d.SectionCode)).Order()
            .Select(code => new TdsSectionSummary(code, ded.Where(d => d.SectionCode == code).Sum(d => d.Amount), dep.Where(d => d.SectionCode == code).Sum(d => d.Amount))).ToList();
        var payableIds = (await AccountsAsync(actor.CompanyId, AccountSubtype.TdsPayable, ct))
            .Union(await db.TdsSections.Where(s => s.CompanyId == actor.CompanyId && s.PayableAccountId != null).Select(s => s.PayableAccountId!.Value).ToListAsync(ct)).ToList();
        var ledger = -await LedgerMovementAsync(actor, DateOnly.MinValue, to, null, payableIds, ct);
        var outstanding = allDed.Sum(d => d.Amount) - allDep.Sum(d => d.Amount);
        return new TdsRegister(from, to, ded, dep, sections, ded.Sum(d => d.Amount), dep.Sum(d => d.Amount), outstanding, ledger, outstanding == ledger);
    }

    public async Task<TdsReceivableRegister> TdsReceivableAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Require(actor); Range(from, to);
        async Task<List<TdsReceivableRow>> RowsAsync(DateOnly f, DateOnly t)
        {
            var q = db.CustomerReceipts.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId && r.JournalId != null && r.TdsAmount > 0
                && (r.Status == CustomerReceiptStatus.Posted || r.Status == CustomerReceiptStatus.Cancelled)
                && ((r.ReceiptDate >= f && r.ReceiptDate <= t) || r.Status == CustomerReceiptStatus.Cancelled));
            if (actor.BranchScope is { } scope) q = q.Where(r => scope.Contains(r.BranchId));
            var list = await q.ToListAsync(ct);
            var rev = await ReversalDatesAsync(list.Select(r => r.JournalId!.Value), ct);
            var cids = list.Select(r => r.CustomerId).Distinct().ToList();
            var customers = await db.Customers.AsNoTracking().Where(c => cids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
            var rows = new List<TdsReceivableRow>();
            foreach (var r in list)
            {
                var c = customers[r.CustomerId];
                if (r.ReceiptDate >= f && r.ReceiptDate <= t) rows.Add(new("Receipt", r.Id, r.Number, r.ReceiptDate, c.Name, c.Pan, r.TdsSection, r.TdsAmount));
                if (rev.TryGetValue(r.JournalId!.Value, out var rd) && rd >= f && rd <= t) rows.Add(new(Cancellation, r.Id, r.Number, rd, c.Name, c.Pan, r.TdsSection, -r.TdsAmount));
            }
            return rows.OrderBy(r => r.Date).ThenBy(r => r.Number).ToList();
        }
        var rows = await RowsAsync(from, to);
        var outstanding = (await RowsAsync(DateOnly.MinValue, to)).Sum(r => r.Amount);
        var ledger = await LedgerMovementAsync(actor, DateOnly.MinValue, to, null, await AccountsAsync(actor.CompanyId, AccountSubtype.TdsReceivable, ct), ct);
        return new TdsReceivableRegister(from, to, rows, rows.Sum(r => r.Amount), outstanding, ledger, outstanding == ledger);
    }
}
