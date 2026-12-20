using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public class PermissionService(RajexDbContext db)
{
    /// <summary>
    /// Resolves the actor for a company, or null when the user has no active access to it.
    /// Inactive users and inactive companies yield no access.
    /// </summary>
    public async Task<Actor?> ResolveAsync(Guid userId, Guid companyId, CancellationToken ct = default)
    {
        var grants = await (
            from ucr in db.UserCompanyRoles
            join u in db.Users on ucr.UserId equals u.Id
            join c in db.Companies on ucr.CompanyId equals c.Id
            join r in db.Roles on ucr.RoleId equals r.Id
            where ucr.UserId == userId && ucr.CompanyId == companyId && u.IsActive && c.IsActive
            select new { ucr.RoleId, ucr.BranchId, r.ApprovalLimit }).ToListAsync(ct);
        if (grants.Count == 0) return null;

        var roleIds = grants.Select(g => g.RoleId).Distinct().ToList();
        var perms = await db.RolePermissions.Where(p => roleIds.Contains(p.RoleId))
            .Select(p => new { p.RoleId, p.Permission }).ToListAsync(ct);
        var permSet = perms.Select(p => p.Permission).ToHashSet();

        IReadOnlyCollection<Guid>? scope = grants.Any(g => g.BranchId is null)
            ? null
            : grants.Select(g => g.BranchId!.Value).Distinct().ToList();

        // A role's approval limit applies to every approval it grants (journals, purchasing, payments, sales, inventory).
        string[] approvals = [Permissions.JournalApprove, Permissions.PurchaseApprove, Permissions.PaymentsApprove, Permissions.SalesApprove, Permissions.InventoryApprove];
        var approverRoles = perms.Where(p => approvals.Contains(p.Permission)).Select(p => p.RoleId).ToHashSet();
        var limits = grants.Where(g => approverRoles.Contains(g.RoleId)).Select(g => g.ApprovalLimit).ToList();
        var unlimited = limits.Any(l => l is null);
        var limit = unlimited || limits.Count == 0 ? null : limits.Max();

        return new Actor(userId, companyId, permSet, scope, limit, unlimited);
    }
}
