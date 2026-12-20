using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public sealed record SodRule(
    string Code,
    string Domain,
    string Severity,
    string PermissionA,
    string PermissionB,
    string Description,
    string Mitigation);

public sealed record SodRoleConflict(
    Guid RoleId,
    string RoleName,
    bool IsSystem,
    bool IsSystemAdminRole,
    string RuleCode,
    string Domain,
    string Severity,
    string PermissionA,
    string PermissionB,
    string Description,
    string Mitigation);

public sealed record SodUserConflict(
    Guid UserId,
    string FullName,
    string Email,
    Guid? BranchId,
    string BranchScope,
    bool HoldsAdministratorRole,
    string RuleCode,
    string Domain,
    string Severity,
    string PermissionA,
    string PermissionB,
    string Description,
    string Mitigation,
    IReadOnlyList<string> RolesGrantingA,
    IReadOnlyList<string> RolesGrantingB,
    bool IsCrossRole);

public sealed record SodSummary(
    int TotalRules,
    int ActiveUsers,
    int UsersWithConflicts,
    int NonAdminUsersWithConflicts,
    int TotalUserConflicts,
    int HighSeverityUserConflicts,
    int RolesWithConflicts,
    int NonAdminRolesWithConflicts,
    DateTimeOffset EvaluatedAtUtc);

public sealed record SodAuditReport(
    bool IncludeAdministrator,
    SodSummary Summary,
    IReadOnlyList<SodRule> Rules,
    IReadOnlyList<SodRoleConflict> RoleConflicts,
    IReadOnlyList<SodUserConflict> UserConflicts);

/// <summary>
/// Evaluates Segregation of Duties (SoD) conflicts across a company's role definitions and active user role grants,
/// respecting branch-scoped role assignments so disjoint branch assignments do not create false positives.
/// </summary>
public class SodAuditService(RajexDbContext db)
{
    public static readonly IReadOnlyList<SodRule> Rules =
    [
        new(
            "SOD-01",
            "Finance — GL",
            "High",
            Permissions.JournalCreate,
            Permissions.JournalApprove,
            "Journal maker and approver combined",
            "Runtime maker-checker enforced on JournalService — creator cannot approve own journal"),
        new(
            "SOD-02",
            "Finance — GL",
            "High",
            Permissions.JournalCreate,
            Permissions.JournalPost,
            "Journal creator can post directly without independent approval",
            "Company RequireJournalApproval policy overrides direct posting"),
        new(
            "SOD-03",
            "AP / Treasury",
            "High",
            Permissions.SuppliersBank,
            Permissions.PaymentsApprove,
            "Vendor bank account editor and payment approver combined",
            "Runtime maker-checker enforced on SupplierBankService — requester cannot approve own bank change"),
        new(
            "SOD-04",
            "AP / Treasury",
            "High",
            Permissions.PaymentsCreate,
            Permissions.PaymentsApprove,
            "Payment creator and payment approver combined",
            "Runtime maker-checker enforced on SupplierPaymentService & PaymentProposalService"),
        new(
            "SOD-05",
            "Procurement",
            "High",
            Permissions.PurchaseCreate,
            Permissions.PurchaseApprove,
            "PO/PR creator and approver combined",
            "Runtime maker-checker enforced on RequisitionService, PurchaseOrderService, PurchaseOrderAmendmentService"),
        new(
            "SOD-06",
            "Procurement — 3-Way Control",
            "High",
            Permissions.PurchaseReceive,
            Permissions.PurchaseInvoice,
            "Goods receipt (GRN) receiver and supplier invoice booker combined",
            "Separate Storekeeper and Accounts Payable roles recommended; 3-way match tolerances enforced"),
        new(
            "SOD-07",
            "Payroll",
            "High",
            Permissions.PayrollManage,
            Permissions.PayrollApprove,
            "Payroll preparer and payroll approver combined",
            "Runtime maker-checker enforced on PayrollService"),
        new(
            "SOD-08",
            "Fixed Assets",
            "High",
            Permissions.AssetsManage,
            Permissions.AssetsApprove,
            "Fixed asset requester and approver combined",
            "Runtime maker-checker enforced on AssetService"),
        new(
            "SOD-09",
            "Inventory",
            "Medium",
            Permissions.InventoryAdjust,
            Permissions.InventoryApprove,
            "Stock adjustment creator and approver combined",
            "Runtime maker-checker enforced on StockAdjustmentService"),
        new(
            "SOD-10",
            "Sales & AR",
            "Medium",
            Permissions.SalesCreate,
            Permissions.SalesApprove,
            "Sales order creator and credit-override/approver combined",
            "Runtime maker-checker enforced on SalesOrderService"),
        new(
            "SOD-11",
            "Sales & AR",
            "Medium",
            Permissions.SalesInvoice,
            Permissions.ReceiptsCreate,
            "Sales billing and customer receipt collection combined",
            "Bank reconciliation and AR aging review recommended"),
        new(
            "SOD-12",
            "Budgets",
            "Medium",
            Permissions.BudgetManage,
            Permissions.BudgetApprove,
            "Budget preparer and approver combined",
            "Runtime maker-checker enforced on BudgetService"),
        new(
            "SOD-13",
            "Engineering / PLM",
            "Medium",
            Permissions.PlmManage,
            Permissions.PlmApprove,
            "Engineering change (ECO) requester and approver combined",
            "Runtime maker-checker enforced on EngineeringChangeService"),
        new(
            "SOD-14",
            "Identity & Governance",
            "High",
            Permissions.RolesManage,
            Permissions.PaymentsApprove,
            "Role administrator also holds payment approval authority",
            "Restrict Administrator role to break-glass / IT accounts; review audit log regularly"),
        new(
            "SOD-15",
            "HR & Payroll",
            "Medium",
            Permissions.HrManage,
            Permissions.PayrollManage,
            "Employee master creator and payroll preparer combined (ghost-employee risk)",
            "Separate HR and Payroll roles + independent payroll.approve sign-off"),
    ];

