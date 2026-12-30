using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Rajex.Domain.Common;

namespace Rajex.Api.Infrastructure;

/// <summary>CSV downloads for reports: UTF-8 with BOM (opens correctly in spreadsheet programs), amounts with two decimals.</summary>
public static class CsvExport
{
    public static bool IsCsv(string? format) => string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);

    public static FileContentResult File(ControllerBase controller, string name, string[] header, IEnumerable<object?[]> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', header.Select(Escape)));
        foreach (var r in rows) sb.AppendLine(string.Join(',', r.Select(v => Escape(v switch
        {
            decimal d => d.ToString("0.00", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Enum e => Wording.Words(e),
            _ => v?.ToString() ?? "",
        }))));
        return controller.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", name);
    }

    /// <summary>Quotes values and neutralises spreadsheet formula injection.</summary>
    public static string Escape(string s)
    {
        if (s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) s = "'" + s;
        return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
    }
}
