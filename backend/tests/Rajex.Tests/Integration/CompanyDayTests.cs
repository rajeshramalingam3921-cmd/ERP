using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Admin;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Tests.Integration;

/// <summary>
/// Which day is today is decided by the company's clock (Administration → Localization), not by the server's, which runs in UTC. Until 05:30 in the
/// morning a company in India would otherwise work with yesterday's date.
/// </summary>
[Collection("api")]
public class CompanyDayTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string? S(JsonNode n, string p) => n[p]?.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task DbAsync(Func<RajexDbContext, Task> work)
    {
        using var scope = fx.Factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<RajexDbContext>());
    }

    /// <summary>A company at a place where it is another day now than in UTC, whatever the hour: 14 hours ahead, or 12 hours behind.</summary>
    private async Task<(CompanyCtx Co, DateOnly Today)> ElsewhereAsync()
    {
        var zone = DateTime.UtcNow.Hour >= 11 ? "Pacific/Kiritimati" : "Etc/GMT+12";
        var co = await fx.NewCompanyAsync(requireApproval: false);
        await DbAsync(async db =>
        {
            db.CompanyLocalizations.Add(new() { CompanyId = co.Id, TimeZone = zone });
            await db.SaveChangesAsync();
        });
        using var scope = fx.Factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<CompanyTimeZones>().Changed(co.Id);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
        Assert.NotEqual(DateOnly.FromDateTime(DateTime.UtcNow), today);
        return (co, today);
    }

    [PgFact]
    public async Task Reports_and_checks_go_by_the_day_at_the_companys_place()
    {
        var (co, today) = await ElsewhereAsync();

        Assert.Equal(Iso(today), S(Ok(await co.Admin.GetAsync($"{co.Base}/inventory/in-transit")), "asOf"));

        // Later than tomorrow is the future; tomorrow is allowed, so that a late shift can write ahead.
        var gauge = Id(Ok(await co.Admin.PostAsync($"{co.Base}/quality/gauges", new { code = "G-1", name = "Vernier", intervalDays = 365 })));
        Task<ApiResult> Calibrate(DateOnly on) => co.Admin.PostAsync($"{co.Base}/quality/gauges/{gauge}/calibrations", new { calibrationDate = Iso(on), passed = true, certificateNo = "C-1" });
        Assert.Equal("gauge.date", (await Calibrate(today.AddDays(2))).Code);
        Ok(await Calibrate(today.AddDays(1)));
    }

    [PgFact]
    public async Task A_delegation_begins_and_ends_with_the_days_at_the_companys_place()
    {
        var (co, today) = await ElsewhereAsync();
        foreach (var (name, permissions) in new[] { ("Head", new[] { "company.view", "purchase.view", "purchase.approve" }), ("Colleague", ["company.view", "purchase.view"]) })
            Ok(await co.Admin.PostAsync($"{co.Base}/roles", new { name, permissions }));
        await co.LoadAsync();
        var (head, _) = await co.UserAsync("Head");
        var (colleague, colleagueId) = await co.UserAsync("Colleague");
        Ok(await co.Admin.PostAsync($"{co.Base}/workflows", new
        {
            documentType = "PurchaseRequisition", name = "Head decides", minAmount = 0m, maxAmount = (decimal?)null, isActive = true,
            steps = new[] { new { stepOrder = 1, roleId = co.Roles["Head"], label = "Head review" }, new { stepOrder = 2, roleId = co.Roles["Head"], label = "Release" } },
        }));
        // For this one day only: a server that counts in UTC would say that it is over, or has not begun.
        Ok(await head.PostAsync($"{co.Base}/workflows/delegations", new { delegateUserId = colleagueId, documentType = "PurchaseRequisition", validFrom = Iso(today), validTo = Iso(today), reason = "One day away" }));

        var pr = Id(Created(await co.Admin.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = Iso(today), lines = new[] { new { description = "Tools", quantity = 1m, uom = "NOS", estimatedRate = 500m } },
        })));
        Assert.Equal("PendingApproval", S(Ok(await co.Admin.PostAsync($"{co.Base}/purchase-requisitions/{pr}/submit")), "status"));
        await fx.NotifyAsync();
        Assert.Contains(Ok(await colleague.GetAsync($"{co.Base}/notifications"))["page"]!["items"]!.AsArray(), n => S(n!, "event") == "requisition.submitted");
        Ok(await colleague.PostAsync($"{co.Base}/purchase-requisitions/{pr}/approve"));
    }

    [PgFact]
    public async Task What_was_created_at_night_belongs_to_the_day_and_the_month_of_the_company()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var lead = Id(Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads", new { code = "L1", name = "Night call", companyName = "Prospect Ltd", stateCode = "33", source = "Web", stage = "New", expectedValue = 5000m, probabilityPercent = 10 })));
        // 1 June, 01:30 in India; still 31 May for the server.
        await DbAsync(db => db.Leads.Where(l => l.Id == lead).ExecuteUpdateAsync(s => s.SetProperty(l => l.CreatedAt, new DateTimeOffset(2026, 5, 31, 20, 0, 0, TimeSpan.Zero))));
        async Task<decimal> Enquiries(string month) =>
            Ok(await co.Admin.GetAsync($"{co.Base}/overview/sales?month={month}"))["kpis"]!.AsArray().Single(k => S(k!, "key") == "enquiries")!["value"]!.GetValue<decimal>();
        Assert.Equal(5000m, await Enquiries("2026-06"));
        Assert.Equal(0m, await Enquiries("2026-05"));
    }

    [PgFact]
    public async Task A_changed_time_zone_counts_at_once()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        async Task<string> Zone()
        {
            using var scope = fx.Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<CompanyTimeZones>().GetAsync(co.Id);
        }
        Assert.Equal("Asia/Kolkata", await Zone());
        Ok(await co.Admin.PutAsync($"{co.Base}/admin/localization", new { timeZone = "America/New_York", dateFormat = "IsoDate", numberGrouping = "International" }));
        Assert.Equal("America/New_York", await Zone());
    }

    [PgFact]
    public async Task A_scheduled_report_carries_the_day_of_the_company_that_it_is_for()
    {
        var (co, today) = await ElsewhereAsync();
        var saved = Id(Created(await co.Admin.PostAsync($"{co.Base}/report-builder/saved", new { name = "Journals", dataSource = "journals", columns = new[] { "number", "status" }, isShared = true })));
        var schedule = Id(Ok(await co.Admin.PostAsync($"{co.Base}/reports/schedules", new { name = "Daily", savedReportId = saved, frequency = "Daily", runHourUtc = 6, recipients = new[] { "x@example.test" } })));
        Assert.Equal($"Daily_{today:yyyyMMdd}.csv", S(Ok(await co.Admin.PostAsync($"{co.Base}/reports/schedules/{schedule}/run")), "fileName"));
    }
}
