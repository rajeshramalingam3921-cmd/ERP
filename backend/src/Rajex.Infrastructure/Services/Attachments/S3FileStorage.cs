using System.Security.Cryptography;
using System.Text;

namespace Rajex.Infrastructure.Services.Attachments;

public sealed class S3StorageOptions
{
    public const string Section = "Storage:S3";
    /// <summary>S3-compatible endpoint URL, e.g. https://s3.ap-south-1.amazonaws.com or https://&lt;account&gt;.r2.cloudflarestorage.com</summary>
    public string Endpoint { get; set; } = "";
    public string Bucket { get; set; } = "";
    public string Region { get; set; } = "auto";
    public string AccessKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string KeyPrefix { get; set; } = "";

    public bool IsSet => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(Bucket)
                         && !string.IsNullOrWhiteSpace(AccessKey) && !string.IsNullOrWhiteSpace(SecretKey);
}

/// <summary>
/// S3-compatible object storage adapter (AWS S3, Cloudflare R2, MinIO, DigitalOcean Spaces) using AWS Signature V4 over HttpClient.
/// Configured via Storage__Provider=S3 and Storage__S3__* environment variables; no third-party SDK required.
/// </summary>
public sealed class S3FileStorage(S3StorageOptions options) : IFileStorage
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(30) };
    public string Name => $"S3 ({options.Bucket})";
    public bool IsConfigured => options.IsSet;

    private string ObjectPath(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains("..") || Path.IsPathRooted(key)
            || key.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '.' or '_')))
            throw new ArgumentException("Invalid storage key.", nameof(key));
        var prefix = string.IsNullOrWhiteSpace(options.KeyPrefix) ? "" : options.KeyPrefix.Trim('/') + "/";
        return $"/{Uri.EscapeDataString(options.Bucket)}/{string.Join('/', (prefix + key.TrimStart('/')).Split('/').Select(Uri.EscapeDataString))}";
    }

    public async Task SaveAsync(string key, Stream content, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        using var resp = await SendSignedAsync(HttpMethod.Put, ObjectPath(key), bytes, ct);
        if (!resp.IsSuccessStatusCode)
            throw new IOException($"S3 PUT failed with HTTP {(int)resp.StatusCode}.");
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken ct)
    {
        using var resp = await SendSignedAsync(HttpMethod.Get, ObjectPath(key), [], ct);
        if (!resp.IsSuccessStatusCode)
            throw new FileNotFoundException($"S3 object '{key}' could not be read (HTTP {(int)resp.StatusCode}).");
        var ms = new MemoryStream();
        await resp.Content.CopyToAsync(ms, ct);
        ms.Position = 0;
        return ms;
    }

    public async Task CheckAsync(CancellationToken ct)
    {
        var probeKey = $".health-{Guid.NewGuid():N}";
        await SaveAsync(probeKey, new MemoryStream([1, 2, 3]), ct);
        try
        {
            await using var s = await OpenReadAsync(probeKey, ct);
            var buf = new byte[3];
            var read = await s.ReadAsync(buf, ct);
            if (read != 3) throw new IOException("S3 storage probe read back wrong length.");
        }
        finally
        {
            try { using var _ = await SendSignedAsync(HttpMethod.Delete, ObjectPath(probeKey), [], ct); } catch { /* best-effort cleanup */ }
        }
    }

    internal async Task<HttpResponseMessage> SendSignedAsync(HttpMethod method, string canonicalUri, byte[] payload, CancellationToken ct)
    {
        var endpoint = new Uri(options.Endpoint.TrimEnd('/'));
        var now = DateTimeOffset.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'");
        var dateStamp = now.ToString("yyyyMMdd");
        var region = string.IsNullOrWhiteSpace(options.Region) ? "auto" : options.Region.Trim();
        var payloadHash = Sha256Hex(payload);
        var host = endpoint.IsDefaultPort ? endpoint.Host : $"{endpoint.Host}:{endpoint.Port}";

        var canonicalHeaders = $"host:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        const string signedHeaders = "host;x-amz-content-sha256;x-amz-date";
        var canonicalRequest = $"{method.Method}\n{canonicalUri}\n\n{canonicalHeaders}\n{signedHeaders}\n{payloadHash}";
        var scope = $"{dateStamp}/{region}/s3/aws4_request";
        var stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{scope}\n{Sha256Hex(Encoding.UTF8.GetBytes(canonicalRequest))}";

        var kDate = Hmac(Encoding.UTF8.GetBytes("AWS4" + options.SecretKey), dateStamp);
        var kRegion = Hmac(kDate, region);
        var kService = Hmac(kRegion, "s3");
        var kSigning = Hmac(kService, "aws4_request");
        var signature = Convert.ToHexString(Hmac(kSigning, stringToSign)).ToLowerInvariant();

        var url = $"{endpoint.GetLeftPart(UriPartial.Authority)}{canonicalUri}";
        using var req = new HttpRequestMessage(method, url);
        if (payload.Length > 0 || method == HttpMethod.Put)
            req.Content = new ByteArrayContent(payload);
        req.Headers.Add("x-amz-date", amzDate);
        req.Headers.Add("x-amz-content-sha256", payloadHash);
        req.Headers.TryAddWithoutValidation("Authorization",
            $"AWS4-HMAC-SHA256 Credential={options.AccessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");

        return await Http.SendAsync(req, ct);
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static byte[] Hmac(byte[] key, string data)
    {
        using var h = new HMACSHA256(key);
        return h.ComputeHash(Encoding.UTF8.GetBytes(data));
    }
}
