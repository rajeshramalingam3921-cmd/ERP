using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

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

    /// <summary>For the start with Storage:Provider=S3: with a setting missing, files would go somewhere else than the administrator thinks.</summary>
    public void Validate()
    {
        foreach (var (name, value) in new[] { (nameof(Endpoint), Endpoint), (nameof(Bucket), Bucket), (nameof(AccessKey), AccessKey), (nameof(SecretKey), SecretKey) })
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException($"Storage:S3:{name} must be set when Storage:Provider is S3.");
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new InvalidOperationException("Storage:S3:Endpoint must be an address that starts with https://");
    }
}

/// <summary>
/// S3-compatible object storage adapter (AWS S3, Cloudflare R2, MinIO, DigitalOcean Spaces) using AWS Signature V4 over HttpClient.
/// Configured via Storage__Provider=S3 and Storage__S3__* environment variables; no third-party SDK required.
/// </summary>
public sealed class S3FileStorage(S3StorageOptions options) : IFileStorage
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) }) { Timeout = TimeSpan.FromSeconds(30) };
    private long goodUntil;     // Environment.TickCount64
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
        using var _ = await AskAsync(HttpMethod.Put, key, ms.ToArray(), ct);
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken ct)
    {
        using var resp = await AskAsync(HttpMethod.Get, key, [], ct);
        var ms = new MemoryStream();
        await resp.Content.CopyToAsync(ms, ct);
        ms.Position = 0;
        return ms;
    }

    /// <summary>
    /// Writes, reads back and deletes a small object. A good result counts for five minutes: the container's health check asks every ten
    /// seconds, and every request to the store takes time and is charged.
    /// </summary>
    public async Task CheckAsync(CancellationToken cancelled)
    {
        if (Environment.TickCount64 < Volatile.Read(ref goodUntil)) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancelled);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = limit.Token;
        var probeKey = $".health-{Guid.NewGuid():N}";
        await SaveAsync(probeKey, new MemoryStream([1, 2, 3]), ct);
        try
        {
            await using var s = await OpenReadAsync(probeKey, ct);
            var buf = new byte[3];
            var read = await s.ReadAsync(buf, ct);
            if (read != 3) throw new IOException("S3 storage probe read back wrong length.");
            Volatile.Write(ref goodUntil, Environment.TickCount64 + 5 * 60_000);
        }
        finally
        {
            try { using var _ = await AskAsync(HttpMethod.Delete, probeKey, [], ct); } catch { /* best-effort cleanup */ }
        }
    }

    /// <summary>The answer of the store when it did what it was asked; otherwise an error with its reason, such as SignatureDoesNotMatch.</summary>
    private async Task<HttpResponseMessage> AskAsync(HttpMethod method, string key, byte[] payload, CancellationToken ct)
    {
        HttpResponseMessage answer;
        try { answer = await SendSignedAsync(method, ObjectPath(key), payload, ct); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new StorageUnavailableException($"The file store did not answer a {method}.", ex);
        }
        if (answer.IsSuccessStatusCode) return answer;
        using (answer)
        {
            var reason = Regex.Match(await answer.Content.ReadAsStringAsync(ct), "<Code>([A-Za-z0-9]{1,80})</Code>").Groups[1].Value;
            throw new StorageUnavailableException($"The file store refused a {method}: HTTP {(int)answer.StatusCode} {reason}".TrimEnd() + ".");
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
