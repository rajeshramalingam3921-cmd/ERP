using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>Financial reports. Add ?format=csv, xlsx or pdf to download the report.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports")]
public class ReportsController(ReportService reports, MisService mis, SalesMarginService margins, FinancialRatiosService ratios,
    Rajex.Infrastructure.Services.Manufacturing.StandardCostService standards) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("dashboard")]
    public Task<Dashboard> Dashboard(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct) => reports.DashboardAsync(Actor, from, to, branchId, ct);

    /// <summary>Executive dashboard: each section is included only when the user may see its source report.</summary>
    [HttpGet("executive")]
    public Task<ExecutiveDashboard> Executive(Guid companyId, DateOnly? from, DateOnly? to, Guid? branchId, CancellationToken ct) => mis.ExecutiveAsync(Actor, from, to, branchId, ct);

    [HttpGet("trial-balance")]
    public async Task<IActionResult> TrialBalance(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var tb = await reports.TrialBalanceAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(tb);
        return await ReportExport.FileAsync(this, format, $"trial-balance_{from:yyyyMMdd}_{to:yyyyMMdd}", "Trial balance", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Code", "Account", "Type", "Opening Dr", "Opening Cr", "Period Dr", "Period Cr", "Closing Dr", "Closing Cr"],
            tb.Rows.Select(r => new object[] { r.Code, r.Name, r.Type, r.OpeningDebit, r.OpeningCredit, r.PeriodDebit, r.PeriodCredit, r.ClosingDebit, r.ClosingCredit })
              .Append(["", "TOTAL", "", tb.TotalOpeningDebit, tb.TotalOpeningCredit, tb.TotalPeriodDebit, tb.TotalPeriodCredit, tb.TotalClosingDebit, tb.TotalClosingCredit]));
    }

    /// <summary>Lines in one CSV or Excel download of a ledger; PDF is limited further because every line becomes printed table rows.</summary>
    public const int LedgerExportMaxLines = 200_000;
    public const int LedgerPdfMaxLines = 20_000;

    [HttpGet("ledger/{accountId:guid}")]
    public async Task<IActionResult> Ledger(Guid companyId, Guid accountId, DateOnly from, DateOnly to, Guid? branchId, string? format,
        int page = 1, int pageSize = ReportService.LedgerDefaultPageSize, CancellationToken ct = default)
    {
        if (!ReportExport.IsExport(format)) return Ok(await reports.LedgerAsync(Actor, accountId, from, to, branchId, page, pageSize, ct));
        var max = string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase) ? LedgerPdfMaxLines : LedgerExportMaxLines;
        var l = await reports.LedgerForExportAsync(Actor, accountId, from, to, branchId, max, ct);
        return await ReportExport.FileAsync(this, format, $"ledger_{l.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}", $"Ledger {l.Code} {l.Name}", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId), ["Date", "Number", "Narration", "Description", "Source", "Debit", "Credit", "Balance"],
            new[] { new object?[] { from, "", "Opening balance", "", "", null, null, l.OpeningBalance } }
                .Concat(l.Entries.Select(e => new object?[] { e.Date, e.Number ?? "", e.Narration, e.Description ?? "", Wording.Words(e.SourceType), e.Debit, e.Credit, e.Balance }))
                .Append([to, "", "Closing balance", "", "", l.TotalDebit, l.TotalCredit, l.ClosingBalance]));
    }

    [HttpGet("cash-book/{accountId:guid}")]
    public async Task<IActionResult> CashBook(Guid companyId, Guid accountId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var b = await reports.CashBookAsync(Actor, accountId, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(b);
        return await ReportExport.FileAsync(this, format, $"{(b.Subtype == Rajex.Domain.Accounting.AccountSubtype.Cash ? "cash" : "bank")}-book_{b.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}",
            $"{(b.Subtype == Rajex.Domain.Accounting.AccountSubtype.Cash ? "Cash" : "Bank")} book {b.Code} {b.Name}",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Date", "Number", "Particulars", "Narration", "Receipt", "Payment", "Balance"],
            new[] { new object?[] { from, "", "Opening balance", "", null, null, b.OpeningBalance } }
                .Concat(b.Days.SelectMany(d => d.Entries.Select(e => new object?[] { d.Date, e.Number ?? "", e.Particulars, e.Narration, e.Receipt, e.Payment, e.Balance })
                    .Append([d.Date, "", "Day total", "", d.Receipts, d.Payments, d.Closing])))
                .Append([to, "", "Closing balance", "", b.TotalReceipts, b.TotalPayments, b.ClosingBalance]));
    }

    /// <summary>Purchase price and production variance against released standard costs.</summary>
    [HttpGet("standard-cost-variance")]
    public async Task<IActionResult> StandardCostVariance(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format = null, CancellationToken ct = default)
    {
        var r = await standards.VarianceAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"standard-cost-variance_{from:yyyyMMdd}_{to:yyyyMMdd}", "Standard cost variance",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Kind", "Code", "Name", "Quantity", "Actual", "Standard", "Variance", "Variance %"],
            r.Rows.Select(x => new object?[] { x.Kind, x.ItemCode, x.ItemName, x.Quantity, x.ActualValue, x.StandardValue, x.Variance, x.VariancePercent })
                .Append(["", "", "Purchase price variance", null, null, null, r.PurchasePriceVariance, null])
                .Append(["", "", "Production variance", null, null, null, r.ProductionVariance, null]));
    }

    /// <summary>Gross margin on posted sales by item, customer or invoice.</summary>
    [HttpGet("sales-margin")]
    public async Task<IActionResult> SalesMargin(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, MarginGroupBy groupBy = MarginGroupBy.Item, string? format = null,
        CancellationToken ct = default)
    {
        var m = await margins.MarginAsync(Actor, from, to, branchId, groupBy, ct);
        if (!ReportExport.IsExport(format)) return Ok(m);
        return await ReportExport.FileAsync(this, format, $"sales-margin_{groupBy.ToString().ToLowerInvariant()}_{from:yyyyMMdd}_{to:yyyyMMdd}", $"Sales margin by {groupBy.ToString().ToLowerInvariant()}",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Code", "Name", "Quantity", "Revenue", "Cost", "Margin", "Margin %", "Uncosted revenue"],
            m.Rows.Select(r => new object?[] { r.Code, r.Name, groupBy == MarginGroupBy.Item ? r.Quantity : null, r.Revenue, r.Cost, r.Margin, r.MarginPercent, r.UncostedRevenue })
                .Append(["", "Total", null, m.Revenue, m.Cost, m.Margin, m.MarginPercent, m.UncostedRevenue]));
    }

    /// <summary>Liquidity, leverage, profitability and efficiency ratios for a period (balance sheet at its end).</summary>
    [HttpGet("financial-ratios")]
    public async Task<IActionResult> FinancialRatios(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await ratios.RatiosAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"financial-ratios_{from:yyyyMMdd}_{to:yyyyMMdd}", "Financial ratios",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Group", "Ratio", "Value", "Unit", "Formula", "Numerator", "Denominator", "Note"],
            r.Ratios.Select(x => new object?[] { x.Group, x.Name, x.Value, x.Unit, x.Formula, x.Numerator, x.Denominator, x.Note ?? "" }));
    }

    [HttpGet("profit-and-loss")]
    public async Task<IActionResult> ProfitAndLoss(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var p = await reports.ProfitAndLossAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(p);
        return await ReportExport.FileAsync(this, format, $"profit-and-loss_{from:yyyyMMdd}_{to:yyyyMMdd}", "Profit and loss statement", $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId), ["Section", "Group", "Code", "Account", "Amount"],
            p.Income.Select(l => new object[] { "Income", l.GroupName ?? "", l.Code, l.Name, l.Amount })
             .Append(["Income", "", "", "Total income", p.TotalIncome])
             .Concat(p.Expenses.Select(l => new object[] { "Expenses", l.GroupName ?? "", l.Code, l.Name, l.Amount }))
             .Append(["Expenses", "", "", "Total expenses", p.TotalExpenses])
             .Append(["", "", "", "Net profit", p.NetProfit]));
    }

    [HttpGet("balance-sheet")]
    public async Task<IActionResult> BalanceSheet(Guid companyId, DateOnly asOf, Guid? branchId, string? format, CancellationToken ct)
    {
        var b = await reports.BalanceSheetAsync(Actor, asOf, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(b);
        return await ReportExport.FileAsync(this, format, $"balance-sheet_{asOf:yyyyMMdd}", "Balance sheet", $"As of {asOf:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId), ["Section", "Group", "Code", "Account", "Amount"],
            b.Assets.Select(l => new object[] { "Assets", l.GroupName ?? "", l.Code, l.Name, l.Amount }).Append(["Assets", "", "", "Total assets", b.TotalAssets])
             .Concat(b.Liabilities.Select(l => new object[] { "Liabilities", l.GroupName ?? "", l.Code, l.Name, l.Amount })).Append(["Liabilities", "", "", "Total liabilities", b.TotalLiabilities])
             .Concat(b.Equity.Select(l => new object[] { "Equity", l.GroupName ?? "", l.Code, l.Name, l.Amount }))
             .Append(["Equity", "", "", "Profit & loss - prior years (unclosed)", b.RetainedProfitPriorYears])
             .Append(["Equity", "", "", "Profit & loss - current year", b.ProfitCurrentYear])
             .Append(["Equity", "", "", "Total equity", b.TotalEquity]));
    }

}
