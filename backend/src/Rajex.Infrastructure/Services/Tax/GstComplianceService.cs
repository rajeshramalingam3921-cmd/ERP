using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Tax;

public record Gstr3bRow(string Table, string Description, decimal TaxableValue, decimal Igst, decimal Cgst, decimal Sgst);
public record Gstr3bReport(string? Gstin, string FilingPeriod, DateOnly From, DateOnly To,
    IReadOnlyList<Gstr3bRow> OutwardAndRcm, IReadOnlyList<Gstr3bRow> EligibleItc,
    decimal TotalOutputIgst, decimal TotalOutputCgst, decimal TotalOutputSgst,
    decimal TotalItcIgst, decimal TotalItcCgst, decimal TotalItcSgst,
    decimal NetPayableIgst, decimal NetPayableCgst, decimal NetPayableSgst,
    decimal TcsCollected, string Disclaimer);

public record Gstr2bPortalEntry(string SupplierGstin, string InvoiceNumber, DateOnly? InvoiceDate, decimal TaxableValue, decimal Cgst, decimal Sgst, decimal Igst);
public record Gstr2bReconcileRow(string Status, string SupplierGstin, string SupplierName, string InvoiceNumber, DateOnly? InvoiceDate,
    decimal BooksTaxable, decimal BooksTax, decimal PortalTaxable, decimal PortalTax, decimal Difference, Guid? SupplierInvoiceId);
public record Gstr2bReconcileReport(DateOnly From, DateOnly To, int MatchedCount, int MismatchCount, int MissingInBooksCount, int MissingIn2bCount,
    decimal BooksTotalTax, decimal PortalTotalTax, decimal AtRiskItc, IReadOnlyList<Gstr2bReconcileRow> Rows);

/// <summary>
/// Indian GST compliance engine: GSTR-1 portal-structured JSON, GSTR-3B working summary (including RCM & ITC),
/// and GSTR-2B purchase reconciliation against posted supplier invoices.
/// </summary>
public class GstComplianceService(RajexDbContext db, TaxReportService taxReports)
{
    private const string Disclaimer = "Working return summary prepared from posted ERP documents. Verify all figures, ITC eligibility and set-off rules against current GST law before uploading to the GST portal.";

