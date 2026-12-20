using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Ehs;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Ehs;

namespace Rajex.Api.Controllers;

/// <summary>Module 16 — Environment, Health &amp; Safety (EHS). Switchable optional module ("EHS").</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/ehs")]
public class EhsController(EhsService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("dashboard")]
    public Task<EhsDashboardView> Dashboard(Guid companyId, [FromQuery] Guid? branchId, CancellationToken ct) =>
        svc.GetDashboardAsync(Actor, branchId, ct);

    // ------------------------------------------------------------------ Incidents & Near-Misses

    [HttpGet("incidents")]
    public async Task<IActionResult> Incidents(
        Guid companyId,
        [FromQuery] IncidentKind? kind,
        [FromQuery] IncidentSeverity? severity,
        [FromQuery] IncidentStatus? status,
        [FromQuery] Guid? branchId,
        [FromQuery] string? search,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var items = await svc.ListIncidentsAsync(Actor, kind, severity, status, branchId, search, ct);
        if (!ReportExport.IsExport(format)) return Ok(items);
        var subtitle = "Safety incidents & near-misses" + await ReportExport.BranchSuffixAsync(this, branchId);
        return await ReportExport.FileAsync(
            this,
            format,
            $"ehs-incidents_{DateOnly.FromDateTime(DateTime.UtcNow):yyyyMMdd}",
            "Safety Incidents & Near-Misses",
            subtitle,
            ["Number", "Branch", "Occurred At", "Kind", "Severity", "Status", "Location", "Title", "Injury", "Property Damage", "Confidential", "Root Cause"],
            items.Select(x => new object?[]
            {
                x.Number,
                x.BranchCode,
                x.OccurredAt.ToString("yyyy-MM-dd HH:mm"),
                x.Kind.ToString(),
                x.Severity.ToString(),
                x.Status.ToString(),
                x.Location,
                x.Title,
                x.InjuryReported ? "Yes" : "No",
                x.PropertyDamage ? "Yes" : "No",
                x.IsConfidential ? "Yes" : "No",
                x.RootCause ?? "",
            }));
    }

    [HttpGet("incidents/{id:guid}")]
    public Task<SafetyIncidentView> Incident(Guid companyId, Guid id, CancellationToken ct) =>
        svc.GetIncidentAsync(Actor, id, ct);

    [HttpPost("incidents")]
    public async Task<ActionResult<SafetyIncidentView>> ReportIncident(Guid companyId, ReportIncidentInput input, CancellationToken ct)
    {
        var created = await svc.ReportIncidentAsync(Actor, input, ct);
        return CreatedAtAction(nameof(Incident), new { companyId, id = created.Id }, created);
    }

    [HttpPost("incidents/{id:guid}/investigate")]
    public Task<SafetyIncidentView> InvestigateIncident(Guid companyId, Guid id, InvestigateIncidentInput input, CancellationToken ct) =>
        svc.InvestigateIncidentAsync(Actor, id, input, ct);

    [HttpPost("incidents/{id:guid}/close")]
    public Task<SafetyIncidentView> CloseIncident(Guid companyId, Guid id, [FromBody] CloseIncidentInput? input = null, CancellationToken ct = default) =>
        svc.CloseIncidentAsync(Actor, id, input ?? new CloseIncidentInput(), ct);

    // ------------------------------------------------------------------ Hazards & 5x5 Risk Matrix

    [HttpGet("hazards")]
    public Task<List<HazardRiskView>> Hazards(
        Guid companyId,
        [FromQuery] HazardStatus? status,
        [FromQuery] Guid? branchId,
        [FromQuery] bool? highRiskOnly,
        [FromQuery] bool? overdueOnly,
        CancellationToken ct) =>
        svc.ListHazardsAsync(Actor, status, branchId, highRiskOnly, overdueOnly, ct);

    [HttpPost("hazards")]
    public async Task<ActionResult<HazardRiskView>> CreateHazard(Guid companyId, HazardRiskInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.SaveHazardAsync(Actor, null, input, ct));

    [HttpPut("hazards/{id:guid}")]
    public Task<HazardRiskView> UpdateHazard(Guid companyId, Guid id, HazardRiskInput input, CancellationToken ct) =>
        svc.SaveHazardAsync(Actor, id, input, ct);

    // ------------------------------------------------------------------ Safety Inspections

    [HttpGet("inspections")]
    public Task<List<SafetyInspectionView>> Inspections(
        Guid companyId,
        [FromQuery] SafetyInspectionStatus? status,
        [FromQuery] Guid? branchId,
        CancellationToken ct) =>
        svc.ListInspectionsAsync(Actor, status, branchId, ct);

    [HttpPost("inspections")]
    public async Task<ActionResult<SafetyInspectionView>> ScheduleInspection(Guid companyId, ScheduleInspectionInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.ScheduleInspectionAsync(Actor, input, ct));

    [HttpPost("inspections/{id:guid}/complete")]
    public Task<SafetyInspectionView> CompleteInspection(Guid companyId, Guid id, CompleteInspectionInput input, CancellationToken ct) =>
        svc.CompleteInspectionAsync(Actor, id, input, ct);

    // ------------------------------------------------------------------ EHS CAPA

    [HttpGet("capas")]
    public async Task<IActionResult> Capas(
        Guid companyId,
        [FromQuery] EhsCapaStatus? status,
        [FromQuery] bool? overdueOnly,
        [FromQuery] Guid? branchId,
        [FromQuery] string? format,
        CancellationToken ct)
    {
        var items = await svc.ListCapasAsync(Actor, status, overdueOnly, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(items);
        var subtitle = "EHS Corrective & Preventive Actions" + await ReportExport.BranchSuffixAsync(this, branchId);
        return await ReportExport.FileAsync(
            this,
            format,
            $"ehs-capas_{DateOnly.FromDateTime(DateTime.UtcNow):yyyyMMdd}",
            "EHS CAPA Register",
            subtitle,
            ["Number", "Branch", "Type", "Priority", "Title", "Owner", "Due Date", "Status", "Overdue", "Linked Ref", "Completion Notes", "Verification Notes"],
            items.Select(x => new object?[]
            {
                x.Number,
                x.BranchCode,
                x.ActionType.ToString(),
                x.Priority.ToString(),
                x.Title,
                x.OwnerName,
                x.DueDate,
                x.Status.ToString(),
                x.IsOverdue ? $"Yes ({x.DaysOverdue}d)" : "No",
                string.Join(" / ", new[] { x.IncidentNumber, x.InspectionNumber, x.HazardCode }.Where(s => !string.IsNullOrEmpty(s))),
                x.CompletionNotes ?? "",
                x.VerificationNotes ?? "",
            }));
    }

    [HttpPost("capas")]
    public async Task<ActionResult<EhsCapaView>> CreateCapa(Guid companyId, CreateCapaInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.CreateCapaAsync(Actor, input, ct));

    [HttpPost("capas/{id:guid}/start")]
    public Task<EhsCapaView> StartCapa(Guid companyId, Guid id, CancellationToken ct) =>
        svc.StartCapaAsync(Actor, id, ct);

    [HttpPost("capas/{id:guid}/complete")]
    public Task<EhsCapaView> CompleteCapa(Guid companyId, Guid id, CompleteCapaInput input, CancellationToken ct) =>
        svc.CompleteCapaAsync(Actor, id, input, ct);

    [HttpPost("capas/{id:guid}/verify")]
    public Task<EhsCapaView> VerifyCapa(Guid companyId, Guid id, [FromBody] VerifyCapaInput? input = null, CancellationToken ct = default) =>
        svc.VerifyCapaAsync(Actor, id, input ?? new VerifyCapaInput(), ct);

    // ------------------------------------------------------------------ Environmental Permits

    [HttpGet("permits")]
    public Task<List<EnvironmentalPermitView>> Permits(
        Guid companyId,
        [FromQuery] EnvironmentalCategory? category,
        [FromQuery] PermitStatus? status,
        [FromQuery] string? expiryAlert,
        [FromQuery] Guid? branchId,
        CancellationToken ct) =>
        svc.ListPermitsAsync(Actor, category, status, expiryAlert, branchId, ct);

    [HttpPost("permits")]
    public async Task<ActionResult<EnvironmentalPermitView>> CreatePermit(Guid companyId, EnvironmentalPermitInput input, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await svc.SavePermitAsync(Actor, null, input, ct));

    [HttpPut("permits/{id:guid}")]
    public Task<EnvironmentalPermitView> UpdatePermit(Guid companyId, Guid id, EnvironmentalPermitInput input, CancellationToken ct) =>
        svc.SavePermitAsync(Actor, id, input, ct);
}
