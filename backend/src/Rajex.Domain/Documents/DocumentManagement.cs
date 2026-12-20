using Rajex.Domain.Common;

namespace Rajex.Domain.Documents;

public enum DocumentCategory { Finance, Procurement, Manufacturing, Engineering, Quality, Hr, Ehs, Legal, Partner }
public enum DocumentAccessScope { Company, RoleRestricted, Confidential }
public enum ControlledDocumentStatus { Draft, InReview, Published, Archived }
public enum DocumentVersionStatus { Draft, InReview, Published, Superseded, Rejected }

/// <summary>
/// Controlled document in the Document Management System (Module 18) and PLM Drawing Register (Module 15.4).
/// Binary versions live in the configured IFileStorage; access, versioning, approval, expiry and audit are enforced server-side.
/// </summary>
public class ControlledDocument : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string DocNumber { get; set; } = "";
    public string Title { get; set; } = "";
    public DocumentCategory Category { get; set; } = DocumentCategory.Engineering;
    public string? Tags { get; set; }
    public string? Description { get; set; }
    /// <summary>Optional business entity type this document belongs to (e.g. item, bom, engineering-change, employee, project, customer, supplier).</summary>
    public string? LinkedEntityType { get; set; }
    public Guid? LinkedEntityId { get; set; }
    public DocumentAccessScope AccessScope { get; set; } = DocumentAccessScope.Company;
    /// <summary>Comma-separated permission codes required when AccessScope is RoleRestricted (e.g. "hr.personal,payroll.view").</summary>
    public string? RequiredPermission { get; set; }
    public int CurrentVersionNo { get; set; } = 1;
    public ControlledDocumentStatus Status { get; set; } = ControlledDocumentStatus.Draft;
    public DateOnly? ExpiryDate { get; set; }
    public Guid? RenewalOwnerUserId { get; set; }
    public Guid? CheckedOutBy { get; set; }
    public DateTimeOffset? CheckedOutAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? RejectionNotes { get; set; }
    public List<DocumentVersion> Versions { get; set; } = [];
    public List<DocumentAuditEvent> AuditEvents { get; set; } = [];
}

public class DocumentVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentId { get; set; }
    public int VersionNo { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public string? RevisionNotes { get; set; }
    public DocumentVersionStatus Status { get; set; } = DocumentVersionStatus.Draft;
    public Guid UploadedBy { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
}

public class DocumentAuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public Guid DocumentId { get; set; }
    public int? VersionNo { get; set; }
    public string Action { get; set; } = "";
    public Guid ActorUserId { get; set; }
    public string? Detail { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}
