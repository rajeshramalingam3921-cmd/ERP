using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rajex.Domain.Common;
using Rajex.Domain.Documents;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Attachments;

namespace Rajex.Infrastructure.Services.Documents;

public sealed record CreateDocumentInput(
    string? DocNumber = null,
    string? Title = null,
    DocumentCategory Category = DocumentCategory.Engineering,
    string? Tags = null,
    string? Description = null,
    string? LinkedEntityType = null,
    Guid? LinkedEntityId = null,
    DocumentAccessScope AccessScope = DocumentAccessScope.Company,
    string? RequiredPermission = null,
    DateOnly? ExpiryDate = null,
    Guid? RenewalOwnerUserId = null,
    string? FileName = null,
    string? ContentType = null,
    string? ContentBase64 = null,
    string? RevisionNotes = null);

public sealed record NewVersionInput(
    string? FileName = null,
    string? ContentType = null,
    string? ContentBase64 = null,
    string? RevisionNotes = null,
    DateOnly? ExpiryDate = null);

public sealed record DocumentActionNotes(string? Notes = null);

public sealed record DocumentVersionDto(
    Guid Id,
    int VersionNo,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    [property: ServerText] string? RevisionNotes,
    DocumentVersionStatus Status,
    Guid UploadedBy,
    string? UploadedByName,
    DateTimeOffset UploadedAt);

public sealed record DocumentAuditEventDto(
    Guid Id,
    int? VersionNo,
    string Action,
    Guid ActorUserId,
    string? ActorUserName,
    [property: ServerText] string? Detail,
    DateTimeOffset OccurredAt);

public sealed record ControlledDocumentSummaryDto(
    Guid Id,
    string DocNumber,
    string Title,
    DocumentCategory Category,
    string? Tags,
    string? Description,
    string? LinkedEntityType,
    Guid? LinkedEntityId,
    DocumentAccessScope AccessScope,
    string? RequiredPermission,
    int CurrentVersionNo,
    ControlledDocumentStatus Status,
    DateOnly? ExpiryDate,
    string ExpiryAlert,
    int? DaysUntilExpiry,
    Guid? RenewalOwnerUserId,
    string? RenewalOwnerName,
    Guid? CheckedOutBy,
    string? CheckedOutByName,
    DateTimeOffset? CheckedOutAt,
    Guid? ApprovedBy,
    string? ApprovedByName,
    DateTimeOffset? ApprovedAt,
    string? RejectionNotes,
    Guid? CreatedBy,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    string? CurrentFileName,
    string? CurrentContentType,
    long CurrentSizeBytes,
    string? CurrentSha256,
    Guid? CurrentUploadedBy,
    string? CurrentUploadedByName,
    DateTimeOffset? CurrentUploadedAt,
    int VersionCount);

public sealed record ControlledDocumentDetailDto(
    Guid Id,
    string DocNumber,
    string Title,
    DocumentCategory Category,
    string? Tags,
    string? Description,
    string? LinkedEntityType,
    Guid? LinkedEntityId,
    DocumentAccessScope AccessScope,
    string? RequiredPermission,
    int CurrentVersionNo,
    ControlledDocumentStatus Status,
    DateOnly? ExpiryDate,
    string ExpiryAlert,
    int? DaysUntilExpiry,
    Guid? RenewalOwnerUserId,
    string? RenewalOwnerName,
    Guid? CheckedOutBy,
    string? CheckedOutByName,
    DateTimeOffset? CheckedOutAt,
    Guid? ApprovedBy,
    string? ApprovedByName,
    DateTimeOffset? ApprovedAt,
    string? RejectionNotes,
    Guid? CreatedBy,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<DocumentVersionDto> Versions,
    IReadOnlyList<DocumentAuditEventDto> AuditEvents);

public sealed record DocumentDownload(Stream Content, string FileName, string ContentType);

internal sealed record DmsAllowedType(string Extension, string ContentType, string Label);

