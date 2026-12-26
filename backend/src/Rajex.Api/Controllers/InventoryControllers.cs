using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/items")]
public class ItemsController(ItemService items) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<ItemView>> List(Guid companyId, [FromQuery] string? search, [FromQuery] ItemType? type, [FromQuery] Guid? categoryId, [FromQuery] bool? active,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        items.ListAsync(Actor, search, type, categoryId, active, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<ItemView> Get(Guid companyId, Guid id, CancellationToken ct) => items.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<ItemView>> Create(Guid companyId, ItemInput b, CancellationToken ct)
    {
        var v = await items.SaveAsync(Actor, null, b, ct);
        return CreatedAtAction(nameof(Get), new { companyId, id = v.Id }, v);
    }

    [HttpPut("{id:guid}")] public Task<ItemView> Update(Guid companyId, Guid id, ItemInput b, CancellationToken ct) => items.SaveAsync(Actor, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class InventoryMastersController(ItemService items) : PurchasingControllerBase
{
    [HttpGet("units")] public Task<List<UnitView>> Units(Guid companyId, CancellationToken ct) => items.UnitsAsync(Actor, ct);
    [HttpPost("units")] public async Task<ActionResult<UnitView>> CreateUnit(Guid companyId, UnitInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await items.SaveUnitAsync(Actor, null, b, ct));
    [HttpPut("units/{id:guid}")] public Task<UnitView> UpdateUnit(Guid companyId, Guid id, UnitInput b, CancellationToken ct) => items.SaveUnitAsync(Actor, id, b, ct);

    [HttpGet("item-categories")] public Task<List<CategoryView>> Categories(Guid companyId, CancellationToken ct) => items.CategoriesAsync(Actor, ct);
    [HttpPost("item-categories")] public async Task<ActionResult<CategoryView>> CreateCategory(Guid companyId, CategoryInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await items.SaveCategoryAsync(Actor, null, b, ct));
    [HttpPut("item-categories/{id:guid}")] public Task<CategoryView> UpdateCategory(Guid companyId, Guid id, CategoryInput b, CancellationToken ct) => items.SaveCategoryAsync(Actor, id, b, ct);

    [HttpGet("warehouses")] public Task<List<WarehouseView>> Warehouses(Guid companyId, CancellationToken ct) => items.WarehousesAsync(Actor, ct);
    [HttpPost("warehouses")] public async Task<ActionResult<WarehouseView>> CreateWarehouse(Guid companyId, WarehouseInput b, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await items.SaveWarehouseAsync(Actor, null, b, ct));
    [HttpPut("warehouses/{id:guid}")] public Task<WarehouseView> UpdateWarehouse(Guid companyId, Guid id, WarehouseInput b, CancellationToken ct) => items.SaveWarehouseAsync(Actor, id, b, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/stock-adjustments")]
public class StockAdjustmentsController(StockAdjustmentService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<StockAdjustmentView>> List(Guid companyId, [FromQuery] StockAdjustmentStatus? status, [FromQuery] StockAdjustmentKind? kind, [FromQuery] Guid? warehouseId,
        [FromQuery] Guid? workOrderId = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, kind, warehouseId, new PageRequest(page, pageSize), ct, workOrderId);

    [HttpGet("{id:guid}")] public Task<StockAdjustmentView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<StockAdjustmentView>> Create(Guid companyId, StockAdjustmentInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<StockAdjustmentView> Update(Guid companyId, Guid id, StockAdjustmentInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<StockAdjustmentView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<StockAdjustmentView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);
    [HttpPost("{id:guid}/reject")] public Task<StockAdjustmentView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<StockAdjustmentView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/stock-transfers")]
public class StockTransfersController(StockTransferService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<StockTransferView>> List(Guid companyId, [FromQuery] StockTransferStatus? status, [FromQuery] Guid? warehouseId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, warehouseId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<StockTransferView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<StockTransferView>> Create(Guid companyId, StockTransferInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<StockTransferView> Update(Guid companyId, Guid id, StockTransferInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/post")] public Task<StockTransferView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<StockTransferView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.Reason, ct);

    /// <summary>Two-step transfers: receive (part of) the goods at the destination.</summary>
    [HttpPost("{id:guid}/receive")]
    public Task<StockTransferView> Receive(Guid companyId, Guid id, StockTransferReceiveInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        svc.ReceiveAsync(Actor, id, b, Key(key), ct);

    /// <summary>Two-step transfers: an approver writes off what never arrived.</summary>
    [HttpPost("{id:guid}/write-off-shortage")]
    public Task<StockTransferView> WriteOffShortage(Guid companyId, Guid id, StockTransferShortageInput b, CancellationToken ct) => svc.WriteOffShortageAsync(Actor, id, b, ct);

    [HttpGet("~/api/v1/companies/{companyId:guid}/inventory/in-transit")]
    public Task<InTransitReport> InTransit(Guid companyId, CancellationToken ct) => svc.InTransitAsync(Actor, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/landed-costs")]
public class LandedCostsController(LandedCostService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<LandedCostView>> List(Guid companyId, [FromQuery] LandedCostStatus? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<LandedCostView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<LandedCostView>> Create(Guid companyId, LandedCostInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<LandedCostView> Update(Guid companyId, Guid id, LandedCostInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/post")] public Task<LandedCostView> Post(Guid companyId, Guid id, CancellationToken ct) => svc.PostAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<LandedCostView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/serial-numbers")]
public class SerialNumbersController(SerialNumberService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<SerialView>> List(Guid companyId, [FromQuery] Guid? itemId, [FromQuery] Guid? warehouseId, [FromQuery] SerialStatus? status, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 100, CancellationToken ct = default) =>
        svc.ListAsync(Actor, itemId, warehouseId, status, search, new PageRequest(page, pageSize), ct);

    [HttpGet("history")]
    public Task<List<SerialHistory>> History(Guid companyId, [FromQuery] string serialNo, [FromQuery] Guid? itemId, CancellationToken ct) =>
        svc.HistoryAsync(Actor, serialNo, itemId, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/inventory")]
public class InventoryReportsController(InventoryReportService reports) : PurchasingControllerBase
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    [HttpGet("stock-summary")]
    public async Task<IActionResult> StockSummary(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] Guid? warehouseId, [FromQuery] Guid? categoryId,
        [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.StockSummaryAsync(Actor, asOf ?? Today, warehouseId, categoryId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"stock-valuation_{r.AsOf:yyyyMMdd}", "Stock valuation", $"As of {r.AsOf:dd MMM yyyy}",
            ["Item code", "Item", "Category", "Warehouse", "Unit", "Quantity", "Average cost", "Value"],
            r.Rows.Select(x => new object?[] { x.ItemCode, x.ItemName, x.Category, x.WarehouseCode, x.Unit, x.Quantity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                x.AverageCost, x.Value })
             .Append(["", "TOTAL", "", "", "", "", null, r.TotalValue]));
    }

    private static string Q(decimal v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    [HttpGet("movements")]
    public async Task<IActionResult> Movements(Guid companyId, [FromQuery] Guid itemId, [FromQuery] Guid? warehouseId, [FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] string? format, CancellationToken ct)
    {
        var r = await reports.MovementLedgerAsync(Actor, itemId, warehouseId, from, to, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"stock-movements_{r.ItemCode}_{from:yyyyMMdd}_{to:yyyyMMdd}", $"Stock movements {r.ItemCode} {r.ItemName}",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy} · unit {r.Unit}" + (warehouseId is null ? " · all warehouses" : ""),
            ["Date", "Warehouse", "Source", "Number", "Batch", "In", "Out", "Unit cost", "Value", "Balance quantity", "Balance value"],
            new[] { new object?[] { from, "", "Opening balance", "", "", "", "", null, null, Q(r.OpeningQuantity), r.OpeningValue } }
                .Concat(r.Rows.Select(x => new object?[] { x.Date, x.WarehouseCode, x.SourceType + (x.IsReversal ? " (reversal)" : ""), x.SourceNumber ?? "", x.BatchNo ?? "",
                    Q(x.InQuantity), Q(x.OutQuantity), x.UnitCost, x.Value, Q(x.BalanceQuantity), x.BalanceValue }))
                .Append([to, "", "Closing balance", "", "", Q(r.InQuantity), Q(r.OutQuantity), null, null, Q(r.ClosingQuantity), r.ClosingValue]));
    }

    [HttpGet("availability")]
    public async Task<IActionResult> Availability(Guid companyId, [FromQuery] Guid? warehouseId, [FromQuery] bool belowReorderOnly = false, [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var r = await reports.AvailabilityAsync(Actor, warehouseId, belowReorderOnly, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"stock-availability_{Today:yyyyMMdd}", "Stock availability",
            $"As of {Today:dd MMM yyyy}" + (warehouseId is null ? " · all warehouses" : "") + (belowReorderOnly ? " · at or below reorder level only" : ""),
            ["Item code", "Item", "Unit", "By warehouse", "On hand", "Reserved", "Available", "On order", "Reorder level", "Reorder quantity", "At or below reorder"],
            r.Select(x => new object?[] { x.ItemCode, x.ItemName, x.Unit, string.Join("; ", x.Warehouses.Select(w => $"{w.WarehouseCode} {Q(w.Quantity)}")),
                Q(x.OnHand), Q(x.Reserved), Q(x.Available), Q(x.OnOrder), Q(x.ReorderLevel), Q(x.ReorderQuantity), x.BelowReorder ? "Yes" : "No" }));
    }

    [HttpGet("slow-moving")]
    public async Task<IActionResult> SlowMoving(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] int days = 90, [FromQuery] Guid? warehouseId = null,
        [FromQuery] bool includeMoving = false, [FromQuery] string? format = null, CancellationToken ct = default)
    {
        var r = await reports.SlowMovingAsync(Actor, asOf ?? Today, days, warehouseId, includeMoving, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"slow-moving-stock_{r.AsOf:yyyyMMdd}", "Slow-moving and non-moving stock",
            $"As of {r.AsOf:dd MMM yyyy} · window {r.Days} days" + (warehouseId is null ? " · all warehouses" : ""),
            ["Item code", "Item", "Unit", "On hand", "Value", "Last issue", "Days since last issue", "Issued in window", "Class"],
            r.Rows.Select(x => new object?[] { x.ItemCode, x.ItemName, x.Unit, Q(x.OnHand), x.Value, x.LastIssueDate, x.DaysSinceLastIssue?.ToString() ?? "",
                Q(x.IssuedInWindow), x.Class switch { MovementClass.NonMoving => "Non-moving", MovementClass.SlowMoving => "Slow-moving", _ => "Moving" } })
             .Append(["", "Non-moving value", "", "", r.NonMovingValue, null, "", "", ""])
             .Append(["", "Slow-moving value", "", "", r.SlowMovingValue, null, "", "", ""]));
    }

    [HttpGet("batch-expiry")]
    public async Task<IActionResult> BatchExpiry(Guid companyId, [FromQuery] DateOnly? asOf, [FromQuery] int withinDays = 90, [FromQuery] Guid? warehouseId = null,
        [FromQuery] string? format = null, CancellationToken ct = default)
    {
        var on = asOf ?? Today;
        var r = await reports.BatchExpiryAsync(Actor, on, withinDays, warehouseId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"batch-expiry_{on:yyyyMMdd}", "Batch expiry",
            $"As of {on:dd MMM yyyy} · expired or expiring within {withinDays} days" + (warehouseId is null ? " · all warehouses" : ""),
            ["Item code", "Item", "Warehouse", "Batch", "Expiry date", "Quantity", "Unit", "Days to expiry", "Expired"],
            r.Select(x => new object?[] { x.ItemCode, x.ItemName, x.WarehouseCode, x.BatchNo, x.ExpiryDate, Q(x.Quantity), x.Unit, x.DaysToExpiry.ToString(), x.Expired ? "Yes" : "No" }));
    }

    /// <summary>Stock movements caused by one document, e.g. sourceType=Delivery.</summary>
    [HttpGet("document-movements")]
    public Task<List<MovementRow>> DocumentMovements(Guid companyId, [FromQuery] string sourceType, [FromQuery] Guid sourceId, CancellationToken ct) =>
        reports.DocumentMovementsAsync(Actor, sourceType, sourceId, ct);
}
