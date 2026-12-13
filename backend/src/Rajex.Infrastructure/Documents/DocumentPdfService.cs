using Microsoft.EntityFrameworkCore;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;

using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Hr;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Documents;

/// <summary>
/// Server-generated PDFs of single documents. Each one is read through the same service call as the screen that shows it, so the
/// permission, branch and personal-data rules are the same: a user who cannot open the invoice or payslip cannot download it either.
/// </summary>
public class DocumentPdfService(RajexDbContext db, SalesInvoiceService invoices, PayrollService payroll)
{
    public async Task<(byte[] Pdf, string FileName)> SalesInvoiceAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var v = await invoices.GetAsync(actor, id, ct);
        var inv = await db.SalesInvoices.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == v.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == v.CustomerId, ct);
        var final = v.Status is SalesInvoiceStatus.Posted or SalesInvoiceStatus.Cancelled;
        var title = final ? "Tax invoice" : "Draft — not a tax invoice";
        var seller = company.LegalName ?? company.Name;

        var doc = PdfSupport.NewDocument($"{title} {v.Number}", landscape: false);
        var sec = doc.LastSection;
        PdfSupport.Footer(sec, $"{seller} · {(v.Number ?? "draft")} · generated {DateTimeOffset.UtcNow:dd MMM yyyy HH:mm} UTC");

        var head = sec.AddTable();
        var w = PdfSupport.Width(sec);
        head.AddColumn(Unit.FromCentimeter(w * 0.6)); head.AddColumn(Unit.FromCentimeter(w * 0.4));
        var r = head.AddRow();
        var left = r.Cells[0];
        Bold(left.AddParagraph(seller), 12);
        AddLines(left, branch.Address ?? company.Address);
        Optional(left, "GSTIN", branch.Gstin ?? company.Gstin);
        Optional(left, "PAN", company.Pan);
        var right = r.Cells[1];
        right.Format.Alignment = ParagraphAlignment.Right;
        Bold(right.AddParagraph(title), 14);
        if (v.Status == SalesInvoiceStatus.Cancelled) Bold(right.AddParagraph("CANCELLED"), 11).Format.Font.Color = Colors.DarkRed;
        right.AddParagraph($"Invoice no. {v.Number ?? "—"}");
        right.AddParagraph($"Date {PdfSupport.Date(v.InvoiceDate)}");
        right.AddParagraph($"Due {PdfSupport.Date(v.DueDate)}");
        if (!string.IsNullOrWhiteSpace(v.CustomerPoNumber)) right.AddParagraph($"Customer PO {v.CustomerPoNumber}");
        Space(sec, 8);

        var parties = sec.AddTable();
        parties.Borders.Width = 0.25; parties.Borders.Color = Colors.LightGray;
        parties.AddColumn(Unit.FromCentimeter(w / 2)); parties.AddColumn(Unit.FromCentimeter(w / 2));
        var pr = parties.AddRow();
        pr.TopPadding = pr.BottomPadding = Unit.FromPoint(3);
        var bill = pr.Cells[0];
        Bold(bill.AddParagraph("Bill to"), 8).Format.Font.Color = Colors.Gray;
        Bold(bill.AddParagraph(customer.LegalName ?? customer.Name), 9);
        AddLines(bill, v.BillingAddress ?? customer.BillingAddress);
        Optional(bill, "GSTIN", inv.BuyerGstin);
        var ship = pr.Cells[1];
        Bold(ship.AddParagraph("Ship to"), 8).Format.Font.Color = Colors.Gray;
        AddLines(ship, v.ShippingAddress ?? v.BillingAddress ?? customer.BillingAddress);
        Optional(ship, "Place of supply", v.PlaceOfSupply);
        ship.AddParagraph(v.IsInterState ? "Inter-state supply (IGST)" : "Intra-state supply (CGST + SGST)");
        Space(sec, 8);

        var cols = v.IsInterState
            ? new[] { ("#", 0.5), ("Description", 5.0), ("HSN/SAC", 1.6), ("Qty", 1.3), ("Rate", 1.8), ("Disc.", 1.4), ("Taxable", 2.0), ("GST%", 1.2), ("IGST", 1.7), ("Total", 2.0) }
            : new[] { ("#", 0.5), ("Description", 4.4), ("HSN/SAC", 1.5), ("Qty", 1.2), ("Rate", 1.7), ("Disc.", 1.3), ("Taxable", 1.9), ("GST%", 1.1), ("CGST", 1.5), ("SGST", 1.5), ("Total", 1.9) };
        var lines = Table(sec, cols, w, numericFrom: 3);
        foreach (var l in v.Lines.OrderBy(l => l.LineNo))
        {
            var cells = new List<string> { l.LineNo.ToString(), l.Description, l.HsnCode ?? "", $"{l.Quantity:0.###} {l.Uom}", PdfSupport.Money(l.Rate),
                PdfSupport.Money(l.DiscountAmount), PdfSupport.Money(l.TaxableAmount), $"{l.GstRate:0.##}" };
            if (v.IsInterState) cells.Add(PdfSupport.Money(l.Igst)); else { cells.Add(PdfSupport.Money(l.Cgst)); cells.Add(PdfSupport.Money(l.Sgst)); }
            cells.Add(PdfSupport.Money(l.Total));
            Row(lines, cells, numericFrom: 3);
        }
        Space(sec, 6);

        var totals = sec.AddTable();
        totals.AddColumn(Unit.FromCentimeter(w - 6.5)); totals.AddColumn(Unit.FromCentimeter(4)); totals.AddColumn(Unit.FromCentimeter(2.5));
        void Total(string label, decimal amount, bool bold = false)
        {
            var tr = totals.AddRow();
            tr.Cells[1].AddParagraph(label);
            tr.Cells[2].AddParagraph(PdfSupport.Money(amount)).Format.Alignment = ParagraphAlignment.Right;
            if (bold) tr.Format.Font.Bold = true;
        }
        if (v.DiscountAmount != 0) Total("Discount", v.DiscountAmount);
        Total("Taxable value", v.TaxableAmount);
        if (v.IsInterState) Total("IGST", v.Igst); else { Total("CGST", v.Cgst); Total("SGST", v.Sgst); }
        if (v.TcsAmount > 0) Total($"TCS ({v.TcsSection ?? "TCS"} @ {v.TcsRate:0.###}%)", v.TcsAmount);
        Total("Invoice total (₹)", v.TotalAmount, bold: true);
        var words = sec.AddParagraph($"Amount in words: {v.AmountInWords}");
        words.Format.SpaceBefore = Unit.FromPoint(4);
        words.Format.Font.Italic = true;
        Space(sec, 8);

        // HSN-wise tax summary.
        Bold(sec.AddParagraph("Tax summary by HSN/SAC"), 9).Format.SpaceAfter = Unit.FromPoint(2);
        var hsnCols = v.IsInterState
            ? new[] { ("HSN/SAC", 3.0), ("GST %", 2.0), ("Taxable", 3.5), ("IGST", 3.5), ("Total tax", 3.5) }
            : new[] { ("HSN/SAC", 3.0), ("GST %", 2.0), ("Taxable", 3.0), ("CGST", 3.0), ("SGST", 3.0), ("Total tax", 3.0) };
        var hsn = Table(sec, hsnCols, w * 0.75, numericFrom: 1);
        foreach (var g in v.Lines.GroupBy(l => (l.HsnCode ?? "", l.GstRate)).OrderBy(g => g.Key.Item1).ThenBy(g => g.Key.GstRate))
        {
            var cells = new List<string> { g.Key.Item1 == "" ? "—" : g.Key.Item1, $"{g.Key.GstRate:0.##}", PdfSupport.Money(g.Sum(l => l.TaxableAmount)) };
            if (v.IsInterState) cells.Add(PdfSupport.Money(g.Sum(l => l.Igst)));
            else { cells.Add(PdfSupport.Money(g.Sum(l => l.Cgst))); cells.Add(PdfSupport.Money(g.Sum(l => l.Sgst))); }
            cells.Add(PdfSupport.Money(g.Sum(l => l.Cgst + l.Sgst + l.Igst)));
            Row(hsn, cells, numericFrom: 1);
        }
        Space(sec, 8);

        if (!string.IsNullOrWhiteSpace(inv.Irn))
        {
            var e = sec.AddParagraph($"IRN: {inv.Irn}");
            e.Format.Font.Size = 7;
            if (inv.IrnAckNumber is not null) sec.AddParagraph($"Ack. no. {inv.IrnAckNumber}" + (inv.IrnAckDate is { } ad ? $" dated {ad:dd MMM yyyy}" : "")).Format.Font.Size = 7;
        }
        if (!string.IsNullOrWhiteSpace(inv.EwayBillNumber)) sec.AddParagraph($"E-way bill no. {inv.EwayBillNumber}").Format.Font.Size = 7;
        if (!string.IsNullOrWhiteSpace(v.Notes)) { Space(sec, 4); sec.AddParagraph($"Notes: {v.Notes}"); }

        Space(sec, 18);
        var sign = sec.AddParagraph($"For {seller}");
        sign.Format.Alignment = ParagraphAlignment.Right;
        Space(sec, 24);
        sec.AddParagraph("Authorised signatory").Format.Alignment = ParagraphAlignment.Right;

        var name = $"invoice_{Safe(v.Number ?? "draft")}.pdf";
        return (PdfSupport.Render(doc), name);
    }

    public async Task<(byte[] Pdf, string FileName)> PayslipAsync(Actor actor, Guid runId, Guid employeeId, CancellationToken ct = default)
    {
        var p = await payroll.PayslipAsync(actor, runId, employeeId, ct);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var employer = company.LegalName ?? company.Name;
        var month = p.Month.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var final = p.RunStatus is PayrollRunStatus.Approved;

        var doc = PdfSupport.NewDocument($"Payslip {p.EmployeeCode} {month}", landscape: false);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        PdfSupport.Footer(sec, $"Payslip {p.EmployeeCode} {month} · computer-generated · {DateTimeOffset.UtcNow:dd MMM yyyy HH:mm} UTC");
        Bold(sec.AddParagraph(employer), 12);
        AddLines(sec, company.Address);
        Space(sec, 4);
        Bold(sec.AddParagraph($"Payslip for {month}"), 14);
        if (!final) Bold(sec.AddParagraph($"Payroll run status: {p.RunStatus} — not final"), 9).Format.Font.Color = Colors.DarkRed;
        Space(sec, 6);

        var info = sec.AddTable();
        info.Borders.Width = 0.25; info.Borders.Color = Colors.LightGray;
        foreach (var c in new[] { 0.2, 0.3, 0.2, 0.3 }) info.AddColumn(Unit.FromCentimeter(w * c));
        void Pair(string l1, string? v1, string l2, string? v2)
        {
            var row = info.AddRow();
            row.Cells[0].AddParagraph(l1).Format.Font.Color = Colors.Gray; row.Cells[1].AddParagraph(v1 ?? "—");
            row.Cells[2].AddParagraph(l2).Format.Font.Color = Colors.Gray; row.Cells[3].AddParagraph(v2 ?? "—");
        }
        Pair("Employee", $"{p.EmployeeName} ({p.EmployeeCode})", "Branch", p.BranchName);
        Pair("Designation", p.Designation, "Department", p.Department);
        Pair("Date of joining", PdfSupport.Date(p.DateOfJoining), "PAN", p.Pan);
        Pair("UAN", p.Uan, "Bank account", p.BankAccount);
        Pair("Days in month", p.DaysInMonth.ToString(), "Payable days", $"{p.PayableDays:0.##} (LOP {p.LopDays:0.##})");
        Space(sec, 8);

        var earnings = p.Lines.Where(l => l.Kind is PayslipLineKind.Earning or PayslipLineKind.Reimbursement).ToList();
        var deductions = p.Lines.Where(l => l.Kind is PayslipLineKind.Deduction or PayslipLineKind.AdvanceRecovery).ToList();
        var t = Table(sec, [("Earnings", 5.5), ("Full month", 2.3), ("Amount", 2.3), ("Deductions", 5.6), ("Amount", 2.3)], w);
        foreach (var i in new[] { 1, 2, 4 }) t.Rows[0].Cells[i].Format.Alignment = ParagraphAlignment.Right;
        for (var i = 0; i < Math.Max(earnings.Count, deductions.Count); i++)
        {
            var e = i < earnings.Count ? earnings[i] : null;
            var d = i < deductions.Count ? deductions[i] : null;
            var row = t.AddRow();
            if (e is not null)
            {
                row.Cells[0].AddParagraph(e.Kind == PayslipLineKind.Reimbursement ? $"{e.Name} (reimbursement)" : e.Name);
                Right(row.Cells[1], PdfSupport.Money(e.FullAmount)); Right(row.Cells[2], PdfSupport.Money(e.Amount));
            }
            if (d is not null)
            {
                row.Cells[3].AddParagraph(d.Kind == PayslipLineKind.AdvanceRecovery ? $"{d.Name} (advance recovery)" : d.Name);
                Right(row.Cells[4], PdfSupport.Money(d.Amount));
            }
        }
        var tot = t.AddRow();
        tot.Format.Font.Bold = true; tot.Shading.Color = new Color(245, 246, 248);
        tot.Cells[0].AddParagraph("Total earnings"); Right(tot.Cells[2], PdfSupport.Money(p.Gross + p.Reimbursements));
        tot.Cells[3].AddParagraph("Total deductions"); Right(tot.Cells[4], PdfSupport.Money(p.Deductions + p.AdvanceRecovery));
        Space(sec, 8);
        var net = sec.AddParagraph($"Net pay: ₹ {PdfSupport.Money(p.Net)}");
        Bold(net, 12);
        sec.AddParagraph($"In words: {SalesRules.AmountInWords(p.Net)}").Format.Font.Italic = true;
        if (p.PaidOn is { } paid) sec.AddParagraph($"Paid on {PdfSupport.Date(paid)}");

        var employerLines = p.Lines.Where(l => l.Kind == PayslipLineKind.EmployerContribution).ToList();
        if (employerLines.Count > 0)
        {
            Space(sec, 8);
            Bold(sec.AddParagraph("Employer contributions (not part of net pay)"), 9).Format.SpaceAfter = Unit.FromPoint(2);
            var ec = Table(sec, [("Component", 6.0), ("Amount", 2.5)], w * 0.5, numericFrom: 1);
            foreach (var l in employerLines) Row(ec, [l.Name, PdfSupport.Money(l.Amount)], numericFrom: 1);
        }
        return (PdfSupport.Render(doc), $"payslip_{Safe(p.EmployeeCode)}_{p.Month:yyyyMM}.pdf");
    }

    private static Table Table(Section sec, (string Name, double Weight)[] cols, double width, int numericFrom = int.MaxValue)
    {
        var t = sec.AddTable();
        t.Borders.Bottom.Width = 0.25; t.Borders.Bottom.Color = Colors.LightGray;
        t.Format.Font.Size = 7.5;
        var total = cols.Sum(c => c.Weight);
        foreach (var c in cols) t.AddColumn(Unit.FromCentimeter(width * c.Weight / total));
        var h = t.AddRow();
        h.HeadingFormat = true; h.Format.Font.Bold = true; h.Shading.Color = new Color(232, 236, 242);
        for (var i = 0; i < cols.Length; i++)
        {
            h.Cells[i].AddParagraph(cols[i].Name);
            if (i >= numericFrom) h.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }
        return t;
    }

    private static void Row(Table t, IList<string> cells, int numericFrom)
    {
        var r = t.AddRow();
        for (var i = 0; i < cells.Count; i++)
        {
            r.Cells[i].AddParagraph(cells[i]);
            if (i >= numericFrom) r.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }
    }

    private static void Right(Cell c, string text) => c.AddParagraph(text).Format.Alignment = ParagraphAlignment.Right;

    private static Paragraph Bold(Paragraph p, double size)
    {
        p.Format.Font.Bold = true; p.Format.Font.Size = size;
        return p;
    }

    private static void Space(Section sec, double points) => sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(points);

    private static void AddLines(Cell c, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) c.AddParagraph(line);
    }

    private static void AddLines(Section s, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) s.AddParagraph(line);
    }

    private static void Optional(Cell c, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) c.AddParagraph($"{label}: {value}");
    }

    private static string Safe(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
}