internal static class DocumentFileTypes
{
    public static readonly IReadOnlyList<DmsAllowedType> All =
    [
        new(".pdf", "application/pdf", "PDF"),
        new(".png", "image/png", "PNG image"),
        new(".jpg", "image/jpeg", "JPEG image"),
        new(".jpeg", "image/jpeg", "JPEG image"),
        new(".webp", "image/webp", "WebP image"),
        new(".doc", "application/msword", "Word document (.doc)"),
        new(".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "Word document"),
        new(".xls", "application/vnd.ms-excel", "Excel workbook (.xls)"),
        new(".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Excel workbook"),
        new(".csv", "text/csv", "CSV"),
        new(".txt", "text/plain", "Text"),
        new(".dxf", "application/dxf", "AutoCAD DXF"),
        new(".dwg", "application/acad", "AutoCAD DWG"),
        new(".step", "application/step", "STEP 3D CAD"),
        new(".stp", "application/step", "STEP 3D CAD"),
        new(".iges", "model/iges", "IGES CAD"),
        new(".zip", "application/zip", "ZIP archive"),
    ];

    public static DmsAllowedType? ForName(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return All.FirstOrDefault(t => t.Extension == ext);
    }

    public static bool Matches(DmsAllowedType type, ReadOnlySpan<byte> head)
    {
        if (head.IsEmpty) return false;
        if (IsExecutable(head)) return false;

        return type.Extension switch
        {
            ".pdf" => Starts(head, "%PDF-"u8),
            ".png" => Starts(head, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
            ".jpg" or ".jpeg" => Starts(head, [0xFF, 0xD8, 0xFF]),
            ".webp" => head.Length >= 12 && Starts(head, "RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8),
            ".doc" or ".xls" => Starts(head, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]),
            ".docx" or ".xlsx" or ".zip" => Starts(head, [0x50, 0x4B, 0x03, 0x04]) || Starts(head, [0x50, 0x4B, 0x05, 0x06]),
            ".csv" or ".txt" or ".step" or ".stp" or ".iges" => IsText(head),
            ".dxf" => Starts(head, "AutoCAD Binary DXF"u8) || IsText(head),
            ".dwg" => true,
            _ => false,
        };
    }

    private static bool Starts(ReadOnlySpan<byte> head, ReadOnlySpan<byte> sig) =>
        head.Length >= sig.Length && head[..sig.Length].SequenceEqual(sig);

    private static bool IsExecutable(ReadOnlySpan<byte> head) =>
        Starts(head, [0x4D, 0x5A]) // PE/MZ Windows executable
        || Starts(head, [0x7F, 0x45, 0x4C, 0x46]) // ELF binary
        || Starts(head, [0xCA, 0xFE, 0xBA, 0xBE]) // Mach-O fat / Java class
        || Starts(head, [0xCF, 0xFA, 0xED, 0xFE]) // Mach-O 64
        || Starts(head, "#!"u8); // Shell script

    private static bool IsText(ReadOnlySpan<byte> head)
    {
        foreach (var b in head)
            if (b < 0x20 && b is not (0x09 or 0x0A or 0x0D)) return false;
        return true;
    }
}

/// <summary>
/// Controlled Document Management System (Module 18) and PLM Engineering Drawings &amp; CAD Specifications (Module 15.4).
/// Binary versions are persisted in <see cref="IFileStorage"/> with SHA-256 integrity checks, strict server-side access control,
/// checkout locking, maker-checker approval/publishing, expiry tracking, and immutable audit trails.
/// </summary>
public class DocumentManagementService(RajexDbContext db, AuditWriter audit, IFileStorage storage, IOptions<AttachmentOptions> options)
{
    private const int DefaultExpiryWarningDays = 30;

    private long MaxBytes => options.Value.MaxBytes;

    /// <summary>Strict server-side access check applied to every list, detail, version, audit, and download operation.</summary>
    public static bool CanAccess(Actor actor, ControlledDocument doc)
    {
        if (!actor.Has(Permissions.DocumentsView)) return false;

        if (doc.AccessScope == DocumentAccessScope.Confidential)
            return actor.Has(Permissions.DocumentsApprove) || doc.CreatedBy == actor.UserId;

        if (doc.AccessScope == DocumentAccessScope.RoleRestricted && !string.IsNullOrWhiteSpace(doc.RequiredPermission))
        {
            if (actor.Has(Permissions.DocumentsApprove) || doc.CreatedBy == actor.UserId) return true;
            var required = doc.RequiredPermission.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return required.Any(actor.Has);
        }

        return true;
    }

    public static string ComputeExpiryAlert(DateOnly? expiryDate, DateOnly today, int warningDays = DefaultExpiryWarningDays)
    {
        if (expiryDate is null) return "Valid";
        if (expiryDate.Value < today) return "Expired";
        if (expiryDate.Value <= today.AddDays(warningDays)) return "ExpiringSoon";
        return "Valid";
    }

    public async Task<List<ControlledDocumentSummaryDto>> ListAsync(
        Actor actor,
        DocumentCategory? category = null,
        ControlledDocumentStatus? status = null,
        string? linkedEntityType = null,
        Guid? linkedEntityId = null,
        string? search = null,
        int? expiringWithinDays = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsView);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var q = db.ControlledDocuments
            .AsNoTracking()
            .Include(d => d.Versions)
            .Where(d => d.CompanyId == actor.CompanyId);

        if (category is { } cat) q = q.Where(d => d.Category == cat);
        if (status is { } st) q = q.Where(d => d.Status == st);
        if (!string.IsNullOrWhiteSpace(linkedEntityType))
        {
            var lt = linkedEntityType.Trim().ToLowerInvariant();
            q = q.Where(d => d.LinkedEntityType != null && d.LinkedEntityType.ToLower() == lt);
        }
        if (linkedEntityId is { } lid) q = q.Where(d => d.LinkedEntityId == lid);

        if (expiringWithinDays is { } days)
        {
            var cutoff = today.AddDays(Math.Clamp(days, 0, 3650));
            q = q.Where(d => d.ExpiryDate != null && d.ExpiryDate <= cutoff && d.Status != ControlledDocumentStatus.Archived);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            q = q.Where(d =>
                d.DocNumber.ToLower().Contains(term)
                || d.Title.ToLower().Contains(term)
                || (d.Tags != null && d.Tags.ToLower().Contains(term))
                || (d.Description != null && d.Description.ToLower().Contains(term)));
        }

        var ordered = expiringWithinDays.HasValue
            ? q.OrderBy(d => d.ExpiryDate).ThenBy(d => d.DocNumber)
            : q.OrderByDescending(d => d.UpdatedAt ?? d.CreatedAt);

        var rows = (await ordered.Take(500).ToListAsync(ct))
            .Where(d => CanAccess(actor, d))
            .ToList();

        var userIds = new HashSet<Guid>();
        foreach (var d in rows)
        {
            if (d.CreatedBy is { } cb) userIds.Add(cb);
            if (d.CheckedOutBy is { } co) userIds.Add(co);
            if (d.ApprovedBy is { } ab) userIds.Add(ab);
            if (d.RenewalOwnerUserId is { } ro) userIds.Add(ro);
            var cur = d.Versions.FirstOrDefault(v => v.VersionNo == d.CurrentVersionNo);
            if (cur is not null) userIds.Add(cur.UploadedBy);
        }

        var names = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var warningWindow = expiringWithinDays is { } w && w > 0 ? w : DefaultExpiryWarningDays;

        return rows.Select(d =>
        {
            var cur = d.Versions.FirstOrDefault(v => v.VersionNo == d.CurrentVersionNo);
            var alert = ComputeExpiryAlert(d.ExpiryDate, today, warningWindow);
            int? daysLeft = d.ExpiryDate is { } exp ? exp.DayNumber - today.DayNumber : null;
            return new ControlledDocumentSummaryDto(
                d.Id, d.DocNumber, d.Title, d.Category, d.Tags, d.Description,
                d.LinkedEntityType, d.LinkedEntityId, d.AccessScope, d.RequiredPermission,
                d.CurrentVersionNo, d.Status, d.ExpiryDate, alert, daysLeft,
                d.RenewalOwnerUserId, d.RenewalOwnerUserId is { } ro ? names.GetValueOrDefault(ro) : null,
                d.CheckedOutBy, d.CheckedOutBy is { } co ? names.GetValueOrDefault(co) : null, d.CheckedOutAt,
                d.ApprovedBy, d.ApprovedBy is { } ab ? names.GetValueOrDefault(ab) : null, d.ApprovedAt,
                d.RejectionNotes,
                d.CreatedBy, d.CreatedBy is { } cb ? names.GetValueOrDefault(cb) : null,
                d.CreatedAt, d.UpdatedAt,
                cur?.FileName, cur?.ContentType, cur?.SizeBytes ?? 0, cur?.Sha256,
                cur?.UploadedBy, cur is not null ? names.GetValueOrDefault(cur.UploadedBy) : null, cur?.UploadedAt,
                d.Versions.Count);
        }).ToList();
    }

    public Task<List<ControlledDocumentSummaryDto>> ListExpiringAsync(Actor actor, int days = DefaultExpiryWarningDays, CancellationToken ct = default) =>
        ListAsync(actor, expiringWithinDays: Math.Clamp(days, 0, 3650), ct: ct);

    public async Task<ControlledDocumentDetailDto> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsView);
        var doc = await db.ControlledDocuments
            .AsNoTracking()
            .Include(d => d.Versions)
            .Include(d => d.AuditEvents)
            .FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Document not found.");

