using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Security;

namespace Rajex.Infrastructure.Services;

public record RoleGrant(Guid RoleId, Guid? BranchId);
public record CompanyUser(Guid Id, string Email, string FullName, bool IsActive, DateTimeOffset? LastLoginAt, IReadOnlyList<RoleGrantView> Roles);
public record RoleGrantView(Guid RoleId, string RoleName, Guid? BranchId);
public record CreateCompanyUserRequest(string Email, string FullName, string? InitialPassword, IReadOnlyList<RoleGrant> Roles);
public record RoleInput(string Name, string? Description, decimal? ApprovalLimit, IReadOnlyList<string> Permissions);

public class UserAdminService(RajexDbContext db, AuditWriter audit, PasswordService passwords, SessionService sessions)
{
    public static string Normalize(string email) => email.Trim().ToUpperInvariant();

    public async Task<List<CompanyUser>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersView);
        var grants = await (from g in db.UserCompanyRoles join r in db.Roles on g.RoleId equals r.Id
                            where g.CompanyId == actor.CompanyId select new { g.UserId, g.RoleId, r.Name, g.BranchId }).ToListAsync(ct);
        var ids = grants.Select(g => g.UserId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).OrderBy(u => u.FullName).ToListAsync(ct);
        return users.Select(u => new CompanyUser(u.Id, u.Email, u.FullName, u.IsActive, u.LastLoginAt,
            grants.Where(g => g.UserId == u.Id).Select(g => new RoleGrantView(g.RoleId, g.Name, g.BranchId)).ToList())).ToList();
    }

    /// <summary>Adds a user to the company. An existing account with the same email is linked rather than duplicated.</summary>
    public async Task<CompanyUser> AddAsync(Actor actor, CreateCompanyUserRequest req, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersManage);
        if (req.Roles.Count == 0) throw new BusinessRuleException("user.no_roles", "Assign at least one role.");
        var normalized = Normalize(req.Email);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (user is null)
        {
            if (string.IsNullOrEmpty(req.InitialPassword)) throw new BusinessRuleException("user.password_required", "An initial password is required for a new user.");
            PasswordService.EnsureStrong(req.InitialPassword);
            user = new User { Email = req.Email.Trim(), NormalizedEmail = normalized, FullName = req.FullName.Trim() };
            user.PasswordHash = passwords.Hash(user, req.InitialPassword);
            db.Users.Add(user);
        }
        else if (await db.UserCompanyRoles.AnyAsync(g => g.UserId == user.Id && g.CompanyId == actor.CompanyId, ct))
            throw new ConflictException("user.already_member", "This user already has access to the company.");

        await AddGrantsAsync(actor, user.Id, req.Roles, ct);
        audit.Add(actor.CompanyId, "user.added", nameof(User), user.Id, new { user.Email, roles = req.Roles });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ListAsync(actor, ct)).First(u => u.Id == user.Id);
    }

    public async Task SetRolesAsync(Actor actor, Guid userId, IReadOnlyList<RoleGrant> roles, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.UserCompanyRoles.Where(g => g.UserId == userId && g.CompanyId == actor.CompanyId).ToListAsync(ct);
        if (existing.Count == 0) throw new NotFoundException("User not found in this company.");
        db.UserCompanyRoles.RemoveRange(existing);
        await db.SaveChangesAsync(ct);
        await AddGrantsAsync(actor, userId, roles, ct);
        await db.SaveChangesAsync(ct);
        await EnsureAdministratorRemainsAsync(actor.CompanyId, ct);
        audit.Add(actor.CompanyId, "user.roles_changed", nameof(User), userId, new { roles });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Removes all of the user's access to this company and revokes their sessions.</summary>
    public async Task RemoveAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersManage);
        if (userId == actor.UserId) throw new BusinessRuleException("user.self_remove", "You cannot remove your own access.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.UserCompanyRoles.Where(g => g.UserId == userId && g.CompanyId == actor.CompanyId).ToListAsync(ct);
        if (existing.Count == 0) throw new NotFoundException("User not found in this company.");
        db.UserCompanyRoles.RemoveRange(existing);
        await db.SaveChangesAsync(ct);
        await EnsureAdministratorRemainsAsync(actor.CompanyId, ct);
        await RevokeSessionsAsync(userId, "access removed", ct);
        audit.Add(actor.CompanyId, "user.removed", nameof(User), userId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Signs the user out everywhere: every session and refresh token is revoked and access tokens stop working.</summary>
    public Task<int> RevokeSessionsAsync(Guid userId, string reason, CancellationToken ct) => sessions.RevokeAllAsync(userId, null, reason, ct);

    /// <summary>A company member's signed-in devices, for administrators of that company.</summary>
    public async Task<List<SessionView>> SessionsAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersView);
        await EnsureMemberAsync(actor, userId, ct);
        return await sessions.ListAsync(userId, null, ct);
    }

    /// <summary>Signs a company member out of every device (e.g. a lost phone or a suspected compromise).</summary>
    public async Task<int> RevokeMemberSessionsAsync(Actor actor, Guid userId, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersManage);
        await EnsureMemberAsync(actor, userId, ct);
        var n = await sessions.RevokeAllAsync(userId, null, "revoked by administrator", ct);
        audit.Add(actor.CompanyId, "user.sessions_revoked", nameof(User), userId, new { sessions = n });
        await db.SaveChangesAsync(ct);
        return n;
    }

    private async Task EnsureMemberAsync(Actor actor, Guid userId, CancellationToken ct)
    {
        if (!await db.UserCompanyRoles.AnyAsync(g => g.UserId == userId && g.CompanyId == actor.CompanyId, ct))
            throw new NotFoundException("User not found in this company.");
    }

    private async Task AddGrantsAsync(Actor actor, Guid userId, IReadOnlyList<RoleGrant> roles, CancellationToken ct)
    {
        var roleIds = roles.Select(r => r.RoleId).Distinct().ToList();
        if (await db.Roles.CountAsync(r => roleIds.Contains(r.Id) && r.CompanyId == actor.CompanyId, ct) != roleIds.Count)
            throw new BusinessRuleException("user.role_missing", "A role was not found in this company.");
        var branchIds = roles.Where(r => r.BranchId is not null).Select(r => r.BranchId!.Value).Distinct().ToList();
        if (await db.Branches.CountAsync(b => branchIds.Contains(b.Id) && b.CompanyId == actor.CompanyId, ct) != branchIds.Count)
            throw new BusinessRuleException("user.branch_missing", "A branch was not found in this company.");
        foreach (var r in roles.Distinct())
            db.UserCompanyRoles.Add(new UserCompanyRole { UserId = userId, CompanyId = actor.CompanyId, RoleId = r.RoleId, BranchId = r.BranchId });
    }

    /// <summary>Prevents lock-out: at least one active user must keep the system Administrator role for all branches.</summary>
    private async Task EnsureAdministratorRemainsAsync(Guid companyId, CancellationToken ct)
    {
        var ok = await (from g in db.UserCompanyRoles join r in db.Roles on g.RoleId equals r.Id join u in db.Users on g.UserId equals u.Id
                        where g.CompanyId == companyId && r.IsSystem && r.Name == "Administrator" && g.BranchId == null && u.IsActive
                        select g).AnyAsync(ct);
        if (!ok) throw new BusinessRuleException("user.last_admin", "At least one active Administrator (all branches) must remain.");
    }

    // ------------------------------------------------------------------ roles

    public Task<List<Role>> RolesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.UsersView);
        return db.Roles.AsNoTracking().Include(r => r.Permissions).Where(r => r.CompanyId == actor.CompanyId).OrderBy(r => r.Name).ToListAsync(ct);
    }

    public async Task<Role> SaveRoleAsync(Actor actor, Guid? id, RoleInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.RolesManage);
        var unknown = input.Permissions.Where(p => !Permissions.All.ContainsKey(p)).ToList();
        if (unknown.Count > 0) throw new BusinessRuleException("role.unknown_permission", $"Unknown permission(s): {string.Join(", ", unknown)}");
        if (input.ApprovalLimit is < 0) throw new BusinessRuleException("role.limit", "Approval limit cannot be negative.");
        var name = input.Name.Trim();
        if (await db.Roles.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Name == name && r.Id != id, ct))
            throw new ConflictException("role.duplicate", $"A role named '{name}' already exists.");

        Role role;
        if (id is null) { role = new Role { CompanyId = actor.CompanyId }; db.Roles.Add(role); }
        else
        {
            role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Role not found.");
            if (role.IsSystem) throw new BusinessRuleException("role.system", "The Administrator role cannot be modified.");
            db.RolePermissions.RemoveRange(role.Permissions);
            role.Permissions.Clear();
        }
        role.Name = name; role.Description = input.Description; role.ApprovalLimit = input.ApprovalLimit;
        foreach (var p in input.Permissions.Distinct()) role.Permissions.Add(new RolePermission { RoleId = role.Id, Permission = p });
        audit.Add(actor.CompanyId, id is null ? "role.created" : "role.updated", nameof(Role), role.Id, input);
        await db.SaveChangesAsync(ct);
        return role;
    }
}
