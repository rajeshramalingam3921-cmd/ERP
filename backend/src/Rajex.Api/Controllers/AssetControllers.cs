using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Assets;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Assets;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class AssetsController(AssetService svc) : PurchasingControllerBase
{
    [HttpGet("asset-categories")] public Task<List<AssetCategoryView>> Categories(Guid companyId, CancellationToken ct) => svc.CategoriesAsync(Actor, ct);
    [HttpPost("asset-categories")] public Task<AssetCategoryView> CreateCategory(Guid companyId, AssetCategoryInput b, CancellationToken ct) => svc.SaveCategoryAsync(Actor, null, b, ct);
    [HttpPut("asset-categories/{id:guid}")]
    public Task<AssetCategoryView> UpdateCategory(Guid companyId, Guid id, AssetCategoryInput b, CancellationToken ct) => svc.SaveCategoryAsync(Actor, id, b, ct);

    [HttpGet("assets")]
    public Task<Paged<AssetView>> List(Guid companyId, [FromQuery] string? search, [FromQuery] AssetStatus? status, [FromQuery] Guid? categoryId,
        [FromQuery] Guid? branchId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, search, status, categoryId, branchId, new PageRequest(page, pageSize), ct);

    [HttpGet("assets/{id:guid}")] public Task<AssetView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost("assets")]
    public async Task<ActionResult<AssetView>> Create(Guid companyId, AssetInput b, CancellationToken ct)
    {
        var v = await svc.SaveAsync(Actor, null, b, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = v.Id }, v);
    }

    [HttpPut("assets/{id:guid}")] public Task<AssetView> Update(Guid companyId, Guid id, AssetInput b, CancellationToken ct) => svc.SaveAsync(Actor, id, b, ct);
    [HttpGet("assets/{id:guid}/history")] public Task<List<AssetBookEntryView>> History(Guid companyId, Guid id, CancellationToken ct) => svc.HistoryAsync(Actor, id, ct);

    [HttpGet("assets/{id:guid}/schedule")]
    public Task<List<ScheduleMonth>> Schedule(Guid companyId, Guid id, [FromQuery] int months = 60, [FromQuery] decimal? cost = null, [FromQuery] DateOnly? date = null,
        CancellationToken ct = default) => svc.ScheduleAsync(Actor, id, months, cost, date, ct);

    [HttpPost("assets/{id:guid}/transactions")]
    public async Task<ActionResult<AssetTransactionView>> RequestTransaction(Guid companyId, Guid id, AssetTransactionInput b, [FromHeader(Name = "Idempotency-Key")] string? key,
        CancellationToken ct)
    {
        var (v, replayed) = await svc.RequestAsync(Actor, id, b, Key(key), ct);
        return Created(nameof(Transaction), companyId, v.Id, v, replayed);
    }

    [HttpGet("asset-transactions")]
    public Task<List<AssetTransactionView>> Transactions(Guid companyId, [FromQuery] Guid? assetId, [FromQuery] AssetTransactionStatus? status, CancellationToken ct) =>
        svc.TransactionsAsync(Actor, assetId, status, ct);

    [HttpGet("asset-transactions/{id:guid}")]
    public Task<AssetTransactionView> Transaction(Guid companyId, Guid id, CancellationToken ct) => svc.TransactionAsync(Actor, id, ct);
    [HttpPost("asset-transactions/{id:guid}/approve")]
    public Task<AssetTransactionView> Approve(Guid companyId, Guid id, AssetDecisionInput b, CancellationToken ct) => svc.ApproveAsync(Actor, id, b, ct);
    [HttpPost("asset-transactions/{id:guid}/reject")]
    public Task<AssetTransactionView> Reject(Guid companyId, Guid id, AssetDecisionInput b, CancellationToken ct) => svc.RejectAsync(Actor, id, b, ct);
    [HttpPost("asset-transactions/{id:guid}/cancel")]
    public Task<AssetTransactionView> Cancel(Guid companyId, Guid id, AssetDecisionInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class DepreciationController(DepreciationService svc) : PurchasingControllerBase
{
    [HttpGet("depreciation-runs")] public Task<List<DepreciationRunListItem>> Runs(Guid companyId, CancellationToken ct) => svc.RunsAsync(Actor, ct);
    [HttpGet("depreciation-runs/{id:guid}")] public Task<DepreciationRunView> Run(Guid companyId, Guid id, CancellationToken ct) => svc.RunAsync(Actor, id, ct);

    [HttpPost("depreciation-runs")]
    public async Task<ActionResult<DepreciationRunView>> Create(Guid companyId, DepreciationRunInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Run), companyId, v.Id, v, replayed);
    }

    [HttpPost("depreciation-runs/{id:guid}/recalculate")]
    public Task<DepreciationRunView> Recalculate(Guid companyId, Guid id, CancellationToken ct) => svc.RecalculateAsync(Actor, id, ct);
    [HttpDelete("depreciation-runs/{id:guid}")]
    public async Task<IActionResult> Discard(Guid companyId, Guid id, CancellationToken ct) { await svc.DiscardAsync(Actor, id, ct); return NoContent(); }
    [HttpPost("depreciation-runs/{id:guid}/post")]
    public Task<DepreciationRunView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("depreciation-runs/{id:guid}/reverse")]
    public Task<DepreciationRunView> Reverse(Guid companyId, Guid id, ReverseRunInput b, CancellationToken ct) => svc.ReverseAsync(Actor, id, b, ct);

    [HttpGet("reports/asset-register")]
    public async Task<IActionResult> Register(Guid companyId, [FromQuery] DateOnly asOf, [FromQuery] Guid? categoryId, [FromQuery] Guid? branchId,
        [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.RegisterAsync(Actor, asOf, categoryId, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"asset-register_{asOf:yyyyMMdd}", "Fixed asset register",
            $"As of {asOf:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Code", "Asset", "Category", "Location", "Custodian", "Capitalised", "Cost", "Accumulated depreciation", "Impairment", "Net book value", "Status"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.CategoryCode, x.Location, x.CustodianName, x.CapitalisationDate, x.Cost, x.AccumulatedDepreciation,
                x.Impairment, x.NetBookValue, x.Status })
             .Append(["", "TOTAL", "", "", "", null, r.Cost, r.AccumulatedDepreciation, r.Impairment, r.NetBookValue, ""]));
    }
    [HttpGet("reports/asset-depreciation")]
    public async Task<IActionResult> Movement(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? categoryId, [FromQuery] string? format,
        CancellationToken ct)
    {
        var r = await svc.MovementAsync(Actor, from, to, categoryId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        static object?[] Row(MovementRow x, string code, string name, string cat) => [code, name, cat, x.OpeningCost, x.OpeningAccumulated, x.OpeningNbv, x.Additions,
            x.BroughtIn, x.Depreciation, x.Impairment, x.DisposalCost, x.DisposalAccumulated, x.ClosingCost, x.ClosingAccumulated, x.ClosingNbv];
        return await ReportExport.FileAsync(this, format, $"asset-movement_{from:yyyyMMdd}_{to:yyyyMMdd}", "Fixed asset movement and depreciation",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + (categoryId is null ? "" : " · one category"),
            ["Code", "Asset", "Category", "Opening cost", "Opening accumulated", "Opening NBV", "Additions", "Brought in", "Depreciation", "Impairment", "Disposal cost",
             "Disposal accumulated", "Closing cost", "Closing accumulated", "Closing NBV"],
            r.Rows.Select(x => Row(x, x.Code, x.Name, x.CategoryCode)).Append(Row(r.Totals, "", "TOTAL", "")));
    }
    [HttpGet("reports/tax-depreciation")]
    public async Task<IActionResult> Tax(Guid companyId, [FromQuery] DateOnly yearStart, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.TaxAsync(Actor, yearStart, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"tax-depreciation_{r.YearStart:yyyyMMdd}", "Depreciation as per tax blocks (working aid)",
            $"{r.YearStart:dd MMM yyyy} to {r.YearEnd:dd MMM yyyy} · rates as configured by the company; to be reviewed by a tax professional",
            ["Code", "Block", "Rate %", "Opening WDV", "Additions", "Additions at half rate", "Deletions", "Base", "Depreciation", "Closing WDV", "Note"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.Rate?.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) ?? "", x.Opening, x.Additions,
                x.AdditionsHalfRate, x.Deletions, x.Base, x.Depreciation, x.Closing, x.Note ?? "" })
             .Append(["", "TOTAL", "", null, null, null, null, null, r.Depreciation, null, ""]));
    }
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/asset-verifications")]
public class AssetVerificationsController(AssetVerificationService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<AssetVerificationListRow>> List(Guid companyId, [FromQuery] AssetVerificationStatus? status, CancellationToken ct) =>
        svc.ListAsync(Actor, status, ct);

    [HttpGet("{id:guid}")] public Task<AssetVerificationView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<AssetVerificationView>> Create(Guid companyId, AssetVerificationInput b,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(idempotencyKey), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}/results")]
    public Task<AssetVerificationView> Record(Guid companyId, Guid id, AssetVerificationResultsBody b, CancellationToken ct) => svc.RecordAsync(Actor, id, b, ct);

    [HttpPost("{id:guid}/complete")] public Task<AssetVerificationView> Complete(Guid companyId, Guid id, CancellationToken ct) => svc.CompleteAsync(Actor, id, ct);

    [HttpPost("{id:guid}/cancel")]
    public Task<AssetVerificationView> Cancel(Guid companyId, Guid id, AssetVerificationCancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);
}
