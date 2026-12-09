using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services.Tax;

namespace Rajex.Api.Controllers;

/// <summary>GST and TDS registers, reconciled to the ledgers. Add ?format=csv, xlsx or pdf to download the report.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports/tax")]
public class TaxReportsController(TaxReportService reports) : PurchasingControllerBase
{
    [HttpGet("gst-outward")]
    public async Task<IActionResult> Outward(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await reports.OutwardRegisterAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"gst-outward_{from:yyyyMMdd}_{to:yyyyMMdd}", "GST outward supplies register", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Section", "Document", "Number", "Date", "Customer", "GSTIN", "Place of supply", "Original", "GST rate", "Taxable", "CGST", "SGST", "IGST", "Total"],
            r.Rows.Select(x => new object?[] { x.Section, x.DocumentType, x.Number, x.Date, x.CustomerName, x.Gstin, x.PlaceOfSupply, x.OriginalNumber, x.GstRate,
                x.TaxableAmount, x.Cgst, x.Sgst, x.Igst, x.TotalAmount })
             .Append(["TOTAL", "", "", "", "", "", "", "", "", r.Total.TaxableAmount, r.Total.Cgst, r.Total.Sgst, r.Total.Igst, r.Total.TaxableAmount + r.Total.Tax]));
    }

    [HttpGet("hsn-summary")]
    public async Task<IActionResult> Hsn(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await reports.HsnSummaryAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"hsn-summary_{from:yyyyMMdd}_{to:yyyyMMdd}", "HSN-wise summary of outward supplies", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId), ["HSN/SAC", "UQC", "GST rate", "Quantity", "Taxable", "CGST", "SGST", "IGST", "Total tax"],
            r.Rows.Select(x => new object?[] { x.HsnCode, x.Uom, x.GstRate, x.Quantity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), x.TaxableAmount, x.Cgst, x.Sgst, x.Igst, x.Cgst + x.Sgst + x.Igst }));
    }

    [HttpGet("gst-inward")]
    public async Task<IActionResult> Inward(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await reports.InwardRegisterAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"gst-inward_{from:yyyyMMdd}_{to:yyyyMMdd}", "GST inward supplies register", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Section", "Document", "Number", "Supplier invoice", "Invoice date", "Posting date", "Supplier", "GSTIN", "GST rate", "Taxable", "CGST", "SGST", "IGST", "Total"],
            r.Rows.Select(x => new object?[] { x.Section, x.DocumentType, x.Number, x.SupplierInvoiceNumber, x.InvoiceDate, x.PostingDate, x.SupplierName, x.Gstin, x.GstRate,
                x.TaxableAmount, x.Cgst, x.Sgst, x.Igst, x.TotalAmount }));
    }

    [HttpGet("gst-summary")]
    public async Task<IActionResult> Summary(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await reports.GstSummaryAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"gst-summary_{from:yyyyMMdd}_{to:yyyyMMdd}", "GST summary: registers against ledgers", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId), ["Side", "Component", "Per register", "Per ledger", "Difference"],
            r.Output.Select(x => new object?[] { "Output", x.Component, x.Register, x.Ledger, x.Difference })
             .Concat(r.Input.Select(x => new object?[] { "Input", x.Component, x.Register, x.Ledger, x.Difference })));
    }

    [HttpGet("tds-register")]
    public async Task<IActionResult> Tds(Guid companyId, DateOnly from, DateOnly to, string? format, CancellationToken ct)
    {
        var r = await reports.TdsRegisterAsync(Actor, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"tds-register_{from:yyyyMMdd}_{to:yyyyMMdd}", "TDS deducted and deposited", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}",
            ["Kind", "Document", "Number", "Reference", "Date", "Party / period", "PAN / BSR", "Deductee / serial", "Section", "Base", "Rate", "Amount"],
            r.Deductions.Select(x => new object?[] { "Deducted", x.DocumentType, x.Number, x.SupplierInvoiceNumber, x.Date, x.SupplierName, x.Pan, x.DeducteeType, x.SectionCode, x.Base, x.Rate.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), x.Amount })
             .Concat(r.Deposits.Select(x => new object?[] { "Deposited", x.DocumentType, x.Number, "", x.Date, x.PeriodMonth.ToString("yyyy-MM"), x.BsrCode, x.ChallanSerial, x.SectionCode, "", "", x.Amount })));
    }

    [HttpGet("tds-receivable")]
    public async Task<IActionResult> TdsReceivable(Guid companyId, DateOnly from, DateOnly to, string? format, CancellationToken ct)
    {
        var r = await reports.TdsReceivableAsync(Actor, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"tds-receivable_{from:yyyyMMdd}_{to:yyyyMMdd}", "TDS deducted by customers", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}", ["Document", "Number", "Date", "Customer", "PAN", "Section", "Amount"],
            r.Rows.Select(x => new object?[] { x.DocumentType, x.Number, x.Date, x.CustomerName, x.CustomerPan, x.Section, x.Amount }));
    }
}
