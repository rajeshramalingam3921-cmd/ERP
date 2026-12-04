using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>Financial reports. Add ?format=csv to download a CSV file.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports")]
public class ReportsController(ReportService reports) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("dashboard")]
    public Task<Dashboard> Dashboard(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct) => reports.DashboardAsync(Actor, from, to, branchId, ct);

    [HttpGet("trial-balance")]
    public async Task<IActionResult> TrialBalance(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var tb = await reports.TrialBalanceAsync(Actor, from, to, branchId, ct);
        if (!IsCsv(format)) return Ok(tb);
        return Csv($"trial-balance_{from:yyyyMMdd}_{to:yyyyMMdd}.csv",
            ["Code", "Account", "Type", "Opening Dr", "Opening Cr", "Period Dr", "Period Cr", "Closing Dr", "Closing Cr"],
            tb.Rows.Select(r => new object[] { r.Code, r.Name, r.Type, r.OpeningDebit, r.OpeningCredit, r.PeriodDebit, r.PeriodCredit, r.ClosingDebit, r.ClosingCredit })
              .Append(["", "TOTAL", "", tb.TotalOpeningDebit, tb.TotalOpeningCredit, tb.TotalPeriodDebit, tb.TotalPeriodCredit, tb.TotalClosingDebit, tb.TotalClosingCredit]));
    }

    [HttpGet("ledger/{accountId:guid}")]
    public async Task<IActionResult> Ledger(Guid companyId, Guid accountId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var l = await reports.LedgerAsync(Actor, accountId, from, to, branchId, ct);
        if (!IsCsv(format)) return Ok(l);
        return Csv($"ledger_{l.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}.csv", ["Date", "Number", "Narration", "Description", "Source", "Debit", "Credit", "Balance"],
            new[] { new object[] { from.ToString("yyyy-MM-dd"), "", "Opening balance", "", "", "", "", l.OpeningBalance } }
                .Concat(l.Entries.Select(e => new object[] { e.Date.ToString("yyyy-MM-dd"), e.Number ?? "", e.Narration, e.Description ?? "", e.SourceType, e.Debit, e.Credit, e.Balance })));
    }

    [HttpGet("profit-and-loss")]
    public async Task<IActionResult> ProfitAndLoss(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var p = await reports.ProfitAndLossAsync(Actor, from, to, branchId, ct);
        if (!IsCsv(format)) return Ok(p);
        return Csv($"profit-and-loss_{from:yyyyMMdd}_{to:yyyyMMdd}.csv", ["Section", "Group", "Code", "Account", "Amount"],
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
        if (!IsCsv(format)) return Ok(b);
        return Csv($"balance-sheet_{asOf:yyyyMMdd}.csv", ["Section", "Group", "Code", "Account", "Amount"],
            b.Assets.Select(l => new object[] { "Assets", l.GroupName ?? "", l.Code, l.Name, l.Amount }).Append(["Assets", "", "", "Total assets", b.TotalAssets])
             .Concat(b.Liabilities.Select(l => new object[] { "Liabilities", l.GroupName ?? "", l.Code, l.Name, l.Amount })).Append(["Liabilities", "", "", "Total liabilities", b.TotalLiabilities])
             .Concat(b.Equity.Select(l => new object[] { "Equity", l.GroupName ?? "", l.Code, l.Name, l.Amount }))
             .Append(["Equity", "", "", "Profit & loss - prior years (unclosed)", b.RetainedProfitPriorYears])
             .Append(["Equity", "", "", "Profit & loss - current year", b.ProfitCurrentYear])
             .Append(["Equity", "", "", "Total equity", b.TotalEquity]));
    }

    private static bool IsCsv(string? f) => string.Equals(f, "csv", StringComparison.OrdinalIgnoreCase);

    private FileContentResult Csv(string name, string[] header, IEnumerable<object[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', header.Select(Escape)));
        foreach (var r in rows) sb.AppendLine(string.Join(',', r.Select(v => Escape(v switch
        {
            decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
            _ => v?.ToString() ?? "",
        }))));
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", name);
    }

    /// <summary>Quotes values and neutralises spreadsheet formula injection.</summary>
    private static string Escape(string s)
    {
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
