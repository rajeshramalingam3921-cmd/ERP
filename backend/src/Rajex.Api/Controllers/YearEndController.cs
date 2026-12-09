using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

/// <summary>Year-end closing to retained earnings, and the cash flow statement (add ?format=csv to download it).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class YearEndController(YearEndService yearEnd, CashFlowService cashFlow) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("year-end/preview")]
    public Task<YearEndPreview> Preview(Guid companyId, Guid financialYearId, Guid? retainedEarningsAccountId, CancellationToken ct) =>
        yearEnd.PreviewAsync(Actor, financialYearId, retainedEarningsAccountId, ct);

    [HttpGet("year-end/closings")]
    public Task<List<YearEndClosingView>> List(Guid companyId, Guid? financialYearId, CancellationToken ct) => yearEnd.ListAsync(Actor, financialYearId, ct);

    [HttpGet("year-end/closings/{id:guid}")]
    public Task<YearEndClosingView> Get(Guid companyId, Guid id, CancellationToken ct) => yearEnd.GetAsync(Actor, id, ct);

    [HttpPost("year-end/closings")]
    public Task<YearEndClosingView> Create(Guid companyId, YearEndRequest b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        yearEnd.RequestAsync(Actor, b, key, ct);

    [HttpPost("year-end/closings/{id:guid}/approve")]
    public Task<YearEndClosingView> Approve(Guid companyId, Guid id, CancellationToken ct) => yearEnd.ApproveAsync(Actor, id, ct);

    [HttpPost("year-end/closings/{id:guid}/reject")]
    public Task<YearEndClosingView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => yearEnd.RejectAsync(Actor, id, b.Reason, ct);

    [HttpPost("year-end/closings/{id:guid}/reverse")]
    public Task<YearEndClosingView> Reverse(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => yearEnd.ReverseAsync(Actor, id, b.Reason, ct);

    [HttpGet("reports/cash-flow")]
    public async Task<IActionResult> CashFlow(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, string? format, CancellationToken ct)
    {
        var r = await cashFlow.StatementAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        IEnumerable<object[]> Section(string name, List<CashFlowLine> lines, decimal total) =>
            lines.Select(l => new object[] { name, l.Code, l.Name, l.Amount }).Append([name, "", $"Net cash from {name.ToLowerInvariant()} activities", total]);
        var rows = new List<object[]> { new object[] { "Operating", "", "Net profit", r.NetProfit } }
            .Concat(Section("Operating", r.Operating, r.OperatingTotal))
            .Concat(Section("Investing", r.Investing, r.InvestingTotal))
            .Concat(Section("Financing", r.Financing, r.FinancingTotal))
            .Append(["", "", "Net change in cash and bank", r.NetChange])
            .Append(["", "", "Opening cash and bank", r.OpeningCash])
            .Append(["", "", "Closing cash and bank", r.ClosingCash])
            .Concat(r.Direct.Select(d => new object[] { "Direct", d.SourceType, d.Label, d.Receipts - d.Payments }))
            .Append(["", "", r.Reconciles ? "Reconciles to cash and bank ledgers" : "DOES NOT RECONCILE to cash and bank ledgers", ""]);
        return await ReportExport.FileAsync(this, format, $"cash-flow_{r.From:yyyyMMdd}_{r.To:yyyyMMdd}", "Cash flow statement", $"{r.From:dd MMM yyyy} to {r.To:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId), ["Section", "Code", "Item", "Amount"], rows);
    }
}
