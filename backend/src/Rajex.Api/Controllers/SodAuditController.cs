using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sod-audit")]
public class SodAuditController(SodAuditService sod) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet]
    public async Task<IActionResult> Get(
        Guid companyId,
        [FromQuery] bool includeAdministrator = true,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var report = await sod.EvaluateAsync(Actor, includeAdministrator, ct);
        if (!CsvExport.IsCsv(format)) return Ok(report);

        string[] header =
        [
            "Scope",
            "Subject",
            "Email",
            "Branch Scope",
            "Rule Code",
            "Domain",
            "Severity",
            "Permission A",
            "Permission B",
            "Roles Granting A",
            "Roles Granting B",
            "Cross-Role",
            "Administrator",
            "Description",
            "Mitigation",
        ];

        var userRows = report.UserConflicts.Select(c => new object?[]
        {
            "User",
            c.FullName,
            c.Email,
            c.BranchScope,
            c.RuleCode,
            c.Domain,
            c.Severity,
            c.PermissionA,
            c.PermissionB,
            string.Join("; ", c.RolesGrantingA),
            string.Join("; ", c.RolesGrantingB),
            c.IsCrossRole ? "Yes" : "No",
            c.HoldsAdministratorRole ? "Yes" : "No",
            c.Description,
            c.Mitigation,
        });

        var roleRows = report.RoleConflicts.Select(c => new object?[]
        {
            "Role",
            c.RoleName,
            "",
            "Company role",
            c.RuleCode,
            c.Domain,
            c.Severity,
            c.PermissionA,
            c.PermissionB,
            c.RoleName,
            c.RoleName,
            "No",
            c.IsSystemAdminRole ? "Yes" : "No",
            c.Description,
            c.Mitigation,
        });

        return CsvExport.File(this, "sod-audit.csv", header, userRows.Concat(roleRows));
    }
}