    public async Task<object> Gstr1JsonAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxView);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var branchGstin = branchId is { } bid
            ? await db.Branches.AsNoTracking().Where(b => b.Id == bid && b.CompanyId == actor.CompanyId).Select(b => b.Gstin).FirstOrDefaultAsync(ct)
            : null;
        var gstin = branchGstin ?? company.Gstin ?? "";

        var outward = await taxReports.OutwardRegisterAsync(actor, from, to, branchId, ct);
        var hsn = await taxReports.HsnSummaryAsync(actor, from, to, branchId, ct);
        var fp = $"{from:MMyyyy}";

        // Group B2B by customer GSTIN -> invoice -> rate items (official GSTN GSTR-1 JSON schema structure).
        var b2b = outward.Rows.Where(r => r.Section == "B2B" && r.DocumentType == "Invoice")
            .GroupBy(r => r.Gstin ?? "")
            .Select(cg => new
            {
                ctin = cg.Key,
                inv = cg.GroupBy(x => (x.Number, x.Date, x.PlaceOfSupply)).Select(ig => new
                {
                    inum = ig.Key.Number,
                    idt = ig.Key.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                    val = Math.Round(ig.Sum(x => x.TotalAmount), 2),
                    pos = ig.Key.PlaceOfSupply ?? "",
                    rchrg = "N",
                    inv_typ = "R",
                    itms = ig.Select((x, idx) => new
                    {
                        num = (idx + 1) * 100 + (int)x.GstRate,
                        itm_det = new { rt = x.GstRate, txval = x.TaxableAmount, iamt = x.Igst, camt = x.Cgst, samt = x.Sgst, csamt = 0m }
                    }).ToList()
                }).ToList()
            }).ToList();

        var b2cl = outward.Rows.Where(r => r.Section == "B2CL")
            .GroupBy(r => r.PlaceOfSupply ?? "")
            .Select(pg => new
            {
                pos = pg.Key,
                inv = pg.GroupBy(x => (x.Number, x.Date)).Select(ig => new
                {
                    inum = ig.Key.Number,
                    idt = ig.Key.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                    val = Math.Round(ig.Sum(x => x.TotalAmount), 2),
                    itms = ig.Select((x, idx) => new { num = idx + 1, itm_det = new { rt = x.GstRate, txval = x.TaxableAmount, iamt = x.Igst, csamt = 0m } }).ToList()
                }).ToList()
            }).ToList();

        var b2cs = outward.Rows.Where(r => r.Section == "B2CS")
            .GroupBy(r => (Pos: r.PlaceOfSupply ?? "", Rate: r.GstRate, Inter: r.Igst != 0))
            .Select(g => new
            {
                sply_ty = g.Key.Inter ? "INTER" : "INTRA",
                pos = g.Key.Pos,
                typ = "OE",
                rt = g.Key.Rate,
                txval = Math.Round(g.Sum(x => x.TaxableAmount), 2),
                iamt = Math.Round(g.Sum(x => x.Igst), 2),
                camt = Math.Round(g.Sum(x => x.Cgst), 2),
                samt = Math.Round(g.Sum(x => x.Sgst), 2),
                csamt = 0m
            }).ToList();

        var cdnr = outward.Rows.Where(r => r.Section == "CDNR")
            .GroupBy(r => r.Gstin ?? "")
            .Select(cg => new
            {
                ctin = cg.Key,
                nt = cg.GroupBy(x => (x.Number, x.Date, x.DocumentType, x.PlaceOfSupply)).Select(ng => new
                {
                    ntty = ng.Key.DocumentType.Contains("Credit", StringComparison.OrdinalIgnoreCase) ? "C" : "D",
                    nt_num = ng.Key.Number,
                    nt_dt = ng.Key.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                    val = Math.Round(Math.Abs(ng.Sum(x => x.TotalAmount)), 2),
                    pos = ng.Key.PlaceOfSupply ?? "",
                    rchrg = "N",
                    itms = ng.Select((x, idx) => new
                    {
                        num = idx + 1,
                        itm_det = new { rt = x.GstRate, txval = Math.Abs(x.TaxableAmount), iamt = Math.Abs(x.Igst), camt = Math.Abs(x.Cgst), samt = Math.Abs(x.Sgst), csamt = 0m }
                    }).ToList()
                }).ToList()
            }).ToList();

        var exp = outward.Rows.Where(r => r.Section is "EXPWP" or "EXPWOP")
            .GroupBy(r => r.Section == "EXPWP" ? "WPAY" : "WOPAY")
            .Select(eg => new
            {
                exp_typ = eg.Key,
                inv = eg.GroupBy(x => (x.Number, x.Date)).Select(ig => new
                {
                    inum = ig.Key.Number,
                    idt = ig.Key.Date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                    val = Math.Round(ig.Sum(x => x.TotalAmount), 2),
                    itms = ig.Select(x => new { txval = x.TaxableAmount, rt = x.GstRate, iamt = x.Igst }).ToList()
                }).ToList()
            }).ToList();

        var hsnData = hsn.Rows.Select((x, idx) => new
        {
            num = idx + 1,
            hsn_sc = x.HsnCode,
            uqc = x.Uom,
            qty = x.Quantity,
            rt = x.GstRate,
            txval = x.TaxableAmount,
            iamt = x.Igst,
            camt = x.Cgst,
            samt = x.Sgst,
            csamt = 0m
        }).ToList();

        return new
        {
            gstin,
            fp,
            version = "GST3.1.6",
            disclaimer = Disclaimer,
            b2b,
            b2cl,
            b2cs,
            cdnr,
            exp,
            hsn = new { data = hsnData }
        };
    }

    public async Task<Gstr3bReport> Gstr3bAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxView);
        if (to < from) throw new BusinessRuleException("report.dates", "End date cannot be before start date.");
        if (branchId is { } bid) actor.RequireBranch(bid);

        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var outward = await taxReports.OutwardRegisterAsync(actor, from, to, branchId, ct);
        var inward = await taxReports.InwardRegisterAsync(actor, from, to, branchId, ct);

        // Split outward supplies into 3.1(a) taxable, 3.1(b) zero-rated (SEZ/EXP), 3.1(c) nil/exempt.
        var zeroRated = outward.Rows.Where(r => r.Section is "EXPWP" or "EXPWOP" or "SEZWP" or "SEZWOP").ToList();
        var nilExempt = outward.Rows.Where(r => r.Section is not ("EXPWP" or "EXPWOP" or "SEZWP" or "SEZWOP") && r.GstRate == 0m).ToList();
        var normalTax = outward.Rows.Where(r => r.Section is not ("EXPWP" or "EXPWOP" or "SEZWP" or "SEZWOP") && r.GstRate > 0m).ToList();

        // RCM inward supplies from posted supplier invoices.
        var rcmQ = db.SupplierInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.Status == SupplierInvoiceStatus.Posted && i.IsReverseCharge
                && i.PostingDate >= from && i.PostingDate <= to);
        if (actor.BranchScope is { } scope) rcmQ = rcmQ.Where(i => scope.Contains(i.BranchId));
        if (branchId is { } b2) rcmQ = rcmQ.Where(i => i.BranchId == b2);
        var rcmBills = await rcmQ.ToListAsync(ct);

        var rcmTaxable = rcmBills.Sum(x => x.TaxableAmount);
        var rcmIgst = rcmBills.Sum(x => x.Igst);
        var rcmCgst = rcmBills.Sum(x => x.Cgst);
        var rcmSgst = rcmBills.Sum(x => x.Sgst);

        // Regular ITC = total inward register minus RCM bills (RCM appears on 4(A)(3)).
        var otherItcTaxable = inward.Total.TaxableAmount - rcmTaxable;
        var otherItcIgst = inward.Total.Igst - rcmIgst;
        var otherItcCgst = inward.Total.Cgst - rcmCgst;
        var otherItcSgst = inward.Total.Sgst - rcmSgst;

        var table31 = new List<Gstr3bRow>
        {
            new("3.1(a)", "Outward taxable supplies (other than zero rated, nil rated and exempted)",
                normalTax.Sum(x => x.TaxableAmount), normalTax.Sum(x => x.Igst), normalTax.Sum(x => x.Cgst), normalTax.Sum(x => x.Sgst)),
            new("3.1(b)", "Outward taxable supplies (zero rated — exports & SEZ)",
                zeroRated.Sum(x => x.TaxableAmount), zeroRated.Sum(x => x.Igst), zeroRated.Sum(x => x.Cgst), zeroRated.Sum(x => x.Sgst)),
            new("3.1(c)", "Other outward supplies (nil rated, exempted)",
                nilExempt.Sum(x => x.TaxableAmount), 0m, 0m, 0m),
            new("3.1(d)", "Inward supplies (liable to reverse charge)",
                rcmTaxable, rcmIgst, rcmCgst, rcmSgst),
        };

        var table4 = new List<Gstr3bRow>
        {
            new("4(A)(3)", "Inward supplies liable to reverse charge (ITC)", rcmTaxable, rcmIgst, rcmCgst, rcmSgst),
            new("4(A)(5)", "All other ITC (registered supplier bills net of debit notes)", otherItcTaxable, otherItcIgst, otherItcCgst, otherItcSgst),
        };

        var outIgst = table31.Sum(x => x.Igst);
        var outCgst = table31.Sum(x => x.Cgst);
        var outSgst = table31.Sum(x => x.Sgst);
        var itcIgst = table4.Sum(x => x.Igst);
        var itcCgst = table4.Sum(x => x.Cgst);
        var itcSgst = table4.Sum(x => x.Sgst);

        // TCS collected on posted sales invoices in period.
        var tcsQ = db.SalesInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.Status == SalesInvoiceStatus.Posted && i.InvoiceDate >= from && i.InvoiceDate <= to);
        if (actor.BranchScope is { } s2) tcsQ = tcsQ.Where(i => s2.Contains(i.BranchId));
        if (branchId is { } b3) tcsQ = tcsQ.Where(i => i.BranchId == b3);
        var tcsTotal = await tcsQ.SumAsync(i => (decimal?)i.TcsAmount, ct) ?? 0m;

        return new Gstr3bReport(company.Gstin, $"{from:MMyyyy}", from, to, table31, table4,
            outIgst, outCgst, outSgst, itcIgst, itcCgst, itcSgst,
            outIgst - itcIgst, outCgst - itcCgst, outSgst - itcSgst, tcsTotal, Disclaimer);
    }

    /// <summary>Matches uploaded GSTR-2B portal lines against posted supplier bills by GSTIN + normalized invoice number.</summary>
    public async Task<Gstr2bReconcileReport> ReconcileGstr2bAsync(Actor actor, DateOnly from, DateOnly to,
        IReadOnlyList<Gstr2bPortalEntry> portalEntries, decimal tolerance = 1.00m, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxView);
        if (to < from) throw new BusinessRuleException("report.dates", "End date cannot be before start date.");

        var q = db.SupplierInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.Status == SupplierInvoiceStatus.Posted
                && i.PostingDate >= from && i.PostingDate <= to && i.SupplierGstin != null && i.SupplierGstin != "");
        if (actor.BranchScope is { } scope) q = q.Where(i => scope.Contains(i.BranchId));
        var books = await q.ToListAsync(ct);
        var supIds = books.Select(b => b.SupplierId).Distinct().ToList();
        var supNames = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        static string Key(string gstin, string invNo) =>
            $"{(gstin ?? "").Trim().ToUpperInvariant()}|{PurchaseRules.NormalizeInvoiceNumber(invNo ?? "")}";

        var bookMap = books.GroupBy(b => Key(b.SupplierGstin!, b.SupplierInvoiceNumber)).ToDictionary(g => g.Key, g => g.First());
        var portalMap = portalEntries
            .Where(p => !string.IsNullOrWhiteSpace(p.SupplierGstin) && !string.IsNullOrWhiteSpace(p.InvoiceNumber))
            .GroupBy(p => Key(p.SupplierGstin, p.InvoiceNumber))
            .ToDictionary(g => g.Key, g => new Gstr2bPortalEntry(
                g.First().SupplierGstin.Trim().ToUpperInvariant(),
                g.First().InvoiceNumber.Trim(),
                g.First().InvoiceDate,
                g.Sum(x => x.TaxableValue), g.Sum(x => x.Cgst), g.Sum(x => x.Sgst), g.Sum(x => x.Igst)));

        var rows = new List<Gstr2bReconcileRow>();
        var matched = 0; var mismatch = 0; var missingBooks = 0; var missing2b = 0;

        foreach (var (k, b) in bookMap)
        {
            var bTax = b.Cgst + b.Sgst + b.Igst;
            var sName = supNames.GetValueOrDefault(b.SupplierId, "");
            if (portalMap.TryGetValue(k, out var p))
            {
                var pTax = p.Cgst + p.Sgst + p.Igst;
                var diff = bTax - pTax;
                var isMatch = Math.Abs(b.TaxableAmount - p.TaxableValue) <= tolerance && Math.Abs(diff) <= tolerance;
                if (isMatch) matched++; else mismatch++;
                rows.Add(new(isMatch ? "Matched" : "ValueMismatch", b.SupplierGstin!, sName, b.SupplierInvoiceNumber, b.InvoiceDate,
                    b.TaxableAmount, bTax, p.TaxableValue, pTax, diff, b.Id));
            }
            else
            {
                missing2b++;
                rows.Add(new("MissingIn2B", b.SupplierGstin!, sName, b.SupplierInvoiceNumber, b.InvoiceDate,
                    b.TaxableAmount, bTax, 0m, 0m, bTax, b.Id));
            }
        }

        foreach (var (k, p) in portalMap)
        {
            if (bookMap.ContainsKey(k)) continue;
            missingBooks++;
            var pTax = p.Cgst + p.Sgst + p.Igst;
            rows.Add(new("MissingInBooks", p.SupplierGstin, "", p.InvoiceNumber, p.InvoiceDate,
                0m, 0m, p.TaxableValue, pTax, -pTax, null));
        }

        var ordered = rows.OrderBy(r => r.Status).ThenBy(r => r.SupplierGstin).ThenBy(r => r.InvoiceNumber).ToList();
        var booksTotalTax = ordered.Sum(r => r.BooksTax);
        var portalTotalTax = ordered.Sum(r => r.PortalTax);
        var atRisk = ordered.Where(r => r.Status == "MissingIn2B" || (r.Status == "ValueMismatch" && r.Difference > 0))
            .Sum(r => Math.Max(0m, r.Difference));

        return new Gstr2bReconcileReport(from, to, matched, mismatch, missingBooks, missing2b, booksTotalTax, portalTotalTax, atRisk, ordered);
    }

    public static List<Gstr2bPortalEntry> ParseGstr2bCsv(string csv)
    {
        var rows = BulkImportService.ParseCsv(csv);
        if (rows.Count < 2) throw new BusinessRuleException("gstr2b.empty", "Upload a CSV with header and at least one GSTR-2B row.");
        var hdr = rows[0].Select(h => h.Trim().ToLowerInvariant().Replace(" ", "_")).ToArray();
        int Col(params string[] names) { foreach (var n in names) { var i = Array.IndexOf(hdr, n); if (i >= 0) return i; } return -1; }
        var iGstin = Col("supplier_gstin", "gstin", "ctin");
        var iInv = Col("invoice_number", "inum", "invoice_no");
        var iDate = Col("invoice_date", "idt", "date");
        var iTaxable = Col("taxable_value", "txval", "taxable");
        var iCgst = Col("cgst", "camt");
        var iSgst = Col("sgst", "samt");
        var iIgst = Col("igst", "iamt");
        if (iGstin < 0 || iInv < 0 || iTaxable < 0)
            throw new BusinessRuleException("gstr2b.columns", "CSV must include supplier_gstin, invoice_number and taxable_value columns.");

        static decimal Dec(string[] r, int idx) => idx >= 0 && idx < r.Length && decimal.TryParse(r[idx].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;
        var list = new List<Gstr2bPortalEntry>();
        for (var i = 1; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            DateOnly? dt = iDate >= 0 && iDate < r.Length && DateOnly.TryParse(r[iDate].Trim(), CultureInfo.InvariantCulture, out var d) ? d : null;
            list.Add(new(r[iGstin].Trim(), r[iInv].Trim(), dt, Dec(r, iTaxable), Dec(r, iCgst), Dec(r, iSgst), Dec(r, iIgst)));
        }
        return list;
    }
}
