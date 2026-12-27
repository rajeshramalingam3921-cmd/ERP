using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Rajex.Infrastructure.Services.Assistant;

public sealed class AiOptions
{
    public const string Section = "AI";
    /// <summary>None (default), Gemini, or OpenAi (any OpenAI-compatible endpoint).</summary>
    public string Provider { get; set; } = "";
    public string ApiKey { get; set; } = "";
    /// <summary>The provider's name of the model. There is no default: providers replace their models within a year or two.</summary>
    public string Model { get; set; } = "";
    /// <summary>Optional custom base URL for OpenAI-compatible or enterprise gateway endpoints.</summary>
    public string BaseUrl { get; set; } = "";

    public bool IsProvider(string name) => string.Equals(Provider?.Trim(), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>For the start: with half of the settings the service would stay off without a word.</summary>
    public void Validate()
    {
        var off = string.IsNullOrWhiteSpace(Provider) || IsProvider("None");
        if (off && string.IsNullOrWhiteSpace(ApiKey)) return;
        if (off || !(IsProvider("Gemini") || IsProvider("OpenAi"))) throw new InvalidOperationException("AI:Provider must be Gemini or OpenAi, with AI:ApiKey, or neither of them is set.");
        if (string.IsNullOrWhiteSpace(ApiKey)) throw new InvalidOperationException("AI:ApiKey must be set when AI:Provider is set.");
        if (string.IsNullOrWhiteSpace(Model)) throw new InvalidOperationException("AI:Model must be set when AI:Provider is set: the name of a model that the provider offers today.");
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !BaseUrl.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("AI:BaseUrl must be an address that starts with https://");
    }
}

public record ExtractedInvoiceLine(string Description, string? HsnCode, decimal Quantity, decimal UnitPrice, decimal GstRate, decimal LineTotal);

public record ExtractedInvoiceDraft(
    string? SupplierName,
    string? SupplierGstin,
    Guid? MatchedSupplierId,
    string? MatchedSupplierName,
    string? InvoiceNumber,
    DateOnly? InvoiceDate,
    decimal? TaxableAmount,
    decimal? TaxAmount,
    decimal? TotalAmount,
    IReadOnlyList<ExtractedInvoiceLine> Lines,
    string ExtractionMethod,
    IReadOnlyList<string> Warnings);

/// <summary>The AI service refused, did not answer, or answered something that cannot be read. The message is for the user.</summary>
public sealed class AiProviderException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
}

internal static class AiCall
{
    /// <summary>Sends the request and returns the text that <paramref name="pick"/> finds in the answer; whatever goes wrong is an <see cref="AiProviderException"/>.</summary>
    public static async Task<string> TextAsync(HttpClient http, HttpRequestMessage request, Func<JsonElement, string?> pick, ILogger log, CancellationToken ct)
    {
        try
        {
            using var resp = await http.SendAsync(request, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                log.LogWarning("The AI service returned HTTP {Status}", (int)resp.StatusCode);
                throw (int)resp.StatusCode < 500
                    ? new AiProviderException("ai.refused", $"The AI service refused the request (HTTP {(int)resp.StatusCode}). An administrator should check the key, the model and the limits of the account.")
                    : NoAnswer(null);
            }
            using var doc = JsonDocument.Parse(raw);
            return pick(doc.RootElement) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : throw Unreadable(null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "The AI service did not answer");
            throw NoAnswer(ex);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            log.LogWarning(ex, "The answer of the AI service could not be read");
            throw Unreadable(ex);
        }
    }

    public static AiProviderException Unreadable(Exception? inner) => new("ai.unreadable", "The answer of the AI service could not be read. Try again.", inner);
    private static AiProviderException NoAnswer(Exception? inner) => new("ai.no_answer", "The AI service did not answer. Try again later.", inner);
}

public interface IAiProvider
{
    string Name { get; }
    bool IsConfigured { get; }
    Task<string> AnswerQuestionAsync(string question, string groundedErpJson, CancellationToken ct);
    Task<ExtractedInvoiceDraft> ExtractInvoiceAsync(byte[] fileBytes, string contentType, string fileName, CancellationToken ct);
}

public sealed class UnconfiguredAiProvider : IAiProvider
{
    public string Name => "Not configured";
    public bool IsConfigured => false;

    public Task<string> AnswerQuestionAsync(string question, string groundedErpJson, CancellationToken ct) =>
        throw new InvalidOperationException("No AI language model provider is configured on this server.");

    public Task<ExtractedInvoiceDraft> ExtractInvoiceAsync(byte[] fileBytes, string contentType, string fileName, CancellationToken ct) =>
        throw new InvalidOperationException("No AI provider is configured for PDF/image extraction.");
}

