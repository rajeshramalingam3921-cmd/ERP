using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Enterprise;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Manufacturing;
using Rajex.Infrastructure.Services.Tally;

namespace Rajex.Api.Controllers;

// -------------------- Tally XML Import & Export --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/tally-xml")]
public class TallyXmlController(TallyXmlService svc, TallyExportService export) : PurchasingControllerBase
{
    public record TallyXmlImportBody(string XmlContent, bool DryRun = true, bool SkipExisting = true);

    [HttpGet("export/masters")]
    public async Task<IActionResult> ExportMasters(Guid companyId, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to, CancellationToken ct)
    {
        var (bytes, name) = await export.MastersAsync(Actor, from, to, ct);
        return File(bytes, "application/xml", name);
    }

    [HttpGet("export/vouchers")]
    public async Task<IActionResult> ExportVouchers(Guid companyId, [FromQuery, BindRequired] DateOnly from, [FromQuery, BindRequired] DateOnly to, CancellationToken ct)
    {
        var (bytes, name) = await export.VouchersAsync(Actor, from, to, ct);
        return File(bytes, "application/xml", name);
    }

    [HttpPost("import/masters")]
    public Task<TallyXmlImportResult> ImportMasters(Guid companyId, TallyXmlImportBody body, CancellationToken ct) =>
        svc.ImportMastersXmlAsync(Actor, body.XmlContent, body.DryRun, body.SkipExisting, ct);
}

// -------------------- Job Work / Subcontracting & GST ITC-04 --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/job-work")]
public class JobWorkController(JobWorkService svc) : PurchasingControllerBase
{
    public record DispatchBody(DateOnly? DispatchDate);

    [HttpGet]
    public Task<List<JobWorkOrderView>> List(Guid companyId, [FromQuery] JobWorkStatus? status, CancellationToken ct) =>
        svc.ListAsync(Actor, status, ct);

    [HttpGet("{id:guid}")]
    public Task<JobWorkOrderView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<JobWorkOrderView>> Create(Guid companyId, JobWorkCreateInput body, CancellationToken ct)
    {
        var created = await svc.CreateAsync(Actor, body, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = created.Id }, created);
    }

    [HttpPost("{id:guid}/dispatch")]
    public Task<JobWorkOrderView> Dispatch(Guid companyId, Guid id, DispatchBody? body, CancellationToken ct) =>
        svc.DispatchAsync(Actor, id, body?.DispatchDate, ct);

    [HttpPost("{id:guid}/receive")]
    public Task<JobWorkOrderView> Receive(Guid companyId, Guid id, JobWorkReceiveInput body, CancellationToken ct) =>
        svc.ReceiveAsync(Actor, id, body, ct);

    [HttpGet("itc04")]
    public async Task<IActionResult> Itc04(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] string? format = null, CancellationToken ct = default)
    {
        var r = await svc.Itc04ReportAsync(Actor, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"gst-itc04_{from:yyyyMMdd}_{to:yyyyMMdd}", "GST ITC-04 Job Work Register",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy} · {r.TotalChallans} challans ({r.OverdueChallans} overdue)",
            ["Challan #", "Dispatch date", "Job worker", "GSTIN", "Kind", "Return by", "Finished item", "Dispatched value", "Planned", "Received", "Pending", "Received value", "Status"],
            r.Rows.Select(x => new object?[] { x.ChallanNumber, x.DispatchDate, x.JobWorkerName, x.JobWorkerGstin, x.MaterialKind.ToString(),
                x.StatutoryReturnBy, x.FinishedItem, x.DispatchedValue, x.PlannedOutputQty, x.ReceivedOutputQty, x.PendingOutputQty, x.ReceivedValue, x.Status.ToString() })
             .Append(["TOTAL", "", "", "", "", "", "", r.TotalDispatchedValue, "", "", "", r.TotalReceivedValue, ""]));
    }
}

// -------------------- Project / Job Costing --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/projects")]
public class ProjectController(ProjectService svc) : PurchasingControllerBase
{
    public record ToggleMilestoneBody(bool IsCompleted);

    [HttpGet]
    public Task<List<ProjectView>> List(Guid companyId, [FromQuery] ProjectStatus? status, CancellationToken ct) =>
        svc.ListAsync(Actor, status, ct);

    [HttpPost]
    public Task<ProjectView> Create(Guid companyId, ProjectInput body, CancellationToken ct) => svc.SaveAsync(Actor, null, body, ct);

    [HttpPut("{id:guid}")]
    public Task<ProjectView> Update(Guid companyId, Guid id, ProjectInput body, CancellationToken ct) => svc.SaveAsync(Actor, id, body, ct);

    [HttpPost("{id:guid}/milestones")]
    public Task<ProjectView> AddMilestone(Guid companyId, Guid id, MilestoneInput body, CancellationToken ct) =>
        svc.AddMilestoneAsync(Actor, id, body, ct);

    [HttpPost("{id:guid}/milestones/{milestoneId:guid}/toggle")]
    public Task<ProjectView> ToggleMilestone(Guid companyId, Guid id, Guid milestoneId, ToggleMilestoneBody body, CancellationToken ct) =>
        svc.ToggleMilestoneAsync(Actor, id, milestoneId, body.IsCompleted, ct);

    [HttpGet("profitability")]
    public async Task<IActionResult> Profitability(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] Guid? projectId = null, [FromQuery] string? format = null, CancellationToken ct = default)
    {
        var r = await svc.ProfitabilityAsync(Actor, from, to, projectId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"project-profitability_{from:yyyyMMdd}_{to:yyyyMMdd}", "Project / Job Costing Profitability",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}",
            ["Code", "Project", "Customer", "Cost centre", "Status", "Contract", "Budget", "Actual revenue", "Actual cost", "Gross margin", "Margin %", "Budget var"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.CustomerName, x.CostCentreCode, x.Status.ToString(),
                x.ContractValue, x.BudgetCost, x.ActualRevenue, x.ActualCost, x.GrossMargin, x.MarginPercent, x.BudgetVariance })
             .Append(["TOTAL", "", "", "", "", r.TotalContractValue, r.TotalBudgetCost, r.TotalActualRevenue, r.TotalActualCost, r.TotalGrossMargin, "", ""]));
    }
}

// -------------------- Multi-Company Financial Consolidation (SAP Group Reporting) --------------------

[ApiController, Authorize]
[Route("api/v1/consolidation")]
public class ConsolidationController(ConsolidationService svc) : ControllerBase
{
    [HttpPost]
    public Task<ConsolidationReport> Run(ConsolidationRequest body, CancellationToken ct) =>
        svc.ConsolidateAsync(User.UserId()!.Value, body, ct);
}
