using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Rajex.Tests.Integration;

/// <summary>
/// Regression sweep over every company-scoped endpoint the API registers (read from the routing table, not a hand-kept list),
/// so a new endpoint that forgets its permission check fails here.
/// </summary>
[Collection("api")]
public class PermissionSweepTests(ApiFixture fx, ITestOutputHelper output)
{
    private static readonly Regex Param = new(@"\{(?<name>[^}:]+)(:[^}]*)?\}", RegexOptions.Compiled);

    // Writes that touch only the caller's own data, never the company's: asking the assistant (reads within the caller's permissions),
    // marking one's own notifications read, and one's own e-mail notification preference.
    private static readonly string[] OwnDataWrites = ["/assistant/ask", "/notifications/read-all", "/notifications/settings"];

    // File uploads accept only multipart bodies; routing answers 415 to a JSON body before anything else runs.
    private static readonly string[] Uploads = ["/attachments", "/tally-xml/backup/preview", "/tally-xml/backup/import", "/assistant/extract-invoice"];
    private static bool IsRefusedUpload(ApiResult r, string template) => r.Status == HttpStatusCode.UnsupportedMediaType && Uploads.Any(template.EndsWith);

    private List<(string Method, string Template)> CompanyEndpoints()
    {
        var source = fx.Factory.Services.GetRequiredService<EndpointDataSource>();
        return source.Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(m => (m, "/" + e.RoutePattern.RawText!.TrimStart('/'))))
            .Where(x => x.Item2.StartsWith("/api/v1/companies/{companyId", StringComparison.OrdinalIgnoreCase))
            .Distinct().OrderBy(x => x.Item2).ThenBy(x => x.Item1).ToList();
    }

    private static string Fill(string template, Guid companyId) => Param.Replace(template, m =>
        m.Groups["name"].Value.Equals("companyId", StringComparison.OrdinalIgnoreCase) ? companyId.ToString()
        : m.Value.Contains(":guid") ? Guid.NewGuid().ToString()
        : m.Value.Contains(":int") ? "1"
        : "x");

    [PgFact]
    public async Task Every_company_endpoint_needs_sign_in_and_a_member_of_that_company()
    {
        var co = await fx.NewCompanyAsync();
        var other = await fx.NewCompanyAsync();
        var (outsider, _) = await other.UserAsync("Administrator");
        var anonymous = new Api(fx.Factory.CreateClient());
        var endpoints = CompanyEndpoints();
        Assert.True(endpoints.Count > 300, $"Only {endpoints.Count} company endpoints found; the sweep is not seeing the routing table.");

        var failures = new List<string>();
        foreach (var (method, template) in endpoints)
        {
            var url = Fill(template, co.Id);
            var body = method is "GET" or "DELETE" ? null : new { };
            var anon = await anonymous.SendAsync(new HttpMethod(method), url, body);
            if (anon.Status != HttpStatusCode.Unauthorized && !IsRefusedUpload(anon, template)) failures.Add($"anonymous {method} {template} -> {(int)anon.Status}");
            var cross = await outsider.SendAsync(new HttpMethod(method), url, body);
            if (cross.Status is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound) && !IsRefusedUpload(cross, template))
                failures.Add($"other company's administrator {method} {template} -> {(int)cross.Status}");
        }
        output.WriteLine($"Checked {endpoints.Count} endpoints.");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [PgFact]
    public async Task A_viewer_cannot_change_anything_through_any_endpoint()
    {
        var co = await fx.NewCompanyAsync();
        var (viewer, _) = await co.UserAsync("Viewer");
        var writes = CompanyEndpoints().Where(e => e.Method is "POST" or "PUT" or "PATCH" or "DELETE")
            .Where(e => !OwnDataWrites.Any(r => e.Template.EndsWith(r, StringComparison.OrdinalIgnoreCase))).ToList();
        Assert.True(writes.Count > 150, $"Only {writes.Count} write endpoints found.");

        var failures = new List<string>();
        foreach (var (method, template) in writes)
        {
            var r = await viewer.SendAsync(new HttpMethod(method), Fill(template, co.Id), method == "DELETE" ? null : new { });
            if ((int)r.Status is >= 200 and < 300 || (int)r.Status >= 500) failures.Add($"viewer {method} {template} -> {(int)r.Status}");
        }
        output.WriteLine($"Checked {writes.Count} write endpoints.");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