        if (!CanAccess(actor, doc))
            throw new ForbiddenException("You do not have access to this document.");

        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> CreateAsync(Actor actor, CreateDocumentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsManage);

        var title = CleanText(input.Title, 200) ?? throw new BusinessRuleException("document.title", "Document title is required.");
        if (!Enum.IsDefined(input.Category)) throw new BusinessRuleException("document.category", "Unknown document category.");
        if (!Enum.IsDefined(input.AccessScope)) throw new BusinessRuleException("document.access_scope", "Unknown access scope.");

        var requiredPerm = CleanText(input.RequiredPermission, 200);
        if (input.AccessScope == DocumentAccessScope.RoleRestricted && string.IsNullOrWhiteSpace(requiredPerm))
            throw new BusinessRuleException("document.required_permission", "Specify at least one permission code for role-restricted documents.");
        if (input.AccessScope != DocumentAccessScope.RoleRestricted)
            requiredPerm = null;

        var tags = CleanText(input.Tags, 400);
        var description = CleanText(input.Description, 2000);
        var linkedEntityType = CleanText(input.LinkedEntityType, 60)?.ToLowerInvariant();
        var revisionNotes = CleanText(input.RevisionNotes, 1000);

        var prepared = PrepareFile(input.FileName, input.ContentBase64);

