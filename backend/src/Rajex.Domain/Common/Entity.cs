namespace Rajex.Domain.Common;

/// <summary>Base type for persisted entities. Audit columns are populated by the persistence layer.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Entities owned by a single company. Every query on these must filter by CompanyId.</summary>
public interface ICompanyOwned
{
    Guid CompanyId { get; }
}

/// <summary>A company-owned document that belongs to one branch; used where access follows the document's branch.</summary>
public interface IBranchDocument : ICompanyOwned
{
    Guid Id { get; }
    Guid BranchId { get; }
}
