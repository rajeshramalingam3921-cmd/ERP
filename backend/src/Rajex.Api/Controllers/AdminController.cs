using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Audit;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class AdminController(UserAdminService users, RajexDbContext db) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("users")]
    public Task<List<CompanyUser>> Users(Guid companyId, CancellationToken ct) => users.ListAsync(Actor, ct);

    [HttpPost("users")]
    public Task<CompanyUser> AddUser(Guid companyId, AddUserBody b, CancellationToken ct) =>
        users.AddAsync(Actor, new CreateCompanyUserRequest(b.Email, b.FullName, b.InitialPassword, b.Roles.Select(r => new RoleGrant(r.RoleId, r.BranchId)).ToList()), ct);

    [HttpPut("users/{userId:guid}/roles")]
    public async Task<IActionResult> SetRoles(Guid companyId, Guid userId, SetRolesBody b, CancellationToken ct)
    {
        await users.SetRolesAsync(Actor, userId, b.Roles.Select(r => new RoleGrant(r.RoleId, r.BranchId)).ToList(), ct);
        return NoContent();
    }

    [HttpGet("users/{userId:guid}/sessions")]
    public Task<List<SessionView>> UserSessions(Guid companyId, Guid userId, CancellationToken ct) => users.SessionsAsync(Actor, userId, ct);

    /// <summary>Signs the member out of every browser and device.</summary>
    [HttpPost("users/{userId:guid}/sessions/revoke")]
    public async Task<object> RevokeUserSessions(Guid companyId, Guid userId, CancellationToken ct) => new { revoked = await users.RevokeMemberSessionsAsync(Actor, userId, ct) };

    [HttpDelete("users/{userId:guid}")]
    public async Task<IActionResult> RemoveUser(Guid companyId, Guid userId, CancellationToken ct)
    {
        await users.RemoveAsync(Actor, userId, ct);
        return NoContent();
    }

    [HttpGet("roles")]
    public async Task<IEnumerable<object>> Roles(Guid companyId, CancellationToken ct) =>
        (await users.RolesAsync(Actor, ct)).Select(r => new { r.Id, r.Name, r.Description, r.IsSystem, r.ApprovalLimit, permissions = r.Permissions.Select(p => p.Permission).Order() });

    [HttpPost("roles")]
    public async Task<object> CreateRole(Guid companyId, RoleBody b, CancellationToken ct)
    {
        var r = await users.SaveRoleAsync(Actor, null, new RoleInput(b.Name, b.Description, b.ApprovalLimit, b.Permissions), ct);
        return new { r.Id, r.Name };
    }

    [HttpPut("roles/{roleId:guid}")]
    public async Task<object> UpdateRole(Guid companyId, Guid roleId, RoleBody b, CancellationToken ct)
    {
        var r = await users.SaveRoleAsync(Actor, roleId, new RoleInput(b.Name, b.Description, b.ApprovalLimit, b.Permissions), ct);
        return new { r.Id, r.Name };
    }

    [HttpGet("audit-logs")]
    public async Task<Paged<AuditLog>> AuditLogs(Guid companyId, string? entityType, string? entityId, int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        Actor.Require(Permissions.AuditView);
        var q = db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == companyId);
        if (!string.IsNullOrEmpty(entityType)) q = q.Where(a => a.EntityType == entityType);
        if (!string.IsNullOrEmpty(entityId)) q = q.Where(a => a.EntityId == entityId);
        var p = new PageRequest(page, pageSize);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(a => a.Id).Skip(p.Skip).Take(p.SafeSize).ToListAsync(ct);
        return new Paged<AuditLog>(items, p.SafePage, p.SafeSize, total);
    }
}
