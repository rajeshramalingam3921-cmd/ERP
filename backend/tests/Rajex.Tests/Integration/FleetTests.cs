using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Module 17 — Logistics Fleet Management: Vehicle Master &amp; Compliance (17.2) and Route &amp; Trip Sheets (17.7).</summary>
[Collection("api")]
public class FleetTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static int I(JsonNode n, string p) => n[p]!.GetValue<int>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static bool B(JsonNode n, string p) => n[p]!.GetValue<bool>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Vehicle_master_computes_compliance_alerts_and_rejects_duplicate_registration()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var tBase = $"{co.Base}/transport";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var carrier = Ok(await co.Admin.PostAsync($"{tBase}/carriers", new
        {
            code = "CAR-01",
            name = "Southern Roadways",
            mode = "Road",
            phone = "9840011223",
            isActive = true,
        }));
        var carrierId = Id(carrier);

        // Create vehicle with expiring permit (10 days), expired insurance (-5 days), and valid fitness (+120 days).
        var v1 = Created(await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "tn-01-ab-1234",
            vehicleType = "10T Truck",
            capacityKg = 10000m,
            ownFleet = false,
            carrierId,
            driverName = "Karthik",
            driverPhone = "9840099887",
            permitExpiry = today.AddDays(10).ToString("yyyy-MM-dd"),
            insuranceExpiry = today.AddDays(-5).ToString("yyyy-MM-dd"),
            fitnessExpiry = today.AddDays(120).ToString("yyyy-MM-dd"),
            status = "Active",
            notes = "National permit highway truck",
        }));
        var v1Id = Id(v1);

        Assert.Equal("TN-01-AB-1234", S(v1, "registrationNo"));
        Assert.Equal("Southern Roadways", S(v1, "carrierName"));
        Assert.Equal("ExpiringSoon", S(v1, "permitStatus"));
        Assert.Equal("Expired", S(v1, "insuranceStatus"));
        Assert.Equal("Valid", S(v1, "fitnessStatus"));
        Assert.True(B(v1, "hasComplianceAlert"));

        // Create second own-fleet vehicle with all valid compliance dates.
        var v2 = Created(await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "TN-09-CD-5678",
            vehicleType = "Mini Van",
            capacityKg = 2500m,
            ownFleet = true,
            permitExpiry = today.AddDays(90).ToString("yyyy-MM-dd"),
            insuranceExpiry = today.AddDays(180).ToString("yyyy-MM-dd"),
            fitnessExpiry = today.AddDays(200).ToString("yyyy-MM-dd"),
            status = "Active",
        }));
        Assert.False(B(v2, "hasComplianceAlert"));
        Assert.Equal("Valid", S(v2, "permitStatus"));

        // Duplicate registration (case-insensitive) is rejected.
        var dup = await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "TN-01-AB-1234",
            vehicleType = "Truck",
            ownFleet = true,
            status = "Active",
        });
        Assert.Equal("vehicle.duplicate_registration", dup.Code);

        // Carrier ownership check rejects unknown carrier IDs.
        var badCarrier = await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "TN-02-ZZ-9999",
            vehicleType = "Truck",
            ownFleet = false,
            carrierId = Guid.NewGuid(),
            status = "Active",
        });
        Assert.Equal("vehicle.carrier", badCarrier.Code);

        // Listing with ownFleet filter returns exact subsets.
        var all = Ok(await co.Admin.GetAsync($"{tBase}/vehicles")).AsArray();
        Assert.Equal(2, all.Count);
        var ownOnly = Ok(await co.Admin.GetAsync($"{tBase}/vehicles?ownFleet=true")).AsArray();
        Assert.Single(ownOnly);
        Assert.Equal("TN-09-CD-5678", S(ownOnly[0]!, "registrationNo"));

        // Updating vehicle refreshes insurance expiry to valid.
        var updated = Ok(await co.Admin.PutAsync($"{tBase}/vehicles/{v1Id}", new
        {
            registrationNo = "TN-01-AB-1234",
            vehicleType = "10T Truck",
            capacityKg = 10000m,
            ownFleet = false,
            carrierId,
            driverName = "Karthik",
            driverPhone = "9840099887",
            permitExpiry = today.AddDays(10).ToString("yyyy-MM-dd"),
            insuranceExpiry = today.AddDays(180).ToString("yyyy-MM-dd"),
            fitnessExpiry = today.AddDays(120).ToString("yyyy-MM-dd"),
            status = "Active",
        }));
        Assert.Equal("ExpiringSoon", S(updated, "permitStatus"));
        Assert.Equal("Valid", S(updated, "insuranceStatus"));
        Assert.True(B(updated, "hasComplianceAlert"));
    }

    [PgFact]
    public async Task Trip_sheet_lifecycle_fleet_summary_validation_permissions_and_module_switch()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var tBase = $"{co.Base}/transport";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var viewer = (await co.UserAsync("Viewer")).Api;

        var carrierId = Id(Ok(await co.Admin.PostAsync($"{tBase}/carriers", new
        {
            code = "FAST",
            name = "FastLine Logistics",
            mode = "Road",
            isActive = true,
        })));

        // Active vehicle with valid compliance.
        var vehicleId = Id(Created(await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "KA-01-TR-4400",
            vehicleType = "Container 20ft",
            capacityKg = 15000m,
            ownFleet = true,
            carrierId,
            driverName = "Ramesh",
            driverPhone = "9900112233",
            permitExpiry = today.AddDays(120).ToString("yyyy-MM-dd"),
            insuranceExpiry = today.AddDays(120).ToString("yyyy-MM-dd"),
            fitnessExpiry = today.AddDays(120).ToString("yyyy-MM-dd"),
            status = "Active",
        })));

        // Second vehicle in maintenance with permit expiring in 15 days.
        Created(await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "KA-01-TR-4401",
            vehicleType = "Truck",
            ownFleet = true,
            permitExpiry = today.AddDays(15).ToString("yyyy-MM-dd"),
            status = "Maintenance",
        }));

        // Create trip sheet.
        var trip1 = Created(await co.Admin.PostAsync($"{tBase}/trips", new
        {
            branchId = co.HeadOffice,
            vehicleId,
            plannedDate = today.ToString("yyyy-MM-dd"),
            origin = "Chennai Plant",
            destination = "Bengaluru Hub",
            routeStops = "Vellore, Hosur",
            odometerStart = 10000.0m,
        }));
        var trip1Id = Id(trip1);
        Assert.Equal("TRIP-0001", S(trip1, "number"));
        Assert.Equal("Planned", S(trip1, "status"));
        Assert.Equal("KA-01-TR-4400", S(trip1, "vehicleRegistrationNo"));
        Assert.Equal("FastLine Logistics", S(trip1, "carrierName"));
        Assert.Equal("Ramesh", S(trip1, "driverName"));

        // Dispatch trip with confirmed odometer start.
        var dispatched = Ok(await co.Admin.PostAsync($"{tBase}/trips/{trip1Id}/dispatch", new
        {
            odometerStart = 10050.0m,
        }));
        Assert.Equal("Dispatched", S(dispatched, "status"));
        Assert.NotNull(dispatched["dispatchedAt"]);
        Assert.Equal(10050m, D(dispatched, "odometerStart"));

        // Cancelling a dispatched trip is rejected.
        var badCancel = await co.Admin.PostAsync($"{tBase}/trips/{trip1Id}/cancel", new { reason = "Too late" });
        Assert.Equal("trip.state", badCancel.Code);

        // Invalid odometerEnd < odometerStart is rejected.
        var badOdo = await co.Admin.PostAsync($"{tBase}/trips/{trip1Id}/complete", new
        {
            odometerEnd = 9999.0m,
            fuelCost = 2000m,
            tollAndOtherCost = 400m,
        });
        Assert.Equal("trip.odometer", badOdo.Code);

        // Complete trip with valid odometer & fuel/toll costs (distance = 350 km, total cost = 4900 -> 14.00/km).
        var completed = Ok(await co.Admin.PostAsync($"{tBase}/trips/{trip1Id}/complete", new
        {
            odometerEnd = 10400.0m,
            fuelCost = 4200m,
            tollAndOtherCost = 700m,
            delayNotes = "15 min highway toll queue",
        }));
        Assert.Equal("Completed", S(completed, "status"));
        Assert.NotNull(completed["completedAt"]);
        Assert.Equal(350m, D(completed, "distanceKm"));
        Assert.Equal(4900m, D(completed, "totalCost"));

        // Create a second planned trip and cancel it.
        var trip2 = Created(await co.Admin.PostAsync($"{tBase}/trips", new
        {
            branchId = co.HeadOffice,
            vehicleId,
            plannedDate = today.ToString("yyyy-MM-dd"),
            origin = "Chennai Plant",
            destination = "Coimbatore Depot",
        }));
        var trip2Id = Id(trip2);
        Assert.Equal("TRIP-0002", S(trip2, "number"));

        var cancelled = Ok(await co.Admin.PostAsync($"{tBase}/trips/{trip2Id}/cancel", new { reason = "Order rescheduled" }));
        Assert.Equal("Cancelled", S(cancelled, "status"));

        // Verify fleet summary KPIs.
        var summary = Ok(await viewer.GetAsync($"{tBase}/fleet-summary"));
        Assert.Equal(2, I(summary, "totalVehicles"));
        Assert.Equal(1, I(summary, "activeVehicles"));
        Assert.Equal(1, I(summary, "maintenanceVehicles"));
        Assert.Equal(1, I(summary, "expiringComplianceCount"));
        Assert.Equal(2, I(summary, "totalTrips"));
        Assert.Equal(1, I(summary, "completedTrips"));
        Assert.Equal(1, I(summary, "cancelledTrips"));
        Assert.Equal(100m, D(summary, "tripCompletionRatePercent"));
        Assert.Equal(350m, D(summary, "totalDistanceKm"));
        Assert.Equal(4200m, D(summary, "totalFuelCost"));
        Assert.Equal(700m, D(summary, "totalTollAndOtherCost"));
        Assert.Equal(4900m, D(summary, "totalTripCost"));
        Assert.Equal(14m, D(summary, "averageCostPerKm"));

        // Verify CSV export of trip sheets.
        using var csvRes = await viewer.Http.GetAsync($"{tBase}/trips?format=csv");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode);
        Assert.Equal("text/csv", csvRes.Content.Headers.ContentType!.MediaType);
        var csv = await csvRes.Content.ReadAsStringAsync();
        Assert.Contains("Trip #", csv);
        Assert.Contains("TRIP-0001", csv);
        Assert.Contains("KA-01-TR-4400", csv);
        Assert.Contains("Bengaluru Hub", csv);

        // Viewer can read vehicles and trips, but is denied all writes.
        Ok(await viewer.GetAsync($"{tBase}/vehicles"));
        Ok(await viewer.GetAsync($"{tBase}/trips"));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "KA-99-XX-0001",
            vehicleType = "Truck",
            ownFleet = true,
            status = "Active",
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{tBase}/vehicles/{vehicleId}", new
        {
            registrationNo = "KA-01-TR-4400",
            vehicleType = "Truck",
            ownFleet = true,
            status = "Active",
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{tBase}/trips", new
        {
            branchId = co.HeadOffice,
            plannedDate = today.ToString("yyyy-MM-dd"),
            origin = "A",
            destination = "B",
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{tBase}/trips/{trip1Id}/dispatch", new { })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{tBase}/trips/{trip1Id}/complete", new
        {
            odometerEnd = 10500m,
            fuelCost = 0m,
            tollAndOtherCost = 0m,
        })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{tBase}/trips/{trip1Id}/cancel", new { reason = "No" })).Status);

        // Disabling TM module switch blocks all fleet routes with module.disabled.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "TM" } }));
        foreach (var path in new[] { "vehicles", "trips", "fleet-summary" })
        {
            var blocked = await co.Admin.GetAsync($"{tBase}/{path}");
            Assert.Equal(HttpStatusCode.Forbidden, blocked.Status);
            Assert.Equal("module.disabled", blocked.Code);
        }
        var blockedWrite = await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "KA-88-YY-0001",
            vehicleType = "Truck",
            ownFleet = true,
            status = "Active",
        });
        Assert.Equal(HttpStatusCode.Forbidden, blockedWrite.Status);
        Assert.Equal("module.disabled", blockedWrite.Code);

        // Re-enabling TM restores access.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        Ok(await co.Admin.GetAsync($"{tBase}/fleet-summary"));
    }
}
