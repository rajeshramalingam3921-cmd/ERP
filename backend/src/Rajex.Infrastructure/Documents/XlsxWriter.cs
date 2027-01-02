using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Rajex.Domain.Common;

namespace Rajex.Infrastructure.Documents;

/// <summary>
/// Writes a single-sheet Office Open XML workbook (.xlsx) with typed cells: amounts as numbers (two-decimal format), dates as real
/// dates, text as text — so totals and filters work in a spreadsheet. Text is always stored as text, never as a formula.
/// </summary>
public static class XlsxWriter
{
    private const int StyleBold = 1, StyleMoney = 2, StyleDate = 3, StyleTitle = 4;

    public static byte[] Write(string sheetName, string? title, string? subtitle, string[] header, IEnumerable<object?[]> rows)
    {
        var data = rows.ToList();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                </Types>
                """);
            Entry(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Entry(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            var name = SheetName(sheetName);
            var headerRow = (title is null ? 0 : 1) + (subtitle is null ? 0 : 1) + (title is null && subtitle is null ? 0 : 1) + 1;
            Entry(zip, "xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                <sheets><sheet name="{Esc(name)}" sheetId="1" r:id="rId1"/></sheets>
                <definedNames><definedName name="_xlnm._FilterDatabase" localSheetId="0" hidden="1">'{Esc(name.Replace("'", "''"))}'!$A${headerRow}:${Col(Math.Max(header.Length, 1) - 1)}${headerRow + data.Count}</definedName></definedNames>
                </workbook>
                """);
            Entry(zip, "xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                <numFmts count="2"><numFmt numFmtId="164" formatCode="#,##0.00;-#,##0.00"/><numFmt numFmtId="165" formatCode="dd-mmm-yyyy"/></numFmts>
                <fonts count="3"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="14"/><name val="Calibri"/></font></fonts>
                <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFE8ECF2"/></patternFill></fill></fills>
                <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                <cellXfs count="5">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
                <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>
                </cellXfs>
                </styleSheet>
                """);
            Entry(zip, "xl/worksheets/sheet1.xml", Sheet(title, subtitle, header, data, headerRow));
        }
        return ms.ToArray();
    }

    private static string Sheet(string? title, string? subtitle, string[] header, List<object?[]> rows, int headerRow)
    {
        var widths = header.Select(h => Math.Max(8, h.Length + 2)).ToArray();
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sb.Append($"""<sheetViews><sheetView workbookViewId="0"><pane ySplit="{headerRow}" topLeftCell="A{headerRow + 1}" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        var body = new StringBuilder();
        var r = 1;
        if (title is not null) body.Append($"<row r=\"{r}\">{Text(0, r++, title, StyleTitle)}</row>");
        if (subtitle is not null) body.Append($"<row r=\"{r}\">{Text(0, r++, subtitle, 0)}</row>");
        if (title is not null || subtitle is not null) r++;
        body.Append($"<row r=\"{r}\">");
        for (var c = 0; c < header.Length; c++) body.Append(Text(c, r, header[c], StyleBold));
        body.Append("</row>");
        foreach (var row in rows)
        {
            r++;
            body.Append($"<row r=\"{r}\">");
            for (var c = 0; c < row.Length; c++)
            {
                var v = row[c];
                var len = 10;
                switch (v)
                {
                    case null: continue;
                    case decimal d: body.Append(Num(c, r, d.ToString(CultureInfo.InvariantCulture), StyleMoney)); len = 14; break;
                    case PlainNumber n: body.Append(Num(c, r, n.ToString(), 0)); break;
                    case int or long or short: body.Append(Num(c, r, Convert.ToString(v, CultureInfo.InvariantCulture)!, 0)); len = 8; break;
                    case double or float: body.Append(Num(c, r, Convert.ToDouble(v).ToString("R", CultureInfo.InvariantCulture), 0)); break;
                    case DateOnly dt: body.Append(Num(c, r, (dt.DayNumber - new DateOnly(1899, 12, 30).DayNumber).ToString(CultureInfo.InvariantCulture), StyleDate)); len = 12; break;
                    case bool b: body.Append(Text(c, r, b ? "Yes" : "No", 0)); len = 4; break;
                    default:
                        var s = (v is Enum e ? Wording.Words(e) : v.ToString()) ?? "";
                        if (s.Length == 0) continue;
                        body.Append(Text(c, r, s, 0)); len = s.Length; break;
                }
                if (c < widths.Length) widths[c] = Math.Min(60, Math.Max(widths[c], len + 2));
            }
            body.Append("</row>");
        }
        if (header.Length > 0)
        {
            sb.Append("<cols>");
            for (var c = 0; c < widths.Length; c++) sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{widths[c]}\" customWidth=\"1\"/>");
            sb.Append("</cols>");
        }
        sb.Append("<sheetData>").Append(body).Append("</sheetData>");
        if (header.Length > 0) sb.Append($"<autoFilter ref=\"A{headerRow}:{Col(header.Length - 1)}{Math.Max(r, headerRow)}\"/>");
        sb.Append("</worksheet>");
        return sb.ToString();
    }

    private static string Text(int c, int r, string s, int style) =>
        $"<c r=\"{Col(c)}{r}\" t=\"inlineStr\"{(style == 0 ? "" : $" s=\"{style}\"")}><is><t xml:space=\"preserve\">{Esc(s)}</t></is></c>";
    private static string Num(int c, int r, string v, int style) => $"<c r=\"{Col(c)}{r}\"{(style == 0 ? "" : $" s=\"{style}\"")}><v>{v}</v></c>";

    public static string Col(int i)
    {
        var s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }

    /// <summary>Escapes XML and drops characters XML cannot carry.</summary>
    private static string Esc(string s)
    {
        var clean = new string(s.Where(XmlConvert.IsXmlChar).ToArray());
        return clean.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }

    private static string SheetName(string s)
    {
        var n = new string(s.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray()).Trim('\'');
        if (n.Length == 0) n = "Report";
        return n.Length > 31 ? n[..31] : n;
    }

    private static void Entry(ZipArchive zip, string path, string content)
    {
        using var w = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        w.Write(content.Trim());
    }
}
