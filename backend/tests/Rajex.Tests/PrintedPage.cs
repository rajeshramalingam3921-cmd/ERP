using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf.IO;

namespace Rajex.Tests;

/// <summary>What is on the first page of a PDF file that the application made.</summary>
internal static partial class PrintedPage
{
    /// <summary>The page as it is drawn, with the place of every text.</summary>
    public static byte[] Drawn(byte[] pdf)
    {
        using var doc = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Import);
        return doc.Pages[0].Contents.CreateSingleContent().Stream.UnfilteredValue;
    }

    /// <summary>
    /// The words of the page, one space between them. A word is drawn in parts, each up to a hyphen: they are put together again. Words with letters outside the
    /// Windows character set are left out.
    /// </summary>
    public static string Text(byte[] pdf) =>
        string.Join(' ', Words().Matches(Encoding.Latin1.GetString(Drawn(pdf))).Select(m => m.Groups[1].Value.Replace(@"\(", "(").Replace(@"\)", ")"))).Replace("- ", "-");

    [GeneratedRegex(@"^\((.*)\) Tj\r?$", RegexOptions.Multiline)]
    private static partial Regex Words();
}