/// <summary>Google Gemini API provider (configured via AI__Provider=Gemini, AI__ApiKey, AI__Model).</summary>
public sealed class GeminiAiProvider(IOptions<AiOptions> options, ILogger<GeminiAiProvider> log) : IAiProvider
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(45) };
    private readonly AiOptions opt = options.Value;
    private string Model => opt.Model.Trim();
    public string Name => $"Gemini ({Model})";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(opt.ApiKey);

    public async Task<string> AnswerQuestionAsync(string question, string groundedErpJson, CancellationToken ct)
    {
        var prompt = "You are Vornlo ERP Business Assistant. Answer concisely using ONLY the verified JSON snapshot provided below. " +
                     "Never invent figures, IDs, or transactions not present in the JSON. If the snapshot does not contain the answer, say so clearly.\n\n" +
                     $"USER QUESTION: {question}\n\nVERIFIED ERP SNAPSHOT:\n{groundedErpJson}";
        var body = new { contents = new[] { new { parts = new object[] { new { text = prompt } } } } };
        return await CallGeminiTextAsync(body, ct);
    }

    public async Task<ExtractedInvoiceDraft> ExtractInvoiceAsync(byte[] fileBytes, string contentType, string fileName, CancellationToken ct)
    {
        const string instruction =
            "Extract supplier invoice fields from this document and return ONLY valid JSON matching this schema (use null if a field is unreadable): " +
            "{\"supplierName\":string|null,\"supplierGstin\":string|null,\"invoiceNumber\":string|null,\"invoiceDate\":\"YYYY-MM-DD\"|null," +
            "\"taxableAmount\":number|null,\"taxAmount\":number|null,\"totalAmount\":number|null," +
            "\"lines\":[{\"description\":string,\"hsnCode\":string|null,\"quantity\":number,\"unitPrice\":number,\"gstRate\":number,\"lineTotal\":number}]}";
        var body = new
        {
            contents = new[]
            {
                new
                {
                    parts = new object[]
                    {
                        new { text = instruction },
                        new { inline_data = new { mime_type = contentType, data = Convert.ToBase64String(fileBytes) } },
                    },
                },
            },
            generationConfig = new { responseMimeType = "application/json" },
        };
        var jsonText = await CallGeminiTextAsync(body, ct);
        return InvoiceDocumentParser.ParseAiJson(jsonText, Name);
    }

    private async Task<string> CallGeminiTextAsync(object payload, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(opt.BaseUrl) ? "https://generativelanguage.googleapis.com" : opt.BaseUrl.TrimEnd('/');
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(Model)}:generateContent")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-goog-api-key", opt.ApiKey.Trim());     // not in the address, which ends up in logs
        return await AiCall.TextAsync(Http, req, r => r.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString(), log, ct);
    }
}

/// <summary>OpenAI-compatible Chat Completions provider (configured via AI__Provider=OpenAi, AI__ApiKey, AI__Model, optional AI__BaseUrl). It sets no
/// temperature: newer models refuse a request that does.</summary>
public sealed class OpenAiCompatibleAiProvider(IOptions<AiOptions> options, ILogger<OpenAiCompatibleAiProvider> log) : IAiProvider
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(45) };
    private readonly AiOptions opt = options.Value;
    private string Model => opt.Model.Trim();
    public string Name => $"OpenAI ({Model})";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(opt.ApiKey);

    public async Task<string> AnswerQuestionAsync(string question, string groundedErpJson, CancellationToken ct)
    {
        var body = new
        {
            model = Model,
            messages = new object[]
            {
                new { role = "system", content = "You are Vornlo ERP Business Assistant. Answer concisely using ONLY the verified ERP JSON snapshot provided. Never invent numbers or records." },
                new { role = "user", content = $"QUESTION: {question}\n\nERP SNAPSHOT:\n{groundedErpJson}" },
            },
        };
        return await CallOpenAiAsync(body, ct);
    }

    public async Task<ExtractedInvoiceDraft> ExtractInvoiceAsync(byte[] fileBytes, string contentType, string fileName, CancellationToken ct)
    {
        var dataUri = $"data:{contentType};base64,{Convert.ToBase64String(fileBytes)}";
        var body = new
        {
            model = Model,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "Extract supplier invoice fields as JSON: {supplierName, supplierGstin, invoiceNumber, invoiceDate (YYYY-MM-DD), taxableAmount, taxAmount, totalAmount, lines:[{description, hsnCode, quantity, unitPrice, gstRate, lineTotal}]}." },
                        contentType == "application/pdf" ? new { type = "file", file = new { filename = "bill.pdf", file_data = dataUri } } : new { type = "image_url", image_url = new { url = dataUri } },
                    },
                },
            },
        };
        var jsonText = await CallOpenAiAsync(body, ct);
        return InvoiceDocumentParser.ParseAiJson(jsonText, Name);
    }

    private async Task<string> CallOpenAiAsync(object payload, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(opt.BaseUrl) ? "https://api.openai.com/v1" : opt.BaseUrl.TrimEnd('/');
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opt.ApiKey.Trim());
        return await AiCall.TextAsync(Http, req, r => r.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString(), log, ct);
    }
}

/// <summary>Deterministic parser for NIC Indian e-Invoice JSON, generic invoice JSON, plain text invoices, and LLM JSON output.</summary>
public static partial class InvoiceDocumentParser
{
    [GeneratedRegex(@"\b[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]\b")]
    private static partial Regex GstinRx();

