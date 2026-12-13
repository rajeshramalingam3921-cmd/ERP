using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rajex.Domain.Common;
using Rajex.Domain.Documents;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Attachments;

public class AttachmentOptions
{
    /// <summary>Largest file accepted, in bytes. Default 10 MB.</summary>
    public long MaxBytes { get; set; } = 10 * 1024 * 1024;
}

public record AttachmentDto(Guid Id, string EntityType, Guid EntityId, string FileName, string ContentType, long SizeBytes, string Sha256,
    string? Description, Guid UploadedBy, string? UploadedByName, DateTimeOffset UploadedAt, Guid? RemovedBy, string? RemovedByName,
    DateTimeOffset? RemovedAt, string? RemovalReason);

public record AttachmentList(IReadOnlyList<AttachmentDto> Items, bool CanAttach, bool StorageConfigured, long MaxBytes, IReadOnlyList<string> AllowedExtensions);

public record AttachmentStorageStatus(bool Configured, string Provider, long MaxBytes, IReadOnlyList<string> AllowedExtensions);

public record AttachmentDownload(Stream Content, string FileName, string ContentType);

/// <summary>
/// Files attached to business documents. Access follows the document: to see a document's attachments you need the permission
/// that lets you see the document and access to its branch; to add or remove one you need the permission that lets you
/// prepare that kind of document. Removal hides an attachment but keeps the file and the row (with who and why).
/// </summary>
public class AttachmentService(RajexDbContext db, AuditWriter audit, IFileStorage storage, IOptions<AttachmentOptions> options)
{
    private sealed record Target(string[] ViewAny, string Attach, Func<RajexDbContext, Guid, Guid, Task<Guid?>> Branch);

    private static Func<RajexDbContext, Guid, Guid, Task<Guid?>> Of<T>(Func<RajexDbContext, IQueryable<T>> set) where T : class, IBranchDocument =>
        async (d, company, id) => await set(d).Where(x => x.Id == id && x.CompanyId == company).Select(x => (Guid?)x.BranchId).FirstOrDefaultAsync();

    private static readonly Dictionary<string, Target> Targets = new(StringComparer.Ordinal)
    {
        ["Journal"] = new([Permissions.JournalView], Permissions.JournalCreate, Of(d => d.Journals)),
        ["PurchaseRequisition"] = new([Permissions.PurchaseView], Permissions.PurchaseCreate, Of(d => d.PurchaseRequisitions)),
        ["SupplierQuotation"] = new([Permissions.PurchaseView], Permissions.PurchaseCreate, Of(d => d.SupplierQuotations)),
        ["PurchaseOrder"] = new([Permissions.PurchaseView], Permissions.PurchaseCreate, Of(d => d.PurchaseOrders)),
        ["GoodsReceipt"] = new([Permissions.PurchaseView], Permissions.PurchaseReceive, Of(d => d.GoodsReceipts)),
        ["SupplierInvoice"] = new([Permissions.PurchaseView], Permissions.PurchaseInvoice, Of(d => d.SupplierInvoices)),
        ["SupplierPayment"] = new([Permissions.PurchaseView], Permissions.PaymentsCreate, Of(d => d.SupplierPayments)),
        ["SupplierDebitNote"] = new([Permissions.PurchaseView], Permissions.PurchaseInvoice, Of(d => d.SupplierDebitNotes)),
        ["Quotation"] = new([Permissions.SalesView], Permissions.SalesCreate, Of(d => d.SalesQuotations)),
        ["SalesOrder"] = new([Permissions.SalesView], Permissions.SalesCreate, Of(d => d.SalesOrders)),
        ["Delivery"] = new([Permissions.SalesView], Permissions.SalesDeliver, Of(d => d.Deliveries)),
        ["SalesInvoice"] = new([Permissions.SalesView], Permissions.SalesInvoice, Of(d => d.SalesInvoices)),
        ["CustomerNote"] = new([Permissions.SalesView], Permissions.SalesInvoice, Of(d => d.CustomerNotes)),
        ["CustomerReceipt"] = new([Permissions.SalesView], Permissions.ReceiptsCreate, Of(d => d.CustomerReceipts)),
        ["CustomerRefund"] = new([Permissions.SalesView], Permissions.ReceiptsCreate, Of(d => d.CustomerRefunds)),
        ["ContraVoucher"] = new([Permissions.PaymentsCreate, Permissions.PaymentsApprove, Permissions.BankView], Permissions.PaymentsCreate, Of(d => d.ContraVouchers)),
        ["StockAdjustment"] = new([Permissions.InventoryView], Permissions.InventoryAdjust, Of(d => d.StockAdjustments)),
        ["LandedCostVoucher"] = new([Permissions.InventoryView], Permissions.InventoryAdjust, Of(d => d.LandedCostVouchers)),
        ["ProductionOrder"] = new([Permissions.InventoryView], Permissions.InventoryAdjust, Of(d => d.ProductionOrders)),
        ["TdsChallan"] = new([Permissions.TaxView], Permissions.TdsDeposit, Of(d => d.TdsChallans)),
        ["FixedAsset"] = new([Permissions.AssetsView], Permissions.AssetsManage, Of(d => d.FixedAssets)),
    };

