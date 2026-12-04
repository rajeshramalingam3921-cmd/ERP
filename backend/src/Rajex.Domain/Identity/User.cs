using Rajex.Domain.Common;

namespace Rajex.Domain.Identity;

public class User : Entity
{
    public string Email { get; set; } = "";
    public string NormalizedEmail { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    /// <summary>Platform administrator: may create companies. Does not by itself grant access to company data.</summary>
    public bool IsSystemAdmin { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutEnd { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
}

/// <summary>Roles are company-scoped. Template roles are created for each new company.</summary>
public class Role : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    /// <summary>Maximum journal value this role may approve. Null = unlimited.</summary>
    public decimal? ApprovalLimit { get; set; }
    public List<RolePermission> Permissions { get; set; } = [];
}

public class RolePermission
{
    public Guid RoleId { get; set; }
    public string Permission { get; set; } = "";
}

/// <summary>Grants a user a role in a company, optionally restricted to one branch (null = all branches).</summary>
public class UserCompanyRole : Entity, ICompanyOwned
{
    public Guid UserId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid RoleId { get; set; }
    public Guid? BranchId { get; set; }
}

public class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    /// <summary>SHA-256 hash of the token; the raw token is never stored.</summary>
    public string TokenHash { get; set; } = "";
    public Guid FamilyId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedReason { get; set; }
    public Guid? ReplacedById { get; set; }
    public string? CreatedByIp { get; set; }
}
