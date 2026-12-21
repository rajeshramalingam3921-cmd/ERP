using System.Net;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

/// <summary>Sales enquiries (5.2), quality complaints (8.9) and maintenance requests (9.2).</summary>
[Collection("api")]
public class Phase2DocumentTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string S(JsonNode n, string p) => n[p]!.GetValue<string>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }
    private static JsonNode Created(ApiResult r) { r.EnsureStatus(HttpStatusCode.Created); return r.Body!; }
    private static Dictionary<string, string> Key(string k) => new() { ["Idempotency-Key"] = k };

    [PgFact]
    public async Task Enquiry_is_quoted_once_and_closing_needs_a_reason()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var sales = (await co.UserAsync("Sales")).Api;
        var nos = Id(Ok(await co.Admin.GetAsync($"{co.Base}/units")).AsArray().Single(u => S(u!, "code") == "NOS")!);
        var item = Id(Created(await co.Admin.PostAsync($"{co.Base}/items", new
        {
            code = "PUMP", name = "Pump", unitId = nos, type = "Stock", hsnCode = "8413", gstRate = 18m, salesRate = 500m, incomeAccountId = co.Accounts["4100"],
        })));
        var e = $"{co.Base}/sales-enquiries";

        // A prospect not yet a customer; the item line takes its unit from the item.
        var body = new
        {
            branchId = co.HeadOffice, enquiryDate = "2026-06-01", prospectName = "New Prospect Ltd", contactName = "Buyer", source = "email", subject = "Pumps for plant 2",
            requiredBy = "2026-06-15", lines = new object[] { new { itemId = item, quantity = 4m, targetRate = 450m }, new { description = "Installation", quantity = 1m, uom = "JOB" } },
        };
        var first = await sales.PostAsync(e, body, Key("enq-1"));
        var enq = Created(first);
        Assert.StartsWith("ENQ", S(enq, "number"));
        Assert.Equal("Email", S(enq, "source"));
        Assert.Equal("NOS", S(enq["lines"]![0]!, "uom"));
        Assert.Equal(Id(enq), Id(Ok(await sales.PostAsync(e, body, Key("enq-1")))));   // replay: same enquiry

        Assert.Equal("enquiry.party", (await sales.PostAsync(e, new { branchId = co.HeadOffice, enquiryDate = "2026-06-01", subject = "x", lines = new[] { new { description = "a", quantity = 1m } } })).Code);
        Assert.Equal("validation", (await sales.PostAsync($"{e}/{Id(enq)}/lost", new { reason = " " })).Code);

        // Quoting: the quotation goes to a real customer; the enquiry links to it; repeating returns the same quotation.
        var customer = await co.CustomerAsync();
        var quote = new
        {
            branchId = co.HeadOffice, customerId = customer, quoteDate = "2026-06-02",
            lines = new object[] { new { itemId = item, quantity = 4m, rate = 480m, discountPercent = 0m, gstRate = 18m } },
        };
        var r1 = Ok(await sales.PostAsync($"{e}/{Id(enq)}/quotation", quote));
        Assert.Equal("Quoted", S(r1["enquiry"]!, "status"));
        Assert.Equal(customer, r1["enquiry"]!["customerId"]!.GetValue<Guid>());
        Assert.Equal(S(r1["quotation"]!, "number"), S(r1["enquiry"]!, "quotationNumber"));
        var r2 = Ok(await sales.PostAsync($"{e}/{Id(enq)}/quotation", quote));
        Assert.Equal(Id(r1["quotation"]!), Id(r2["quotation"]!));
        Assert.Single(Ok(await sales.GetAsync($"{co.Base}/quotations"))["items"]!.AsArray());
        Assert.Equal("enquiry.closed", (await sales.PostAsync($"{e}/{Id(enq)}/lost", new { reason = "Price" })).Code);
        Assert.Equal("enquiry.closed", (await sales.PutAsync($"{e}/{Id(enq)}", body)).Code);

        // A second enquiry closed as lost.
        var lost = Created(await sales.PostAsync(e, new { branchId = co.HeadOffice, enquiryDate = "2026-06-03", customerId = customer, subject = "Spares",
            lines = new[] { new { description = "Seal kit", quantity = 2m } } }));
        Assert.Equal("Lost", S(Ok(await sales.PostAsync($"{e}/{Id(lost)}/lost", new { reason = "Went with competitor" })), "status"));
        var list = Ok(await sales.GetAsync(e));
        Assert.Equal(1, list["summary"]!["quoted"]!.GetValue<int>());
        Assert.Equal(1, list["summary"]!["lost"]!.GetValue<int>());
        Assert.Equal(2, list["rows"]!.AsArray().Count);

        // Only sales may see or create enquiries.
        var maint = (await co.UserAsync("Maintenance")).Api;
        Assert.Equal(HttpStatusCode.Forbidden, (await maint.GetAsync(e)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Viewer")).Api.PostAsync(e, body)).Status);
    }

    [PgFact]
    public async Task Complaint_moves_through_investigation_raises_one_ncr_and_resolves()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var qa = (await co.UserAsync("Quality")).Api;
        var c = $"{co.Base}/quality/complaints";
        var customer = await co.CustomerAsync();
        Assert.Contains(Ok(await qa.GetAsync($"{c}/parties"))["customers"]!.AsArray(), x => Id(x!) == customer);
        var cmp = Created(await qa.PostAsync(c, new
        {
            branchId = co.HeadOffice, party = "Customer", customerId = customer, reference = "INV-12", receivedDate = "2026-06-01",
            title = "Cracked housings", description = "3 of 50 cracked", severity = "Major", quantityAffected = 3m,
        }, Key("cmp-1")));
        Assert.StartsWith("CMP", S(cmp, "number"));
        Assert.Equal("Open", S(cmp, "status"));
        Assert.Equal("complaint.party", (await qa.PostAsync(c, new { branchId = co.HeadOffice, party = "Supplier", receivedDate = "2026-06-01", title = "x", severity = "Minor" })).Code);

        Assert.Equal("complaint.root_cause", (await qa.PostAsync($"{c}/{Id(cmp)}/resolve", new { resolution = "Replaced", resolvedDate = "2026-06-05" })).Code);
        Assert.Equal("Investigating", S(Ok(await qa.PostAsync($"{c}/{Id(cmp)}/investigate", new { rootCause = "Mould temperature too low" })), "status"));

        var withNcr = Ok(await qa.PostAsync($"{c}/{Id(cmp)}/ncr"));
        Assert.StartsWith("NCR", S(withNcr, "ncrNumber"));
        Assert.Equal(S(withNcr, "ncrNumber"), S(Ok(await qa.PostAsync($"{c}/{Id(cmp)}/ncr")), "ncrNumber"));   // repeat: same NCR
        var ncrs = Ok(await qa.GetAsync($"{co.Base}/quality/ncrs"));
        Assert.Single(ncrs.AsArray());

        var done = Ok(await qa.PostAsync($"{c}/{Id(cmp)}/resolve", new { resolution = "Replaced 3 housings; mould heater fixed", resolvedDate = "2026-06-05" }));
        Assert.Equal("Resolved", S(done, "status"));
        Assert.Equal(4, done["daysOpen"]!.GetValue<int>());
        Assert.Equal("complaint.closed", (await qa.PostAsync($"{c}/{Id(cmp)}/cancel", new { reason = "x" })).Code);

        var list = Ok(await qa.GetAsync($"{c}?from=2026-06-01&to=2026-06-30"));
        Assert.Equal(1, list["summary"]!["resolvedInRange"]!.GetValue<int>());
        Assert.Equal(4m, list["summary"]!["averageDaysToResolve"]!.GetValue<decimal>());

        // Viewing needs quality.view; changing needs quality.manage.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await co.UserAsync("Sales")).Api.GetAsync(c)).Status);
        var prod = (await co.UserAsync("Production")).Api;   // quality.view only
        Ok(await prod.GetAsync(c));
        Assert.Equal(HttpStatusCode.Forbidden, (await prod.PostAsync($"{c}/{Id(cmp)}/investigate", new { rootCause = "x" })).Status);

        // Switching Quality off closes the routes.
        Ok(await co.Admin.PutAsync($"{co.Base}/modules", new { disabled = new[] { "QM" } }));
        Assert.NotEqual(HttpStatusCode.OK, (await qa.GetAsync(c)).Status);
    }

    [PgFact]
    public async Task Anyone_can_request_maintenance_and_approval_opens_one_work_order()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var mnt = (await co.UserAsync("Maintenance")).Api;
        var operatorApi = (await co.UserAsync("HR")).Api;     // no maintenance permissions: a plain requester
        var viewer = (await co.UserAsync("Sales")).Api;
        var p = $"{co.Base}/maintenance";
        var press = Id(Ok(await mnt.PostAsync($"{p}/equipment", new { code = "PRESS", name = "Power press", branchId = co.HeadOffice, criticality = "High" })));

        Assert.Contains(Ok(await viewer.GetAsync($"{p}/requests/equipment")).AsArray(), x => S(x!, "code") == "PRESS");
        var stopped = Created(await viewer.PostAsync($"{p}/requests", new { equipmentId = press, problem = "Ram stuck", priority = "High",
            stoppedAt = DateTimeOffset.UtcNow.AddHours(-1) }, Key("mrq-1")));
        Assert.StartsWith("MRQ", S(stopped, "number"));
        Assert.True(stopped["canCancel"]!.GetValue<bool>());
        var noise = Created(await operatorApi.PostAsync($"{p}/requests", new { equipmentId = press, problem = "Noise from gearbox", priority = "Normal" }));
        var dup = Created(await operatorApi.PostAsync($"{p}/requests", new { equipmentId = press, problem = "Duplicate", priority = "Low" }));

        // Requesters see only their own; maintenance sees all.
        var mine = Ok(await viewer.GetAsync($"{p}/requests"));
        Assert.False(mine["allRequests"]!.GetValue<bool>());
        Assert.Single(mine["rows"]!.AsArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{p}/requests?view=all")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{p}/requests/{Id(noise)}")).Status);
        var all = Ok(await mnt.GetAsync($"{p}/requests"));
        Assert.Equal(3, all["summary"]!["waiting"]!.GetValue<int>());
        Assert.Equal(1, all["summary"]!["stopped"]!.GetValue<int>());

        // Only the requester withdraws; only maintenance.manage decides.
        Assert.Equal(HttpStatusCode.Forbidden, (await mnt.PostAsync($"{p}/requests/{Id(dup)}/cancel")).Status);
        Assert.Equal("Cancelled", S(Ok(await operatorApi.PostAsync($"{p}/requests/{Id(dup)}/cancel")), "status"));
        Assert.Equal(HttpStatusCode.Forbidden, (await operatorApi.PostAsync($"{p}/requests/{Id(noise)}/approve", new { })).Status);

        var approved = Ok(await mnt.PostAsync($"{p}/requests/{Id(stopped)}/approve", new { assignedTo = "Fitter A" }));
        Assert.Equal("Approved", S(approved, "status"));
        var again = Ok(await mnt.PostAsync($"{p}/requests/{Id(stopped)}/approve", new { }));
        Assert.Equal(S(approved, "workOrderNumber"), S(again, "workOrderNumber"));
        var wo = Ok(await mnt.GetAsync($"{p}/work-orders/{approved["workOrderId"]!.GetValue<Guid>()}"));
        Assert.Equal("Breakdown", S(wo, "type"));
        Assert.Equal("Fitter A", S(wo, "assignedTo"));
        Assert.Equal("request.decided", (await viewer.PostAsync($"{p}/requests/{Id(stopped)}/cancel")).Code);

        Assert.Equal("validation", (await mnt.PostAsync($"{p}/requests/{Id(noise)}/reject", new { reason = "" })).Code);
        var rejected = Ok(await mnt.PostAsync($"{p}/requests/{Id(noise)}/reject", new { reason = "Normal for this model" }));
        Assert.Equal("Rejected", S(rejected, "status"));
        Assert.Equal("request.decided", (await mnt.PostAsync($"{p}/requests/{Id(noise)}/approve", new { })).Code);

        // The requester sees the decision on their own request.
        var seen = Ok(await operatorApi.GetAsync($"{p}/requests/{Id(noise)}"));
        Assert.Equal("Normal for this model", S(seen, "decisionNote"));
        Assert.Equal(1, Ok(await mnt.GetAsync($"{p}/work-orders"))["total"]!.GetValue<int>());   // one work order, from the approved request
    }
}
