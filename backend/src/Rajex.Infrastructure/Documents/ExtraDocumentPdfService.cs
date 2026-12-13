using Microsoft.EntityFrameworkCore;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Documents;

/// <summary>
/// Server-generated PDFs for quotations, orders, delivery challans, purchase orders, receipts, payments and customer notes.
/// Each method loads the document through its own service so permission and branch checks stay identical to the screen.
/// </summary>
public class ExtraDocumentPdfService(
    RajexDbContext db,
    QuotationService quotations,
    SalesOrderService salesOrders,
    DeliveryService deliveries,
    CustomerReceiptService receipts,
    CustomerNoteService customerNotes,
    PurchaseOrderService purchaseOrders,
    SupplierPaymentService supplierPayments)
{
    public async Task<(byte[] Pdf, string FileName)> QuotationAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var q = await quotations.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, q.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == q.CustomerId, ct);
        var title = q.Status == QuotationStatus.Draft ? "Quotation (Draft)" : "Sales Quotation";
        var doc = Begin(company, branch, title, q.Number ?? "Draft",
            [("Date", PdfSupport.Date(q.QuoteDate)), ("Valid until", q.ValidUntil is { } v ? PdfSupport.Date(v) : "—"), ("Status", q.Status.ToString())],
            "Customer", customer.LegalName ?? customer.Name, customer.BillingAddress, customer.Gstin, q.PlaceOfSupply, q.IsInterState);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        AddPricedLines(sec, w, q.IsInterState, q.Lines.OrderBy(l => l.LineNo).Select(l =>
            (l.LineNo, l.Description, l.HsnCode, $"{l.Quantity:0.###} {l.Uom}", l.Rate, l.DiscountAmount, l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.Total)));
        AddTotals(sec, w, q.IsInterState, q.DiscountAmount, q.TaxableAmount, q.Cgst, q.Sgst, q.Igst, q.TotalAmount, SalesRules.AmountInWords(q.TotalAmount));
        AddFooterNotes(sec, company.LegalName ?? company.Name, q.Terms, q.Notes);
        return (PdfSupport.Render(doc), $"quotation_{Safe(q.Number ?? "draft")}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> SalesOrderAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var so = await salesOrders.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, so.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == so.CustomerId, ct);
        var title = so.Status == SalesOrderStatus.Draft ? "Sales Order (Draft)" : "Sales Order";
        var meta = new List<(string, string)> { ("Date", PdfSupport.Date(so.OrderDate)), ("Status", so.Status.ToString()) };
        if (so.ExpectedDeliveryDate is { } ed) meta.Add(("Expected delivery", PdfSupport.Date(ed)));
        if (!string.IsNullOrWhiteSpace(so.CustomerPoNumber)) meta.Add(("Customer PO", so.CustomerPoNumber));
        var doc = Begin(company, branch, title, so.Number ?? "Draft", meta,
            "Customer", customer.LegalName ?? customer.Name, customer.BillingAddress, customer.Gstin, so.PlaceOfSupply, so.IsInterState);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        AddPricedLines(sec, w, so.IsInterState, so.Lines.OrderBy(l => l.LineNo).Select(l =>
            (l.LineNo, l.Description, l.HsnCode, $"{l.Quantity:0.###} {l.Uom}", l.Rate, l.DiscountAmount, l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.Total)));
        AddTotals(sec, w, so.IsInterState, so.DiscountAmount, so.TaxableAmount, so.Cgst, so.Sgst, so.Igst, so.TotalAmount, SalesRules.AmountInWords(so.TotalAmount));
        AddFooterNotes(sec, company.LegalName ?? company.Name, so.Terms, so.Notes);
        return (PdfSupport.Render(doc), $"sales-order_{Safe(so.Number ?? "draft")}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> DeliveryChallanAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var d = await deliveries.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, d.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == d.CustomerId, ct);
        var title = d.Status == DeliveryStatus.Cancelled ? "Delivery Challan (CANCELLED)" : "Delivery Challan";
        var meta = new List<(string, string)> { ("Date", PdfSupport.Date(d.DeliveryDate)), ("Sales order", d.SalesOrderNumber ?? "—"), ("Status", d.Status.ToString()) };
        if (!string.IsNullOrWhiteSpace(d.Transporter)) meta.Add(("Transporter", d.Transporter));
        if (!string.IsNullOrWhiteSpace(d.VehicleNumber)) meta.Add(("Vehicle", d.VehicleNumber));
        if (!string.IsNullOrWhiteSpace(d.TrackingNumber)) meta.Add(("LR / Tracking", d.TrackingNumber));
        var doc = Begin(company, branch, title, d.Number ?? "Draft", meta,
            "Deliver to", customer.LegalName ?? customer.Name, d.ShippingAddress ?? customer.ShippingAddress ?? customer.BillingAddress, customer.Gstin, null, null);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        var cols = new[] { ("#", 0.7), ("Description", 7.8), ("HSN/SAC", 2.2), ("Batch", 2.8), ("Quantity", 2.5), ("Warehouse", 2.0) };
        var tbl = MakeTable(sec, cols, w, numericFrom: 4);
        foreach (var l in d.Lines.OrderBy(x => x.LineNo))
            AddRow(tbl, [l.LineNo.ToString(), l.Description, l.HsnCode ?? "", l.BatchNo ?? "", $"{l.Quantity:0.###} {l.Uom}", d.WarehouseCode ?? "—"], numericFrom: 4);
        if (!string.IsNullOrWhiteSpace(d.ReceivedBy))
        {
            Space(sec, 8);
            sec.AddParagraph($"Received by: {d.ReceivedBy}" + (d.DeliveredOn is { } don ? $" on {PdfSupport.Date(don)}" : ""));
        }
        AddFooterNotes(sec, company.LegalName ?? company.Name, null, d.Notes);
        return (PdfSupport.Render(doc), $"delivery-challan_{Safe(d.Number ?? "draft")}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> PurchaseOrderAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var po = await purchaseOrders.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, po.BranchId, ct);
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == po.SupplierId, ct);
        var title = po.Status == PurchaseOrderStatus.Draft ? "Purchase Order (Draft)" : "Purchase Order";
        var meta = new List<(string, string)> { ("Date", PdfSupport.Date(po.OrderDate)), ("Status", po.Status.ToString()) };
        if (po.ExpectedDate is { } ed) meta.Add(("Expected", PdfSupport.Date(ed)));
        var doc = Begin(company, branch, title, po.Number ?? "Draft", meta,
            "Supplier", supplier.LegalName ?? supplier.Name, supplier.Address, supplier.Gstin, supplier.StateCode, po.IsInterState);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        var cols = new[] { ("#", 0.6), ("Description", 6.4), ("Qty", 2.0), ("Rate", 2.3), ("Taxable", 2.4), ("GST%", 1.4), ("Tax", 2.0), ("Total", 2.4) };
        var tbl = MakeTable(sec, cols, w, numericFrom: 2);
        foreach (var l in po.Lines.OrderBy(x => x.LineNo))
            AddRow(tbl, [l.LineNo.ToString(), l.Description, $"{l.Quantity:0.###} {l.Uom}", PdfSupport.Money(l.Rate),
                PdfSupport.Money(l.TaxableAmount), $"{l.GstRate:0.##}", PdfSupport.Money(l.TaxAmount), PdfSupport.Money(l.TaxableAmount + l.TaxAmount)], numericFrom: 2);
        Space(sec, 6);
        var cgst = po.IsInterState ? 0m : Math.Round(po.TaxAmount / 2m, 2, MidpointRounding.AwayFromZero);
        var sgst = po.IsInterState ? 0m : po.TaxAmount - cgst;
        var igst = po.IsInterState ? po.TaxAmount : 0m;
        AddTotals(sec, w, po.IsInterState, 0m, po.TaxableAmount, cgst, sgst, igst, po.TotalAmount, SalesRules.AmountInWords(po.TotalAmount));
        AddFooterNotes(sec, company.LegalName ?? company.Name, po.Terms, po.Notes);
        return (PdfSupport.Render(doc), $"purchase-order_{Safe(po.Number ?? "draft")}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> CustomerReceiptAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var r = await receipts.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, r.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == r.CustomerId, ct);
        var bank = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == r.DepositAccountId, ct);
        var title = r.Status == CustomerReceiptStatus.Cancelled ? "Receipt Voucher (CANCELLED)" : "Receipt Voucher";
        var meta = new List<(string, string)> { ("Date", PdfSupport.Date(r.ReceiptDate)), ("Mode", r.Mode.ToString()), ("Status", r.Status.ToString()) };
        if (!string.IsNullOrWhiteSpace(r.Reference)) meta.Add(("Reference", r.Reference));
        if (bank is not null) meta.Add(("Deposited to", $"{bank.Code} · {bank.Name}"));
        var doc = Begin(company, branch, title, r.Number ?? "Draft", meta,
            "Received from", customer.LegalName ?? customer.Name, customer.BillingAddress, customer.Gstin, null, null);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);

        if (r.Allocations.Count > 0)
        {
            var cols = new[] { ("Invoice no.", 6.0), ("Allocated amount (₹)", 4.0) };
            var tbl = MakeTable(sec, cols, w * 0.6, numericFrom: 1);
            foreach (var a in r.Allocations)
                AddRow(tbl, [a.InvoiceNumber ?? "—", PdfSupport.Money(a.Amount)], numericFrom: 1);
            Space(sec, 6);
        }
        var sum = sec.AddTable();
        sum.AddColumn(Unit.FromCentimeter(w - 7)); sum.AddColumn(Unit.FromCentimeter(4.5)); sum.AddColumn(Unit.FromCentimeter(2.5));
        void Line(string label, decimal amt, bool bold = false)
        {
            var row = sum.AddRow();
            row.Cells[1].AddParagraph(label);
            row.Cells[2].AddParagraph(PdfSupport.Money(amt)).Format.Alignment = ParagraphAlignment.Right;
            if (bold) row.Format.Font.Bold = true;
        }
        Line("Amount received", r.Amount);
        if (r.TdsAmount > 0) Line($"TDS deducted ({r.TdsSection ?? "TDS"})", r.TdsAmount);
        Line("Total settled (₹)", r.Amount + r.TdsAmount, bold: true);
        var words = sec.AddParagraph($"Amount in words: {SalesRules.AmountInWords(r.Amount + r.TdsAmount)}");
        words.Format.SpaceBefore = Unit.FromPoint(4); words.Format.Font.Italic = true;
        AddFooterNotes(sec, company.LegalName ?? company.Name, null, r.Notes);
        return (PdfSupport.Render(doc), $"receipt_{Safe(r.Number ?? "draft")}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> SupplierPaymentAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var p = await supplierPayments.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, p.BranchId, ct);
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == p.SupplierId, ct);
        var bank = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == p.PaidFromAccountId, ct);
        var title = p.Status == PaymentStatus.Cancelled ? "Payment Voucher (CANCELLED)" : "Payment Voucher";
        var meta = new List<(string, string)> { ("Date", PdfSupport.Date(p.PaymentDate)), ("Mode", p.Mode.ToString()), ("Status", p.Status.ToString()) };
        if (!string.IsNullOrWhiteSpace(p.Reference)) meta.Add(("Reference", p.Reference));
        if (bank is not null) meta.Add(("Paid from", $"{bank.Code} · {bank.Name}"));
        var doc = Begin(company, branch, title, p.Number ?? "Draft", meta,
            "Paid to", supplier.LegalName ?? supplier.Name, supplier.Address, supplier.Gstin, null, null);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);

        if (p.Allocations.Count > 0)
        {
            var cols = new[] { ("Supplier bill", 6.0), ("Allocated amount (₹)", 4.0) };
            var tbl = MakeTable(sec, cols, w * 0.6, numericFrom: 1);
            foreach (var a in p.Allocations)
                AddRow(tbl, [a.SupplierInvoiceNumber ?? "—", PdfSupport.Money(a.Amount)], numericFrom: 1);
            Space(sec, 6);
        }
        var sum = sec.AddTable();
        sum.AddColumn(Unit.FromCentimeter(w - 7)); sum.AddColumn(Unit.FromCentimeter(4.5)); sum.AddColumn(Unit.FromCentimeter(2.5));
        var row = sum.AddRow();
        row.Format.Font.Bold = true;
        row.Cells[1].AddParagraph("Amount paid (₹)");
        row.Cells[2].AddParagraph(PdfSupport.Money(p.Amount)).Format.Alignment = ParagraphAlignment.Right;
        var words = sec.AddParagraph($"Amount in words: {SalesRules.AmountInWords(p.Amount)}");
        words.Format.SpaceBefore = Unit.FromPoint(4); words.Format.Font.Italic = true;
        AddFooterNotes(sec, company.LegalName ?? company.Name, null, p.Notes);
        return (PdfSupport.Render(doc), $"payment_{Safe(p.Number ?? "draft")}.pdf");
    }

    public async Task<(byte[] Pdf, string FileName)> CustomerNoteAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var n = await customerNotes.GetAsync(actor, id, ct);
        var (company, branch) = await OrgAsync(actor.CompanyId, n.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == n.CustomerId, ct);
        var kindTitle = n.Kind == NoteKind.CreditNote ? "Credit Note" : "Debit Note";
        var title = n.Status == NoteStatus.Cancelled ? $"{kindTitle} (CANCELLED)" : kindTitle;
        var meta = new List<(string, string)> { ("Date", PdfSupport.Date(n.NoteDate)), ("Against invoice", n.InvoiceNumber ?? "—"), ("Reason", n.Reason.ToString()), ("Status", n.Status.ToString()) };
        var doc = Begin(company, branch, title, n.Number ?? "Draft", meta,
            "Customer", customer.LegalName ?? customer.Name, customer.BillingAddress, customer.Gstin, customer.StateCode, n.IsInterState);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        AddPricedLines(sec, w, n.IsInterState, n.Lines.OrderBy(l => l.LineNo).Select(l =>
            (l.LineNo, l.Description, (string?)null, $"{l.Quantity:0.###}", l.Rate, 0m, l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.TaxableAmount + l.Cgst + l.Sgst + l.Igst)));
        AddTotals(sec, w, n.IsInterState, 0m, n.TaxableAmount, n.Cgst, n.Sgst, n.Igst, n.TotalAmount, n.AmountInWords);
        AddFooterNotes(sec, company.LegalName ?? company.Name, null, n.Notes ?? n.ReasonText);
        return (PdfSupport.Render(doc), $"{(n.Kind == NoteKind.CreditNote ? "credit" : "debit")}-note_{Safe(n.Number ?? "draft")}.pdf");
    }

    private async Task<(Rajex.Domain.Organization.Company, Rajex.Domain.Organization.Branch)> OrgAsync(Guid companyId, Guid branchId, CancellationToken ct)
    {
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId, ct);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == branchId, ct);
        return (company, branch);
    }

    private static Document Begin(Rajex.Domain.Organization.Company company, Rajex.Domain.Organization.Branch branch,
        string title, string number, IEnumerable<(string Label, string Value)> meta,
        string partyLabel, string partyName, string? partyAddress, string? partyGstin, string? placeOfSupply, bool? interState)
    {
        var seller = company.LegalName ?? company.Name;
        var doc = PdfSupport.NewDocument($"{title} {number}", landscape: false);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        PdfSupport.Footer(sec, $"{seller} · {number} · generated {DateTimeOffset.UtcNow:dd MMM yyyy HH:mm} UTC");

        var head = sec.AddTable();
        head.AddColumn(Unit.FromCentimeter(w * 0.58)); head.AddColumn(Unit.FromCentimeter(w * 0.42));
        var r = head.AddRow();
        var left = r.Cells[0];
        Bold(left.AddParagraph(seller), 12);
        AddLines(left, branch.Address ?? company.Address);
        Optional(left, "GSTIN", branch.Gstin ?? company.Gstin);
        Optional(left, "PAN", company.Pan);
        var right = r.Cells[1];
        right.Format.Alignment = ParagraphAlignment.Right;
        Bold(right.AddParagraph(title), 13);
        right.AddParagraph($"No. {number}");
        foreach (var (k, v) in meta) right.AddParagraph($"{k}: {v}");
        Space(sec, 8);

        var pTbl = sec.AddTable();
        pTbl.Borders.Width = 0.25; pTbl.Borders.Color = Colors.LightGray;
        pTbl.AddColumn(Unit.FromCentimeter(w * 0.6)); pTbl.AddColumn(Unit.FromCentimeter(w * 0.4));
        var pr = pTbl.AddRow();
        pr.TopPadding = pr.BottomPadding = Unit.FromPoint(3);
        Bold(pr.Cells[0].AddParagraph(partyLabel), 8).Format.Font.Color = Colors.Gray;
        Bold(pr.Cells[0].AddParagraph(partyName), 9);
        AddLines(pr.Cells[0], partyAddress);
        Optional(pr.Cells[0], "GSTIN", partyGstin);
        if (!string.IsNullOrWhiteSpace(placeOfSupply)) Optional(pr.Cells[1], "Place of supply", placeOfSupply);
        if (interState is { } isInter) pr.Cells[1].AddParagraph(isInter ? "Inter-state (IGST)" : "Intra-state (CGST + SGST)");
        Space(sec, 8);
        return doc;
    }

    private static void AddPricedLines(Section sec, double w, bool interState,
        IEnumerable<(int LineNo, string Desc, string? Hsn, string Qty, decimal Rate, decimal Disc, decimal Taxable, decimal GstRate, decimal Cgst, decimal Sgst, decimal Igst, decimal Total)> items)
    {
        var cols = interState
            ? new[] { ("#", 0.5), ("Description", 5.0), ("HSN/SAC", 1.6), ("Qty", 1.5), ("Rate", 1.8), ("Disc.", 1.3), ("Taxable", 2.0), ("GST%", 1.1), ("IGST", 1.7), ("Total", 2.0) }
            : new[] { ("#", 0.5), ("Description", 4.4), ("HSN/SAC", 1.5), ("Qty", 1.4), ("Rate", 1.7), ("Disc.", 1.2), ("Taxable", 1.9), ("GST%", 1.1), ("CGST", 1.5), ("SGST", 1.5), ("Total", 1.9) };
        var tbl = MakeTable(sec, cols, w, numericFrom: 3);
        foreach (var l in items)
        {
            var cells = new List<string> { l.LineNo.ToString(), l.Desc, l.Hsn ?? "", l.Qty, PdfSupport.Money(l.Rate), PdfSupport.Money(l.Disc), PdfSupport.Money(l.Taxable), $"{l.GstRate:0.##}" };
            if (interState) cells.Add(PdfSupport.Money(l.Igst)); else { cells.Add(PdfSupport.Money(l.Cgst)); cells.Add(PdfSupport.Money(l.Sgst)); }
            cells.Add(PdfSupport.Money(l.Total));
            AddRow(tbl, cells, numericFrom: 3);
        }
        Space(sec, 6);
    }

    private static void AddTotals(Section sec, double w, bool interState, decimal disc, decimal taxable, decimal cgst, decimal sgst, decimal igst, decimal total, string words)
    {
        var t = sec.AddTable();
        t.AddColumn(Unit.FromCentimeter(w - 6.5)); t.AddColumn(Unit.FromCentimeter(4)); t.AddColumn(Unit.FromCentimeter(2.5));
        void Row(string label, decimal amt, bool bold = false)
        {
            var r = t.AddRow();
            r.Cells[1].AddParagraph(label);
            r.Cells[2].AddParagraph(PdfSupport.Money(amt)).Format.Alignment = ParagraphAlignment.Right;
            if (bold) r.Format.Font.Bold = true;
        }
        if (disc != 0) Row("Discount", disc);
        Row("Taxable value", taxable);
        if (interState) Row("IGST", igst); else { Row("CGST", cgst); Row("SGST", sgst); }
        Row("Total (₹)", total, bold: true);
        var p = sec.AddParagraph($"Amount in words: {words}");
        p.Format.SpaceBefore = Unit.FromPoint(4); p.Format.Font.Italic = true;
    }

    private static void AddFooterNotes(Section sec, string seller, string? terms, string? notes)
    {
        if (!string.IsNullOrWhiteSpace(terms)) { Space(sec, 6); sec.AddParagraph($"Terms: {terms}"); }
        if (!string.IsNullOrWhiteSpace(notes)) { Space(sec, 4); sec.AddParagraph($"Notes: {notes}"); }
        Space(sec, 18);
        sec.AddParagraph($"For {seller}").Format.Alignment = ParagraphAlignment.Right;
        Space(sec, 22);
        sec.AddParagraph("Authorised signatory").Format.Alignment = ParagraphAlignment.Right;
    }

    private static Table MakeTable(Section sec, (string Name, double Weight)[] cols, double widthCm, int numericFrom)
    {
        var t = sec.AddTable();
        t.Borders.Width = 0.25; t.Borders.Color = Colors.LightGray;
        t.Format.Font.Size = 7.5;
        var sum = cols.Sum(c => c.Weight);
        foreach (var c in cols) t.AddColumn(Unit.FromCentimeter(widthCm * c.Weight / sum));
        var h = t.AddRow();
        h.HeadingFormat = true; h.Format.Font.Bold = true; h.Shading.Color = Color.FromRgb(238, 241, 245);
        for (var i = 0; i < cols.Length; i++)
        {
            h.Cells[i].AddParagraph(cols[i].Name);
            if (i >= numericFrom) h.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }
        return t;
    }

    private static void AddRow(Table t, IList<string> cells, int numericFrom)
    {
        var r = t.AddRow();
        for (var i = 0; i < cells.Count; i++)
        {
            r.Cells[i].AddParagraph(cells[i]);
            if (i >= numericFrom) r.Cells[i].Format.Alignment = ParagraphAlignment.Right;
        }
    }

    private static Paragraph Bold(Paragraph p, double size) { p.Format.Font.Bold = true; p.Format.Font.Size = size; return p; }
    private static void Space(Section sec, double pt) => sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(pt);
    private static void AddLines(Cell c, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) c.AddParagraph(line);
    }
    private static void Optional(Cell c, string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) c.AddParagraph($"{label}: {value}"); }
    private static string Safe(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
}