        var docNumber = CleanText(input.DocNumber, 50);
        if (docNumber is not null)
        {
            var exists = await db.ControlledDocuments.AsNoTracking()
                .AnyAsync(d => d.CompanyId == actor.CompanyId && d.DocNumber == docNumber, ct);
            if (exists) throw new ConflictException("document.duplicate_number", $"Document number '{docNumber}' already exists.");
        }
        else
        {
            docNumber = await GenerateDocNumberAsync(actor.CompanyId, input.Category, ct);
        }

        var now = DateTimeOffset.UtcNow;
        var doc = new ControlledDocument
        {
            CompanyId = actor.CompanyId,
            DocNumber = docNumber,
            Title = title,
            Category = input.Category,
            Tags = tags,
            Description = description,
            LinkedEntityType = linkedEntityType,
            LinkedEntityId = linkedEntityType is null ? null : input.LinkedEntityId,
            AccessScope = input.AccessScope,
            RequiredPermission = requiredPerm,
            CurrentVersionNo = 1,
            Status = ControlledDocumentStatus.Draft,
            ExpiryDate = input.ExpiryDate,
            RenewalOwnerUserId = input.RenewalOwnerUserId,
            CreatedBy = actor.UserId,
            CreatedAt = now,
        };

        var version = new DocumentVersion
        {
            DocumentId = doc.Id,
            VersionNo = 1,
            FileName = prepared.FileName,
            ContentType = prepared.ContentType,
            SizeBytes = prepared.Bytes.Length,
            Sha256 = prepared.Sha256,
            RevisionNotes = revisionNotes,
            Status = DocumentVersionStatus.Draft,
            UploadedBy = actor.UserId,
            UploadedAt = now,
        };
        version.StorageKey = BuildStorageKey(actor.CompanyId, doc.Id, 1, version.Id, now);

        using (var ms = new MemoryStream(prepared.Bytes, writable: false))
            await storage.SaveAsync(version.StorageKey, ms, ct);

        var auditEvent = new DocumentAuditEvent
        {
            CompanyId = actor.CompanyId,
            DocumentId = doc.Id,
            VersionNo = 1,
            Action = "Uploaded",
            ActorUserId = actor.UserId,
            Detail = CleanText($"Uploaded v1 ({prepared.FileName}, {prepared.Bytes.Length} bytes)", 1000),
            OccurredAt = now,
        };

