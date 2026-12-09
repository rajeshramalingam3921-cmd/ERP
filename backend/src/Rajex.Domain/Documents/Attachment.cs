namespace Rajex.Domain.Documents;

/// <summary>
/// A file attached to a business document (a supplier's bill scan, a signed challan, a contract). The bytes live in the file
/// store under <see cref="StorageKey"/>; the row records who added it, its size and SHA-256 hash. The database lets only the
/// removal fields change, once: a removed attachment is hidden but kept, with who removed it and why.
/// </summary>
public class Attachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public Guid? BranchId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public string? Description { get; set; }
    public Guid UploadedBy { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public Guid? RemovedBy { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public string? RemovalReason { get; set; }
}
