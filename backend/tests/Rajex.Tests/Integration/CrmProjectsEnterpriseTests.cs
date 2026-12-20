using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Modules 13 (CRM Campaigns, Pipeline Board, Customer 360) and 14 (Project Tasks, Risks/Issues, Project Summary).</summary>
[Collection("api")]
public class CrmProjectsEnterpriseTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();
    private static int I(JsonNode n, string p) => n[p]!.GetValue<int>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }

    [PgFact]
    public async Task Crm_Campaigns_Roi_PipelineBoard_Customer360_Permissions_And_ModuleSwitch_WorkEndToEnd()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var viewer = (await co.UserAsync("Viewer")).Api;

        // 1. Create and update a CRM Campaign.
        var cmp = Ok(await co.Admin.PostAsync($"{co.Base}/crm/campaigns", new
        {
            code = "CMP-Q2",
            name = "Q2 Industrial Expo Outreach",
            channel = "Trade Show",
            audienceSegment = "OEM Manufacturers",
            startDate = "2026-04-01",
            endDate = "2026-06-30",
            budget = 50000m,
            actualSpend = 20000m,
            status = "Active",
            notes = "South India industrial trade fair"
        }));
        var cmpId = Id(cmp);
        Assert.Equal("CMP-Q2", S(cmp, "code"));
        Assert.Equal(0, I(cmp, "leadsCount"));

        // 2. Create 3 leads across Proposal, Qualified (-> Won), and Lost stages, then assign them to the campaign.
        var leadProposal = Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads", new
        {
            code = "LD-PROP",
            name = "Hydraulic Press Supply",
            companyName = "Apex Tooling Ltd",
            contactName = "Ramesh",
            email = "ramesh@apex.test",
            phone = "9876500001",
            stateCode = "33",
            source = "Trade Show",
            stage = "Proposal",
            expectedValue = 100000m,
            probabilityPercent = 60,
            expectedCloseDate = "2026-06-25"
        }));
        var leadProposalId = Id(leadProposal);

        var leadWin = Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads", new
        {
            code = "LD-WIN",
            name = "Precision Valve Contract",
            companyName = "Delta Hydraulics Pvt Ltd",
            contactName = "Meena",
            email = "meena@delta.test",
            phone = "9876500002",
            stateCode = "33",
            gstin = CompanyCtx.Gstin("33"),
            source = "Trade Show",
            stage = "Qualified",
            expectedValue = 80000m,
            probabilityPercent = 50,
            expectedCloseDate = "2026-06-15"
        }));
        var leadWinId = Id(leadWin);

        var leadLost = Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads", new
        {
            code = "LD-LOST",
            name = "Legacy Pump Retrofit",
            companyName = "Kaveri Mills",
            source = "Trade Show",
            stage = "Lost",
            expectedValue = 40000m,
            probabilityPercent = 0,
            lostReason = "Budget frozen"
        }));
        var leadLostId = Id(leadLost);

        var assign1 = Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads/{leadProposalId}/campaign", new { campaignId = cmpId }));
        Assert.Equal(cmpId, assign1["campaignId"]!.GetValue<Guid>());
        Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads/{leadWinId}/campaign", new { campaignId = cmpId }));
        Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads/{leadLostId}/campaign", new { campaignId = cmpId }));

        // Convert leadWin to a real Customer (marks lead as Won, 100%).
        var conv = Ok(await co.Admin.PostAsync($"{co.Base}/crm/leads/{leadWinId}/convert", new { customerCode = "CUST-360" }));
        var customerId = Id(conv["customer"]!);

        // 3. Verify Campaign ROI calculation from real linked leads.
        var campaigns = Ok(await co.Admin.GetAsync($"{co.Base}/crm/campaigns")).AsArray();
        var cmpRow = Assert.Single(campaigns)!;
        Assert.Equal(3, I(cmpRow, "leadsCount"));
        Assert.Equal(1, I(cmpRow, "openLeadsCount"));
        Assert.Equal(1, I(cmpRow, "wonCount"));
        Assert.Equal(1, I(cmpRow, "lostCount"));
        Assert.Equal(100000m, D(cmpRow, "pipelineValue"));
        Assert.Equal(60000m, D(cmpRow, "weightedPipelineValue"));
        Assert.Equal(80000m, D(cmpRow, "wonValue"));
        // ROI = (80,000 - 20,000) / 20,000 * 100 = 300%
        Assert.Equal(300m, D(cmpRow, "roiPercent"));

        // 4. Verify Pipeline Board weighted forecast, stages, conversion and lost reasons.
        var board = Ok(await co.Admin.GetAsync($"{co.Base}/crm/pipeline/board"));
        Assert.Equal(3, I(board, "totalLeads"));
        Assert.Equal(1, I(board, "openLeads"));
        Assert.Equal(1, I(board, "wonLeads"));
        Assert.Equal(1, I(board, "lostLeads"));
        Assert.Equal(100000m, D(board, "totalPipelineValue"));
        Assert.Equal(60000m, D(board, "weightedForecast"));
        Assert.Equal(80000m, D(board, "wonValue"));
        Assert.Equal(40000m, D(board, "lostValue"));
        Assert.Equal(50m, D(board, "winRatePercent"));

        var stages = board["stages"]!.AsArray();
        Assert.Equal(6, stages.Count);
        var proposalCol = stages.Single(s => S(s!, "stage") == "Proposal")!;
        Assert.Equal(1, I(proposalCol, "count"));
        Assert.Equal(60000m, D(proposalCol, "weightedForecast"));
        var proposalCard = Assert.Single(proposalCol["leads"]!.AsArray())!;
        Assert.Equal("CMP-Q2", S(proposalCard, "campaignCode"));

        var lostReason = Assert.Single(board["lostReasons"]!.AsArray())!;
        Assert.Equal("Budget frozen", S(lostReason, "reason"));
        Assert.Equal(1, I(lostReason, "count"));
        Assert.Equal(40000m, D(lostReason, "totalValue"));

        // 5. Create a real Quotation & Service Ticket for the converted customer, then verify Customer 360 aggregates them.
        Created(await co.Admin.PostAsync($"{co.Base}/quotations", new
        {
            branchId = co.HeadOffice,
            customerId,
            quoteDate = "2026-05-15",
            validUntil = "2026-06-15",
            lines = new[]
            {
                new { accountId = co.Accounts["4100"], description = "Precision Control Valve", quantity = 4m, uom = "NOS", rate = 20000m, discountPercent = 0m, gstRate = 18m }
            }
        }));
        Ok(await co.Admin.PostAsync($"{co.Base}/crm/tickets", new
        {
            customerId,
            subject = "Commissioning check",
            priority = "High",
            status = "Open",
            openedOn = "2026-05-16"
        }));

        var c360 = Ok(await co.Admin.GetAsync($"{co.Base}/crm/customers/{customerId}/360"));
        Assert.Equal("CUST-360", S(c360["customer"]!, "code"));
        Assert.Single(c360["leads"]!.AsArray());
        Assert.Equal("Q2 Industrial Expo Outreach", S(c360["leads"]!.AsArray()[0]!, "campaignName"));
        Assert.Single(c360["quotations"]!.AsArray());
        Assert.Single(c360["serviceTickets"]!.AsArray());
        Assert.Equal(0m, D(c360["financials"]!, "outstandingBalance"));

        // 6. Viewer can read CRM analytics & 360, but cannot mutate campaigns or assign leads.
        Ok(await viewer.GetAsync($"{co.Base}/crm/campaigns"));
        Ok(await viewer.GetAsync($"{co.Base}/crm/pipeline/board"));
        Ok(await viewer.GetAsync($"{co.Base}/crm/customers/{customerId}/360"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/crm/campaigns", new { name = "Blocked", startDate = "2026-05-01" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{co.Base}/crm/campaigns/{cmpId}", new { name = "Blocked", startDate = "2026-05-01" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/crm/leads/{leadProposalId}/campaign", new { campaignId = cmpId })).Status);

        // 7. Switching off CRM module blocks all CRM routes with module.disabled.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "CRM" } }));
        foreach (var path in new[] { $"{co.Base}/crm/campaigns", $"{co.Base}/crm/pipeline/board", $"{co.Base}/crm/customers/{customerId}/360" })
        {
            var r = await co.Admin.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("module.disabled", r.Code);
        }
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        Ok(await co.Admin.GetAsync($"{co.Base}/crm/campaigns"));
    }

    [PgFact]
    public async Task Project_Tasks_Risks_Summary_Permissions_And_ModuleSwitch_WorkEndToEnd()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var viewer = (await co.UserAsync("Viewer")).Api;

        // 1. Setup Cost Centre, Project, WBS Element, Milestone, and GL actuals.
        var ccId = Id(Ok(await co.Admin.PostAsync($"{co.Base}/cost-centres", new
        {
            code = "CC-EXEC",
            name = "Automation Plant Upgrade",
            isProfitCentre = true
        })));
        var custId = await co.CustomerAsync("33");

        var proj = Ok(await co.Admin.PostAsync($"{co.Base}/projects", new
        {
            code = "PRJ-EXEC",
            name = "SCADA Automation Upgrade",
            branchId = co.HeadOffice,
            customerId = custId,
            costCentreId = ccId,
            status = "Active",
            startDate = "2026-05-01",
            targetEndDate = "2026-08-31",
            contractValue = 500000m,
            budgetCost = 350000m
        }));
        var projId = Id(proj);

        var wbsReport = Ok(await co.Admin.PostAsync($"{co.Base}/projects/{projId}/wbs", new
        {
            code = "WBS-01",
            name = "PLC Engineering",
            parentId = (Guid?)null,
            budgetHours = 100m,
            budgetCost = 150000m,
            isActive = true
        }));
        var wbsId = Id(wbsReport["elements"]!.AsArray().Single()!);

        Ok(await co.Admin.PostAsync($"{co.Base}/projects/{projId}/milestones", new
        {
            title = "FAT Sign-off",
            dueDate = "2026-06-15",
            billingAmount = 100000m,
            isCompleted = true
        }));

        // Post Revenue 200,000 and Expense 120,000 to the project's Cost Centre.
        var j = Created(await co.Admin.PostAsync($"{co.Base}/journals", new
        {
            branchId = co.HeadOffice,
            journalDate = "2026-05-15",
            narration = "Project billing & direct cost",
            lines = new[]
            {
                new { accountId = co.Accounts["1121"], debit = 200000m, credit = 0m, costCentreId = (Guid?)null },
                new { accountId = co.Accounts["4100"], debit = 0m, credit = 200000m, costCentreId = (Guid?)ccId },
                new { accountId = co.Accounts["5200"], debit = 120000m, credit = 0m, costCentreId = (Guid?)ccId },
                new { accountId = co.Accounts["1121"], debit = 0m, credit = 120000m, costCentreId = (Guid?)null },
            }
        }));
        Ok(await co.Admin.PostAsync($"{co.Base}/journals/{Id(j)}/post"));

        // 2. Create tasks (with WBS link & dependency), update progress, reject self-dependency.
        var t1 = Ok(await co.Admin.PostAsync($"{co.Base}/projects/{projId}/tasks", new
        {
            code = "TSK-01",
            title = "Panel Wiring & PLC Logic",
            wbsElementId = wbsId,
            startDate = "2026-05-05",
            dueDate = "2026-05-25",
            plannedHours = 40m,
            actualHours = 20m,
            percentComplete = 50,
            priority = "High",
            status = "InProgress"
        }));
        var t1Id = Id(t1);
        Assert.Equal("WBS-01", S(t1, "wbsCode"));

        var t2 = Ok(await co.Admin.PostAsync($"{co.Base}/projects/{projId}/tasks", new
        {
            code = "TSK-02",
            title = "Site Commissioning",
            wbsElementId = wbsId,
            dependsOnTaskId = t1Id,
            startDate = "2026-05-26",
            dueDate = "2026-06-10",
            plannedHours = 20m,
            actualHours = 0m,
            percentComplete = 0,
            priority = "Critical",
            status = "Blocked"
        }));
        var t2Id = Id(t2);
        Assert.Equal("TSK-01", S(t2, "dependsOnTaskCode"));

        // Update Task 1 to Completed (100%, 38h actual).
        var t1Done = Ok(await co.Admin.PutAsync($"{co.Base}/projects/{projId}/tasks/{t1Id}", new
        {
            code = "TSK-01",
            title = "Panel Wiring & PLC Logic",
            wbsElementId = wbsId,
            startDate = "2026-05-05",
            dueDate = "2026-05-25",
            plannedHours = 40m,
            actualHours = 38m,
            percentComplete = 100,
            priority = "High",
            status = "Completed"
        }));
        Assert.Equal("Completed", S(t1Done, "status"));
        Assert.Equal(100, I(t1Done, "percentComplete"));

        // Reject self-dependency.
        var selfDep = await co.Admin.PutAsync($"{co.Base}/projects/{projId}/tasks/{t1Id}", new
        {
            code = "TSK-01",
            title = "Panel Wiring & PLC Logic",
            dependsOnTaskId = t1Id,
            plannedHours = 40m,
            actualHours = 38m,
            percentComplete = 100,
            priority = "High",
            status = "Completed"
        });
        Assert.Equal("task.self_dependency", selfDep.Code);

        // 3. Create Risks & Issues, update one.
        var r1 = Ok(await co.Admin.PostAsync($"{co.Base}/projects/{projId}/risks", new
        {
            kind = "Risk",
            title = "PLC module lead-time delay",
            severity = "High",
            likelihood = 4,
            mitigationPlan = "Order backup stock from approved distributor",
            dueDate = "2026-05-20",
            status = "Open"
        }));
        var r1Id = Id(r1);
        Assert.Equal(12, I(r1, "riskScore")); // High (3) * 4

        var r2 = Ok(await co.Admin.PostAsync($"{co.Base}/projects/{projId}/risks", new
        {
            kind = "Issue",
            title = "Site power panel shutdown permit delayed",
            severity = "Critical",
            likelihood = 5,
            status = "Escalated"
        }));
        var r2Id = Id(r2);
        Assert.Equal(20, I(r2, "riskScore")); // Critical (4) * 5

        Ok(await co.Admin.PutAsync($"{co.Base}/projects/{projId}/risks/{r1Id}", new
        {
            kind = "Risk",
            title = "PLC module lead-time delay",
            severity = "High",
            likelihood = 3,
            mitigationPlan = "Backup stock ordered",
            dueDate = "2026-05-20",
            status = "Mitigating"
        }));

        // 4. Verify Project Detail Summary returns real financials, tasks, risks, WBS, and milestones.
        var summary = Ok(await co.Admin.GetAsync($"{co.Base}/projects/{projId}/summary"));
        Assert.Equal("PRJ-EXEC", S(summary["project"]!, "code"));

        var fin = summary["financials"]!;
        Assert.Equal(500000m, D(fin, "contractValue"));
        Assert.Equal(350000m, D(fin, "budgetCost"));
        Assert.Equal(200000m, D(fin, "actualRevenue"));
        Assert.Equal(120000m, D(fin, "actualCost"));
        Assert.Equal(80000m, D(fin, "grossMargin"));
        Assert.Equal(230000m, D(fin, "budgetVariance"));
        Assert.Equal(100000m, D(fin, "completedMilestoneBilling"));

        var tStats = summary["taskStats"]!;
        Assert.Equal(2, I(tStats, "total"));
        Assert.Equal(1, I(tStats, "completed"));
        Assert.Equal(1, I(tStats, "blocked"));
        Assert.Equal(60m, D(tStats, "plannedHours"));
        Assert.Equal(38m, D(tStats, "actualHours"));
        Assert.Equal(50m, D(tStats, "overallProgressPercent"));

        var rStats = summary["riskStats"]!;
        Assert.Equal(2, I(rStats, "total"));
        Assert.Equal(1, I(rStats, "risksCount"));
        Assert.Equal(1, I(rStats, "issuesCount"));
        Assert.Equal(1, I(rStats, "mitigatingCount"));
        Assert.Equal(1, I(rStats, "escalatedCount"));
        Assert.Equal(2, I(rStats, "highOrCriticalOpenCount"));

        var wbsSummary = Assert.Single(summary["wbsElements"]!.AsArray())!;
        Assert.Equal(2, I(wbsSummary, "tasksTotal"));
        Assert.Equal(1, I(wbsSummary, "tasksCompleted"));

        // 5. Viewer can read tasks, risks, and summary, but cannot create/update/delete.
        Ok(await viewer.GetAsync($"{co.Base}/projects/{projId}/tasks"));
        Ok(await viewer.GetAsync($"{co.Base}/projects/{projId}/risks"));
        Ok(await viewer.GetAsync($"{co.Base}/projects/{projId}/summary"));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/projects/{projId}/tasks", new { title = "Blocked" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsync($"{co.Base}/projects/{projId}/tasks/{t1Id}", new { title = "Blocked" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"{co.Base}/projects/{projId}/tasks/{t2Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/projects/{projId}/risks", new { title = "Blocked" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"{co.Base}/projects/{projId}/risks/{r2Id}")).Status);

        // 6. Delete a task and risk as Admin -> 204 No Content.
        (await co.Admin.DeleteAsync($"{co.Base}/projects/{projId}/tasks/{t2Id}")).EnsureStatus(HttpStatusCode.NoContent);
        (await co.Admin.DeleteAsync($"{co.Base}/projects/{projId}/risks/{r2Id}")).EnsureStatus(HttpStatusCode.NoContent);
        var afterDelete = Ok(await co.Admin.GetAsync($"{co.Base}/projects/{projId}/summary"));
        Assert.Equal(1, I(afterDelete["taskStats"]!, "total"));
        Assert.Equal(1, I(afterDelete["riskStats"]!, "total"));

        // 7. Switching off PS module blocks all project routes with module.disabled.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "PS" } }));
        foreach (var path in new[] { $"{co.Base}/projects/{projId}/tasks", $"{co.Base}/projects/{projId}/risks", $"{co.Base}/projects/{projId}/summary" })
        {
            var r = await co.Admin.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, r.Status);
            Assert.Equal("module.disabled", r.Code);
        }
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = Array.Empty<string>() }));
        Ok(await co.Admin.GetAsync($"{co.Base}/projects/{projId}/summary"));
    }
}