        doc.Versions.Add(version);
        doc.AuditEvents.Add(auditEvent);
        db.ControlledDocuments.Add(doc);
        audit.Add(actor.CompanyId, "document.uploaded", nameof(ControlledDocument), doc.Id,
            new { doc.DocNumber, doc.Title, Category = doc.Category.ToString(), VersionNo = 1, prepared.FileName, SizeBytes = prepared.Bytes.Length, prepared.Sha256 });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> CheckOutAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsManage);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status == ControlledDocumentStatus.Archived)
            throw new BusinessRuleException("document.archived", "Archived documents cannot be checked out.");
        if (doc.CheckedOutBy is { } holder && holder != actor.UserId)
            throw new ConflictException("document.checked_out", "This document is already checked out by another user.");
        if (doc.CheckedOutBy == actor.UserId)
            return await MapDetailAsync(doc, ct);

        var now = DateTimeOffset.UtcNow;
        doc.CheckedOutBy = actor.UserId;
        doc.CheckedOutAt = now;
        AddAuditEvent(doc, actor, doc.CurrentVersionNo, "CheckedOut", "Document checked out for revision", now);
        audit.Add(actor.CompanyId, "document.checked_out", nameof(ControlledDocument), doc.Id, new { doc.DocNumber, doc.CurrentVersionNo });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> CheckInCancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsManage);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.CheckedOutBy is null)
            return await MapDetailAsync(doc, ct);
        if (doc.CheckedOutBy != actor.UserId && !actor.Has(Permissions.DocumentsApprove))
            throw new ForbiddenException("Only the user who checked out this document or a document approver can cancel checkout.");

        var now = DateTimeOffset.UtcNow;
        doc.CheckedOutBy = null;
        doc.CheckedOutAt = null;
        AddAuditEvent(doc, actor, doc.CurrentVersionNo, "CheckoutCancelled", "Checkout lock released", now);
        audit.Add(actor.CompanyId, "document.checkout_cancelled", nameof(ControlledDocument), doc.Id, new { doc.DocNumber, doc.CurrentVersionNo });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> UploadNewVersionAsync(Actor actor, Guid id, NewVersionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsManage);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status == ControlledDocumentStatus.Archived)
            throw new BusinessRuleException("document.archived", "Archived documents cannot accept new versions.");
        if (doc.CheckedOutBy is { } holder && holder != actor.UserId)
            throw new ConflictException("document.checked_out", "This document is checked out by another user.");

        var prepared = PrepareFile(input.FileName, input.ContentBase64);
        var revisionNotes = CleanText(input.RevisionNotes, 1000);
        var now = DateTimeOffset.UtcNow;
        var nextVersionNo = doc.CurrentVersionNo + 1;

        var version = new DocumentVersion
        {
            DocumentId = doc.Id,
            VersionNo = nextVersionNo,
            FileName = prepared.FileName,
            ContentType = prepared.ContentType,
            SizeBytes = prepared.Bytes.Length,
            Sha256 = prepared.Sha256,
            RevisionNotes = revisionNotes,
            Status = DocumentVersionStatus.Draft,
            UploadedBy = actor.UserId,
            UploadedAt = now,
        };
        version.StorageKey = BuildStorageKey(actor.CompanyId, doc.Id, nextVersionNo, version.Id, now);

        using (var ms = new MemoryStream(prepared.Bytes, writable: false))
            await storage.SaveAsync(version.StorageKey, ms, ct);

        db.DocumentVersions.Add(version);
        if (!doc.Versions.Contains(version)) doc.Versions.Add(version);
        doc.CurrentVersionNo = nextVersionNo;
        doc.CheckedOutBy = null;
        doc.CheckedOutAt = null;
        doc.RejectionNotes = null;
        if (input.ExpiryDate is { } exp) doc.ExpiryDate = exp;
        doc.Status = ControlledDocumentStatus.Draft;

        var detail = revisionNotes is null
            ? $"Uploaded v{nextVersionNo} ({prepared.FileName}, {prepared.Bytes.Length} bytes)"
            : $"Uploaded v{nextVersionNo} ({prepared.FileName}): {revisionNotes}";
        AddAuditEvent(doc, actor, nextVersionNo, "NewVersion", detail, now);
        audit.Add(actor.CompanyId, "document.new_version", nameof(ControlledDocument), doc.Id,
            new { doc.DocNumber, VersionNo = nextVersionNo, prepared.FileName, SizeBytes = prepared.Bytes.Length, prepared.Sha256 });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> SubmitForReviewAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsManage);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status == ControlledDocumentStatus.InReview)
            return await MapDetailAsync(doc, ct);
        if (doc.Status != ControlledDocumentStatus.Draft)
            throw new BusinessRuleException("document.state", $"Only a Draft document can be submitted for review (current: {doc.Status}).");
        if (doc.CheckedOutBy is { } holder && holder != actor.UserId)
            throw new ConflictException("document.checked_out", "This document is checked out by another user.");

        var now = DateTimeOffset.UtcNow;
        doc.CheckedOutBy = null;
        doc.CheckedOutAt = null;
        doc.RejectionNotes = null;
        doc.Status = ControlledDocumentStatus.InReview;

        var current = doc.Versions.FirstOrDefault(v => v.VersionNo == doc.CurrentVersionNo);
        if (current is not null) current.Status = DocumentVersionStatus.InReview;

        AddAuditEvent(doc, actor, doc.CurrentVersionNo, "SubmittedForReview", $"Submitted v{doc.CurrentVersionNo} for approval", now);
        audit.Add(actor.CompanyId, "document.submitted", nameof(ControlledDocument), doc.Id, new { doc.DocNumber, doc.CurrentVersionNo });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> ApproveAndPublishAsync(Actor actor, Guid id, string? notes = null, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsApprove);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status != ControlledDocumentStatus.InReview)
            throw new BusinessRuleException("document.state", $"Only a document in review can be approved and published (current: {doc.Status}).");

        var current = doc.Versions.FirstOrDefault(v => v.VersionNo == doc.CurrentVersionNo)
            ?? throw new BusinessRuleException("document.version_missing", "Current document version could not be found.");

        var requireApproval = await db.Companies.AsNoTracking()
            .Where(c => c.Id == actor.CompanyId)
            .Select(c => c.RequireJournalApproval)
            .FirstAsync(ct);

        if (requireApproval && current.UploadedBy == actor.UserId)
            throw new BusinessRuleException("document.self_approval", "Maker-checker policy prevents the uploader of the current version from approving and publishing it.");

        var now = DateTimeOffset.UtcNow;
        foreach (var prev in doc.Versions.Where(v => v.VersionNo != doc.CurrentVersionNo && v.Status == DocumentVersionStatus.Published))
            prev.Status = DocumentVersionStatus.Superseded;

        current.Status = DocumentVersionStatus.Published;
        doc.Status = ControlledDocumentStatus.Published;
        doc.ApprovedBy = actor.UserId;
        doc.ApprovedAt = now;
        doc.RejectionNotes = null;
        doc.CheckedOutBy = null;
        doc.CheckedOutAt = null;

        var cleanNotes = CleanText(notes, 1000);
        AddAuditEvent(doc, actor, doc.CurrentVersionNo, "Approved", cleanNotes ?? $"Approved and published v{doc.CurrentVersionNo}", now);
        audit.Add(actor.CompanyId, "document.approved", nameof(ControlledDocument), doc.Id, new { doc.DocNumber, doc.CurrentVersionNo, notes = cleanNotes });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> RejectAsync(Actor actor, Guid id, string? notes, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsApprove);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status != ControlledDocumentStatus.InReview)
            throw new BusinessRuleException("document.state", $"Only a document in review can be rejected (current: {doc.Status}).");

        var reason = CleanText(notes, 1000) ?? throw new BusinessRuleException("document.rejection_notes", "Rejection notes are required.");
        var now = DateTimeOffset.UtcNow;

        doc.Status = ControlledDocumentStatus.Draft;
        doc.RejectionNotes = reason;
        var current = doc.Versions.FirstOrDefault(v => v.VersionNo == doc.CurrentVersionNo);
        if (current is not null) current.Status = DocumentVersionStatus.Rejected;

        AddAuditEvent(doc, actor, doc.CurrentVersionNo, "Rejected", reason, now);
        audit.Add(actor.CompanyId, "document.rejected", nameof(ControlledDocument), doc.Id, new { doc.DocNumber, doc.CurrentVersionNo, reason });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> RestoreVersionAsync(Actor actor, Guid id, int versionNo, string? notes = null, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsApprove);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status == ControlledDocumentStatus.Archived)
            throw new BusinessRuleException("document.archived", "Archived documents cannot be restored.");

        var source = doc.Versions.FirstOrDefault(v => v.VersionNo == versionNo)
            ?? throw new NotFoundException($"Version {versionNo} not found.");

        // Validate that the prior version's stored binary still exists and matches its recorded SHA-256 hash.
        if (!storage.IsConfigured) throw new StorageNotConfiguredException();
        await using (var stream = await storage.OpenReadAsync(source.StorageKey, ct))
        {
            using var verify = new MemoryStream();
            await stream.CopyToAsync(verify, ct);
            var hash = ComputeSha256(verify.GetBuffer(), (int)verify.Length);
            if (verify.Length != source.SizeBytes || !string.Equals(hash, source.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new BusinessRuleException("document.integrity", "The selected prior version failed SHA-256 integrity verification and cannot be restored.");
        }

        var now = DateTimeOffset.UtcNow;
        var nextVersionNo = doc.CurrentVersionNo + 1;
        var cleanNotes = CleanText(notes, 900);
        var revNotes = cleanNotes is null ? $"Restored from v{versionNo}" : $"Restored from v{versionNo}: {cleanNotes}";

        foreach (var prev in doc.Versions.Where(v => v.Status == DocumentVersionStatus.Published))
            prev.Status = DocumentVersionStatus.Superseded;

        var restored = new DocumentVersion
        {
            DocumentId = doc.Id,
            VersionNo = nextVersionNo,
            FileName = source.FileName,
            ContentType = source.ContentType,
            SizeBytes = source.SizeBytes,
            Sha256 = source.Sha256,
            StorageKey = source.StorageKey,
            RevisionNotes = CleanText(revNotes, 1000),
            Status = DocumentVersionStatus.Published,
            UploadedBy = actor.UserId,
            UploadedAt = now,
        };

        db.DocumentVersions.Add(restored);
        if (!doc.Versions.Contains(restored)) doc.Versions.Add(restored);
        doc.CurrentVersionNo = nextVersionNo;
        doc.Status = ControlledDocumentStatus.Published;
        doc.ApprovedBy = actor.UserId;
        doc.ApprovedAt = now;
        doc.CheckedOutBy = null;
        doc.CheckedOutAt = null;
        doc.RejectionNotes = null;

        AddAuditEvent(doc, actor, nextVersionNo, "Restored", revNotes, now);
        audit.Add(actor.CompanyId, "document.restored", nameof(ControlledDocument), doc.Id,
            new { doc.DocNumber, RestoredFromVersion = versionNo, NewVersionNo = nextVersionNo });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<ControlledDocumentDetailDto> ArchiveAsync(Actor actor, Guid id, string? notes = null, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsApprove);
        var doc = await LoadTrackedAsync(actor, id, ct);
        if (doc.Status == ControlledDocumentStatus.Archived)
            return await MapDetailAsync(doc, ct);

        var now = DateTimeOffset.UtcNow;
        var cleanNotes = CleanText(notes, 1000);
        doc.Status = ControlledDocumentStatus.Archived;
        doc.CheckedOutBy = null;
        doc.CheckedOutAt = null;

        AddAuditEvent(doc, actor, doc.CurrentVersionNo, "Archived", cleanNotes ?? "Document archived", now);
        audit.Add(actor.CompanyId, "document.archived", nameof(ControlledDocument), doc.Id, new { doc.DocNumber, notes = cleanNotes });

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(doc, ct);
    }

    public async Task<DocumentDownload> DownloadVersionAsync(Actor actor, Guid id, int versionNo, CancellationToken ct = default)
    {
        actor.Require(Permissions.DocumentsView);
        var doc = await db.ControlledDocuments
            .AsNoTracking()
            .Include(d => d.Versions)
            .FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Document not found.");

        if (!CanAccess(actor, doc))
            throw new ForbiddenException("You do not have access to this document.");

        var version = doc.Versions.FirstOrDefault(v => v.VersionNo == versionNo)
            ?? throw new NotFoundException($"Version {versionNo} not found.");

        if (!storage.IsConfigured) throw new StorageNotConfiguredException();

        await using var stream = await storage.OpenReadAsync(version.StorageKey, ct);
        var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        var hash = ComputeSha256(copy.GetBuffer(), (int)copy.Length);
        if (copy.Length != version.SizeBytes || !string.Equals(hash, version.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("document.integrity", "The stored file does not match its recorded SHA-256 hash.");

        var now = DateTimeOffset.UtcNow;
        db.DocumentAuditEvents.Add(new DocumentAuditEvent
        {
            CompanyId = actor.CompanyId,
            DocumentId = doc.Id,
            VersionNo = version.VersionNo,
            Action = "Downloaded",
            ActorUserId = actor.UserId,
            Detail = CleanText($"Downloaded v{version.VersionNo} ({version.FileName})", 1000),
            OccurredAt = now,
        });
        await db.SaveChangesAsync(ct);

        copy.Position = 0;
        return new DocumentDownload(copy, version.FileName, version.ContentType);
    }

    private async Task<ControlledDocument> LoadTrackedAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var doc = await db.ControlledDocuments
            .Include(d => d.Versions)
            .Include(d => d.AuditEvents)
            .FirstOrDefaultAsync(d => d.Id == id && d.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Document not found.");

        if (!CanAccess(actor, doc))
            throw new ForbiddenException("You do not have access to this document.");

        return doc;
    }

    private void AddAuditEvent(ControlledDocument doc, Actor actor, int? versionNo, string action, string? detail, DateTimeOffset now)
    {
        var ev = new DocumentAuditEvent
        {
            CompanyId = actor.CompanyId,
            DocumentId = doc.Id,
            VersionNo = versionNo,
            Action = action,
            ActorUserId = actor.UserId,
            Detail = CleanText(detail, 1000),
            OccurredAt = now,
        };
        db.DocumentAuditEvents.Add(ev);
        if (!doc.AuditEvents.Contains(ev)) doc.AuditEvents.Add(ev);
    }

    private async Task<string> GenerateDocNumberAsync(Guid companyId, DocumentCategory category, CancellationToken ct)
    {
        var prefix = category == DocumentCategory.Engineering ? "DRW" : "DOC";
        var prefixDash = prefix + "-";
        var existing = await db.ControlledDocuments.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.DocNumber.StartsWith(prefixDash))
            .Select(d => d.DocNumber)
            .ToListAsync(ct);

        var max = 0;
        foreach (var num in existing)
        {
            var suffix = num[prefixDash.Length..];
            if (int.TryParse(suffix, out var parsed) && parsed > max) max = parsed;
        }
        return $"{prefixDash}{max + 1:D4}";
    }

    private sealed record PreparedFile(string FileName, string ContentType, byte[] Bytes, string Sha256);

    private PreparedFile PrepareFile(string? rawFileName, string? contentBase64)
    {
        if (!storage.IsConfigured) throw new StorageNotConfiguredException();
        if (string.IsNullOrWhiteSpace(rawFileName))
            throw new BusinessRuleException("document.file_name", "File name is required.");

        var cleanName = FileTypes.CleanName(rawFileName);
        var allowed = DocumentFileTypes.ForName(cleanName)
            ?? throw new BusinessRuleException("document.file_type",
                $"File type is not allowed. Allowed extensions: {string.Join(", ", DocumentFileTypes.All.Select(t => t.Extension))}.");

        if (string.IsNullOrWhiteSpace(contentBase64))
            throw new BusinessRuleException("document.empty", "File content is required.");

        // Strip optional data URI prefix (e.g., "data:application/pdf;base64,...") if sent by a client.
        var b64 = contentBase64.Trim();
        var commaIdx = b64.IndexOf(',');
        if (b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && commaIdx >= 0)
            b64 = b64[(commaIdx + 1)..];

        // Quick upper-bound check before allocating decoded bytes.
        var approxBytes = (long)b64.Length * 3 / 4;
        if (approxBytes > MaxBytes + 4)
            throw new BusinessRuleException("document.too_large", $"The file exceeds the maximum allowed size of {MaxBytes / (1024 * 1024)} MB.");

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(b64);
        }
        catch (FormatException)
        {
            throw new BusinessRuleException("document.invalid_base64", "File content is not valid base64.");
        }

        if (bytes.Length == 0)
            throw new BusinessRuleException("document.empty", "The uploaded file is empty.");
        if (bytes.Length > MaxBytes)
            throw new BusinessRuleException("document.too_large", $"The file exceeds the maximum allowed size of {MaxBytes / (1024 * 1024)} MB.");

        var head = bytes.AsSpan(0, Math.Min(bytes.Length, 4096));
        if (!DocumentFileTypes.Matches(allowed, head))
            throw new BusinessRuleException("document.content_mismatch", $"The file's content does not match its {allowed.Label} extension.");

        var hash = ComputeSha256(bytes, bytes.Length);
        return new PreparedFile(cleanName, allowed.ContentType, bytes, hash);
    }

    private async Task<ControlledDocumentDetailDto> MapDetailAsync(ControlledDocument doc, CancellationToken ct)
    {
        var userIds = new HashSet<Guid>();
        if (doc.CreatedBy is { } cb) userIds.Add(cb);
        if (doc.CheckedOutBy is { } co) userIds.Add(co);
        if (doc.ApprovedBy is { } ab) userIds.Add(ab);
        if (doc.RenewalOwnerUserId is { } ro) userIds.Add(ro);
        foreach (var v in doc.Versions) userIds.Add(v.UploadedBy);
        foreach (var ev in doc.AuditEvents) userIds.Add(ev.ActorUserId);

        var names = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var alert = ComputeExpiryAlert(doc.ExpiryDate, today);
        int? daysLeft = doc.ExpiryDate is { } exp ? exp.DayNumber - today.DayNumber : null;

        var versions = doc.Versions
            .OrderByDescending(v => v.VersionNo)
            .Select(v => new DocumentVersionDto(
                v.Id, v.VersionNo, v.FileName, v.ContentType, v.SizeBytes, v.Sha256,
                v.RevisionNotes, v.Status, v.UploadedBy, names.GetValueOrDefault(v.UploadedBy), v.UploadedAt))
            .ToList();

        var events = doc.AuditEvents
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Select(e => new DocumentAuditEventDto(
                e.Id, e.VersionNo, e.Action, e.ActorUserId, names.GetValueOrDefault(e.ActorUserId), e.Detail, e.OccurredAt))
            .ToList();

        return new ControlledDocumentDetailDto(
            doc.Id, doc.DocNumber, doc.Title, doc.Category, doc.Tags, doc.Description,
            doc.LinkedEntityType, doc.LinkedEntityId, doc.AccessScope, doc.RequiredPermission,
            doc.CurrentVersionNo, doc.Status, doc.ExpiryDate, alert, daysLeft,
            doc.RenewalOwnerUserId, doc.RenewalOwnerUserId is { } roId ? names.GetValueOrDefault(roId) : null,
            doc.CheckedOutBy, doc.CheckedOutBy is { } coId ? names.GetValueOrDefault(coId) : null, doc.CheckedOutAt,
            doc.ApprovedBy, doc.ApprovedBy is { } abId ? names.GetValueOrDefault(abId) : null, doc.ApprovedAt,
            doc.RejectionNotes,
            doc.CreatedBy, doc.CreatedBy is { } cbId ? names.GetValueOrDefault(cbId) : null,
            doc.CreatedAt, doc.UpdatedAt,
            versions, events);
    }

    private static string BuildStorageKey(Guid companyId, Guid docId, int versionNo, Guid versionId, DateTimeOffset now) =>
        $"dms/{companyId:N}/{now:yyyy}/{now:MM}/{docId:N}/v{versionNo}-{versionId:N}";

    private static string ComputeSha256(byte[] buffer, int length) =>
        Convert.ToHexString(SHA256.HashData(new ReadOnlySpan<byte>(buffer, 0, length))).ToLowerInvariant();

    private static string? CleanText(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }
}
