using Rajex.Infrastructure.Documents;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Hr;

namespace Rajex.Api.Controllers;

/// <summary>Gratuity and leave-encashment provisions. Add ?format=csv, xlsx or pdf to the report and run endpoints to download them.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class ProvisionsController(ProvisionService svc) : PurchasingControllerBase
{
    private static string Label(ProvisionKind k) => k == ProvisionKind.Gratuity ? "Gratuity" : "Leave encashment";
    private static PlainNumber Q(decimal v) => new(v);
    private static readonly string[] Header = ["Code", "Employee", "Wage", "Service years", "Leave days", "Eligible", "Required", "Held before", "Change", "Basis"];
    private static IEnumerable<object?[]> Rows(IEnumerable<ProvisionLineView> lines, decimal required, decimal previous, decimal change) =>
        lines.Select(l => new object?[] { l.EmployeeCode, l.EmployeeName, l.Wage, Q(l.ServiceYears), Q(l.Days), l.Eligible ? "Yes" : "No", l.Required, l.Previous, l.Change, l.Basis ?? "" })
            .Append(["", "TOTAL", null, "", "", "", required, previous, change, ""]);

    [HttpGet("provision-rules")] public Task<List<ProvisionRuleView>> Rules(Guid companyId, CancellationToken ct) => svc.RulesAsync(Actor, ct);
    [HttpPut("provision-rules/{kind}")]
    public Task<ProvisionRuleView> SaveRule(Guid companyId, ProvisionKind kind, ProvisionRuleInput b, CancellationToken ct) => svc.SaveRuleAsync(Actor, kind, b, ct);

    [HttpGet("reports/provisions")]
    public async Task<IActionResult> Report(Guid companyId, [FromQuery] ProvisionKind kind, [FromQuery] DateOnly asOf, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.ReportAsync(Actor, kind, asOf, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"{(kind == ProvisionKind.Gratuity ? "gratuity" : "leave-encashment")}-provision_{asOf:yyyyMMdd}",
            $"{Label(kind)} provision by employee (needs professional review)", $"As of {asOf:dd MMM yyyy} · {r.RuleSummary}", Header,
            Rows(r.Lines, r.Required, r.Previous, r.Change));
    }

    [HttpGet("provision-runs")]
    public Task<List<ProvisionRunListItem>> Runs(Guid companyId, [FromQuery] ProvisionKind? kind, CancellationToken ct) => svc.RunsAsync(Actor, kind, ct);

    [HttpGet("provision-runs/{id:guid}")]
    public async Task<IActionResult> Run(Guid companyId, Guid id, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.RunAsync(Actor, id, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"provision-run_{r.AsOf:yyyyMMdd}", $"{Label(r.Kind)} provision run ({Wording.Words(r.Status).ToLowerInvariant()}, needs professional review)",
            $"As of {r.AsOf:dd MMM yyyy} · {r.RuleSummary}", Header, Rows(r.Lines, r.Required, r.Previous, r.Change));
    }

    [HttpPost("provision-runs")]
    public async Task<ActionResult<ProvisionRunView>> Create(Guid companyId, ProvisionRunInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateRunAsync(Actor, b, Key(key), ct);
        if (replayed) { Response.Headers["Idempotent-Replayed"] = "true"; return Ok(v); }
        return StatusCode(StatusCodes.Status201Created, v);
    }
    [HttpPost("provision-runs/{id:guid}/recalculate")] public Task<ProvisionRunView> Recalculate(Guid companyId, Guid id, CancellationToken ct) => svc.RecalculateAsync(Actor, id, ct);
    [HttpDelete("provision-runs/{id:guid}")]
    public async Task<IActionResult> Discard(Guid companyId, Guid id, CancellationToken ct) { await svc.DiscardAsync(Actor, id, ct); return NoContent(); }
    [HttpPost("provision-runs/{id:guid}/post")] public Task<ProvisionRunView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("provision-runs/{id:guid}/reverse")]
    public Task<ProvisionRunView> Reverse(Guid companyId, Guid id, ProvisionReverseInput b, CancellationToken ct) => svc.ReverseAsync(Actor, id, b, ct);
}