    public static ExtractedInvoiceDraft ParseAiJson(string rawJson, string providerName)
    {
        var clean = rawJson.Trim();
        if (clean.StartsWith("```"))
        {
            var nl = clean.IndexOf('\n');
            if (nl > 0) clean = clean[(nl + 1)..];
            if (clean.EndsWith("```")) clean = clean[..^3];
            clean = clean.Trim();
        }
        try
        {
            using var doc = JsonDocument.Parse(clean);
            return ParseGenericJson(doc.RootElement, $"AI OCR ({providerName})");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw AiCall.Unreadable(ex); }
    }

    public static ExtractedInvoiceDraft ParseStructuredJson(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        var root = doc.RootElement;
        // Indian NIC e-Invoice JSON schema detection (DocDtls / SellerDtls / ItemList / ValDtls)
        if (root.TryGetProperty("DocDtls", out var docDtls) || root.TryGetProperty("SellerDtls", out _))
        {
            var seller = root.TryGetProperty("SellerDtls", out var s) ? s : default;
            var val = root.TryGetProperty("ValDtls", out var v) ? v : default;
            var lines = new List<ExtractedInvoiceLine>();
            if (root.TryGetProperty("ItemList", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var it in list.EnumerateArray())
                {
                    lines.Add(new(
                        Str(it, "PrdDesc") ?? Str(it, "SlNo") ?? "Item",
                        Str(it, "HsnCd"),
                        Dec(it, "Qty") ?? 1m,
                        Dec(it, "UnitPrice") ?? 0m,
                        Dec(it, "GstRt") ?? 0m,
                        Dec(it, "TotItemVal") ?? Dec(it, "AssAmt") ?? 0m));
                }
            }
            var cgst = Dec(val, "CgstVal") ?? 0m;
            var sgst = Dec(val, "SgstVal") ?? 0m;
            var igst = Dec(val, "IgstVal") ?? 0m;
            var tax = cgst + sgst + igst;
            return new(
                Str(seller, "LglNm") ?? Str(seller, "TrdNm"),
                Str(seller, "Gstin"),
                null, null,
                Str(docDtls, "No"),
                ParseDate(Str(docDtls, "Dt")),
                Dec(val, "AssVal"),
                tax > 0 ? tax : null,
                Dec(val, "TotInvVal"),
                lines,
                "Indian e-Invoice JSON parser",
                ["Review all extracted fields and match against PO/GRN before posting."]);
        }
        return ParseGenericJson(root, "Structured JSON parser");
    }

    public static ExtractedInvoiceDraft ParsePlainText(string text)
    {
        var gstin = GstinRx().Match(text.ToUpperInvariant());
        var invMatch = Regex.Match(text, @"(?:Invoice\s*(?:No|Number|#)|Bill\s*No)[:\s#-]*([A-Z0-9/\-]{3,40})", RegexOptions.IgnoreCase);
        var dateMatch = Regex.Match(text, @"\b(\d{4}-\d{2}-\d{2}|\d{2}[/-]\d{2}[/-]\d{4})\b");
        var totalMatch = Regex.Match(text, @"(?:Grand\s*Total|Total\s*Amount|Net\s*Payable)[:\s₹Rs.]*([0-9,]+(?:\.\d{1,2})?)", RegexOptions.IgnoreCase);
        decimal? total = totalMatch.Success && decimal.TryParse(totalMatch.Groups[1].Value.Replace(",", ""), out var t) ? t : null;
        return new(
            null,
            gstin.Success ? gstin.Value : null,
            null, null,
            invMatch.Success ? invMatch.Groups[1].Value.Trim() : null,
            dateMatch.Success ? ParseDate(dateMatch.Groups[1].Value) : null,
            null, null, total, [],
            "Deterministic text parser",
            ["Plain-text extraction captured key header fields; review and add line items manually before saving."]);
    }

    private static ExtractedInvoiceDraft ParseGenericJson(JsonElement root, string method)
    {
        var lines = new List<ExtractedInvoiceLine>();
        if (root.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in arr.EnumerateArray())
            {
                lines.Add(new(
                    Str(l, "description") ?? "Item",
                    Str(l, "hsnCode"),
                    Dec(l, "quantity") ?? 1m,
                    Dec(l, "unitPrice") ?? 0m,
                    Dec(l, "gstRate") ?? 0m,
                    Dec(l, "lineTotal") ?? 0m));
            }
        }
        return new(
            Str(root, "supplierName"),
            Str(root, "supplierGstin")?.ToUpperInvariant(),
            null, null,
            Str(root, "invoiceNumber"),
            ParseDate(Str(root, "invoiceDate")),
            Dec(root, "taxableAmount"),
            Dec(root, "taxAmount"),
            Dec(root, "totalAmount"),
            lines,
            method,
            ["Review every extracted field carefully before saving or submitting the supplier bill."]);
    }

    private static string? Str(JsonElement e, string prop)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        return e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() : null;
    }

    private static decimal? Dec(JsonElement e, string prop)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(prop, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), out var d2)) return d2;
        return null;
    }

    private static DateOnly? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s.Trim(), ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy"], null, System.Globalization.DateTimeStyles.None, out var d)) return d;
        return DateOnly.TryParse(s.Trim(), out var d2) ? d2 : null;
    }
}
