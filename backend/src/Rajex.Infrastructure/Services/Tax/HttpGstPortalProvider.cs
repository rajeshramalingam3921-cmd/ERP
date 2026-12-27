using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Rajex.Infrastructure.Services.Tax;

public sealed class GstPortalOptions
{
    public const string Section = "GstPortal";
    public string ProviderName { get; set; } = "GSP HTTP";
    public string BaseUrl { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    public bool IsSet => !string.IsNullOrWhiteSpace(BaseUrl) && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    /// <summary>For the start: with half of the settings the gateway would stay off without a word.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl + ClientId + ClientSecret)) return;
        if (!IsSet) throw new InvalidOperationException("GstPortal:BaseUrl, GstPortal:ClientId and GstPortal:ClientSecret belong together: set all three, or none.");
        if (!BaseUrl.TrimStart().StartsWith("http", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("GstPortal:BaseUrl must be an address that starts with https://");
    }
}

/// <summary>
/// Configurable HTTP adapter for an authorised Indian GST GSP / IRP gateway.
/// Activated only when GstPortal__BaseUrl, GstPortal__ClientId and GstPortal__ClientSecret are configured; otherwise UnconfiguredGstPortalProvider runs.
/// </summary>
public sealed class HttpGstPortalProvider(IOptions<GstPortalOptions> options, ILogger<HttpGstPortalProvider> log) : IGstPortalProvider
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly GstPortalOptions opt = options.Value;

    public string Name => string.IsNullOrWhiteSpace(opt.ProviderName) ? "GSP HTTP" : opt.ProviderName.Trim();
    public bool IsConfigured => opt.IsSet;

    public IReadOnlyList<string> Validate(EInvoiceDocument document)
    {
        var issues = new List<string>();
        if (document.DocumentNumber.Length > 16) issues.Add("Invoice number exceeds the 16-character IRP limit.");
        if (string.IsNullOrWhiteSpace(document.Seller.Gstin)) issues.Add("Seller GSTIN is required for IRP registration.");
        if (string.IsNullOrWhiteSpace(document.Buyer.Gstin)) issues.Add("Buyer GSTIN is required for B2B IRP registration.");
        if (document.Items.Count == 0) issues.Add("At least one invoice line is required.");
        return issues;
    }

    public async Task<IrnResult> GenerateIrnAsync(EInvoiceDocument document, CancellationToken ct)
    {
        var raw = await PostAsync("/einvoice/irn", document, ct);
        return JsonSerializer.Deserialize<IrnResult>(raw, Json)
            ?? throw new GstPortalException("gst_portal.bad_response", "The GST portal returned an unreadable IRN response.", rejected: false);
    }

    public Task CancelIrnAsync(string sellerGstin, string irn, string reasonCode, string remark, CancellationToken ct) =>
        PostAsync("/einvoice/irn/cancel", new { sellerGstin, irn, reasonCode, remark }, ct);

    public async Task<EwayBillResult> GenerateEwayBillAsync(EwayBillRequest request, CancellationToken ct)
    {
        var raw = await PostAsync("/ewaybill/generate", request, ct);
        return JsonSerializer.Deserialize<EwayBillResult>(raw, Json)
            ?? throw new GstPortalException("gst_portal.bad_response", "The GST portal returned an unreadable e-way bill response.", rejected: false);
    }

    public Task CancelEwayBillAsync(string sellerGstin, string ewayBillNumber, string reasonCode, string remark, CancellationToken ct) =>
        PostAsync("/ewaybill/cancel", new { sellerGstin, ewayBillNumber, reasonCode, remark }, ct);

    private async Task<string> PostAsync(string path, object body, CancellationToken ct)
    {
        var url = opt.BaseUrl.TrimEnd('/') + path;
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("X-Client-Id", opt.ClientId);
        req.Headers.Add("X-Client-Secret", opt.ClientSecret);
        try
        {
            using var resp = await Http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (resp.IsSuccessStatusCode) return text;
            var rejected = resp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity;
            log.LogWarning("GST portal {Path} returned HTTP {Status}", path, (int)resp.StatusCode);
            throw new GstPortalException($"gst_portal.http_{(int)resp.StatusCode}",
                string.IsNullOrWhiteSpace(text) ? $"GST portal returned HTTP {(int)resp.StatusCode}." : text[..Math.Min(text.Length, 300)], rejected);
        }
        catch (GstPortalException) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "GST portal request to {Path} failed", path);
            throw new GstPortalException("gst_portal.unreachable", "Could not reach the configured GST portal provider.", rejected: false);
        }
    }
}
