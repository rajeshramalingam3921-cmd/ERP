using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Module 16 — Environment, Health &amp; Safety (EHS) integration tests.</summary>
[Collection("api")]
public class EhsTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string prop) => n[prop]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r)
    {
        if ((int)r.Status >= 300) Assert.Fail($"Expected 2xx, got {(int)r.Status}: {r.Body?.ToJsonString()}");
        return r.Body!;
    }

    [PgFact]
    public async Task Incident_and_near_miss_lifecycle_enforces_confidential_redaction_and_branch_scope()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (viewer, _) = await co.UserAsync("Viewer");
        var (officer, officerId) = await co.UserAsync("EHS Officer");

        // Create a custom role with ehs.view + ehs.manage (NO ehs.approve) to test confidential injury redaction.
        var roleRes = Ok(await co.Admin.PostAsync($"{co.Base}/roles", new
        {
            name = "EHS Reporter",
            description = "Reports and investigates safety incidents without approval rights",
            permissions = new[] { "company.view", "ehs.view", "ehs.manage" },
        }));
        var reporterRoleId = Id(roleRes);
        var reporterEmail = $"ehsrep{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new
        {
            email = reporterEmail,
            fullName = "EHS Reporter",
            initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = reporterRoleId } },
        })).EnsureOk();
        var reporter = await fx.LoginAsync(reporterEmail, ApiFixture.UserPassword);

        // Viewer cannot report an incident.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/ehs/incidents", new
        {
            kind = "SafetyIncident",
            location = "Press Shop",
            severity = "High",
            injuryReported = true,
            propertyDamage = false,
            isConfidential = true,
            title = "Unauthorized report",
            description = "Should be blocked",
        })).Status);

        // Reporter submits a confidential safety incident with medical details.
        var secretDetails = "Operator laceration on left forearm; treated at plant clinic, 3 stitches.";
        var incRes = await reporter.PostAsync($"{co.Base}/ehs/incidents", new
        {
            branchId = co.HeadOffice,
            kind = "SafetyIncident",
            location = "Press Shop Bay 2",
            severity = "High",
            injuryReported = true,
            propertyDamage = false,
            isConfidential = true,
            title = "Guard pinch point injury",
            description = "Hand contacted moving die guard during cycle change.",
            confidentialInjuryDetails = secretDetails,
        });
        incRes.EnsureStatus(HttpStatusCode.Created);
        var incId = Id(incRes.Body!);
        Assert.Equal("INC-0001", S(incRes.Body!, "number"));
        Assert.Equal("Reported", S(incRes.Body!, "status"));
        // Reporter lacks ehs.approve -> confidential details are redacted immediately in the view.
        Assert.True(incRes.Body!["confidentialRedacted"]!.GetValue<bool>());
        Assert.Null(incRes.Body!["confidentialInjuryDetails"]);

        // Report a non-confidential near-miss -> sequential INC-0002.
        var nmRes = await reporter.PostAsync($"{co.Base}/ehs/incidents", new
        {
            branchId = co.HeadOffice,
            kind = "NearMiss",
            location = "Warehouse Aisle 4",
            severity = "Medium",
            injuryReported = false,
            propertyDamage = false,
            isConfidential = false,
            title = "Forklift pallet slip",
            description = "Pallet shifted during cornering; no injury or damage.",
        });
        nmRes.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("INC-0002", S(nmRes.Body!, "number"));

        // Viewer sees redacted confidential injury details on both GET list and GET detail.
        var viewerDetail = Ok(await viewer.GetAsync($"{co.Base}/ehs/incidents/{incId}"));
        Assert.True(viewerDetail["confidentialRedacted"]!.GetValue<bool>());
        Assert.Null(viewerDetail["confidentialInjuryDetails"]);
        var viewerList = Ok(await viewer.GetAsync($"{co.Base}/ehs/incidents")).AsArray();
        var viewerInc = viewerList.Single(x => Id(x!) == incId)!;
        Assert.True(viewerInc["confidentialRedacted"]!.GetValue<bool>());
        Assert.Null(viewerInc["confidentialInjuryDetails"]);

        // EHS Officer (holds ehs.approve) sees unredacted confidential injury details.
        var officerDetail = Ok(await officer.GetAsync($"{co.Base}/ehs/incidents/{incId}"));
        Assert.False(officerDetail["confidentialRedacted"]!.GetValue<bool>());
        Assert.Equal(secretDetails, S(officerDetail, "confidentialInjuryDetails"));

        // Reporter investigates -> UnderInvestigation, then ActionAssigned.
        var inv1 = Ok(await reporter.PostAsync($"{co.Base}/ehs/incidents/{incId}/investigate", new
        {
            rootCause = "Interlock switch misalignment allowed door to open mid-cycle.",
            investigationNotes = "Maintenance verified sensor gap exceeded 8mm tolerance.",
            assignAction = false,
        }));
        Assert.Equal("UnderInvestigation", S(inv1, "status"));
        Assert.Contains("Interlock", S(inv1, "rootCause"));

        var inv2 = Ok(await reporter.PostAsync($"{co.Base}/ehs/incidents/{incId}/investigate", new
        {
            rootCause = "Interlock switch misalignment allowed door to open mid-cycle.",
            investigationNotes = "Assigned interlock replacement CAPA.",
            assignAction = true,
        }));
        Assert.Equal("ActionAssigned", S(inv2, "status"));

        // Reporter lacks ehs.approve -> cannot close incident.
        Assert.Equal(HttpStatusCode.Forbidden, (await reporter.PostAsync($"{co.Base}/ehs/incidents/{incId}/close", new
        {
            closureNotes = "Attempted unauthorized close",
        })).Status);

        // EHS Officer closes incident.
        var closed = Ok(await officer.PostAsync($"{co.Base}/ehs/incidents/{incId}/close", new
        {
            closureNotes = "Interlock replaced and verified by EHS Officer.",
        }));
        Assert.Equal("Closed", S(closed, "status"));
        Assert.Equal(officerId, closed["closedBy"]!.GetValue<Guid>());
        Assert.NotNull(closed["closedAt"]);

        // Cannot investigate a closed incident.
        var closedEdit = await reporter.PostAsync($"{co.Base}/ehs/incidents/{incId}/investigate", new
        {
            rootCause = "Late edit",
            investigationNotes = "Should fail",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, closedEdit.Status);

        // Branch-scoped user on a second branch cannot view Head Office incidents.
        var br2 = Ok(await co.Admin.PostAsync($"{co.Base}/branches", new { code = "PLT2", name = "Plant 2" }));
        var br2Id = Id(br2);
        var scopedEmail = $"ehsbr2{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new
        {
            email = scopedEmail,
            fullName = "Branch 2 EHS",
            initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["EHS Officer"], branchId = (Guid?)br2Id } },
        })).EnsureOk();
        var branch2User = await fx.LoginAsync(scopedEmail, ApiFixture.UserPassword);

        Assert.Empty(Ok(await branch2User.GetAsync($"{co.Base}/ehs/incidents")).AsArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await branch2User.GetAsync($"{co.Base}/ehs/incidents/{incId}")).Status);
    }

    [PgFact]
    public async Task Hazard_5x5_matrix_inspection_completion_and_capa_overdue_maker_checker()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (officer1, _) = await co.UserAsync("EHS Officer");
        var (officer2, officer2Id) = await co.UserAsync("EHS Officer");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // 1. Hazard & 5x5 Risk Matrix
        var hazCreate = await officer1.PostAsync($"{co.Base}/ehs/hazards", new
        {
            branchId = co.HeadOffice,
            area = "Chemical Store",
            hazard = "Acid drum transfer splash exposure",
            likelihood = 4,
            severity = 5,
            controls = "Initial PPE only",
            residualLikelihood = 4,
            residualSeverity = 3,
            reviewDueDate = today.AddDays(-5).ToString("yyyy-MM-dd"),
            status = "Open",
        });
        hazCreate.EnsureStatus(HttpStatusCode.Created);
        var hazId = Id(hazCreate.Body!);
        Assert.Equal("HAZ-0001", S(hazCreate.Body!, "code"));
        Assert.Equal(20, hazCreate.Body!["inherentScore"]!.GetValue<int>());
        Assert.Equal("Critical", S(hazCreate.Body!, "inherentLevel"));
        Assert.Equal(12, hazCreate.Body!["residualScore"]!.GetValue<int>());
        Assert.Equal("High", S(hazCreate.Body!, "residualLevel"));
        Assert.True(hazCreate.Body!["reviewOverdue"]!.GetValue<bool>());

        // Update hazard with engineering controls -> lower residual risk & future review date.
        var hazUpdated = Ok(await officer1.PutAsync($"{co.Base}/ehs/hazards/{hazId}", new
        {
            branchId = co.HeadOffice,
            area = "Chemical Store",
            hazard = "Acid drum transfer splash exposure",
            likelihood = 4,
            severity = 5,
            controls = "Closed-loop pneumatic pump, bunded containment, eye-wash station",
            residualLikelihood = 2,
            residualSeverity = 2,
            reviewDueDate = today.AddDays(90).ToString("yyyy-MM-dd"),
            status = "Controlled",
        }));
        Assert.Equal(4, hazUpdated["residualScore"]!.GetValue<int>());
        Assert.Equal("Low", S(hazUpdated, "residualLevel"));
        Assert.False(hazUpdated["reviewOverdue"]!.GetValue<bool>());
        Assert.Equal("Controlled", S(hazUpdated, "status"));

        // 2. Safety Inspections: failed -> ActionRequired; passed -> Completed.
        var inspFailCreate = await officer1.PostAsync($"{co.Base}/ehs/inspections", new
        {
            branchId = co.HeadOffice,
            title = "Monthly Fire Safety Audit",
            area = "Assembly Line 1",
            scheduledDate = today.ToString("yyyy-MM-dd"),
            inspectorName = "R. Kumar",
        });
        inspFailCreate.EnsureStatus(HttpStatusCode.Created);
        var inspFailId = Id(inspFailCreate.Body!);
        Assert.Equal("INSP-0001", S(inspFailCreate.Body!, "number"));
        Assert.Equal("Scheduled", S(inspFailCreate.Body!, "status"));

        var inspFailDone = Ok(await officer1.PostAsync($"{co.Base}/ehs/inspections/{inspFailId}/complete", new
        {
            completedDate = today.ToString("yyyy-MM-dd"),
            inspectorName = "R. Kumar",
            findings = "Exit aisle B partially obstructed by empty crates.",
            checklist = new[]
            {
                new { item = "Extinguishers tagged", passed = true, notes = "OK" },
                new { item = "Exit aisles clear", passed = false, notes = "Blocked" },
            },
        }));
        Assert.False(inspFailDone["passed"]!.GetValue<bool>());
        Assert.Equal("ActionRequired", S(inspFailDone, "status"));
        Assert.Equal(2, inspFailDone["checklist"]!.AsArray().Count);

        var inspPassCreate = await officer1.PostAsync($"{co.Base}/ehs/inspections", new
        {
            branchId = co.HeadOffice,
            title = "Electrical Panel Check",
            area = "Utility Room",
            scheduledDate = today.ToString("yyyy-MM-dd"),
            inspectorName = "S. Nair",
        });
        inspPassCreate.EnsureStatus(HttpStatusCode.Created);
        var inspPassId = Id(inspPassCreate.Body!);
        Assert.Equal("INSP-0002", S(inspPassCreate.Body!, "number"));
        var inspPassDone = Ok(await officer1.PostAsync($"{co.Base}/ehs/inspections/{inspPassId}/complete", new
        {
            findings = "All panels labelled and rubber mats intact.",
            checklist = new[]
            {
                new { item = "Rubber mats intact", passed = true },
                new { item = "LOTO tags present", passed = true },
            },
            passed = true,
        }));
        Assert.True(inspPassDone["passed"]!.GetValue<bool>());
        Assert.Equal("Completed", S(inspPassDone, "status"));

        // 3. EHS CAPA: Overdue detection + Start -> Complete -> Maker-Checker Verify.
        var capaCreate = await officer1.PostAsync($"{co.Base}/ehs/capas", new
        {
            branchId = co.HeadOffice,
            actionType = "Corrective",
            inspectionId = inspFailId,
            hazardId = hazId,
            title = "Clear fire exit aisle B and paint floor markings",
            description = "Remove empty crates and mark yellow keep-clear zone.",
            ownerName = "Line Supervisor",
            dueDate = today.AddDays(-3).ToString("yyyy-MM-dd"),
            priority = "High",
        });
        capaCreate.EnsureStatus(HttpStatusCode.Created);
        var capaId = Id(capaCreate.Body!);
        Assert.Equal("CAPA-0001", S(capaCreate.Body!, "number"));
        Assert.Equal("Open", S(capaCreate.Body!, "status"));
        Assert.True(capaCreate.Body!["isOverdue"]!.GetValue<bool>());
        Assert.Equal(3, capaCreate.Body!["daysOverdue"]!.GetValue<int>());
        Assert.Equal("INSP-0001", S(capaCreate.Body!, "inspectionNumber"));
        Assert.Equal("HAZ-0001", S(capaCreate.Body!, "hazardCode"));

        // Start CAPA -> InProgress.
        var started = Ok(await officer1.PostAsync($"{co.Base}/ehs/capas/{capaId}/start"));
        Assert.Equal("InProgress", S(started, "status"));

        // Submit completion -> VerificationPending.
        var completed = Ok(await officer1.PostAsync($"{co.Base}/ehs/capas/{capaId}/complete", new
        {
            completionNotes = "Crates relocated to staging bay; floor markings painted.",
        }));
        Assert.Equal("VerificationPending", S(completed, "status"));

        // Maker-checker: creator (officer1) CANNOT verify their own CAPA when requireApproval is true!
        var selfVerify = await officer1.PostAsync($"{co.Base}/ehs/capas/{capaId}/verify", new
        {
            approved = true,
            verificationNotes = "Self verification should be rejected",
        });
        Assert.Equal(HttpStatusCode.Forbidden, selfVerify.Status);

        // Second EHS Officer verifies & closes the CAPA.
        var verified = Ok(await officer2.PostAsync($"{co.Base}/ehs/capas/{capaId}/verify", new
        {
            approved = true,
            verificationNotes = "Site checked; exit aisle clear and marked.",
        }));
        Assert.Equal("Closed", S(verified, "status"));
        Assert.False(verified["isOverdue"]!.GetValue<bool>());
        Assert.Equal(officer2Id, verified["verifiedBy"]!.GetValue<Guid>());
        Assert.NotNull(verified["verifiedAt"]);
    }

    [PgFact]
    public async Task Environmental_permits_expiry_classification_dashboard_metrics_and_csv_exports()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var (officer, _) = await co.UserAsync("EHS Officer");
        var (viewer, _) = await co.UserAsync("Viewer");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Seed 3 permits: Expired, ExpiringSoon (<= 30 days), Valid (> 30 days).
        var expiredPermit = await officer.PostAsync($"{co.Base}/ehs/permits", new
        {
            branchId = co.HeadOffice,
            permitNumber = "TNPCB-AIR-01",
            name = "Air Consent to Operate",
            authority = "TNPCB",
            category = "Emissions",
            issueDate = today.AddYears(-1).ToString("yyyy-MM-dd"),
            expiryDate = today.AddDays(-10).ToString("yyyy-MM-dd"),
            measurementSummary = "Stack SPM 42 mg/Nm3 (limit 150)",
            status = "Active",
        });
        expiredPermit.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Expired", S(expiredPermit.Body!, "expiryAlert"));

        var soonPermit = await officer.PostAsync($"{co.Base}/ehs/permits", new
        {
            branchId = co.HeadOffice,
            permitNumber = "TNPCB-WAT-02",
            name = "Effluent Discharge Permit",
            authority = "TNPCB",
            category = "Water",
            issueDate = today.AddYears(-1).ToString("yyyy-MM-dd"),
            expiryDate = today.AddDays(15).ToString("yyyy-MM-dd"),
            measurementSummary = "BOD 18 mg/L, COD 85 mg/L",
            status = "RenewalPending",
        });
        soonPermit.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("ExpiringSoon", S(soonPermit.Body!, "expiryAlert"));

        var validPermit = await officer.PostAsync($"{co.Base}/ehs/permits", new
        {
            branchId = co.HeadOffice,
            permitNumber = "HAZ-WST-03",
            name = "Hazardous Waste Authorization",
            authority = "SPCB",
            category = "Waste",
            issueDate = today.AddMonths(-2).ToString("yyyy-MM-dd"),
            expiryDate = today.AddDays(240).ToString("yyyy-MM-dd"),
            measurementSummary = "Used oil manifested 320 kg/quarter",
            status = "Active",
        });
        validPermit.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Valid", S(validPermit.Body!, "expiryAlert"));

        // Seed incidents, high-risk hazard, inspections (1 pass + 1 fail = 50%), and an overdue CAPA.
        var secretText = "CONFIDENTIAL_MEDICAL_RECORD_DO_NOT_EXPORT";
        (await officer.PostAsync($"{co.Base}/ehs/incidents", new
        {
            branchId = co.HeadOffice,
            kind = "SafetyIncident",
            location = "Foundry",
            severity = "Critical",
            injuryReported = true,
            propertyDamage = true,
            isConfidential = true,
            title = "Molten metal splash",
            description = "Crucible lip chipped during pour.",
            confidentialInjuryDetails = secretText,
        })).EnsureStatus(HttpStatusCode.Created);

        (await officer.PostAsync($"{co.Base}/ehs/incidents", new
        {
            branchId = co.HeadOffice,
            kind = "NearMiss",
            location = "Loading Dock",
            severity = "Low",
            injuryReported = false,
            propertyDamage = false,
            isConfidential = false,
            title = "Unchocked truck wheel",
            description = "Caught before dock plate lowered.",
        })).EnsureStatus(HttpStatusCode.Created);

        (await officer.PostAsync($"{co.Base}/ehs/hazards", new
        {
            branchId = co.HeadOffice,
            area = "Foundry",
            hazard = "Furnace thermal radiation",
            likelihood = 4,
            severity = 4,
            residualLikelihood = 3,
            residualSeverity = 4,
            status = "Open",
        })).EnsureStatus(HttpStatusCode.Created);

        var i1 = await officer.PostAsync($"{co.Base}/ehs/inspections", new
        {
            branchId = co.HeadOffice,
            title = "Crane Hook Inspection",
            area = "Bay 1",
            scheduledDate = today.ToString("yyyy-MM-dd"),
        });
        i1.EnsureStatus(HttpStatusCode.Created);
        Ok(await officer.PostAsync($"{co.Base}/ehs/inspections/{Id(i1.Body!)}/complete", new { passed = true, findings = "OK" }));

        var i2 = await officer.PostAsync($"{co.Base}/ehs/inspections", new
        {
            branchId = co.HeadOffice,
            title = "PPE Compliance Walk",
            area = "Bay 2",
            scheduledDate = today.ToString("yyyy-MM-dd"),
        });
        i2.EnsureStatus(HttpStatusCode.Created);
        Ok(await officer.PostAsync($"{co.Base}/ehs/inspections/{Id(i2.Body!)}/complete", new { passed = false, findings = "2 operators without ear plugs" }));

        (await officer.PostAsync($"{co.Base}/ehs/capas", new
        {
            branchId = co.HeadOffice,
            actionType = "Preventive",
            title = "Install acoustic warning signs",
            description = "Place mandatory hearing protection boards at Bay 2 doors.",
            ownerName = "Safety Lead",
            dueDate = today.AddDays(-2).ToString("yyyy-MM-dd"),
            priority = "Medium",
        })).EnsureStatus(HttpStatusCode.Created);

        // Dashboard metrics
        var dash = Ok(await viewer.GetAsync($"{co.Base}/ehs/dashboard"));
        Assert.Equal(2, dash["totalIncidents"]!.GetValue<int>());
        Assert.Equal(2, dash["openIncidents"]!.GetValue<int>());
        Assert.Equal(1, dash["nearMissCount"]!.GetValue<int>());
        Assert.Equal(1, dash["openCapas"]!.GetValue<int>());
        Assert.Equal(1, dash["overdueCapas"]!.GetValue<int>());
        Assert.Equal(1, dash["highRiskHazards"]!.GetValue<int>());
        Assert.Equal(50m, dash["inspectionPassRatePercent"]!.GetValue<decimal>());
        Assert.Equal(1, dash["expiringSoonPermits"]!.GetValue<int>());
        Assert.Equal(1, dash["expiredPermits"]!.GetValue<int>());
        Assert.Equal(6, dash["monthlyTrend"]!.AsArray().Count);

        // CSV exports for incidents & CAPAs
        var incCsvRes = await viewer.GetAsync($"{co.Base}/ehs/incidents?format=csv");
        Assert.Equal(HttpStatusCode.OK, incCsvRes.Status);
        Assert.Equal("text/csv", incCsvRes.Raw.Content.Headers.ContentType?.MediaType);
        var incCsv = await incCsvRes.Raw.Content.ReadAsStringAsync();
        Assert.Contains("INC-0001", incCsv);
        Assert.Contains("Molten metal splash", incCsv);
        Assert.DoesNotContain(secretText, incCsv);

        var capaCsvRes = await viewer.GetAsync($"{co.Base}/ehs/capas?format=csv");
        Assert.Equal(HttpStatusCode.OK, capaCsvRes.Status);
        Assert.Equal("text/csv", capaCsvRes.Raw.Content.Headers.ContentType?.MediaType);
        var capaCsv = await capaCsvRes.Raw.Content.ReadAsStringAsync();
        Assert.Contains("CAPA-0001", capaCsv);
        Assert.Contains("Install acoustic warning signs", capaCsv);
    }

    [PgFact]
    public async Task Disabling_EHS_module_switch_returns_403_module_disabled()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        Ok(await co.Admin.GetAsync($"{co.Base}/ehs/dashboard"));

        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "EHS" } }));

        foreach (var path in new[] { "ehs/dashboard", "ehs/incidents", "ehs/hazards", "ehs/inspections", "ehs/capas", "ehs/permits" })
        {
            var r = await co.Admin.GetAsync($"{co.Base}/{path}");
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("module.disabled", r.Code);
        }

        var writeBlocked = await co.Admin.PostAsync($"{co.Base}/ehs/hazards", new
        {
            area = "Yard",
            hazard = "Traffic",
            likelihood = 3,
            severity = 3,
        });
        Assert.Equal(HttpStatusCode.Forbidden, writeBlocked.Status);
        Assert.Equal("module.disabled", writeBlocked.Code);

        // Switching EHS back on restores access.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        Ok(await co.Admin.GetAsync($"{co.Base}/ehs/dashboard"));
    }
}