/// <summary>Full-and-final settlements of exited employees.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/final-settlements")]
public class FinalSettlementsController(SettlementService svc, Rajex.Infrastructure.Documents.SettlementPdfService pdfs) : PurchasingControllerBase
{
    [HttpGet] public Task<List<SettlementListItem>> List(Guid companyId, [FromQuery] SettlementStatus? status, CancellationToken ct) => svc.ListAsync(Actor, status, ct);
    [HttpGet("suggest")] public Task<SettlementSuggestion> Suggest(Guid companyId, [FromQuery] Guid employeeId, CancellationToken ct) => svc.SuggestAsync(Actor, employeeId, ct);
    [HttpGet("{id:guid}")] public Task<SettlementView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> Pdf(Guid companyId, Guid id, CancellationToken ct)
    {
        var (pdf, name) = await pdfs.StatementAsync(Actor, id, ct);
        return File(pdf, "application/pdf", name);
    }

    [HttpPost]
    public async Task<ActionResult<SettlementView>> Create(Guid companyId, SettlementInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }
    [HttpPut("{id:guid}")] public Task<SettlementView> Update(Guid companyId, Guid id, SettlementInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<SettlementView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<SettlementView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")]
    public Task<SettlementView> Reject(Guid companyId, Guid id, SettlementReasonInput b, CancellationToken ct) => svc.RejectAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")]
    public Task<SettlementView> Cancel(Guid companyId, Guid id, SettlementReasonInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/payment")]
    public async Task<ActionResult<SettlementView>> Pay(Guid companyId, Guid id, SettlementPaymentInput b, [FromHeader(Name = "Idempotency-Key")] string? key,
        CancellationToken ct)
    {
        var (v, replayed) = await svc.PayAsync(Actor, id, b, Key(key), ct);
        if (replayed) Response.Headers["Idempotent-Replayed"] = "true";
        return Ok(v);
    }
    [HttpPost("{id:guid}/payment/cancel")]
    public Task<SettlementView> CancelPayment(Guid companyId, Guid id, SettlementReasonInput b, CancellationToken ct) => svc.CancelPaymentAsync(Actor, id, b, ct);
}

/// <summary>Bank salary-transfer file and payslip e-mail for an approved payroll run.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/payroll-runs/{id:guid}")]
public class PayrollDistributionController(PayrollDistributionService svc) : PurchasingControllerBase
{
    /// <summary>JSON preview, or ?format=csv for the generic transfer file. Needs hr.personal: the file carries bank details.</summary>
    [HttpGet("bank-transfer")]
    public async Task<IActionResult> BankTransfer(Guid companyId, Guid id, [FromQuery] bool unpaidOnly = true, [FromQuery] string? format = null, CancellationToken ct = default)
    {
        var csv = CsvExport.IsCsv(format);
        if (format is not null && !csv) throw new Rajex.Domain.Common.BusinessRuleException("bank_file.format", "The transfer file is generated as CSV only.");
        var v = await svc.BankTransferAsync(Actor, id, unpaidOnly, forDownload: csv, ct);
        if (!csv) return Ok(v);
        Response.Headers.CacheControl = "no-store";
        return CsvExport.File(this, $"salary-transfer_{v.Month:yyyyMM}.csv", ["Employee code", "Employee name", "Bank name", "Account number", "IFSC", "Amount", "Reference"],
            v.Rows.Select(r => new object?[] { r.EmployeeCode, r.EmployeeName, r.BankName ?? "", r.AccountNumber, r.Ifsc, r.Amount, r.Reference }));
    }

    [HttpGet("payslip-emails")]
    public Task<PayslipEmailStatusView> EmailStatus(Guid companyId, Guid id, CancellationToken ct) => svc.EmailStatusAsync(Actor, id, ct);
    [HttpPost("payslip-emails")]
    public Task<PayslipEmailStatusView> QueueEmails(Guid companyId, Guid id, PayslipEmailInput? b, CancellationToken ct) => svc.QueueEmailsAsync(Actor, id, b ?? new(null), ct);
    [HttpPost("payslip-emails/retry-failed")]
    public Task<PayslipEmailStatusView> RetryFailed(Guid companyId, Guid id, CancellationToken ct) => svc.RetryFailedAsync(Actor, id, ct);
}
