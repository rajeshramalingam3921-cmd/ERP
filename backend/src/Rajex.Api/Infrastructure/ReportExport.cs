using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rajex.Infrastructure.Documents;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Api.Infrastructure;

/// <summary>
/// Downloads of tabular reports in the format asked for with ?format=: csv, xlsx (typed cells) or pdf (server-rendered table).
/// The same rows feed all three, so the files always agree with each other and with the on-screen report.
/// </summary>
public static class ReportExport
{
    public static bool IsExport(string? format) => Kind(format) is not null;

    private static string? Kind(string? format) => format?.ToLowerInvariant() switch
    {
        "csv" => "csv", "xlsx" => "xlsx", "excel" => "xlsx", "pdf" => "pdf", _ => null,
    };

    /// <param name="name">File name without extension.</param>
    public static async Task<IActionResult> FileAsync(ControllerBase c, string? format, string name, string title, string? subtitle, string[] header,
        IEnumerable<object?[]> rows)
    {
        switch (Kind(format))
        {
            case "xlsx":
                var company = await CompanyNameAsync(c);
                return c.File(XlsxWriter.Write(title, $"{company} · {title}", subtitle, header, rows),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
            case "pdf":
                return c.File(TablePdf.Render(await CompanyNameAsync(c), title, subtitle, header, rows, DateTimeOffset.UtcNow), "application/pdf", name + ".pdf");
            default:
                return CsvExport.File(c, name + ".csv", header, rows);
        }
    }

    /// <summary>" · branch CODE Name" when a branch filter is applied, otherwise " · all branches".</summary>
    public static async Task<string> BranchSuffixAsync(ControllerBase c, Guid? branchId)
    {
        if (branchId is null) return " · all branches";
        var db = c.HttpContext.RequestServices.GetRequiredService<RajexDbContext>();
        var b = await db.Branches.AsNoTracking().Where(x => x.Id == branchId).Select(x => x.Code + " " + x.Name).FirstOrDefaultAsync();
        return $" · branch {b}";
    }

    private static async Task<string> CompanyNameAsync(ControllerBase c)
    {
        if (!Guid.TryParse(c.RouteData.Values["companyId"]?.ToString(), out var id)) return "";
        var db = c.HttpContext.RequestServices.GetRequiredService<RajexDbContext>();
        return await db.Companies.AsNoTracking().Where(x => x.Id == id).Select(x => x.LegalName ?? x.Name).FirstOrDefaultAsync() ?? "";
    }
}
