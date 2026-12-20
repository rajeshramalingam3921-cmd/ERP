using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class DocumentManagementTests(ApiFixture fx)
{
    private static readonly byte[] PdfV1 = Encoding.ASCII.GetBytes("%PDF-1.4\n% V1 Engineering Drawing\n1 0 obj << /Type /Catalog >> endobj\n%%EOF\n");
    private static readonly byte[] PdfV2 = Encoding.ASCII.GetBytes("%PDF-1.4\n% V2 Updated Engineering Drawing\n1 0 obj << /Type /Catalog /Rev 2 >> endobj\n%%EOF\n");
    private static readonly byte[] StepCad = Encoding.ASCII.GetBytes("ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION(('Gearbox Housing'),'2;1');\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;\n");

    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes);
    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [PgFact]
    public async Task Upload_submit_maker_checker_approve_publish_and_download_logs_audit()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (eng1, eng1Id) = await co.UserAsync("Engineering");
        var (eng2, eng2Id) = await co.UserAsync("Engineering");

        var create = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "Gearbox Housing CAD Drawing",
            category = "Engineering",
            tags = "cad,gearbox,iso",
            description = "Primary housing dimensional drawing",
            linkedEntityType = "item",
            linkedEntityId = Guid.NewGuid(),
            accessScope = "Company",
            fileName = "..\\..\\housing-rev1.pdf",
            contentBase64 = B64(PdfV1),
            revisionNotes = "Initial release candidate",
        });
        create.EnsureStatus(HttpStatusCode.Created);
        var doc = create.Body!;
        var docId = Id(doc);
        Assert.Equal("DRW-0001", doc["docNumber"]!.GetValue<string>());
        Assert.Equal("Draft", doc["status"]!.GetValue<string>());
        Assert.Equal(1, doc["currentVersionNo"]!.GetValue<int>());
        Assert.Equal("housing-rev1.pdf", doc["versions"]!.AsArray()[0]!["fileName"]!.GetValue<string>());
        Assert.Equal(Sha256Hex(PdfV1), doc["versions"]!.AsArray()[0]!["sha256"]!.GetValue<string>());

        // Submit for review
        var submitted = await eng1.PostAsync($"{co.Base}/documents/{docId}/submit");
        submitted.EnsureOk();
        Assert.Equal("InReview", submitted.Body!["status"]!.GetValue<string>());

        // Maker-checker prevents uploader (eng1) from approving their own document
        var selfApprove = await eng1.PostAsync($"{co.Base}/documents/{docId}/approve", new { notes = "Self approve" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, selfApprove.Status);
        Assert.Equal("document.self_approval", selfApprove.Code);

        // Second approver (eng2) approves & publishes
        var approved = await eng2.PostAsync($"{co.Base}/documents/{docId}/approve", new { notes = "Verified tolerances" });
        approved.EnsureOk();
        Assert.Equal("Published", approved.Body!["status"]!.GetValue<string>());
        Assert.Equal(eng2Id, approved.Body!["approvedBy"]!.GetValue<Guid>());
        Assert.Equal("Published", approved.Body!["versions"]!.AsArray()[0]!["status"]!.GetValue<string>());

        // Download succeeds with exact binary, nosniff header, and logs "Downloaded" audit event
        var dl = await eng2.GetAsync($"{co.Base}/documents/{docId}/versions/1/download");
        dl.EnsureOk();
        Assert.Equal("application/pdf", dl.Raw.Content.Headers.ContentType!.MediaType);
        Assert.True(dl.Raw.Headers.TryGetValues("X-Content-Type-Options", out var nosniff) && nosniff.Contains("nosniff"));
        Assert.Equal(PdfV1, await dl.Raw.Content.ReadAsByteArrayAsync());

        var detail = await eng1.GetAsync($"{co.Base}/documents/{docId}");
        detail.EnsureOk();
        var actions = detail.Body!["auditEvents"]!.AsArray().Select(e => e!["action"]!.GetValue<string>()).ToList();
        Assert.Contains("Uploaded", actions);
        Assert.Contains("SubmittedForReview", actions);
        Assert.Contains("Approved", actions);
        Assert.Contains("Downloaded", actions);
        Assert.Equal(eng1Id, detail.Body!["createdBy"]!.GetValue<Guid>());
    }

    [PgFact]
    public async Task Checkout_lock_versioning_superseding_and_restore_work()
    {
        var co = await fx.NewCompanyAsync(requireApproval: true);
        var (eng1, eng1Id) = await co.UserAsync("Engineering");
        var (eng2, _) = await co.UserAsync("Engineering");

        // Create & publish v1
        var created = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "Assembly Specification",
            category = "Engineering",
            fileName = "assembly-v1.pdf",
            contentBase64 = B64(PdfV1),
        });
        created.EnsureStatus(HttpStatusCode.Created);
        var docId = Id(created.Body!);

        (await eng1.PostAsync($"{co.Base}/documents/{docId}/submit")).EnsureOk();
        (await eng2.PostAsync($"{co.Base}/documents/{docId}/approve")).EnsureOk();

        // eng1 checks out document
        var coRes = await eng1.PostAsync($"{co.Base}/documents/{docId}/checkout");
        coRes.EnsureOk();
        Assert.Equal(eng1Id, coRes.Body!["checkedOutBy"]!.GetValue<Guid>());

        // eng2 is blocked from checking out or uploading v2 while checked out by eng1
        var blockedCheckout = await eng2.PostAsync($"{co.Base}/documents/{docId}/checkout");
        Assert.Equal(HttpStatusCode.Conflict, blockedCheckout.Status);
        Assert.Equal("document.checked_out", blockedCheckout.Code);

        var blockedV2 = await eng2.PostAsync($"{co.Base}/documents/{docId}/versions", new
        {
            fileName = "assembly-v2.pdf",
            contentBase64 = B64(PdfV2),
            revisionNotes = "Unauthorized revision",
        });
        Assert.Equal(HttpStatusCode.Conflict, blockedV2.Status);
        Assert.Equal("document.checked_out", blockedV2.Code);

        // Owner (eng1) uploads v2 (clears checkout lock, transitions status to Draft)
        var v2 = await eng1.PostAsync($"{co.Base}/documents/{docId}/versions", new
        {
            fileName = "assembly-v2.pdf",
            contentBase64 = B64(PdfV2),
            revisionNotes = "Updated shaft tolerance",
        });
        v2.EnsureStatus(HttpStatusCode.Created);
        Assert.Equal(2, v2.Body!["currentVersionNo"]!.GetValue<int>());
        Assert.Equal("Draft", v2.Body!["status"]!.GetValue<string>());
        Assert.Null(v2.Body!["checkedOutBy"]);

        // Submit & approve v2 -> v1 becomes Superseded, v2 becomes Published
        (await eng1.PostAsync($"{co.Base}/documents/{docId}/submit")).EnsureOk();
        var pubV2 = await eng2.PostAsync($"{co.Base}/documents/{docId}/approve", new { notes = "Approved v2" });
        pubV2.EnsureOk();
        var versionsAfterV2 = pubV2.Body!["versions"]!.AsArray().ToDictionary(v => v!["versionNo"]!.GetValue<int>(), v => v!["status"]!.GetValue<string>());
        Assert.Equal("Published", versionsAfterV2[2]);
        Assert.Equal("Superseded", versionsAfterV2[1]);

        // Restore v1 -> creates v3 pointing to v1's validated storage key/hash and records "Restored"
        var restored = await eng2.PostAsync($"{co.Base}/documents/{docId}/versions/1/restore", new { notes = "Rollback to v1" });
        restored.EnsureOk();
        Assert.Equal(3, restored.Body!["currentVersionNo"]!.GetValue<int>());
        Assert.Equal("Published", restored.Body!["status"]!.GetValue<string>());
        var versionsAfterRestore = restored.Body!["versions"]!.AsArray().ToDictionary(v => v!["versionNo"]!.GetValue<int>(), v => v!);
        Assert.Equal("Published", versionsAfterRestore[3]["status"]!.GetValue<string>());
        Assert.Equal("Superseded", versionsAfterRestore[2]["status"]!.GetValue<string>());
        Assert.Equal(Sha256Hex(PdfV1), versionsAfterRestore[3]["sha256"]!.GetValue<string>());
        Assert.Contains("Restored", restored.Body!["auditEvents"]!.AsArray().Select(e => e!["action"]!.GetValue<string>()));

        var dlV3 = await eng1.GetAsync($"{co.Base}/documents/{docId}/versions/3/download");
        dlV3.EnsureOk();
        Assert.Equal(PdfV1, await dlV3.Raw.Content.ReadAsByteArrayAsync());
    }

    [PgFact]
    public async Task Confidential_and_role_restricted_access_control_enforced_server_side()
    {
        var co = await fx.NewCompanyAsync();
        var (creator, _) = await co.UserAsync("Accountant");
        var (viewer, _) = await co.UserAsync("Viewer");
        var (approver, _) = await co.UserAsync("Approver");
        var (hrUser, _) = await co.UserAsync("HR");

        // Create Confidential document
        var confRes = await creator.PostAsync($"{co.Base}/documents", new
        {
            title = "Board M&A Valuation Memo",
            category = "Legal",
            accessScope = "Confidential",
            fileName = "valuation.pdf",
            contentBase64 = B64(PdfV1),
        });
        confRes.EnsureStatus(HttpStatusCode.Created);
        var confId = Id(confRes.Body!);
        Assert.Equal("DOC-0001", confRes.Body!["docNumber"]!.GetValue<string>());

        // Create RoleRestricted document requiring hr.personal
        var hrDocRes = await creator.PostAsync($"{co.Base}/documents", new
        {
            title = "Employee Statutory Policy",
            category = "Hr",
            accessScope = "RoleRestricted",
            requiredPermission = "hr.personal",
            fileName = "hr-policy.pdf",
            contentBase64 = B64(PdfV1),
        });
        hrDocRes.EnsureStatus(HttpStatusCode.Created);
        var hrDocId = Id(hrDocRes.Body!);

        // Viewer cannot see Confidential or RoleRestricted docs in list, detail, or download
        var viewerList = await viewer.GetAsync($"{co.Base}/documents");
        viewerList.EnsureOk();
        var viewerIds = viewerList.Body!.AsArray().Select(d => Id(d!)).ToList();
        Assert.DoesNotContain(confId, viewerIds);
        Assert.DoesNotContain(hrDocId, viewerIds);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/documents/{confId}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/documents/{confId}/versions/1/download")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{co.Base}/documents/{hrDocId}/versions/1/download")).Status);

        // Approver (documents.approve) CAN see and download Confidential doc
        var approverList = await approver.GetAsync($"{co.Base}/documents");
        approverList.EnsureOk();
        Assert.Contains(confId, approverList.Body!.AsArray().Select(d => Id(d!)));
        (await approver.GetAsync($"{co.Base}/documents/{confId}")).EnsureOk();
        (await approver.GetAsync($"{co.Base}/documents/{confId}/versions/1/download")).EnsureOk();

        // HR user (holds hr.personal) CAN see & download the RoleRestricted HR doc, but NOT Confidential
        var hrList = await hrUser.GetAsync($"{co.Base}/documents");
        hrList.EnsureOk();
        var hrIds = hrList.Body!.AsArray().Select(d => Id(d!)).ToList();
        Assert.Contains(hrDocId, hrIds);
        Assert.DoesNotContain(confId, hrIds);
        (await hrUser.GetAsync($"{co.Base}/documents/{hrDocId}/versions/1/download")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await hrUser.GetAsync($"{co.Base}/documents/{confId}/versions/1/download")).Status);
    }

    [PgFact]
    public async Task Expiring_documents_reject_archive_and_file_validation_work()
    {
        var co = await fx.NewCompanyAsync();
        var (eng1, _) = await co.UserAsync("Engineering");
        var (eng2, _) = await co.UserAsync("Engineering");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // Invalid extension rejected
        var badExt = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "Bad Executable",
            category = "Engineering",
            fileName = "payload.exe",
            contentBase64 = B64([0x4D, 0x5A, 0x90, 0x00]),
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badExt.Status);
        Assert.Equal("document.file_type", badExt.Code);

        // Disguised executable renamed to .pdf rejected
        var spoofed = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "Spoofed PDF",
            category = "Engineering",
            fileName = "fake.pdf",
            contentBase64 = B64([0x4D, 0x5A, 0x90, 0x00]),
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, spoofed.Status);
        Assert.Equal("document.content_mismatch", spoofed.Code);

        // Valid CAD STEP file expiring soon (10 days)
        var soonRes = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "ISO 9001 Calibration Certificate",
            category = "Quality",
            expiryDate = today.AddDays(10).ToString("yyyy-MM-dd"),
            fileName = "housing.step",
            contentBase64 = B64(StepCad),
        });
        soonRes.EnsureStatus(HttpStatusCode.Created);
        var soonId = Id(soonRes.Body!);
        Assert.Equal("ExpiringSoon", soonRes.Body!["expiryAlert"]!.GetValue<string>());

        // Already expired document
        var expiredRes = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "Expired Factory Safety Permit",
            category = "Ehs",
            expiryDate = today.AddDays(-2).ToString("yyyy-MM-dd"),
            fileName = "permit.pdf",
            contentBase64 = B64(PdfV1),
        });
        expiredRes.EnsureStatus(HttpStatusCode.Created);
        var expiredId = Id(expiredRes.Body!);
        Assert.Equal("Expired", expiredRes.Body!["expiryAlert"]!.GetValue<string>());

        // Long-dated valid document (90 days out)
        var validRes = await eng1.PostAsync($"{co.Base}/documents", new
        {
            title = "Long-Term NDA",
            category = "Legal",
            expiryDate = today.AddDays(90).ToString("yyyy-MM-dd"),
            fileName = "nda.pdf",
            contentBase64 = B64(PdfV1),
        });
        validRes.EnsureStatus(HttpStatusCode.Created);
        var validId = Id(validRes.Body!);
        Assert.Equal("Valid", validRes.Body!["expiryAlert"]!.GetValue<string>());

        // Expiring endpoint surfaces expired + soon-to-expire, excludes 90-day doc
        var expList = await eng1.GetAsync($"{co.Base}/documents/expiring?days=30");
        expList.EnsureOk();
        var expIds = expList.Body!.AsArray().Select(d => Id(d!)).ToList();
        Assert.Contains(soonId, expIds);
        Assert.Contains(expiredId, expIds);
        Assert.DoesNotContain(validId, expIds);

        // Reject and Archive flows
        (await eng1.PostAsync($"{co.Base}/documents/{soonId}/submit")).EnsureOk();
        var rej = await eng2.PostAsync($"{co.Base}/documents/{soonId}/reject", new { notes = "Missing lab stamp" });
        rej.EnsureOk();
        Assert.Equal("Draft", rej.Body!["status"]!.GetValue<string>());
        Assert.Equal("Missing lab stamp", rej.Body!["rejectionNotes"]!.GetValue<string>());

        var arch = await eng2.PostAsync($"{co.Base}/documents/{expiredId}/archive", new { notes = "Superseded permit" });
        arch.EnsureOk();
        Assert.Equal("Archived", arch.Body!["status"]!.GetValue<string>());
    }
}
