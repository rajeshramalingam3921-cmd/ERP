using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Ehs;
using Rajex.Infrastructure.Services.Ehs;

namespace Rajex.Api.Controllers;

/// <summary>Environment, health and safety: incidents, actions, permits to work, safety inspections, environmental readings and the summary.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/ehs")]
public class EhsController(EhsSupport support, EhsActionService actions, EhsIncidentService incidents, EhsPermitService permits,
    EhsInspectionService inspections, EhsEnvironmentService environment, EhsReportService reports) : PurchasingControllerBase
{
    [HttpGet("lookups")] public Task<EhsLookups> Lookups(Guid companyId, CancellationToken ct) => support.LookupsAsync(Actor, ct);

    [HttpGet("summary")]
    public Task<EhsSummary> Summary(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? branchId,
        [FromQuery] decimal? hoursWorked, CancellationToken ct) => reports.SummaryAsync(Actor, from, to, branchId, hoursWorked, ct);

    // Incidents
    [HttpGet("incidents")]
    public Task<IReadOnlyList<IncidentView>> Incidents(Guid companyId, [FromQuery] IncidentStatus? status, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        CancellationToken ct) => incidents.ListAsync(Actor, status, from, to, ct);
    [HttpGet("incidents/{id:guid}")] public Task<IncidentView> Incident(Guid companyId, Guid id, CancellationToken ct) => incidents.GetAsync(Actor, id, ct);

    [HttpPost("incidents")]
    public async Task<ActionResult<IncidentView>> Report(Guid companyId, IncidentInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await incidents.ReportAsync(Actor, b, Key(key), ct);
        return Created(nameof(Incident), companyId, v.Id, v, replayed);
    }

    [HttpPut("incidents/{id:guid}")] public Task<IncidentView> UpdateIncident(Guid companyId, Guid id, IncidentInput b, CancellationToken ct) => incidents.UpdateAsync(Actor, id, b, ct);
    [HttpPut("incidents/{id:guid}/investigation")]
    public Task<IncidentView> Investigate(Guid companyId, Guid id, IncidentInvestigationInput b, CancellationToken ct) => incidents.InvestigateAsync(Actor, id, b.RootCause, ct);
    [HttpPost("incidents/{id:guid}/actions")]
    public Task<IncidentView> AddIncidentAction(Guid companyId, Guid id, EhsActionInput b, CancellationToken ct) => incidents.AddActionAsync(Actor, id, b, ct);
    [HttpPost("incidents/{id:guid}/close")]
    public Task<IncidentView> CloseIncident(Guid companyId, Guid id, IncidentCloseInput b, CancellationToken ct) => incidents.CloseAsync(Actor, id, b.Note, ct);
    [HttpPost("incidents/{id:guid}/cancel")]
    public Task<IncidentView> CancelIncident(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => incidents.CancelAsync(Actor, id, b.Reason, ct);

    // Action tracker
    [HttpGet("actions")]
    public Task<List<EhsActionView>> Actions(Guid companyId, [FromQuery] EhsActionStatus? status, [FromQuery] bool overdue, CancellationToken ct) =>
        actions.ListAsync(Actor, status, overdue, ct);
    [HttpPut("actions/{id:guid}")] public Task<EhsActionView> UpdateAction(Guid companyId, Guid id, EhsActionInput b, CancellationToken ct) => actions.UpdateAsync(Actor, id, b, ct);
    [HttpPost("actions/{id:guid}/done")]
    public Task<EhsActionView> CompleteAction(Guid companyId, Guid id, EhsActionDoneInput b, CancellationToken ct) => actions.CompleteAsync(Actor, id, b.Outcome, ct);
    [HttpPost("actions/{id:guid}/cancel")]
    public Task<EhsActionView> CancelAction(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => actions.CancelAsync(Actor, id, b.Reason, ct);

    // Permits to work
    [HttpGet("permits")]
    public Task<IReadOnlyList<PermitView>> Permits(Guid companyId, [FromQuery] PermitStatus? status, CancellationToken ct) => permits.ListAsync(Actor, status, ct);
    [HttpGet("permits/{id:guid}")] public Task<PermitView> Permit(Guid companyId, Guid id, CancellationToken ct) => permits.GetAsync(Actor, id, ct);

    [HttpPost("permits")]
    public async Task<ActionResult<PermitView>> CreatePermit(Guid companyId, PermitInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await permits.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Permit), companyId, v.Id, v, replayed);
    }

    [HttpPut("permits/{id:guid}")] public Task<PermitView> UpdatePermit(Guid companyId, Guid id, PermitInput b, CancellationToken ct) => permits.UpdateAsync(Actor, id, b, ct);
    [HttpPost("permits/{id:guid}/request")] public Task<PermitView> RequestPermit(Guid companyId, Guid id, CancellationToken ct) => permits.RequestAsync(Actor, id, ct);
    [HttpPost("permits/{id:guid}/approve")]
    public Task<PermitView> ApprovePermit(Guid companyId, Guid id, PermitDecisionInput b, CancellationToken ct) => permits.ApproveAsync(Actor, id, b.Note, ct);
    [HttpPost("permits/{id:guid}/reject")]
    public Task<PermitView> RejectPermit(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => permits.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("permits/{id:guid}/close")]
    public Task<PermitView> ClosePermit(Guid companyId, Guid id, PermitCloseInput b, CancellationToken ct) => permits.CloseAsync(Actor, id, b.Note, ct);
    [HttpPost("permits/{id:guid}/cancel")]
    public Task<PermitView> CancelPermit(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => permits.CancelAsync(Actor, id, b.Reason, ct);

    // Checklists and safety inspections
    [HttpGet("checklists")] public Task<IReadOnlyList<ChecklistView>> Checklists(Guid companyId, CancellationToken ct) => inspections.ChecklistsAsync(Actor, ct);
    [HttpPost("checklists")] public Task<ChecklistView> CreateChecklist(Guid companyId, ChecklistInput b, CancellationToken ct) => inspections.SaveChecklistAsync(Actor, null, b, ct);
    [HttpPut("checklists/{id:guid}")]
    public Task<ChecklistView> UpdateChecklist(Guid companyId, Guid id, ChecklistInput b, CancellationToken ct) => inspections.SaveChecklistAsync(Actor, id, b, ct);

    [HttpGet("inspections")]
    public Task<IReadOnlyList<SafetyInspectionView>> Inspections(Guid companyId, [FromQuery] SafetyInspectionStatus? status, CancellationToken ct) =>
        inspections.ListAsync(Actor, status, ct);
    [HttpGet("inspections/{id:guid}")] public Task<SafetyInspectionView> Inspection(Guid companyId, Guid id, CancellationToken ct) => inspections.GetAsync(Actor, id, ct);

    [HttpPost("inspections")]
    public async Task<ActionResult<SafetyInspectionView>> CreateInspection(Guid companyId, SafetyInspectionInput b, [FromHeader(Name = "Idempotency-Key")] string? key,
        CancellationToken ct)
    {
        var (v, replayed) = await inspections.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Inspection), companyId, v.Id, v, replayed);
    }

    [HttpPut("inspections/{id:guid}/results")]
    public Task<SafetyInspectionView> SaveResults(Guid companyId, Guid id, InspectionResultsInput b, CancellationToken ct) => inspections.SaveResultsAsync(Actor, id, b, ct);
    [HttpPost("inspections/{id:guid}/complete")]
    public Task<SafetyInspectionView> CompleteInspection(Guid companyId, Guid id, InspectionCompleteInput b, CancellationToken ct) => inspections.CompleteAsync(Actor, id, b, ct);
    [HttpPost("inspections/{id:guid}/cancel")]
    public Task<SafetyInspectionView> CancelInspection(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => inspections.CancelAsync(Actor, id, b.Reason, ct);

    // Environmental monitoring (manual entry)
    [HttpGet("parameters")] public Task<IReadOnlyList<EnvParameterView>> Parameters(Guid companyId, CancellationToken ct) => environment.ParametersAsync(Actor, ct);
    [HttpPost("parameters")]
    public Task<EnvParameterView> CreateParameter(Guid companyId, EnvParameterInput b, CancellationToken ct) => environment.SaveParameterAsync(Actor, null, b, ct);
    [HttpPut("parameters/{id:guid}")]
    public Task<EnvParameterView> UpdateParameter(Guid companyId, Guid id, EnvParameterInput b, CancellationToken ct) => environment.SaveParameterAsync(Actor, id, b, ct);

    [HttpGet("readings")]
    public Task<IReadOnlyList<EnvReadingView>> Readings(Guid companyId, [FromQuery] Guid? parameterId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to,
        [FromQuery] bool exceeded, CancellationToken ct) => environment.ReadingsAsync(Actor, parameterId, from, to, exceeded, ct);

    [HttpPost("readings")]
    public async Task<ActionResult<EnvReadingView>> RecordReading(Guid companyId, EnvReadingInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await environment.RecordAsync(Actor, b, Key(key), ct);
        if (replayed) { Response.Headers["Idempotent-Replayed"] = "true"; return Ok(v); }
        return StatusCode(StatusCodes.Status201Created, v);
    }

    [HttpPost("readings/{id:guid}/cancel")]
    public Task<EnvReadingView> CancelReading(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => environment.CancelAsync(Actor, id, b.Reason, ct);
    [HttpPost("readings/{id:guid}/action")]
    public Task<EnvReadingView> RaiseReadingAction(Guid companyId, Guid id, EhsActionInput b, CancellationToken ct) => environment.RaiseActionAsync(Actor, id, b, ct);
}
