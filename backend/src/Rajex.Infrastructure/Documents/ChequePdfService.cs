using Microsoft.EntityFrameworkCore;
using MigraDoc.DocumentObjectModel;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Documents;

/// <summary>
/// Tally-style CTS-2010 Indian cheque leaf PDF generator (standard 202mm × 92mm layout)
/// with A/C Payee crossing, DDMMYYYY date boxes, payee legal name, amount in words and boxed ₹ figure.
/// </summary>
public class ChequePdfService(RajexDbContext db, SupplierPaymentService payments)
{
    public async Task<(byte[] Pdf, string FileName)> SupplierChequeAsync(Actor actor, Guid paymentId, bool accountPayee = true, CancellationToken ct = default)
    {
        var p = await payments.GetAsync(actor, paymentId, ct);
        var supplier = await db.Suppliers.AsNoTracking().FirstAsync(s => s.Id == p.SupplierId, ct);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var payee = supplier.LegalName ?? supplier.Name;

        PdfSupport.EnsureFonts();
        var doc = new Document();
        doc.Info.Title = $"Cheque {p.Number ?? "draft"}";
        doc.Styles[StyleNames.Normal]!.Font.Name = BundledFontResolver.Family;
        doc.Styles[StyleNames.Normal]!.Font.Size = 9.5;

        var sec = doc.AddSection();
        // Official Indian CTS-2010 cheque leaf size: 202mm × 92mm.
        sec.PageSetup.PageWidth = Unit.FromMillimeter(202);
        sec.PageSetup.PageHeight = Unit.FromMillimeter(92);
        sec.PageSetup.LeftMargin = Unit.FromMillimeter(14);
        sec.PageSetup.RightMargin = Unit.FromMillimeter(10);
        sec.PageSetup.TopMargin = Unit.FromMillimeter(8);
        sec.PageSetup.BottomMargin = Unit.FromMillimeter(6);

        var top = sec.AddTable();
        top.AddColumn(Unit.FromMillimeter(110));
        top.AddColumn(Unit.FromMillimeter(68));
        var tr = top.AddRow();
        if (accountPayee)
        {
            var ap = tr.Cells[0].AddParagraph("══ A/C PAYEE ONLY ══");
            ap.Format.Font.Bold = true; ap.Format.Font.Size = 8;
        }
        var dtDigits = string.Join("  ", p.PaymentDate.ToString("ddMMyyyy").Select(ch => ch.ToString()));
        var dtP = tr.Cells[1].AddParagraph($"Date:  {dtDigits}");
        dtP.Format.Alignment = ParagraphAlignment.Right;
        dtP.Format.Font.Bold = true; dtP.Format.Font.Size = 10;

        var pay = sec.AddParagraph($"Pay:   {payee}");
        pay.Format.SpaceBefore = Unit.FromMillimeter(8);
        pay.Format.Font.Bold = true; pay.Format.Font.Size = 10.5;

        var mid = sec.AddTable();
        mid.Format.SpaceBefore = Unit.FromMillimeter(5);
        mid.LeftPadding = mid.RightPadding = Unit.FromMillimeter(2);
        mid.TopPadding = mid.BottomPadding = Unit.FromMillimeter(1.5);
        mid.AddColumn(Unit.FromMillimeter(126));
        mid.AddColumn(Unit.FromMillimeter(52));
        var mr = mid.AddRow();
        var words = mr.Cells[0].AddParagraph($"Rupees:  {SalesRules.AmountInWords(p.Amount)}");
        words.Format.Font.Size = 9;
        var fig = mr.Cells[1].AddParagraph($"₹ {PdfSupport.Money(p.Amount)} /-");
        fig.Format.Alignment = ParagraphAlignment.Right;
        fig.Format.Font.Bold = true; fig.Format.Font.Size = 11;
        mr.Cells[1].Borders.Width = 0.75; mr.Cells[1].Borders.Color = Colors.Black;

        var foot = sec.AddTable();
        foot.Format.SpaceBefore = Unit.FromMillimeter(14);
        foot.AddColumn(Unit.FromMillimeter(100));
        foot.AddColumn(Unit.FromMillimeter(78));
        var fr = foot.AddRow();
        var rf = fr.Cells[0].AddParagraph($"Voucher: {p.Number ?? "Draft"}" + (!string.IsNullOrWhiteSpace(p.Reference) ? $"  ·  Chq/Ref: {p.Reference}" : ""));
        rf.Format.Font.Size = 7; rf.Format.Font.Color = Colors.Gray;
        var sig = fr.Cells[1].AddParagraph($"For {company.LegalName ?? company.Name}\n\nAuthorised Signatory");
        sig.Format.Alignment = ParagraphAlignment.Right; sig.Format.Font.Size = 8;

        var safe = new string((p.Number ?? "draft").Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
        return (PdfSupport.Render(doc), $"cheque_{safe}.pdf");
    }
}
