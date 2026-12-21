using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>CRM contacts and activities (13), project allocation (14), ECRs and designs (15), HIRA and safety training (16), dispatch board and freight cost (17).</summary>
[Collection("api")]
public class Phase3BTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static int I(JsonNode n, string p) => n[p]!.GetValue<int>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static string Day(int d) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(d).ToString("yyyy-MM-dd");

    [PgFact]
    public async Task Crm_contacts_keep_one_primary_and_follow_ups_are_closed_with_an_outcome()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var sales = (await co.UserAsync("Sales")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var acme = await co.CustomerAsync();
        var other = await co.CustomerAsync();
        var crm = $"{co.Base}/crm";

        var c1 = Ok(await sales.PostAsync($"{crm}/contacts", new { customerId = acme, name = "Priya", designation = "Purchase head", email = "priya@acme.test", isPrimary = true, isActive = true }));
        var c2 = Ok(await sales.PostAsync($"{crm}/contacts", new { customerId = acme, name = "Arun", isPrimary = true, isActive = true }));
        var list = Ok(await viewer.GetAsync($"{crm}/contacts?customerId={acme}")).AsArray();
        Assert.Equal("Arun", S(list.Single(c => c!["isPrimary"]!.GetValue<bool>())!, "name"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{crm}/contacts", new { customerId = acme, name = "X", isActive = true })).Status);
        Assert.Equal("contact.customer_fixed", (await sales.PutAsync($"{crm}/contacts/{Id(c1)}", new { customerId = other, name = "Priya", isActive = true })).Code);

        // An activity must name a contact of the same customer, and cannot be logged in the future.
        Assert.Equal("activity.contact", (await sales.PostAsync($"{crm}/activities", new
        {
            customerId = other, contactId = Id(c2), kind = "Call", activityAt = DateTimeOffset.UtcNow.AddHours(-1), subject = "Intro",
        })).Code);
        Assert.Equal("activity.future", (await sales.PostAsync($"{crm}/activities", new
        {
            customerId = acme, kind = "Visit", activityAt = DateTimeOffset.UtcNow.AddDays(2), subject = "Plant visit",
        })).Code);
        var overdue = Ok(await sales.PostAsync($"{crm}/activities", new
        {
            customerId = acme, contactId = Id(c1), kind = "Meeting", activityAt = DateTimeOffset.UtcNow.AddDays(-5), subject = "Quote review", followUpOn = Day(-1),
        }));
        Assert.True(overdue["overdue"]!.GetValue<bool>());
        Assert.Equal("Priya", S(overdue, "contactName"));
        Ok(await sales.PostAsync($"{crm}/activities", new { customerId = acme, kind = "Call", activityAt = DateTimeOffset.UtcNow.AddHours(-2), subject = "Price check" }));

        var acct = Ok(await viewer.GetAsync($"{crm}/accounts")).AsArray().Single(a => a!["customerId"]!.GetValue<Guid>() == acme)!;
        Assert.Equal(2, I(acct, "contacts"));
        Assert.Equal("Arun", S(acct, "primaryContact"));
        Assert.Equal(1, I(acct, "openFollowUps"));
        Assert.Equal(1, I(acct, "overdueFollowUps"));

        Assert.Equal("validation", (await sales.PostAsync($"{crm}/activities/{Id(overdue)}/follow-up-done", new { outcome = " " })).Code);
        var done = Ok(await sales.PostAsync($"{crm}/activities/{Id(overdue)}/follow-up-done", new { outcome = "PO promised next week" }));
        Assert.True(done["followUpDone"]!.GetValue<bool>());
        Assert.Empty(Ok(await viewer.GetAsync($"{crm}/activities?openFollowUps=true")).AsArray());
        // Repeating the call returns the closed follow-up unchanged.
        Assert.Equal("PO promised next week", S(Ok(await sales.PostAsync($"{crm}/activities/{Id(overdue)}/follow-up-done", new { outcome = "Again" })), "followUpOutcome"));

        // The CRM module switch closes these routes.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "CRM" } }));
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"{crm}/contacts")).Status);
    }

    [PgFact]
    public async Task Project_allocations_never_exceed_100_percent_of_a_persons_day()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        async Task<Guid> Project(string code, string status = "Active") => Id(Ok(await co.Admin.PostAsync($"{co.Base}/projects", new
        {
            code, name = $"Project {code}", branchId = co.HeadOffice, status, startDate = Day(-30), targetEndDate = Day(120), contractValue = 1000m, budgetCost = 500m,
        })));
        var p1 = await Project("P1");
        var p2 = await Project("P2");
        var closed = await Project("P3", "Completed");
        Assert.Equal(HttpStatusCode.Created, (await co.Admin.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice, code = "EN1", name = "Kavya", employmentType = "Permanent", dateOfJoining = "2026-01-05",
        })).Status);
        var emp = Id(Ok(await co.Admin.GetAsync($"{co.Base}/employees"))["items"]!.AsArray().Single(e => S(e!, "code") == "EN1")!);
        object Alloc(int from, int to, int percent) => new { employeeId = emp, role = "Engineer", fromDate = Day(from), toDate = Day(to), percent };

        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{p1}/allocations", Alloc(0, 30, 60)));
        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{p2}/allocations", Alloc(31, 60, 80)));   // no overlap
        var over = await co.Admin.PostAsync($"{co.Base}/projects/{p2}/allocations", Alloc(20, 40, 50));   // 60 + 50 on days 20–30
        Assert.Equal("allocation.over_100", over.Code);
        var ok = Ok(await co.Admin.PostAsync($"{co.Base}/projects/{p2}/allocations", Alloc(10, 25, 40)));   // exactly 100
        Assert.Equal(40, I(ok, "percent"));
        Assert.Equal("allocation.project_closed", (await co.Admin.PostAsync($"{co.Base}/projects/{closed}/allocations", Alloc(0, 5, 10))).Code);
        Assert.Equal("allocation.dates", (await co.Admin.PostAsync($"{co.Base}/projects/{p1}/allocations", Alloc(5, 1, 10))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Viewer")).Api.PostAsync($"{co.Base}/projects/{p1}/allocations", Alloc(70, 80, 10))).Status);

        var load = Ok(await co.Admin.GetAsync($"{co.Base}/projects/resource-load?from={Day(0)}&to={Day(60)}"));
        var row = load["people"]!.AsArray().Single()!;
        Assert.Equal(100, I(row, "peakPercent"));
        Assert.Equal(2, I(row, "projects"));

        // Cancelling frees the capacity; the record stays.
        Assert.Equal("validation", (await co.Admin.PostAsync($"{co.Base}/projects/{p2}/allocations/{Id(ok)}/cancel", new { reason = "" })).Code);
        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{p2}/allocations/{Id(ok)}/cancel", new { reason = "Moved to support" }));
        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{p2}/allocations", Alloc(20, 30, 40)));
        var p2List = Ok(await co.Admin.GetAsync($"{co.Base}/projects/{p2}/allocations")).AsArray();
        Assert.Equal(3, p2List.Count);
        Assert.Single(p2List, a => a!["isCancelled"]!.GetValue<bool>());
    }

    [PgFact]
    public async Task Change_requests_and_design_releases_need_a_second_person()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (eng1, _) = await co.UserAsync("Engineering");
        var (eng2, _) = await co.UserAsync("Engineering");
        var viewer = (await co.UserAsync("Viewer")).Api;
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        static Guid ItemOf(ApiResult r) => Id(r.Body!);
        var pump = ItemOf(await co.Admin.PostAsync($"{co.Base}/items", new { code = "PUMP", name = "Pump", unitId = nos, type = "Stock", hsnCode = "8413", gstRate = 18m }));
        var seal = ItemOf(await co.Admin.PostAsync($"{co.Base}/items", new { code = "SEAL", name = "Seal", unitId = nos, type = "Stock", hsnCode = "8484", gstRate = 18m }));
        var bom = ItemOf(await co.Admin.PostAsync($"{co.Base}/manufacturing/boms", new
        {
            code = "BOM-PUMP", name = "Pump", finishedItemId = pump, outputQuantity = 1m, isActive = true,
            lines = new[] { new { componentItemId = seal, quantity = 2m, scrapPercent = 0m } },
        }));
        var ec = $"{co.Base}/engineering-changes";

        Assert.Equal("ecr.bom", (await eng1.PostAsync($"{ec}/requests", new
        {
            branchId = co.HeadOffice, itemId = seal, bomId = bom, title = "x", problem = "y", priority = "Normal",
        })).Code);
        var ecr = Ok(await eng1.PostAsync($"{ec}/requests", new
        {
            branchId = co.HeadOffice, itemId = pump, bomId = bom, title = "Seal leaks", problem = "Field returns show seal leaks at 40°C", proposedChange = "Use a Viton seal", priority = "Urgent",
        }));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{ec}/requests/{Id(ecr)}/submit")).Status);
        var submitted = Ok(await eng1.PostAsync($"{ec}/requests/{Id(ecr)}/submit"));
        Assert.StartsWith("ECR", S(submitted, "number"));
        Assert.Equal("ecr.self_approval", (await eng1.PostAsync($"{ec}/requests/{Id(ecr)}/accept", new { note = "ok" })).Code);
        Assert.Equal("ecr.state", (await eng1.PostAsync($"{ec}/requests/{Id(ecr)}/link", new { engineeringChangeId = Guid.NewGuid() })).Code);
        Assert.Equal("Accepted", S(Ok(await eng2.PostAsync($"{ec}/requests/{Id(ecr)}/accept", new { note = "Go ahead" })), "status"));
        var eco = ItemOf(await eng1.PostAsync(ec, new
        {
            branchId = co.HeadOffice, bomId = bom, title = "Viton seal", reason = "ECR", priority = "Urgent", effectiveDate = Day(1), proposedOutputQuantity = 1m,
            lines = new[] { new { componentItemId = seal, quantity = 2m, scrapPercent = 1m } },
        }));
        var linked = Ok(await eng1.PostAsync($"{ec}/requests/{Id(ecr)}/link", new { engineeringChangeId = eco }));
        Assert.Equal(eco, linked["engineeringChangeId"]!.GetValue<Guid>());
        Assert.Single(Ok(await viewer.GetAsync($"{ec}/requests?status=Accepted")).AsArray());

        // Design revisions: only one open at a time; release by a second person obsoletes the previous release.
        var d1 = Ok(await eng1.PostAsync($"{ec}/designs", new { itemId = pump, title = "Pump rev 1", specification = "Cast iron body" }));
        Assert.Equal(1, I(d1, "revision"));
        Assert.Equal("design.open_revision", (await eng1.PostAsync($"{ec}/designs", new { itemId = pump, title = "Another" })).Code);
        Ok(await eng1.PostAsync($"{ec}/designs/{Id(d1)}/submit"));
        Assert.Equal("design.self_approval", (await eng1.PostAsync($"{ec}/designs/{Id(d1)}/release", new { })).Code);
        Assert.Equal("Released", S(Ok(await eng2.PostAsync($"{ec}/designs/{Id(d1)}/release", new { note = "Approved" })), "status"));
        Assert.Equal("design.state", (await eng1.PutAsync($"{ec}/designs/{Id(d1)}", new { itemId = pump, title = "Edit released" })).Code);
        var d2 = Ok(await eng1.PostAsync($"{ec}/designs", new { itemId = pump, title = "Pump rev 2", specification = "Viton seal" }));
        Assert.Equal(2, I(d2, "revision"));
        Ok(await eng1.PostAsync($"{ec}/designs/{Id(d2)}/submit"));
        Assert.Equal("InDesign", S(Ok(await eng2.PostAsync($"{ec}/designs/{Id(d2)}/return", new { reason = "Add the drawing" })), "status"));
        Ok(await eng1.PostAsync($"{ec}/designs/{Id(d2)}/submit"));
        Ok(await eng2.PostAsync($"{ec}/designs/{Id(d2)}/release", new { }));
        var designs = Ok(await viewer.GetAsync($"{ec}/designs?itemId={pump}")).AsArray();
        Assert.Equal("Obsolete", S(designs.Single(d => I(d!, "revision") == 1)!, "status"));
        Assert.Equal("Released", S(designs.Single(d => I(d!, "revision") == 2)!, "status"));

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PLM" } }));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{ec}/designs")).Status);
    }

    [PgFact]
    public async Task Hira_requires_controls_on_high_risks_and_safety_training_shows_gaps()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var officer = (await co.UserAsync("EHS officer")).Api;
        var manager = (await co.UserAsync("EHS manager")).Api;
        var ra = $"{co.Base}/ehs/risk-assessments";
        object Line(string hazard, int l, int s, string? extra = null, int? rl = null, int? rs = null) => new
        {
            hazard, likelihood = l, severity = s, existingControls = "Guarding", additionalControls = extra, residualLikelihood = rl, residualSeverity = rs,
        };
        object Body(params object[] lines) => new { branchId = co.HeadOffice, activity = "Press shop operation", area = "Press shop", assessedOn = Day(0), reviewDue = Day(365), lines };

        Assert.Equal("hira.scale", (await officer.PostAsync(ra, Body(Line("Noise", 6, 1)))).Code);
        var draft = Ok(await officer.PostAsync(ra, Body(Line("Hand caught in press", 4, 5), Line("Noise", 3, 2))));
        Assert.Equal(20, I(draft, "highestRating"));
        Assert.Equal("VeryHigh", S(draft, "highestBand"));
        Assert.Equal("hira.controls_required", (await officer.PostAsync($"{ra}/{Id(draft)}/submit")).Code);
        Ok(await officer.PutAsync($"{ra}/{Id(draft)}", Body(Line("Hand caught in press", 4, 5, "Light curtain", 4, 5), Line("Noise", 3, 2))));
        Assert.Equal("hira.residual_not_lower", (await officer.PostAsync($"{ra}/{Id(draft)}/submit")).Code);
        var fixedDraft = Ok(await officer.PutAsync($"{ra}/{Id(draft)}", Body(Line("Hand caught in press", 4, 5, "Light curtain and two-hand control", 1, 5), Line("Noise", 3, 2))));
        Assert.Equal(5, fixedDraft["lines"]!.AsArray()[0]!["residualRating"]!.GetValue<int>());
        var sub = Ok(await officer.PostAsync($"{ra}/{Id(draft)}/submit"));
        Assert.StartsWith("HIRA", S(sub, "number"));
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsync($"{ra}/{Id(draft)}/approve")).Status);
        Assert.Equal("Approved", S(Ok(await manager.PostAsync($"{ra}/{Id(draft)}/approve")), "status"));
        // Revising copies the lines; approving the revision supersedes the original.
        var rev = Ok(await officer.PostAsync($"{ra}/{Id(draft)}/revise"));
        Assert.Equal(2, rev["lines"]!.AsArray().Count);
        Assert.Equal("hira.open_revision", (await officer.PostAsync($"{ra}/{Id(draft)}/revise")).Code);
        Ok(await officer.PostAsync($"{ra}/{Id(rev)}/submit"));
        Ok(await manager.PostAsync($"{ra}/{Id(rev)}/approve"));
        Assert.Equal("Superseded", S(Ok(await officer.GetAsync($"{ra}/{Id(draft)}")), "status"));

        // Safety training: a course marked as safety counts every active employee.
        foreach (var code in new[] { "W1", "W2", "W3" })
            Assert.Equal(HttpStatusCode.Created, (await co.Admin.PostAsync($"{co.Base}/employees", new
            {
                branchId = co.HeadOffice, code, name = $"Worker {code}", employmentType = "Permanent", dateOfJoining = "2025-01-01",
            })).Status);
        var emps = Ok(await co.Admin.GetAsync($"{co.Base}/employees"))["items"]!.AsArray().ToDictionary(e => S(e!, "code"), e => Id(e!));
        var course = Ok(await co.Admin.PostAsync($"{co.Base}/workforce/courses", new { code = "FIRE", name = "Fire safety", validityMonths = 12, isActive = true, isSafety = true }));
        Assert.True(course["isSafety"]!.GetValue<bool>());
        Ok(await co.Admin.PostAsync($"{co.Base}/workforce/courses", new { code = "EXCEL", name = "Excel", isActive = true }));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        async Task Train(string emp, DateOnly on) => Ok(await co.Admin.PostAsync($"{co.Base}/workforce/training", new
        {
            employeeId = emps[emp], courseId = Id(course), completedOn = on.ToString("yyyy-MM-dd"), passed = true,
        }));
        await Train("W1", today.AddMonths(-1));                 // valid
        await Train("W2", today.AddMonths(-12).AddDays(10));    // expires in ~10 days
        var t = Ok(await officer.GetAsync($"{co.Base}/ehs/training"));
        var row = t["courses"]!.AsArray().Single()!;
        Assert.Equal("FIRE", S(row, "code"));
        Assert.Equal(1, I(row, "valid"));
        Assert.Equal(1, I(row, "expiring"));
        Assert.Equal(1, I(row, "notTrained"));
        Assert.Equal(66.7m, D(row, "compliancePercent"));
        Assert.Equal(2, t["gaps"]!.AsArray().Count);
        Assert.Equal("NotTrained", S(t["gaps"]!.AsArray()[0]!, "state"));
    }

    [PgFact]
    public async Task Freight_cost_adds_shipment_freight_and_trip_costs_by_month_carrier_and_vehicle()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var tBase = $"{co.Base}/transport";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var carrierId = Id(Ok(await co.Admin.PostAsync($"{tBase}/carriers", new { code = "FAST", name = "FastLine", mode = "Road", isActive = true })));
        var vehicle = await co.Admin.PostAsync($"{tBase}/vehicles", new
        {
            registrationNo = "TN-09-AA-1111", vehicleType = "Truck", ownFleet = true, status = "Active",
            permitExpiry = today.AddDays(200).ToString("yyyy-MM-dd"), insuranceExpiry = today.AddDays(200).ToString("yyyy-MM-dd"), fitnessExpiry = today.AddDays(200).ToString("yyyy-MM-dd"),
        });
        var vehicleId = Id(vehicle.Body!);
        var trip = Id((await co.Admin.PostAsync($"{tBase}/trips", new
        {
            branchId = co.HeadOffice, vehicleId, plannedDate = today.ToString("yyyy-MM-dd"), origin = "Plant", destination = "Depot", odometerStart = 1000m,
        })).Body!);
        Ok(await co.Admin.PostAsync($"{tBase}/trips/{trip}/dispatch", new { odometerStart = 1000m }));
        Ok(await co.Admin.PostAsync($"{tBase}/trips/{trip}/complete", new { odometerEnd = 1200m, fuelCost = 3000m, tollAndOtherCost = 500m }));
        var cancelled = Id((await co.Admin.PostAsync($"{tBase}/trips", new
        {
            branchId = co.HeadOffice, vehicleId, plannedDate = today.ToString("yyyy-MM-dd"), origin = "Plant", destination = "Port",
        })).Body!);
        Ok(await co.Admin.PostAsync($"{tBase}/trips/{cancelled}/cancel", new { reason = "Not needed" }));
        var planned = Id((await co.Admin.PostAsync($"{tBase}/trips", new
        {
            branchId = co.HeadOffice, vehicleId, plannedDate = today.ToString("yyyy-MM-dd"), origin = "Plant", destination = "Yard",
        })).Body!);

        var f = Ok(await co.Admin.GetAsync($"{tBase}/freight-cost?from={today.AddDays(-5):yyyy-MM-dd}&to={today:yyyy-MM-dd}"));
        Assert.Equal(3000m, D(f, "fuel"));
        Assert.Equal(500m, D(f, "tollAndOther"));
        Assert.Equal(3500m, D(f, "total"));
        var v = f["vehicles"]!.AsArray().Single()!;
        Assert.Equal(2, I(v, "trips"));             // completed + planned; the cancelled trip is excluded
        Assert.Equal(200m, D(v, "distanceKm"));
        Assert.Equal(17.5m, D(v, "costPerKm"));     // 3500 ÷ 200

        var board = Ok(await co.Admin.GetAsync($"{tBase}/dispatch-board"));
        Assert.Contains(board["trips"]!.AsArray(), x => Id(x!) == planned);
        Assert.DoesNotContain(board["trips"]!.AsArray(), x => Id(x!) == trip);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("HR")).Api.GetAsync($"{tBase}/dispatch-board")).Status);
        _ = carrierId;
    }
}
