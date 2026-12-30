using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Manufacturing;

namespace Rajex.Api.Controllers;

/// <summary>Batch genealogy, production yield / WIP and inspection rejection-rate reports. Add ?format=csv, xlsx or pdf to download.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports")]
public class ManufacturingReportsController(ManufacturingReportService svc) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet("batch-genealogy")]
    public async Task<IActionResult> Genealogy(Guid companyId, Guid itemId, string batchNo, GenealogyDirection direction = GenealogyDirection.Backward, string? format = null,
        CancellationToken ct = default)
    {
        var r = await svc.GenealogyAsync(Actor, itemId, batchNo, direction, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        var byKey = r.Nodes.ToDictionary(n => n.Key);
        string Label(string key) => byKey.TryGetValue(key, out var n) ? $"{n.ItemCode} / {n.BatchNo ?? "no batch"}" : key;
        return await ReportExport.FileAsync(this, format, $"batch-genealogy_{r.ItemCode}_{r.BatchNo}_{direction.ToString().ToLowerInvariant()}",
            $"Batch genealogy ({(direction == GenealogyDirection.Backward ? "where it came from" : "where it went")})", $"{r.ItemCode} · {r.ItemName} batch {r.BatchNo}",
            ["Level", "Item", "Batch", "Document", "Type", "Date", "Quantity", "Party / produced from"],
            r.Nodes.SelectMany(n => n.Events.Select(e => new object?[] { n.Level, n.ItemCode, n.BatchNo ?? "(not batch-tracked)", e.Number, Wording.Words(e.SourceType), e.Date, e.Quantity, e.Party })
                .DefaultIfEmpty([n.Level, n.ItemCode, n.BatchNo ?? "(not batch-tracked)", null, null, null, null, null]))
                .Concat(r.Links.Select(l => new object?[] { null, Label(l.FromKey), "→ " + Label(l.ToKey), l.OrderNumber, "Production order", l.Date, l.ComponentQuantity, $"{l.FinishedQuantity:0.###} produced" })));
    }

    [HttpGet("production-yield")]
    public async Task<IActionResult> Yield(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, YieldGroupBy groupBy = YieldGroupBy.Item, string? format = null,
        CancellationToken ct = default)
    {
        var r = await svc.YieldAsync(Actor, from, to, branchId, groupBy, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"production-yield_{from:yyyyMMdd}_{to:yyyyMMdd}", "Production yield and work in progress",
            $"Completed {from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Code", "Name", "Orders", "Planned", "Good", "Scrap", "Yield %", "Plan attained %", "Material cost", "Total cost", "Cost per good unit"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.Orders, x.Planned, x.Good, x.Scrap, x.YieldPercent, x.AttainmentPercent, x.MaterialCost, x.TotalCost, x.CostPerGoodUnit })
                .Append(["", "Total", r.Orders, r.Planned, r.Good, r.Scrap, r.YieldPercent, r.AttainmentPercent, r.MaterialCost, r.TotalCost, null])
                .Append(["", $"Work in progress on {r.AsOf:dd MMM yyyy}", r.Wip.Count, null, null, null, null, null, r.WipValue, null, null])
                .Concat(r.Wip.Select(w => new object?[] { w.Number, $"WIP · {w.ItemCode} · {w.ItemName}", null, w.Planned, null, null, null, null, w.MaterialCost, null, null })));
    }

    [HttpGet("rejection-rate")]
    public async Task<IActionResult> Rejection(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, RejectionGroupBy groupBy = RejectionGroupBy.Supplier,
        string? format = null, CancellationToken ct = default)
    {
        var r = await svc.RejectionAsync(Actor, from, to, branchId, groupBy, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"rejection-rate_{groupBy.ToString().ToLowerInvariant()}_{from:yyyyMMdd}_{to:yyyyMMdd}",
            $"Rejection rate by {groupBy.ToString().ToLowerInvariant()}", $"Inspected {from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Code", "Name", "Lots", "Lots rejected", "Lots partly accepted", "Inspected", "Accepted", "Rejected", "Rejection %", "NCRs"],
            r.Rows.Select(x => new object?[] { x.Code, x.Name, x.Lots, x.LotsRejected, x.LotsPartial, x.Inspected, x.Accepted, x.Rejected, x.RejectionPercent, x.Ncrs })
                .Append(["", "Total", r.Lots, null, null, r.Inspected, r.Accepted, r.Rejected, r.RejectionPercent, r.Ncrs]));
    }
}