    public static IReadOnlyCollection<string> EntityTypes => Targets.Keys;

    private long MaxBytes => options.Value.MaxBytes;

    public AttachmentStorageStatus Status() => new(storage.IsConfigured, storage.Name, MaxBytes, FileTypes.All.Select(t => t.Extension).ToList());

    /// <summary>Checks the actor may see the document and returns its branch and the rule for the type.</summary>
    private async Task<(Target Rule, Guid BranchId)> ResolveAsync(Actor actor, string entityType, Guid entityId)
    {
        if (!Targets.TryGetValue(entityType ?? "", out var rule))
            throw new BusinessRuleException("attachment.entity_type", $"Attachments are not supported for '{entityType}'.");
        if (!rule.ViewAny.Any(actor.Has))
            actor.Require(rule.ViewAny[0]);
        var branch = await rule.Branch(db, actor.CompanyId, entityId) ?? throw new NotFoundException("Document not found.");
        actor.RequireBranch(branch);
        return (rule, branch);
    }

    public async Task<AttachmentList> ListAsync(Actor actor, string entityType, Guid entityId, bool includeRemoved)
    {
        var (rule, _) = await ResolveAsync(actor, entityType, entityId);
        var q = db.Attachments.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.EntityType == entityType && a.EntityId == entityId);
        if (!includeRemoved) q = q.Where(a => a.RemovedAt == null);
        var rows = await q.OrderBy(a => a.UploadedAt).ToListAsync();
        var userIds = rows.Select(r => r.UploadedBy).Concat(rows.Where(r => r.RemovedBy != null).Select(r => r.RemovedBy!.Value)).Distinct().ToList();
        var names = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var items = rows.Select(a => new AttachmentDto(a.Id, a.EntityType, a.EntityId, a.FileName, a.ContentType, a.SizeBytes, a.Sha256, a.Description,
            a.UploadedBy, names.GetValueOrDefault(a.UploadedBy), a.UploadedAt, a.RemovedBy, a.RemovedBy is { } rb ? names.GetValueOrDefault(rb) : null,
            a.RemovedAt, a.RemovalReason)).ToList();
        return new(items, actor.Has(rule.Attach), storage.IsConfigured, MaxBytes, FileTypes.All.Select(t => t.Extension).ToList());
    }

    public async Task<AttachmentDto> UploadAsync(Actor actor, string entityType, Guid entityId, string fileName, Stream content, string? description, CancellationToken ct)
    {
        var (rule, branch) = await ResolveAsync(actor, entityType, entityId);
        actor.Require(rule.Attach);
        if (!storage.IsConfigured) throw new StorageNotConfiguredException();

        var name = FileTypes.CleanName(fileName);
        var type = FileTypes.ForName(name) ?? throw new BusinessRuleException("attachment.type",
            $"This file type is not allowed. Allowed: {string.Join(", ", FileTypes.All.Select(t => t.Extension))}.");
        description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (description is { Length: > 200 }) throw new BusinessRuleException("attachment.description", "Description must be at most 200 characters.");

        // Read into memory with a hard cap (the cap is small) while hashing, so the size check does not trust any header.
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes) throw new BusinessRuleException("attachment.too_large", $"The file is larger than the limit of {MaxBytes / (1024 * 1024)} MB.");
            buffer.Write(chunk, 0, read);
        }
        if (buffer.Length == 0) throw new BusinessRuleException("attachment.empty", "The file is empty.");
        var bytes = new ArraySegment<byte>(buffer.GetBuffer(), 0, (int)buffer.Length);
        if (!FileTypes.Matches(type, bytes.AsSpan(0, Math.Min(bytes.Count, 4096))))
            throw new BusinessRuleException("attachment.content_mismatch", $"The file's content does not match its {type.Label} extension.");
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        var now = DateTimeOffset.UtcNow;
        var a = new Attachment
        {
            CompanyId = actor.CompanyId, EntityType = entityType, EntityId = entityId, BranchId = branch, FileName = name, ContentType = type.ContentType,
            SizeBytes = buffer.Length, Sha256 = hash, Description = description, UploadedBy = actor.UserId, UploadedAt = now,
        };
        a.StorageKey = $"{actor.CompanyId:N}/{now:yyyy}/{now:MM}/{a.Id:N}";
        // The file is written before the row: a failure after this leaves an unreferenced file, never a row without a file.
        buffer.Position = 0;
        await storage.SaveAsync(a.StorageKey, buffer, ct);
        db.Attachments.Add(a);
        audit.Add(actor.CompanyId, "attachment.added", entityType, entityId, new { attachmentId = a.Id, a.FileName, a.SizeBytes, a.Sha256 });
        await db.SaveChangesAsync(ct);
        var uploader = await db.Users.Where(u => u.Id == actor.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        return new(a.Id, a.EntityType, a.EntityId, a.FileName, a.ContentType, a.SizeBytes, a.Sha256, a.Description, a.UploadedBy, uploader, a.UploadedAt,
            null, null, null, null);
    }

    private async Task<(Attachment A, Target Rule)> LoadAsync(Actor actor, Guid id)
    {
        var a = await db.Attachments.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId) ?? throw new NotFoundException("Attachment not found.");
        var (rule, _) = await ResolveAsync(actor, a.EntityType, a.EntityId);
        return (a, rule);
    }

    public async Task<AttachmentDownload> DownloadAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var (a, _) = await LoadAsync(actor, id);
        if (a.RemovedAt != null) throw new NotFoundException("Attachment not found.");
        if (!storage.IsConfigured) throw new StorageNotConfiguredException();
        await using var stream = await storage.OpenReadAsync(a.StorageKey, ct);
        var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        var hash = Convert.ToHexString(SHA256.HashData(new ArraySegment<byte>(copy.GetBuffer(), 0, (int)copy.Length))).ToLowerInvariant();
        if (copy.Length != a.SizeBytes || hash != a.Sha256)
            throw new BusinessRuleException("attachment.integrity", "The stored file does not match the hash recorded when it was uploaded. It may have been altered.");
        copy.Position = 0;
        return new(copy, a.FileName, a.ContentType);
    }

    public async Task RemoveAsync(Actor actor, Guid id, string? reason)
    {
        var (a, rule) = await LoadAsync(actor, id);
        actor.Require(rule.Attach);
        if (a.RemovedAt != null) throw new ConflictException("attachment.removed", "The attachment has already been removed.");
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason)) throw new BusinessRuleException("attachment.reason", "A reason is required to remove an attachment.");
        if (reason.Length > 200) throw new BusinessRuleException("attachment.reason", "Reason must be at most 200 characters.");
        a.RemovedBy = actor.UserId;
        a.RemovedAt = DateTimeOffset.UtcNow;
        a.RemovalReason = reason;
        audit.Add(actor.CompanyId, "attachment.removed", a.EntityType, a.EntityId, new { attachmentId = a.Id, a.FileName, reason });
        await db.SaveChangesAsync();
    }
}