    public async Task<SodAuditReport> EvaluateAsync(Actor actor, bool includeAdministrator = true, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.UsersView) && !actor.Has(Permissions.AuditView))
            actor.Require(Permissions.UsersView);

        var roles = await db.Roles.AsNoTracking()
            .Include(r => r.Permissions)
            .Where(r => r.CompanyId == actor.CompanyId)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        var branches = await db.Branches.AsNoTracking()
            .Where(b => b.CompanyId == actor.CompanyId)
            .OrderBy(b => b.Code)
            .ToListAsync(ct);

        var grants = await db.UserCompanyRoles.AsNoTracking()
            .Where(g => g.CompanyId == actor.CompanyId)
            .ToListAsync(ct);

        var userIds = grants.Select(g => g.UserId).Distinct().ToList();
        var activeUsers = userIds.Count == 0
            ? new List<User>()
            : await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id) && u.IsActive)
                .OrderBy(u => u.FullName)
                .ThenBy(u => u.Email)
                .ToListAsync(ct);

        var roleById = roles.ToDictionary(r => r.Id);
        var permsByRole = roles.ToDictionary(
            r => r.Id,
            r => r.Permissions.Select(p => p.Permission).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var branchById = branches.ToDictionary(b => b.Id);

        // 1. Role-level conflicts
        var roleConflicts = new List<SodRoleConflict>();
        foreach (var role in roles)
        {
            var isSystemAdmin = IsSystemAdminRole(role);
            if (!includeAdministrator && isSystemAdmin) continue;

            var permSet = permsByRole[role.Id];
            foreach (var rule in Rules)
            {
                if (permSet.Contains(rule.PermissionA) && permSet.Contains(rule.PermissionB))
                {
                    roleConflicts.Add(new SodRoleConflict(
                        role.Id,
                        role.Name,
                        role.IsSystem,
                        isSystemAdmin,
                        rule.Code,
                        rule.Domain,
                        rule.Severity,
                        rule.PermissionA,
                        rule.PermissionB,
                        rule.Description,
                        rule.Mitigation));
                }
            }
        }

        roleConflicts = roleConflicts
            .OrderBy(c => c.IsSystemAdminRole)
            .ThenBy(c => SeverityRank(c.Severity))
            .ThenBy(c => c.RoleName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.RuleCode, StringComparer.Ordinal)
            .ToList();

        // 2. User-level branch-scoped conflicts
        var grantsByUser = grants.GroupBy(g => g.UserId).ToDictionary(g => g.Key, g => g.ToList());
        var userConflicts = new List<SodUserConflict>();

        foreach (var user in activeUsers)
        {
            if (!grantsByUser.TryGetValue(user.Id, out var rawGrants)) continue;

            var resolvedGrants = new List<(Role Role, Guid? BranchId)>();
            foreach (var grant in rawGrants)
            {
                if (roleById.TryGetValue(grant.RoleId, out var role))
                    resolvedGrants.Add((role, grant.BranchId));
            }
            if (resolvedGrants.Count == 0) continue;

            var holdsAdmin = resolvedGrants.Any(g => IsSystemAdminRole(g.Role));
            var effectiveGrants = includeAdministrator
                ? resolvedGrants
                : resolvedGrants.Where(g => !IsSystemAdminRole(g.Role)).ToList();

            if (effectiveGrants.Count == 0) continue;

            var allBranchGrants = effectiveGrants.Where(g => g.BranchId is null).ToList();
            var specificBranchIds = effectiveGrants
                .Where(g => g.BranchId is not null)
                .Select(g => g.BranchId!.Value)
                .Distinct()
                .OrderBy(id => branchById.TryGetValue(id, out var b) ? b.Code : id.ToString(), StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var rule in Rules)
            {
                // First evaluate all-branch grants: if both permissions apply across all branches,
                // report once at company scope instead of duplicating per branch.
                var allA = allBranchGrants.Where(g => permsByRole[g.Role.Id].Contains(rule.PermissionA)).ToList();
                var allB = allBranchGrants.Where(g => permsByRole[g.Role.Id].Contains(rule.PermissionB)).ToList();
                if (allA.Count > 0 && allB.Count > 0)
                {
                    AddUserConflict(userConflicts, user, null, "All branches", holdsAdmin, rule, allA, allB);
                    continue;
                }

                // Otherwise evaluate each branch where the user holds a branch-scoped role grant,
                // combining that branch's grants with any all-branch grants.
                foreach (var branchId in specificBranchIds)
                {
                    var scopedGrants = allBranchGrants
                        .Concat(effectiveGrants.Where(g => g.BranchId == branchId))
                        .ToList();
                    var scopedA = scopedGrants.Where(g => permsByRole[g.Role.Id].Contains(rule.PermissionA)).ToList();
                    var scopedB = scopedGrants.Where(g => permsByRole[g.Role.Id].Contains(rule.PermissionB)).ToList();

                    if (scopedA.Count > 0 && scopedB.Count > 0)
                    {
                        var scopeLabel = branchById.TryGetValue(branchId, out var branch)
                            ? $"{branch.Code} — {branch.Name}"
                            : branchId.ToString();
                        AddUserConflict(userConflicts, user, branchId, scopeLabel, holdsAdmin, rule, scopedA, scopedB);
                    }
                }
            }
        }

        userConflicts = userConflicts
            .OrderBy(c => c.HoldsAdministratorRole)
            .ThenBy(c => SeverityRank(c.Severity))
            .ThenBy(c => c.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.BranchScope, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.RuleCode, StringComparer.Ordinal)
            .ToList();

        var summary = new SodSummary(
            TotalRules: Rules.Count,
            ActiveUsers: activeUsers.Count,
            UsersWithConflicts: userConflicts.Select(c => c.UserId).Distinct().Count(),
            NonAdminUsersWithConflicts: userConflicts.Where(c => !c.HoldsAdministratorRole).Select(c => c.UserId).Distinct().Count(),
            TotalUserConflicts: userConflicts.Count,
            HighSeverityUserConflicts: userConflicts.Count(c => string.Equals(c.Severity, "High", StringComparison.OrdinalIgnoreCase)),
            RolesWithConflicts: roleConflicts.Select(c => c.RoleId).Distinct().Count(),
            NonAdminRolesWithConflicts: roleConflicts.Where(c => !c.IsSystemAdminRole).Select(c => c.RoleId).Distinct().Count(),
            EvaluatedAtUtc: DateTimeOffset.UtcNow);

        return new SodAuditReport(includeAdministrator, summary, Rules, roleConflicts, userConflicts);
    }

    private static bool IsSystemAdminRole(Role role) =>
        role.IsSystem && string.Equals(role.Name, "Administrator", StringComparison.Ordinal);

    private static int SeverityRank(string severity) =>
        string.Equals(severity, "High", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

    private static void AddUserConflict(
        List<SodUserConflict> target,
        User user,
        Guid? branchId,
        string branchScope,
        bool holdsAdministratorRole,
        SodRule rule,
        List<(Role Role, Guid? BranchId)> grantsA,
        List<(Role Role, Guid? BranchId)> grantsB)
    {
        var roleIdsA = grantsA.Select(x => x.Role.Id).ToHashSet();
        var roleIdsB = grantsB.Select(x => x.Role.Id).ToHashSet();
        var isCrossRole = !roleIdsA.Overlaps(roleIdsB);

        var rolesGrantingA = grantsA
            .Select(x => x.Role.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var rolesGrantingB = grantsB
            .Select(x => x.Role.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        target.Add(new SodUserConflict(
            user.Id,
            user.FullName,
            user.Email,
            branchId,
            branchScope,
            holdsAdministratorRole,
            rule.Code,
            rule.Domain,
            rule.Severity,
            rule.PermissionA,
            rule.PermissionB,
            rule.Description,
            rule.Mitigation,
            rolesGrantingA,
            rolesGrantingB,
            isCrossRole));
    }
}
