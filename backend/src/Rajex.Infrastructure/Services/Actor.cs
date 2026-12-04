using Rajex.Domain.Common;

namespace Rajex.Infrastructure.Services;

/// <summary>
/// The authenticated user acting within one company, with permissions resolved from the database for this request.
/// </summary>
public sealed record Actor(Guid UserId, Guid CompanyId, IReadOnlySet<string> Permissions, IReadOnlyCollection<Guid>? BranchScope, decimal? ApprovalLimit, bool HasUnlimitedApproval)
{
    public bool Has(string permission) => Permissions.Contains(permission);

    public void Require(string permission)
    {
        if (!Has(permission)) throw new ForbiddenException($"Missing permission '{permission}'.");
    }

    /// <summary>Null scope means access to all branches of the company.</summary>
    public bool CanAccessBranch(Guid branchId) => BranchScope is null || BranchScope.Contains(branchId);

    public void RequireBranch(Guid branchId)
    {
        if (!CanAccessBranch(branchId)) throw new ForbiddenException("You do not have access to this branch.");
    }
}

public record PageRequest(int Page = 1, int PageSize = 50)
{
    public int SafePage => Math.Max(1, Page);
    public int SafeSize => Math.Clamp(PageSize, 1, 200);
    public int Skip => (SafePage - 1) * SafeSize;
}

public record Paged<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
