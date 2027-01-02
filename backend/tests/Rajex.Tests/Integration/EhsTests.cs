using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Tests.Integration;

/// <summary>Environment, health and safety: incidents, actions, permits to work, safety inspections, environmental readings, summary.</summary>
[Collection("api")]
public class EhsTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static int I(JsonNode n, string p) => n[p]!.GetValue<int>();
    private static JsonNode OkBody(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode CreatedBody(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }
    private static string Ts(DateTimeOffset t) => t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ");
    private static string Today => CompanyClock.Today.ToString("yyyy-MM-dd");

    private static async Task GuardAsync(ApiFixture fx, string sql, Guid id)
    {
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql, id));
        Assert.Contains("ledger_integrity", ex.MessageText);
    }

    [PgFact]
    public async Task Incident_is_reported_investigated_and_closed_only_when_its_actions_are_finished()
    {
        var co = await fx.NewCompanyAsync();
        var officer = (await co.UserAsync("EHS officer")).Api;
        var manager = (await co.UserAsync("EHS manager")).Api;
        var viewer = (await co.UserAsync("Viewer")).Api;
        var p = $"{co.Base}/ehs";
        var emp = Id(CreatedBody(await co.Admin.PostAsync($"{co.Base}/employees",
            new { branchId = co.HeadOffice, code = "E1", name = "Arun K", employmentType = "Permanent", dateOfJoining = "2026-04-01" })));
        var people = OkBody(await officer.GetAsync($"{p}/lookups"));
        Assert.Equal("Arun K", S(people["employees"]!.AsArray().Single()!, "name"));

        var occurred = DateTimeOffset.UtcNow.AddHours(-3);
        object Body(string kind = "Injury", bool lostTime = true, int lostDays = 2, bool reportable = true, string? authorityReference = null,
            DateTimeOffset? at = null) => new
        {
            branchId = co.HeadOffice, kind, severity = "Major", occurredAt = Ts(at ?? occurred), title = "Hand caught in press guard",
            description = "Operator reached past the guard", location = "Press shop", immediateAction = "First aid, machine stopped",
            employeeId = kind == "Injury" ? emp : (Guid?)null, injuryNature = kind == "Injury" ? "Laceration" : null, bodyPart = kind == "Injury" ? "Left hand" : null,
            lostTime = kind == "Injury" && lostTime, lostDays = kind == "Injury" ? lostDays : 0, reportable, authorityReference,
        };

        // Permissions and validation.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{p}/incidents")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{p}/incidents", Body())).Status);
        Assert.Equal("incident.occurred_at", (await officer.PostAsync($"{p}/incidents", Body(at: DateTimeOffset.UtcNow.AddHours(2)))).Code);
        Assert.Equal("incident.lost_days", (await officer.PostAsync($"{p}/incidents", Body(lostTime: false))).Code);
        var nearMiss = new
        {
            branchId = co.HeadOffice, kind = "NearMiss", severity = "Minor", occurredAt = Ts(occurred), title = "Forklift near miss", lostTime = false, lostDays = 3,
            reportable = false,
        };
        Assert.Equal("incident.injury_fields", (await officer.PostAsync($"{p}/incidents", nearMiss)).Code);

        // Reported and numbered at once; a retry with the same key does not report twice.
        var key = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString() };
        var inc = CreatedBody(await officer.PostAsync($"{p}/incidents", Body(), key));
        var id = Id(inc);
        Assert.StartsWith("INC", S(inc, "number"));
        Assert.Equal("Reported", S(inc, "status"));
        Assert.Contains("Arun K", S(inc, "employeeName"));
        var replay = await officer.PostAsync($"{p}/incidents", Body(), key);
        replay.EnsureOk();
        Assert.Equal(id, Id(replay.Body!));
        Assert.Single(OkBody(await officer.GetAsync($"{p}/incidents")).AsArray());

        // Closing needs an investigation, the manager's permission, finished actions and, if reportable, the authority's reference.
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsync($"{p}/incidents/{id}/close", new { note = "done" })).Status);
        Assert.Equal("incident.state", (await manager.PostAsync($"{p}/incidents/{id}/close", new { note = "done" })).Code);
        Assert.Equal("UnderInvestigation", S(OkBody(await officer.PutAsync($"{p}/incidents/{id}/investigation", new { rootCause = "Guard interlock bypassed" })), "status"));
        var withAction = OkBody(await officer.PostAsync($"{p}/incidents/{id}/actions", new { description = "Repair interlock and retrain operators", owner = "Maintenance lead", dueDate = Today }));
        var actionId = Id(withAction["actions"]!.AsArray().Single()!);
        Assert.Equal(1, I(withAction, "openActions"));
        Assert.Equal("ehs_action.due_date", (await officer.PutAsync($"{p}/actions/{actionId}", new { description = "x", dueDate = "2020-01-01" })).Code);
        Assert.Equal("incident.open_actions", (await manager.PostAsync($"{p}/incidents/{id}/close", new { note = "done" })).Code);
        OkBody(await officer.PostAsync($"{p}/actions/{actionId}/done", new { outcome = "Interlock repaired; 12 operators retrained" }));
        Assert.Equal("ehs_action.state", (await officer.PostAsync($"{p}/actions/{actionId}/cancel", new { reason = "x" })).Code);
        Assert.Equal("incident.authority_reference", (await manager.PostAsync($"{p}/incidents/{id}/close", new { note = "done" })).Code);
        OkBody(await officer.PutAsync($"{p}/incidents/{id}", Body(authorityReference: "FORM-18/2026/044")));
        var closed = OkBody(await manager.PostAsync($"{p}/incidents/{id}/close", new { note = "Actions verified on site" }));
        Assert.Equal("Closed", S(closed, "status"));

        // Final: no edits, no cancel, and the database refuses changes and deletes.
        Assert.Equal("incident.state", (await officer.PutAsync($"{p}/incidents/{id}", Body(authorityReference: "X"))).Code);
        Assert.Equal("incident.state", (await manager.PostAsync($"{p}/incidents/{id}/cancel", new { reason = "x" })).Code);
        await GuardAsync(fx, "UPDATE ehs_incidents SET title = 'x' WHERE id = {0}", id);
        await GuardAsync(fx, "DELETE FROM ehs_incidents WHERE id = {0}", id);
        await GuardAsync(fx, "UPDATE ehs_actions SET description = 'x' WHERE id = {0}", actionId);

        // An incident logged in error is cancelled with its open actions; a near miss with no actions closes with a note.
        var wrong = Id(CreatedBody(await officer.PostAsync($"{p}/incidents", Body(kind: "PropertyDamage", reportable: false))));
        OkBody(await officer.PostAsync($"{p}/incidents/{wrong}/actions", new { description = "Check rack" }));
        var cancelled = OkBody(await manager.PostAsync($"{p}/incidents/{wrong}/cancel", new { reason = "Duplicate of another report" }));
        Assert.Equal("Cancelled", S(cancelled, "status"));
        Assert.Equal("Cancelled", S(cancelled["actions"]!.AsArray().Single()!, "status"));
        var nm = Id(CreatedBody(await officer.PostAsync($"{p}/incidents", Body(kind: "NearMiss", reportable: false))));
        OkBody(await officer.PutAsync($"{p}/incidents/{nm}/investigation", new { rootCause = "Blind corner" }));
        Assert.Equal("incident.no_actions", (await manager.PostAsync($"{p}/incidents/{nm}/close", new { })).Code);
        Assert.Equal("Closed", S(OkBody(await manager.PostAsync($"{p}/incidents/{nm}/close", new { note = "Mirror already installed the same day" })), "status"));
    }

    [PgFact]
    public async Task Permit_to_work_needs_a_second_person_and_cannot_overlap_on_the_same_equipment()
    {
        var co = await fx.NewCompanyAsync();
        var officer = (await co.UserAsync("EHS officer")).Api;
        var (manager, managerId) = await co.UserAsync("EHS manager");
        var manager2 = (await co.UserAsync("EHS manager")).Api;
        var p = $"{co.Base}/ehs";
        var press = Id(OkBody(await co.Admin.PostAsync($"{co.Base}/maintenance/equipment", new { code = "BOILER", name = "Boiler 1", branchId = co.HeadOffice, criticality = "High" })));
        var from = DateTimeOffset.UtcNow.AddHours(1);
        object Body(string kind = "HotWork", string? precautions = "Fire watch, extinguisher, gas test", int startHours = 1, int hours = 8) => new
        {
            branchId = co.HeadOffice, kind, location = "Boiler house", equipmentId = press, description = "Weld repair on feed line",
            hazards = "Fire, burns, fumes", precautions, workers = "Ravi (welder), Suresh (fire watch)",
            validFrom = Ts(DateTimeOffset.UtcNow.AddHours(startHours)), validTo = Ts(DateTimeOffset.UtcNow.AddHours(startHours + hours)),
        };

        Assert.Equal("permit.precautions", (await officer.PostAsync($"{p}/permits", Body(precautions: null))).Code);
        Assert.Equal("permit.window", (await officer.PostAsync($"{p}/permits", Body(startHours: -10, hours: 2))).Code);
        var permit = CreatedBody(await manager.PostAsync($"{p}/permits", Body()));
        var id = Id(permit);
        Assert.Equal("Draft", S(permit, "status"));
        Assert.Null(permit["number"]);
        var requested = OkBody(await manager.PostAsync($"{p}/permits/{id}/request"));
        Assert.StartsWith("PTW", S(requested, "number"));
        Assert.Equal("permit.state", (await manager.PutAsync($"{p}/permits/{id}", Body())).Code);

        // The requester may not approve, even holding the approval permission; an officer has no approval permission at all.
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsync($"{p}/permits/{id}/approve", new { })).Status);
        Assert.Equal("permit.self_approval", (await manager.PostAsync($"{p}/permits/{id}/approve", new { })).Code);
        var approved = OkBody(await manager2.PostAsync($"{p}/permits/{id}/approve", new { note = "Gas test 0% LEL" }));
        Assert.Equal(("Approved", "Pending"), (S(approved, "status"), S(approved, "phase")));
        Assert.NotEqual(managerId, approved["approvedBy"]!.GetValue<Guid>());

        // A second hot-work permit on the boiler overlapping in time is refused; a non-overlapping one is fine.
        var clash = Id(CreatedBody(await officer.PostAsync($"{p}/permits", Body(startHours: 5, hours: 4))));
        OkBody(await officer.PostAsync($"{p}/permits/{clash}/request"));
        Assert.Equal("permit.overlap", (await manager.PostAsync($"{p}/permits/{clash}/approve", new { })).Code);
        OkBody(await officer.PostAsync($"{p}/permits/{clash}/cancel", new { reason = "Combined with the earlier permit" }));
        var later = Id(CreatedBody(await officer.PostAsync($"{p}/permits", Body(startHours: 12, hours: 4))));
        OkBody(await officer.PostAsync($"{p}/permits/{later}/request"));
        Assert.Equal("Approved", S(OkBody(await manager.PostAsync($"{p}/permits/{later}/approve", new { })), "status"));
        var general = Id(CreatedBody(await officer.PostAsync($"{p}/permits", Body(kind: "General", precautions: null, startHours: 30))));
        Assert.Equal("permit.state", (await manager.PostAsync($"{p}/permits/{general}/reject", new { reason = "Not requested yet" })).Code);
        OkBody(await officer.PostAsync($"{p}/permits/{general}/request"));
        Assert.Equal("Rejected", S(OkBody(await manager.PostAsync($"{p}/permits/{general}/reject", new { reason = "Do it during the shutdown" })), "status"));

        // Closing confirms the area is safe; a closed permit is final.
        Assert.Equal("validation", (await officer.PostAsync($"{p}/permits/{id}/close", new { note = " " })).Code);
        var done = OkBody(await officer.PostAsync($"{p}/permits/{id}/close", new { note = "Work complete, area inspected 30 min after, no smouldering" }));
        Assert.Equal(("Closed", "Closed"), (S(done, "status"), S(done, "phase")));
        Assert.Equal("permit.state", (await officer.PostAsync($"{p}/permits/{id}/cancel", new { reason = "x" })).Code);
        await GuardAsync(fx, "UPDATE ehs_permits SET location = 'x' WHERE id = {0}", id);
        Assert.Equal(3, OkBody(await officer.GetAsync($"{p}/permits")).AsArray().Count(x => S(x!, "status") is "Closed" or "Approved" or "Cancelled"));
    }

    [PgFact]
    public async Task Inspections_and_environmental_exceedances_raise_actions_and_feed_the_summary()
    {
        var co = await fx.NewCompanyAsync();
        var officer = (await co.UserAsync("EHS officer")).Api;
        var p = $"{co.Base}/ehs";

        // Checklist → inspection: every line needs a result, failures need a remark, and each failure raises an action.
        var cl = OkBody(await officer.PostAsync($"{p}/checklists", new { code = "fire", name = "Monthly fire safety", isActive = true,
            items = new[] { "Extinguishers charged and tagged", "Exits clear", "Alarm tested", " " } }));
        Assert.Equal(3, cl["items"]!.AsArray().Count);
        Assert.Equal("checklist.code_taken", (await officer.PostAsync($"{p}/checklists", new { code = "FIRE", name = "x", isActive = true, items = new[] { "a" } })).Code);
        var ins = CreatedBody(await officer.PostAsync($"{p}/inspections", new { branchId = co.HeadOffice, checklistId = Id(cl), inspectionDate = Today, area = "Stores", inspector = "Priya" }));
        var insId = Id(ins);
        Assert.StartsWith("SIN", S(ins, "number"));
        Assert.Equal(3, I(ins, "pending"));
        Assert.Equal("inspection.pending", (await officer.PostAsync($"{p}/inspections/{insId}/complete", new { })).Code);
        OkBody(await officer.PutAsync($"{p}/inspections/{insId}/results", new { items = new object[] {
            new { lineNo = 1, result = "Pass" }, new { lineNo = 2, result = "Fail" }, new { lineNo = 3, result = "NotApplicable" } } }));
        Assert.Equal("inspection.remarks", (await officer.PostAsync($"{p}/inspections/{insId}/complete", new { })).Code);
        OkBody(await officer.PutAsync($"{p}/inspections/{insId}/results", new { items = new[] { new { lineNo = 2, result = "Fail", remarks = "Pallets blocking exit B" } } }));
        var done = OkBody(await officer.PostAsync($"{p}/inspections/{insId}/complete", new { actionOwner = "Stores supervisor", actionDueDate = Today }));
        Assert.Equal(("Completed", 50m), (S(done, "status"), done["score"]!.GetValue<decimal>()));
        Assert.NotNull(done["items"]![1]!["actionId"]);
        Assert.Equal("inspection.state", (await officer.PutAsync($"{p}/inspections/{insId}/results", new { items = Array.Empty<object>() })).Code);
        await GuardAsync(fx, "UPDATE ehs_inspection_items SET remarks = 'x' WHERE inspection_id = {0}", insId);
        var actions = OkBody(await officer.GetAsync($"{p}/actions?status=Open"));
        var insAction = actions.AsArray().Single()!;
        Assert.Equal(("Inspection", S(done, "number")), (S(insAction, "source"), S(insAction, "sourceNumber")));
        Assert.Contains("Pallets blocking exit B", S(insAction, "description"));

        // Environmental readings are manual, checked against the limits in force, and immutable.
        var ph = OkBody(await officer.PostAsync($"{p}/parameters", new { branchId = co.HeadOffice, code = "etp-ph", name = "ETP outlet pH", category = "Water",
            unit = "pH", lowerLimit = 6.5m, upperLimit = 8.5m, isActive = true }));
        Assert.Equal("parameter.limits", (await officer.PostAsync($"{p}/parameters", new { branchId = co.HeadOffice, code = "X", name = "x", category = "Air",
            unit = "mg", lowerLimit = 5m, upperLimit = 1m, isActive = true })).Code);
        var ok = CreatedBody(await officer.PostAsync($"{p}/readings", new { parameterId = Id(ph), readingDate = Today, value = 7.2m, reference = "Lab 101" }));
        Assert.False(ok["exceeded"]!.GetValue<bool>());
        Assert.Equal("Manual entry", S(ok, "source"));
        Assert.Equal("reading.within_limits", (await officer.PostAsync($"{p}/readings/{Id(ok)}/action", new { description = "x" })).Code);
        var high = CreatedBody(await officer.PostAsync($"{p}/readings", new { parameterId = Id(ph), readingDate = Today, value = 9.1m, reference = "Lab 102" }));
        Assert.True(high["exceeded"]!.GetValue<bool>());
        Assert.Equal("reading.date", (await officer.PostAsync($"{p}/readings", new { parameterId = Id(ph), readingDate = CompanyClock.Today.AddDays(2).ToString("yyyy-MM-dd"), value = 7m })).Code);
        var raised = OkBody(await officer.PostAsync($"{p}/readings/{Id(high)}/action", new { description = "Check dosing pump", dueDate = Today }));
        Assert.NotNull(raised["actionId"]);
        Assert.Equal("reading.action_exists", (await officer.PostAsync($"{p}/readings/{Id(high)}/action", new { description = "x" })).Code);
        Assert.Equal("reading.open_action", (await officer.PostAsync($"{p}/readings/{Id(high)}/cancel", new { reason = "x" })).Code);
        await GuardAsync(fx, "UPDATE ehs_readings SET value = 7 WHERE id = {0}", Id(high));
        Assert.True(OkBody(await officer.PostAsync($"{p}/readings/{Id(ok)}/cancel", new { reason = "Sample mislabelled" }))["cancelled"]!.GetValue<bool>());
        Assert.Single(OkBody(await officer.GetAsync($"{p}/readings?exceeded=true")).AsArray());
        // Limits changed later do not rewrite old readings.
        OkBody(await officer.PutAsync($"{p}/parameters/{Id(ph)}", new { branchId = co.HeadOffice, code = "ETP-PH", name = "ETP outlet pH", category = "Water",
            unit = "pH", lowerLimit = 6m, upperLimit = 9.5m, isActive = true }));
        Assert.Equal(8.5m, OkBody(await officer.GetAsync($"{p}/readings?parameterId={Id(ph)}")).AsArray().Single(r => Id(r!) == Id(high))!["upperLimit"]!.GetValue<decimal>());

        // One lost-time injury with 4 lost days.
        var inc = CreatedBody(await officer.PostAsync($"{p}/incidents", new { branchId = co.HeadOffice, kind = "Injury", severity = "Moderate",
            occurredAt = Ts(DateTimeOffset.UtcNow.AddHours(-1)), title = "Slip", description = "Contract worker slipped on oil", lostTime = true, lostDays = 4, reportable = false }));

        // Summary: without hours worked the rates are not estimated.
        var url = $"{p}/summary?from={Today}&to={Today}";
        var s = OkBody(await officer.GetAsync(url));
        Assert.Equal((1, 1, 1, 4), (I(s, "incidents"), I(s, "injuries"), I(s, "lostTimeInjuries"), I(s, "lostDays")));
        Assert.Null(s["ltifr"]);
        Assert.Equal((2, 1, 50m), (I(s, "openActions"), I(s, "inspectionsCompleted"), s["averageInspectionScore"]!.GetValue<decimal>()));
        Assert.Equal((1, 1, 0), (I(s, "readings"), I(s, "exceedances"), I(s, "exceedancesWithoutAction")));
        var rated = OkBody(await officer.GetAsync(url + "&hoursWorked=200000"));
        Assert.Equal((5m, 20m), (rated["ltifr"]!.GetValue<decimal>(), rated["severityRate"]!.GetValue<decimal>()));
        Assert.Equal("validation", (await officer.GetAsync(url + "&hoursWorked=0")).Code);
        Assert.Equal(1, I(s, "openIncidents"));
        Assert.Equal("Reported", S(inc, "status"));

        // The module can be switched off; the API then refuses it.
        OkBody(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "EHS" } }));
        var off = await officer.GetAsync($"{p}/incidents");
        Assert.Equal(HttpStatusCode.Forbidden, off.Status);
        Assert.Equal("module.disabled", off.Code);
    }
}
