using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Attachments;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class AttachmentTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static JsonNode Ok(ApiResult r) { r.EnsureOk(); return r.Body!; }

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static async Task<ApiResult> UploadAsync(Api api, CompanyCtx co, string entityType, Guid entityId, string fileName, byte[] bytes, string? description = null)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(entityType), "entityType");
        form.Add(new StringContent(entityId.ToString()), "entityId");
        if (description is not null) form.Add(new StringContent(description), "description");
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        var res = await api.Http.PostAsync($"{co.Base}/attachments", form);
        var text = await res.Content.ReadAsStringAsync();
        JsonNode? node = string.IsNullOrWhiteSpace(text) || !(res.Content.Headers.ContentType?.MediaType?.Contains("json") ?? false) ? null : JsonNode.Parse(text);
        return new ApiResult(res.StatusCode, node, res);
    }

    private static Task<ApiResult> ListAsync(Api api, CompanyCtx co, string type, Guid id, bool removed = false) =>
        api.GetAsync($"{co.Base}/attachments?entityType={type}&entityId={id}&includeRemoved={removed}");

    private static async Task<Guid> DraftJournalAsync(CompanyCtx co, Api maker)
    {
        var j = await co.CreateAsync(maker, "2026-06-01", [new("1110", 100, 0), new("3100", 0, 100)]);
        j.EnsureStatus(HttpStatusCode.Created);
        return Id(j.Body!);
    }

    [PgFact]
    public async Task Upload_list_download_and_remove_follow_the_document()
    {
        var co = await fx.NewCompanyAsync();
        var (maker, makerId) = await co.UserAsync("Accountant");
        var (viewer, _) = await co.UserAsync("Viewer");
        var journal = await DraftJournalAsync(co, maker);

        var up = await UploadAsync(maker, co, "Journal", journal, "..\\..\\bill scan.PDF", Pdf, "Supplier bill");
        up.EnsureStatus(HttpStatusCode.Created);
        var att = up.Body!;
        Assert.Equal("bill scan.PDF", att["fileName"]!.GetValue<string>());          // path stripped
        Assert.Equal("application/pdf", att["contentType"]!.GetValue<string>());      // from the allow-list, not the browser
        Assert.Equal(Pdf.Length, att["sizeBytes"]!.GetValue<long>());
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Pdf)).ToLowerInvariant(), att["sha256"]!.GetValue<string>());
        Assert.Equal(makerId, att["uploadedBy"]!.GetValue<Guid>());

        // A viewer can see and download but not add.
        var list = Ok(await ListAsync(viewer, co, "Journal", journal));
        Assert.Single(list["items"]!.AsArray());
        Assert.False(list["canAttach"]!.GetValue<bool>());
        Assert.True(list["storageConfigured"]!.GetValue<bool>());
        Assert.True(Ok(await ListAsync(maker, co, "Journal", journal))["canAttach"]!.GetValue<bool>());
        var dl = await viewer.GetAsync($"{co.Base}/attachments/{Id(att)}/download");
        dl.EnsureOk();
        Assert.Equal("application/pdf", dl.Raw.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Pdf, await dl.Raw.Content.ReadAsByteArrayAsync());
        Assert.Contains("attachment", dl.Raw.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(viewer, co, "Journal", journal, "x.pdf", Pdf)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{co.Base}/attachments/{Id(att)}/remove", new { reason = "no" })).Status);

        // Removal needs a reason, hides the file, keeps the record, and is audited.
        Assert.Equal("attachment.reason", (await maker.PostAsync($"{co.Base}/attachments/{Id(att)}/remove", new { reason = " " })).Code);
        (await maker.PostAsync($"{co.Base}/attachments/{Id(att)}/remove", new { reason = "Wrong bill" })).EnsureStatus(HttpStatusCode.NoContent);
        Assert.Equal("attachment.removed", (await maker.PostAsync($"{co.Base}/attachments/{Id(att)}/remove", new { reason = "again" })).Code);
        Assert.Empty(Ok(await ListAsync(viewer, co, "Journal", journal))["items"]!.AsArray());
        var removed = Assert.Single(Ok(await ListAsync(viewer, co, "Journal", journal, removed: true))["items"]!.AsArray())!;
        Assert.Equal("Wrong bill", removed["removalReason"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{co.Base}/attachments/{Id(att)}/download")).Status);

        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var actions = await db.AuditLogs.Where(a => a.CompanyId == co.Id && a.EntityType == "Journal" && a.EntityId == journal.ToString() && a.Action.StartsWith("attachment."))
            .Select(a => a.Action).ToListAsync();
        Assert.Equal(["attachment.added", "attachment.removed"], actions.Order().ToList());
    }

    [PgFact]
    public async Task Files_are_checked_by_type_content_and_size()
    {
        var co = await fx.NewCompanyAsync();
        var (maker, _) = await co.UserAsync("Accountant");
        var journal = await DraftJournalAsync(co, maker);

        Assert.Equal("attachment.type", (await UploadAsync(maker, co, "Journal", journal, "run.exe", [0x4D, 0x5A, 0x90, 0x00])).Code);
        Assert.Equal("attachment.content_mismatch", (await UploadAsync(maker, co, "Journal", journal, "invoice.pdf", [0x4D, 0x5A, 0x90, 0x00])).Code);
        Assert.Equal("attachment.content_mismatch", (await UploadAsync(maker, co, "Journal", journal, "notes.txt", [0x41, 0x00, 0x01, 0x42])).Code);
        Assert.Equal("attachment.empty", (await UploadAsync(maker, co, "Journal", journal, "empty.txt", [])).Code);
        Assert.Equal("attachment.entity_type", (await UploadAsync(maker, co, "Employee", journal, "a.pdf", Pdf)).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(maker, co, "Journal", Guid.NewGuid(), "a.pdf", Pdf)).Status);
        (await UploadAsync(maker, co, "Journal", journal, "ledger.csv", Encoding.UTF8.GetBytes("date,amount\r\n2026-06-01,100.00\r\n"))).EnsureStatus(HttpStatusCode.Created);

        // A smaller limit applies through configuration.
        await using var small = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.Configure<AttachmentOptions>(o => o.MaxBytes = 2048)));
        var api = new Api(small.CreateClient(new() { BaseAddress = new Uri("https://localhost") }));
        api.Http.DefaultRequestHeaders.Authorization = maker.Http.DefaultRequestHeaders.Authorization;
        var big = new byte[4096];
        Pdf.CopyTo(big, 0);
        Assert.Equal("attachment.too_large", (await UploadAsync(api, co, "Journal", journal, "big.pdf", big)).Code);
        (await UploadAsync(api, co, "Journal", journal, "ok.pdf", Pdf)).EnsureStatus(HttpStatusCode.Created);
    }

    [PgFact]
    public async Task Branch_and_company_boundaries_hold()
    {
        var co = await fx.NewCompanyAsync();
        var (maker, _) = await co.UserAsync("Accountant");
        var journal = await DraftJournalAsync(co, maker);
        var att = (await UploadAsync(maker, co, "Journal", journal, "a.pdf", Pdf)).Body!;

        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var email = $"u{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch accountant", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Accountant"], branchId = (Guid?)blr } } })).EnsureOk();
        var branchUser = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await ListAsync(branchUser, co, "Journal", journal)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await branchUser.GetAsync($"{co.Base}/attachments/{Id(att)}/download")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(branchUser, co, "Journal", journal, "b.pdf", Pdf)).Status);

        // Another company cannot reach the file, through its own company or this one.
        var other = await fx.NewCompanyAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.Admin.GetAsync($"{other.Base}/attachments/{Id(att)}/download")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ListAsync(other.Admin, other, "Journal", journal)).Status);
        var (outsider, _) = await other.UserAsync("Accountant");
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"{co.Base}/attachments/{Id(att)}/download")).Status);   // company not disclosed
    }

    [PgFact]
    public async Task Stored_rows_and_files_are_tamper_evident()
    {
        var co = await fx.NewCompanyAsync();
        var (maker, _) = await co.UserAsync("Accountant");
        var journal = await DraftJournalAsync(co, maker);
        var id = Id((await UploadAsync(maker, co, "Journal", journal, "a.pdf", Pdf)).Body!);

        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RajexDbContext>();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE attachments SET file_name = 'other.pdf' WHERE id = {0}", id));
        Assert.Contains("only be marked removed", ex.MessageText);
        ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM attachments WHERE id = {0}", id));
        Assert.Contains("cannot be deleted", ex.MessageText);

        // A file changed on disk after upload is refused on download.
        var key = await db.Attachments.Where(a => a.Id == id).Select(a => a.StorageKey).SingleAsync();
        var path = new LocalFileStorage(fx.StoragePath).PathFor(key);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[^2] ^= 0x01;
        await File.WriteAllBytesAsync(path, bytes);
        Assert.Equal("attachment.integrity", (await maker.GetAsync($"{co.Base}/attachments/{id}/download")).Code);

        // After removal nothing more may change.
        (await maker.PostAsync($"{co.Base}/attachments/{id}/remove", new { reason = "Corrupted" })).EnsureStatus(HttpStatusCode.NoContent);
        ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE attachments SET removal_reason = 'x' WHERE id = {0}", id));
        Assert.Contains("cannot be changed", ex.MessageText);
    }

    [PgFact]
    public async Task Other_document_types_use_their_own_permissions()
    {
        var co = await fx.NewCompanyAsync();
        var (purchaser, _) = await co.UserAsync("Purchaser");
        var (accountant, _) = await co.UserAsync("Accountant");
        var pr = await purchaser.PostAsync($"{co.Base}/purchase-requisitions", new
        {
            branchId = co.HeadOffice, requisitionDate = "2026-04-25", lines = new[] { new { description = "Printer paper", quantity = 10m, uom = "box", estimatedRate = 95m } },
        });
        pr.EnsureStatus(HttpStatusCode.Created);
        var prId = Id(pr.Body!);

        // purchase.create attaches to a requisition; the accountant (purchase.view, no purchase.create) can only read.
        (await UploadAsync(purchaser, co, "PurchaseRequisition", prId, "quote.pdf", Pdf)).EnsureStatus(HttpStatusCode.Created);
        var list = Ok(await ListAsync(accountant, co, "PurchaseRequisition", prId));
        Assert.Single(list["items"]!.AsArray());
        Assert.False(list["canAttach"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(accountant, co, "PurchaseRequisition", prId, "b.pdf", Pdf)).Status);
        // The purchaser has no journal.view, so journal attachments are closed to them.
        var journal = await DraftJournalAsync(co, accountant);
        Assert.Equal(HttpStatusCode.Forbidden, (await ListAsync(purchaser, co, "Journal", journal)).Status);
        // An id is looked up only in the table of the named type.
        Assert.Equal(HttpStatusCode.NotFound, (await ListAsync(co.Admin, co, "SupplierInvoice", prId)).Status);
        Assert.True(Ok(await co.Admin.GetAsync($"{co.Base}/attachments/storage"))["configured"]!.GetValue<bool>());
    }
}
