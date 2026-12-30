using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>Custom Report Builder &amp; Saved Reports (Module 11.9). Add ?format=csv, xlsx or pdf on /run to export.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/report-builder")]
public class ReportBuilderController(ReportBuilderService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("sources")]
    public IReadOnlyList<ReportSourceDef> Sources(Guid companyId) => svc.GetSources(Actor);

    [HttpGet("run")]
    public async Task<IActionResult> Run(
        Guid companyId,
        [FromQuery] string source = "",
        [FromQuery] string? columns = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        [FromQuery] string? groupBy = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] bool sortDesc = true,
        [FromQuery] int limit = ReportBuilderService.MaxRows,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var cols = string.IsNullOrWhiteSpace(columns)
            ? null
            : columns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var query = new ReportBuilderQuery(source, cols, from, to, status, search, groupBy, sortBy, sortDesc, limit);
        var result = await svc.RunAsync(Actor, query, ct);

        if (!ReportExport.IsExport(format))
            return Ok(result);

        var parts = new List<string>();
        if (from.HasValue && to.HasValue) parts.Add($"{from.Value:dd MMM yyyy} to {to.Value:dd MMM yyyy}");
        else if (from.HasValue) parts.Add($"From {from.Value:dd MMM yyyy}");
        else if (to.HasValue) parts.Add($"Through {to.Value:dd MMM yyyy}");
        if (!string.IsNullOrWhiteSpace(status)) parts.Add($"Status: {Wording.Words(status.Trim())}");
        if (!string.IsNullOrWhiteSpace(result.GroupBy)) parts.Add($"Grouped by: {result.Columns.FirstOrDefault(c => c.Key == result.GroupBy)?.Label ?? result.GroupBy}");
        parts.Add($"{result.RowCount} row(s)");
        var subtitle = string.Join(" · ", parts);

        var header = result.Columns.Select(c => c.Label).ToArray();
        var exportRows = result.Rows
            .Select(row => result.Columns.Select(col => ReportBuilderService.Shown(col, row.GetValueOrDefault(col.Key))).ToArray())
            .ToList();

        if (result.Totals.Count > 0)
        {
            var totalRow = new object?[result.Columns.Count];
            var labelled = false;
            for (var i = 0; i < result.Columns.Count; i++)
            {
                var col = result.Columns[i];
                if (result.Totals.TryGetValue(col.Key, out var total))
                {
                    totalRow[i] = total;
                }
                else if (!labelled)
                {
                    totalRow[i] = "TOTAL";
                    labelled = true;
                }
            }
            if (!labelled && totalRow.Length > 0) totalRow[0] = "TOTAL";
            exportRows.Add(totalRow);
        }

        var fileName = $"report_{result.DataSource}_{CompanyClock.Local(DateTimeOffset.UtcNow):yyyyMMdd_HHmm}";
        return await ReportExport.FileAsync(this, format, fileName, result.SourceLabel, subtitle, header, exportRows);
    }

    [HttpGet("saved")]
    public Task<IReadOnlyList<SavedReportDto>> ListSaved(Guid companyId, CancellationToken ct) =>
        svc.ListSavedAsync(Actor, ct);

    [HttpPost("saved")]
    public async Task<ActionResult<SavedReportDto>> CreateSaved(Guid companyId, SaveReportInput input, CancellationToken ct)
    {
        var created = await svc.CreateSavedAsync(Actor, input, ct);
        return Created($"/api/v1/companies/{companyId}/report-builder/saved/{created.Id}", created);
    }

    [HttpPut("saved/{id:guid}")]
    public Task<SavedReportDto> UpdateSaved(Guid companyId, Guid id, SaveReportInput input, CancellationToken ct) =>
        svc.UpdateSavedAsync(Actor, id, input, ct);

    [HttpDelete("saved/{id:guid}")]
    public async Task<IActionResult> DeleteSaved(Guid companyId, Guid id, CancellationToken ct)
    {
        await svc.DeleteSavedAsync(Actor, id, ct);
        return NoContent();
    }
}
