using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class HrEnterpriseTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();

    [PgFact]
    public async Task Recruitment_lifecycle_creates_approves_interviews_and_converts_candidate_to_employee()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (hrMaker, _) = await co.UserAsync("HR");
        var (hrApprover, _) = await co.UserAsync("HR");
        var (viewer, _) = await co.UserAsync("Viewer");

        var dept = Id((await co.Admin.PostAsync($"{co.Base}/departments", new { code = "ENG", name = "Engineering" })).Body!);
        var desig = Id((await co.Admin.PostAsync($"{co.Base}/designations", new { code = "SWE", name = "Software Engineer" })).Body!);

        // Viewer cannot read or write recruitment endpoints.
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/recruitment/requisitions")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/recruitment/requisitions", new
        {
            branchId = co.HeadOffice,
            code = "REQ-NOPE",
            title = "Blocked",
            openings = 1,
        })).Status);

        // 1. Create requisition in Draft.
        var created = await hrMaker.PostAsync($"{co.Base}/recruitment/requisitions", new
        {
            branchId = co.HeadOffice,
            code = "REQ-ENG-01",
            title = "Senior Backend Engineer",
            departmentId = dept,
            designationId = desig,
            openings = 2,
            employmentType = "Permanent",
            budgetCtcMin = 1500000m,
            budgetCtcMax = 2200000m,
            targetJoinDate = "2026-06-01",
            justification = "Platform scaling",
            jobDescription = ".NET and PostgreSQL backend services",
        });
        created.EnsureStatus(HttpStatusCode.Created);
        var reqId = Id(created.Body!);
        Assert.Equal("Draft", S(created.Body!, "status"));
        Assert.Equal("REQ-ENG-01", S(created.Body!, "code"));

        // Adding candidate before approval is refused.
        var earlyCand = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates", new
        {
            requisitionId = reqId,
            candidateName = "Priya Nair",
            email = "priya.nair@example.test",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, earlyCand.Status);
        Assert.Equal("recruitment.requisition_not_open", earlyCand.Code);

        // 2. Submit requisition.
        var submitted = await hrMaker.PostAsync($"{co.Base}/recruitment/requisitions/{reqId}/submit");
        submitted.EnsureOk();
        Assert.Equal("Submitted", S(submitted.Body!, "status"));

        // 3. Maker-checker: creator cannot approve own requisition when requireApproval is true.
        var selfApprove = await hrMaker.PostAsync($"{co.Base}/recruitment/requisitions/{reqId}/approve");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, selfApprove.Status);
        Assert.Equal("recruitment.self_approval", selfApprove.Code);

        // 4. Independent approver approves requisition.
        var approved = await hrApprover.PostAsync($"{co.Base}/recruitment/requisitions/{reqId}/approve");
        approved.EnsureOk();
        Assert.Equal("Approved", S(approved.Body!, "status"));

        // 5. Add candidate -> transitions requisition to Open.
        var candRes = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates", new
        {
            requisitionId = reqId,
            candidateName = "Priya Nair",
            email = "priya.nair@example.test",
            phone = "9876543210",
            source = "Referral",
            experienceYears = 5.5m,
            expectedCtc = 1850000m,
            notes = "Strong systems design background",
        });
        candRes.EnsureStatus(HttpStatusCode.Created);
        var candId = Id(candRes.Body!);
        Assert.Equal("Applied", S(candRes.Body!, "stage"));

        var reqDetail = await hrMaker.GetAsync($"{co.Base}/recruitment/requisitions/{reqId}");
        reqDetail.EnsureOk();
        Assert.Equal("Open", S(reqDetail.Body!["requisition"]!, "status"));
        Assert.Equal(1, reqDetail.Body!["requisition"]!["candidateCount"]!.GetValue<int>());

        // 6. Progress through Screening -> Interview -> Offer.
        var screened = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates/{candId}/stage", new
        {
            stage = "Screening",
            notes = "Resume shortlisted",
        });
        screened.EnsureOk();
        Assert.Equal("Screening", S(screened.Body!, "stage"));

        var interviewed = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates/{candId}/stage", new
        {
            stage = "Interview",
            interviewAt = "2026-05-10T10:00:00Z",
            interviewerName = "Arjun Menon",
            interviewRating = 5,
            interviewFeedback = "Excellent architecture and SQL depth",
        });
        interviewed.EnsureOk();
        Assert.Equal("Interview", S(interviewed.Body!, "stage"));
        Assert.Equal(5, interviewed.Body!["interviewRating"]!.GetValue<int>());

        var offered = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates/{candId}/stage", new
        {
            stage = "Offer",
            offeredCtc = 1900000m,
            offeredJoinDate = "2026-06-01",
        });
        offered.EnsureOk();
        Assert.Equal("Offer", S(offered.Body!, "stage"));
        Assert.Equal(1900000m, D(offered.Body!, "offeredCtc"));

        // 7. Convert offered candidate to an Employee record.
        var converted = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates/{candId}/convert", new
        {
            employeeCode = "EMP-HIRE-01",
            workEmail = "priya.nair@company.test",
        });
        converted.EnsureOk();
        var employeeId = converted.Body!["employeeId"]!.GetValue<Guid>();
        Assert.Equal("EMP-HIRE-01", S(converted.Body!, "employeeCode"));
        Assert.Equal("Hired", S(converted.Body!["candidate"]!, "stage"));
        Assert.Equal(employeeId, converted.Body!["candidate"]!["convertedEmployeeId"]!.GetValue<Guid>());

        // Duplicate conversion is blocked.
        var dupConvert = await hrMaker.PostAsync($"{co.Base}/recruitment/candidates/{candId}/convert", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, dupConvert.Status);
        Assert.Equal("recruitment.already_converted", dupConvert.Code);

        // Employee exists in /employees and has a Joined employment history record.
        var emps = await hrMaker.GetAsync($"{co.Base}/employees?search=EMP-HIRE-01");
        emps.EnsureOk();
        var emp = Assert.Single(emps.Body!["items"]!.AsArray())!;
        Assert.Equal(employeeId, Id(emp));
        Assert.Equal("Priya Nair", S(emp, "name"));
        Assert.Equal("Engineering", S(emp, "departmentName"));
        Assert.Equal("Software Engineer", S(emp, "designationName"));
        Assert.Equal("2026-06-01", S(emp, "dateOfJoining"));

        var hist = await hrMaker.GetAsync($"{co.Base}/employees/{employeeId}/history");
        hist.EnsureOk();
        Assert.Equal("Joined", S(Assert.Single(hist.Body!.AsArray())!, "type"));

        // 8. Close requisition.
        var closed = await hrMaker.PostAsync($"{co.Base}/recruitment/requisitions/{reqId}/close");
        closed.EnsureOk();
        Assert.Equal("Closed", S(closed.Body!, "status"));
    }

    [PgFact]
    public async Task Performance_cycle_and_review_computes_weighted_ratings_and_completes()
    {
        var co = await fx.NewCompanyAsync();
        var (hr, _) = await co.UserAsync("HR");

        var mgrId = Id((await hr.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice,
            code = "MGR01",
            name = "Kavya Rao",
            employmentType = "Permanent",
            dateOfJoining = "2026-04-01",
            workEmail = "kavya@work.test",
        })).Body!);

        var empId = Id((await hr.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice,
            code = "EMP01",
            name = "Rohan Kulkarni",
            managerId = mgrId,
            employmentType = "Permanent",
            dateOfJoining = "2026-04-01",
            workEmail = "rohan@work.test",
        })).Body!);

        // 1. Create and activate performance cycle.
        var cycleRes = await hr.PostAsync($"{co.Base}/performance/cycles", new
        {
            code = "FY26-27",
            name = "FY 2026-27 Annual Appraisal",
            periodStart = "2026-04-01",
            periodEnd = "2027-03-31",
            notes = "Company-wide annual KPI cycle",
        });
        cycleRes.EnsureStatus(HttpStatusCode.Created);
        var cycleId = Id(cycleRes.Body!);
        Assert.Equal("Draft", S(cycleRes.Body!, "status"));

        var activeCycle = await hr.PostAsync($"{co.Base}/performance/cycles/{cycleId}/activate");
        activeCycle.EnsureOk();
        Assert.Equal("Active", S(activeCycle.Body!, "status"));

        // 2. Create review with weighted KPI goals.
        var reviewRes = await hr.PostAsync($"{co.Base}/performance/reviews", new
        {
            cycleId,
            employeeId = empId,
            goals = new[]
            {
                new { title = "On-time sprint delivery", metric = ">= 95% commitments met", weightPercent = 60m },
                new { title = "Production defect reduction", metric = "< 2 P1 incidents", weightPercent = 40m },
            },
        });
        reviewRes.EnsureStatus(HttpStatusCode.Created);
        var reviewId = Id(reviewRes.Body!);
        Assert.Equal("GoalSetting", S(reviewRes.Body!, "status"));
        Assert.Equal("Kavya Rao", S(reviewRes.Body!, "reviewerName"));
        var goals = reviewRes.Body!["goals"]!.AsArray();
        Assert.Equal(2, goals.Count);
        var goal1Id = Id(goals.Single(g => S(g!, "title") == "On-time sprint delivery")!);
        var goal2Id = Id(goals.Single(g => S(g!, "title") == "Production defect reduction")!);

        // Open self-review.
        var opened = await hr.PostAsync($"{co.Base}/performance/reviews/{reviewId}/open-self-review");
        opened.EnsureOk();
        Assert.Equal("SelfReview", S(opened.Body!, "status"));

        // 3. Submit self-assessment: 60% * 4.0 + 40% * 5.0 = 4.40.
        var selfRes = await hr.PostAsync($"{co.Base}/performance/reviews/{reviewId}/self-assessment", new
        {
            selfComments = "Delivered all milestones with zero P1 outages.",
            goalScores = new[]
            {
                new { goalId = goal1Id, score = 4.0m, comments = "Consistent velocity" },
                new { goalId = goal2Id, score = 5.0m, comments = "Zero P1 incidents" },
            },
        });
        selfRes.EnsureOk();
        Assert.Equal("ManagerReview", S(selfRes.Body!, "status"));
        Assert.Equal(4.40m, D(selfRes.Body!, "selfRating"));

        // 4. Submit manager review: 60% * 4.5 + 40% * 4.0 = 4.30.
        var mgrRes = await hr.PostAsync($"{co.Base}/performance/reviews/{reviewId}/manager-review", new
        {
            managerComments = "Strong technical ownership across releases.",
            developmentPlan = "Lead architecture reviews in Q2.",
            goalScores = new[]
            {
                new { goalId = goal1Id, score = 4.5m },
                new { goalId = goal2Id, score = 4.0m },
            },
        });
        mgrRes.EnsureOk();
        Assert.Equal("Completed", S(mgrRes.Body!, "status"));
        Assert.Equal(4.30m, D(mgrRes.Body!, "managerRating"));
        Assert.Equal(4.30m, D(mgrRes.Body!, "finalRating"));
        Assert.NotNull(mgrRes.Body!["completedAt"]);

        // Cycle summary reflects completed review and average rating.
        var cycles = (await hr.GetAsync($"{co.Base}/performance/cycles")).Body!.AsArray();
        var cyc = Assert.Single(cycles)!;
        Assert.Equal(1, cyc["reviewCount"]!.GetValue<int>());
        Assert.Equal(1, cyc["completedCount"]!.GetValue<int>());
        Assert.Equal(4.30m, D(cyc, "averageFinalRating"));

        // 5. Close cycle and verify no further reviews can be created in it.
        var closedCycle = await hr.PostAsync($"{co.Base}/performance/cycles/{cycleId}/close");
        closedCycle.EnsureOk();
        Assert.Equal("Closed", S(closedCycle.Body!, "status"));

        var blockedReview = await hr.PostAsync($"{co.Base}/performance/reviews", new
        {
            cycleId,
            employeeId = mgrId,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedReview.Status);
        Assert.Equal("performance.cycle_closed", blockedReview.Code);
    }

    [PgFact]
    public async Task Ess_enforces_user_isolation_and_blocks_unlinked_viewer_writes()
    {
        var co = await fx.NewCompanyAsync();
        var (hr, _) = await co.UserAsync("HR");
        var (viewerUnlinked, _) = await co.UserAsync("Viewer");
        var (empUser1, user1Id) = await co.UserAsync("Viewer");
        var (empUser2, user2Id) = await co.UserAsync("Viewer");

        var dept = Id((await co.Admin.PostAsync($"{co.Base}/departments", new { code = "FIN", name = "Finance" })).Body!);
        var desig = Id((await co.Admin.PostAsync($"{co.Base}/designations", new { code = "ANL", name = "Analyst" })).Body!);

        var emp1Id = Id((await hr.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice,
            code = "ESS01",
            name = "Meera Iyer",
            departmentId = dept,
            designationId = desig,
            employmentType = "Permanent",
            dateOfJoining = "2026-04-01",
            workEmail = "meera@work.test",
        })).Body!);

        var emp2Id = Id((await hr.PostAsync($"{co.Base}/employees", new
        {
            branchId = co.HeadOffice,
            code = "ESS02",
            name = "Vikram Joshi",
            departmentId = dept,
            designationId = desig,
            employmentType = "Permanent",
            dateOfJoining = "2026-04-01",
            workEmail = "vikram@work.test",
        })).Body!);

        // Link empUser1 -> emp1 and empUser2 -> emp2. Leave viewerUnlinked unlinked.
        (await hr.PutAsync($"{co.Base}/ess/employees/{emp1Id}/link-user", new { userId = user1Id })).EnsureOk();
        (await hr.PutAsync($"{co.Base}/ess/employees/{emp2Id}/link-user", new { userId = user2Id })).EnsureOk();

        // Prepare leave type + credit and a performance review for emp1.
        var leaveTypeId = Id((await hr.PostAsync($"{co.Base}/leave-types", new
        {
            code = "CL",
            name = "Casual Leave",
            isPaid = true,
            allowHalfDay = true,
            countNonWorkingDays = false,
            allowNegativeBalance = false,
            isActive = true,
        })).Body!);

        (await hr.PostAsync($"{co.Base}/leave-credits", new
        {
            employeeId = emp1Id,
            leaveTypeId,
            date = "2026-04-01",
            kind = "Allocation",
            days = 10m,
            notes = "Annual grant",
        })).EnsureOk();

        (await hr.PostAsync($"{co.Base}/attendance", new
        {
            marks = new[] { new { employeeId = emp1Id, date = "2026-04-02", status = "Present", notes = "On time" } },
        })).EnsureOk();

        var cycleId = Id((await hr.PostAsync($"{co.Base}/performance/cycles", new
        {
            code = "ESS-CYC",
            name = "ESS Review Cycle",
            periodStart = "2026-04-01",
            periodEnd = "2026-09-30",
        })).Body!);
        (await hr.PostAsync($"{co.Base}/performance/cycles/{cycleId}/activate")).EnsureOk();
        var emp1ReviewId = Id((await hr.PostAsync($"{co.Base}/performance/reviews", new
        {
            cycleId,
            employeeId = emp1Id,
            goals = new[] { new { title = "Close monthly books on time", weightPercent = 100m } },
        })).Body!);

        // 1. Unlinked Viewer: profile returns linked = false; all ESS writes return 422 ess.not_linked (never 2xx/5xx).
        var unlinkedProfile = await viewerUnlinked.GetAsync($"{co.Base}/ess/profile");
        unlinkedProfile.EnsureOk();
        Assert.False(unlinkedProfile.Body!["linked"]!.GetValue<bool>());
        Assert.Null(unlinkedProfile.Body!["employee"]);

        var unlinkedLeaveWrite = await viewerUnlinked.PostAsync($"{co.Base}/ess/leave", new
        {
            leaveTypeId,
            fromDate = "2026-04-06",
            toDate = "2026-04-07",
            reason = "Should fail",
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unlinkedLeaveWrite.Status);
        Assert.Equal("ess.not_linked", unlinkedLeaveWrite.Code);

        var unlinkedReimbWrite = await viewerUnlinked.PostAsync($"{co.Base}/ess/reimbursements", new
        {
            claimDate = "2026-04-10",
            description = "Client travel",
            amount = 1200m,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unlinkedReimbWrite.Status);
        Assert.Equal("ess.not_linked", unlinkedReimbWrite.Code);

        // 2. Linked empUser1 can view own profile, attendance, and submit own leave, reimbursement, and self-assessment.
        var p1 = await empUser1.GetAsync($"{co.Base}/ess/profile");
        p1.EnsureOk();
        Assert.True(p1.Body!["linked"]!.GetValue<bool>());
        Assert.Equal("ESS01", S(p1.Body!["employee"]!, "code"));
        Assert.Equal("Finance", S(p1.Body!["employee"]!, "departmentName"));
        Assert.Equal("Analyst", S(p1.Body!["employee"]!, "designationName"));

        var att1 = await empUser1.GetAsync($"{co.Base}/ess/attendance?month=2026-04-01");
        att1.EnsureOk();
        Assert.Equal(1, att1.Body!["presentCount"]!.GetValue<int>());

        var leaveApply = await empUser1.PostAsync($"{co.Base}/ess/leave", new
        {
            leaveTypeId,
            fromDate = "2026-04-06",
            toDate = "2026-04-07",
            reason = "Family event",
        });
        leaveApply.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Pending", S(leaveApply.Body!, "status"));
        Assert.Equal(2m, D(leaveApply.Body!, "days"));

        var reimbSubmit = await empUser1.PostAsync($"{co.Base}/ess/reimbursements", new
        {
            claimDate = "2026-04-10",
            description = "Client site cab fare",
            amount = 850.50m,
        });
        reimbSubmit.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal("Pending", S(reimbSubmit.Body!, "status"));
        Assert.Equal(850.50m, D(reimbSubmit.Body!, "amount"));

        var reviews1 = await empUser1.GetAsync($"{co.Base}/ess/reviews");
        reviews1.EnsureOk();
        var rev1 = Assert.Single(reviews1.Body!.AsArray())!;
        Assert.Equal(emp1ReviewId, Id(rev1));

        // 3. Isolation: empUser2 cannot see emp1's leave, reimbursements, attendance, or reviews, nor submit on emp1's review.
        var p2 = await empUser2.GetAsync($"{co.Base}/ess/profile");
        p2.EnsureOk();
        Assert.Equal("ESS02", S(p2.Body!["employee"]!, "code"));

        var leave2 = await empUser2.GetAsync($"{co.Base}/ess/leave");
        leave2.EnsureOk();
        Assert.Empty(leave2.Body!["applications"]!.AsArray());

        var reimb2 = await empUser2.GetAsync($"{co.Base}/ess/reimbursements");
        reimb2.EnsureOk();
        Assert.Empty(reimb2.Body!["claims"]!.AsArray());

        var att2 = await empUser2.GetAsync($"{co.Base}/ess/attendance?month=2026-04-01");
        att2.EnsureOk();
        Assert.Empty(att2.Body!["entries"]!.AsArray());

        var reviews2 = await empUser2.GetAsync($"{co.Base}/ess/reviews");
        reviews2.EnsureOk();
        Assert.Empty(reviews2.Body!.AsArray());

        var crossSelf = await empUser2.PostAsync($"{co.Base}/ess/reviews/{emp1ReviewId}/self-assessment", new
        {
            selfRating = 5m,
            selfComments = "Cross-employee attempt",
        });
        Assert.Equal(HttpStatusCode.NotFound, crossSelf.Status);

        // empUser1 submits own self-assessment successfully.
        var ownSelf = await empUser1.PostAsync($"{co.Base}/ess/reviews/{emp1ReviewId}/self-assessment", new
        {
            selfRating = 4.5m,
            selfComments = "Closed every month ahead of SLA",
        });
        ownSelf.EnsureOk();
        Assert.Equal("ManagerReview", S(ownSelf.Body!, "status"));
        Assert.Equal(4.5m, D(ownSelf.Body!, "selfRating"));
    }
}
