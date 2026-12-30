using Microsoft.EntityFrameworkCore;
using MigraDoc.DocumentObjectModel;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Infrastructure.Documents;

/// <summary>Printable full-and-final settlement statement, read through the same service call (and access rules) as the screen.</summary>
public class SettlementPdfService(RajexDbContext db, SettlementService settlements)
{
    public async Task<(byte[] Pdf, string FileName)> StatementAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        var s = await settlements.GetAsync(actor, id, ct);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var doc = PdfSupport.NewDocument($"Full and final settlement {s.EmployeeCode}", landscape: false);
        var sec = doc.LastSection;
        var w = PdfSupport.Width(sec);
        PdfSupport.Footer(sec, $"Full and final settlement {s.EmployeeCode} · computer-generated · {CompanyClock.Local(DateTimeOffset.UtcNow):dd MMM yyyy HH:mm}");
        Bold(sec.AddParagraph(company.LegalName ?? company.Name), 12);
        if (!string.IsNullOrWhiteSpace(company.Address))
            foreach (var line in company.Address.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) sec.AddParagraph(line);
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(4);
        Bold(sec.AddParagraph("Full and final settlement statement"), 14);
        if (s.Status is not (SettlementStatus.Approved or SettlementStatus.Paid))
            Bold(sec.AddParagraph($"Status: {Wording.Words(s.Status)} — not final"), 9).Format.Font.Color = Colors.DarkRed;
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(6);

        var info = sec.AddTable();
        info.Borders.Width = 0.25; info.Borders.Color = Colors.LightGray;
        info.TopPadding = info.BottomPadding = Unit.FromPoint(1);
        foreach (var c in new[] { 0.2, 0.3, 0.2, 0.3 }) info.AddColumn(Unit.FromCentimeter(w * c));
        void Pair(string l1, string? v1, string l2, string? v2)
        {
            var row = info.AddRow();
            row.Cells[0].AddParagraph(l1).Format.Font.Color = Colors.Gray; row.Cells[1].AddParagraph(v1 ?? "—");
            row.Cells[2].AddParagraph(l2).Format.Font.Color = Colors.Gray; row.Cells[3].AddParagraph(v2 ?? "—");
        }
        Pair("Employee", $"{s.EmployeeName} ({s.EmployeeCode})", "Branch", s.BranchName);
        Pair("Date of joining", PdfSupport.Date(s.DateOfJoining), "Exit date", PdfSupport.Date(s.ExitDate) + (s.ExitReason is null ? "" : $" ({s.ExitReason})"));
        Pair("Service counted", $"{s.ServiceYears:0.####} years", "Settlement date", PdfSupport.Date(s.SettlementDate));
        Pair("Salary days paid here", $"{s.SalaryDays:0.#}", "Leave days encashed", $"{s.LeaveDays:0.##}");
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(8);

        var t = sec.AddTable();
        t.Borders.Bottom.Width = 0.25; t.Borders.Bottom.Color = Colors.LightGray;
        t.Format.Font.Size = 7.5;
        foreach (var c in new[] { 0.22, 0.38, 0.22, 0.18 }) t.AddColumn(Unit.FromCentimeter(w * c));
        var h = t.AddRow();
        h.HeadingFormat = true; h.Format.Font.Bold = true; h.Shading.Color = new Color(232, 236, 242);
        h.Cells[0].AddParagraph("Item"); h.Cells[1].AddParagraph("Basis"); h.Cells[2].AddParagraph("Earnings").Format.Alignment = ParagraphAlignment.Right;
        h.Cells[3].AddParagraph("Deductions").Format.Alignment = ParagraphAlignment.Right;
        foreach (var l in s.Lines)
        {
            var r = t.AddRow();
            var deduction = l.Kind is SettlementLineKind.Deduction or SettlementLineKind.OtherDeduction or SettlementLineKind.AdvanceRecovery;
            if (l.Kind == SettlementLineKind.EmployerContribution) continue; // employer cost, not part of the employee's amount
            r.Cells[0].AddParagraph(l.Description);
            r.Cells[1].AddParagraph(l.Basis ?? "");
            r.Cells[deduction ? 3 : 2].AddParagraph(PdfSupport.Money(l.Amount)).Format.Alignment = ParagraphAlignment.Right;
        }
        var tot = t.AddRow();
        tot.Format.Font.Bold = true; tot.Shading.Color = new Color(245, 246, 248);
        tot.Cells[0].AddParagraph("Total");
        tot.Cells[2].AddParagraph(PdfSupport.Money(s.TotalEarnings)).Format.Alignment = ParagraphAlignment.Right;
        tot.Cells[3].AddParagraph(PdfSupport.Money(s.TotalDeductions)).Format.Alignment = ParagraphAlignment.Right;
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(8);
        Bold(sec.AddParagraph($"Net amount payable: ₹ {PdfSupport.Money(s.Net)}"), 12);
        sec.AddParagraph($"In words: {SalesRules.AmountInWords(s.Net)}").Format.Font.Italic = true;
        if (s.PaymentDate is { } paid) sec.AddParagraph($"Paid on {PdfSupport.Date(paid)}" + (s.PaymentReference is null ? "" : $", reference {s.PaymentReference}"));
        if (s.OverrideNote is not null) sec.AddParagraph($"Amounts entered instead of calculated: {s.OverrideNote}");
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(8);
        var notice = sec.AddParagraph(s.ReviewNotice);
        notice.Format.Font.Size = 7; notice.Format.Font.Color = Colors.Gray;
        sec.AddParagraph().Format.SpaceBefore = Unit.FromPoint(30);
        var sign = sec.AddTable();
        foreach (var _ in new[] { 1, 2 }) sign.AddColumn(Unit.FromCentimeter(w / 2));
        var sr = sign.AddRow();
        sr.Cells[0].AddParagraph("Authorised signatory");
        sr.Cells[1].AddParagraph("Received in full and final settlement (employee)").Format.Alignment = ParagraphAlignment.Right;
        return (PdfSupport.Render(doc), $"settlement_{Safe(s.EmployeeCode)}_{s.ExitDate:yyyyMMdd}.pdf");
    }

    private static Paragraph Bold(Paragraph p, double size)
    {
        p.Format.Font.Bold = true; p.Format.Font.Size = size;
        return p;
    }

    private static string Safe(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray());
}
