using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Manufacturing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Api.Controllers;

// -------------------- Price Lists (Tally) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/price-lists")]
public class PriceListsController(PriceListService svc) : PurchasingControllerBase
{
    public record AssignCustomerBody(Guid? PriceListId);

    [HttpGet]
    public Task<List<PriceListView>> List(Guid companyId, [FromQuery] PriceListKind? kind, CancellationToken ct) =>
        svc.ListAsync(Actor, kind, ct);

    [HttpGet("{id:guid}")]
    public Task<PriceListView> Get(Guid companyId, Guid id, CancellationToken ct) =>
        svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public Task<PriceListView> Create(Guid companyId, PriceListInput body, CancellationToken ct) =>
        svc.SaveAsync(Actor, null, body, ct);

    [HttpPut("{id:guid}")]
    public Task<PriceListView> Update(Guid companyId, Guid id, PriceListInput body, CancellationToken ct) =>
        svc.SaveAsync(Actor, id, body, ct);

    [HttpGet("resolve")]
    public Task<ResolvedPrice> Resolve(Guid companyId, [FromQuery] Guid itemId, [FromQuery] Guid? customerId, [FromQuery] Guid? priceListId,
        [FromQuery] decimal quantity = 1m, [FromQuery] DateOnly? date = null, [FromQuery] PriceListKind kind = PriceListKind.Sales, CancellationToken ct = default) =>
        svc.ResolveAsync(Actor, itemId, customerId, priceListId, quantity, date ?? CompanyClock.Today, kind, ct);

    [HttpPost("assign-customer/{customerId:guid}")]
    public async Task<IActionResult> AssignCustomer(Guid companyId, Guid customerId, AssignCustomerBody body, CancellationToken ct)
    {
        await svc.AssignToCustomerAsync(Actor, customerId, body.PriceListId, ct);
        return NoContent();
    }
}

// -------------------- Bulk CSV Import (Tally / Excel Migration) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/import")]
public class BulkImportController(BulkImportService svc) : PurchasingControllerBase
{
    public record BulkImportBody(string CsvContent, bool DryRun = true, bool SkipExisting = true);

    [HttpGet("{entity}/template")]
    public IActionResult Template(Guid companyId, string entity)
    {
        if (!BulkImportService.Templates.TryGetValue(entity, out var csv))
            return NotFound();
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"{entity.ToLowerInvariant()}_template.csv");
    }

    [HttpPost("{entity}")]
    public Task<BulkImportResult> Import(Guid companyId, string entity, BulkImportBody body, CancellationToken ct) =>
        svc.ImportAsync(Actor, entity, body.CsvContent, body.DryRun, body.SkipExisting, ct);
}

// -------------------- Multi-Currency & Forex (SAP FI) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/currencies")]
public class MultiCurrencyController(MultiCurrencyService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<List<CurrencyView>> List(Guid companyId, CancellationToken ct) => svc.ListCurrenciesAsync(Actor, ct);

    [HttpPost]
    public Task<CurrencyView> Create(Guid companyId, CurrencyInput body, CancellationToken ct) => svc.SaveCurrencyAsync(Actor, null, body, ct);

    [HttpPut("{id:guid}")]
    public Task<CurrencyView> Update(Guid companyId, Guid id, CurrencyInput body, CancellationToken ct) => svc.SaveCurrencyAsync(Actor, id, body, ct);

    [HttpGet("rates")]
    public Task<List<ExchangeRateView>> Rates(Guid companyId, [FromQuery] string? currencyCode, CancellationToken ct) => svc.ListRatesAsync(Actor, currencyCode, ct);

    [HttpPost("rates")]
    public Task<ExchangeRateView> SaveRate(Guid companyId, ExchangeRateInput body, CancellationToken ct) => svc.SaveRateAsync(Actor, body, ct);

    [HttpGet("resolve")]
    public Task<ResolvedRateView> Resolve(Guid companyId, [FromQuery] string? currencyCode, [FromQuery] DateOnly? date, CancellationToken ct) =>
        svc.ResolveRateAsync(Actor, currencyCode, date ?? CompanyClock.Today, ct);

    [HttpPost("forex-gain-loss")]
    public Task<ForexGainLossResult> PostForex(Guid companyId, ForexGainLossInput body, CancellationToken ct) =>
        svc.PostForexGainLossAsync(Actor, body, ct);
}

// -------------------- Cost Centre P&L Report (SAP CO) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/reports/cost-centres")]
public class CostCentreReportsController(CostCentreReportService svc) : PurchasingControllerBase
{
    [HttpGet("profit-and-loss")]
    public async Task<IActionResult> ProfitAndLoss(Guid companyId, DateOnly from, DateOnly to, Guid? branchId, Guid? costCentreId, string? format, CancellationToken ct)
    {
        var r = await svc.ProfitAndLossAsync(Actor, from, to, branchId, costCentreId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"cost-centre-pnl_{from:yyyyMMdd}_{to:yyyyMMdd}", "Cost centre profit & loss",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy}" + await ReportExport.BranchSuffixAsync(this, branchId),
            ["Cost centre", "Name", "Type", "Income", "Expense", "Net profit", "Margin %"],
            r.CostCentres.Select(x => new object?[] { x.Code, x.Name, x.IsProfitCentre ? "Profit centre" : "Cost centre", x.Income, x.Expense, x.NetProfit, x.MarginPercent })
             .Append(["TOTAL", "", "", r.TotalIncome, r.TotalExpense, r.NetProfit, r.TotalIncome > 0 ? Math.Round(r.NetProfit / r.TotalIncome * 100m, 2) : null]));
    }
}

// -------------------- Manufacturing: BOMs, Production Orders, MRP (SAP PP) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/manufacturing")]
public class ManufacturingController(ManufacturingService svc) : PurchasingControllerBase
{
    [HttpGet("boms")]
    public Task<List<BomView>> ListBoms(Guid companyId, [FromQuery] bool? activeOnly, CancellationToken ct) => svc.ListBomsAsync(Actor, activeOnly, ct);

    [HttpGet("boms/{id:guid}")]
    public Task<BomView> GetBom(Guid companyId, Guid id, CancellationToken ct) => svc.GetBomAsync(Actor, id, ct);

    [HttpPost("boms")]
    public Task<BomView> CreateBom(Guid companyId, BomInput body, CancellationToken ct) => svc.SaveBomAsync(Actor, null, body, ct);

    [HttpPut("boms/{id:guid}")]
    public Task<BomView> UpdateBom(Guid companyId, Guid id, BomInput body, CancellationToken ct) => svc.SaveBomAsync(Actor, id, body, ct);

    [HttpGet("orders")]
    public Task<Paged<ProductionOrderView>> ListOrders(Guid companyId, [FromQuery] ProductionOrderStatus? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListOrdersAsync(Actor, status, new PageRequest(page, pageSize), ct);

    [HttpGet("orders/{id:guid}")]
    public Task<ProductionOrderView> GetOrder(Guid companyId, Guid id, CancellationToken ct) => svc.GetOrderAsync(Actor, id, ct);

    [HttpPost("orders")]
    public async Task<ActionResult<ProductionOrderView>> CreateOrder(Guid companyId, ProductionOrderInput body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateOrderAsync(Actor, body, Key(key), ct);
        return Created(nameof(GetOrder), companyId, v.Id, v, replayed);
    }

    [HttpPost("orders/{id:guid}/release")]
    public Task<ProductionOrderView> ReleaseOrder(Guid companyId, Guid id, CancellationToken ct) => svc.ReleaseAsync(Actor, id, ct);

    [HttpPost("orders/{id:guid}/approve")]
    public Task<ProductionOrderView> ApproveOrder(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct: ct);

    [HttpPost("orders/{id:guid}/reject")]
    public Task<ProductionOrderView> RejectOrder(Guid companyId, Guid id, Rajex.Api.Contracts.ReasonBody body, CancellationToken ct) => svc.RejectAsync(Actor, id, body.Reason, ct);

    [HttpPost("orders/{id:guid}/issue")]
    public Task<ProductionOrderView> IssueMaterials(Guid companyId, Guid id, [FromBody] IssueMaterialsInput? body, CancellationToken ct) => svc.IssueMaterialsAsync(Actor, id, body, ct);

    [HttpPost("orders/{id:guid}/complete")]
    public Task<ProductionOrderView> CompleteOrder(Guid companyId, Guid id, CompleteProductionInput body, CancellationToken ct) => svc.CompleteAsync(Actor, id, body, ct);

    [HttpPost("orders/{id:guid}/hold")]
    public Task<ProductionOrderView> HoldOrder(Guid companyId, Guid id, Rajex.Api.Contracts.ReasonBody body, CancellationToken ct) => svc.HoldAsync(Actor, id, body.Reason, ct);

    [HttpPost("orders/{id:guid}/resume")]
    public Task<ProductionOrderView> ResumeOrder(Guid companyId, Guid id, CancellationToken ct) => svc.ResumeAsync(Actor, id, ct);

    [HttpPost("orders/{id:guid}/reschedule")]
    public Task<ProductionOrderView> RescheduleOrder(Guid companyId, Guid id, RescheduleInput body, CancellationToken ct) => svc.RescheduleAsync(Actor, id, body, ct);

    [HttpPost("orders/{id:guid}/cancel")]
    public Task<ProductionOrderView> CancelOrder(Guid companyId, Guid id, CancelBody body, CancellationToken ct) => svc.CancelAsync(Actor, id, body.ReversalDate, body.Reason, ct);

    [HttpGet("mrp")]
    public async Task<IActionResult> Mrp(Guid companyId, [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.MrpAsync(Actor, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"mrp_{r.AsOf:yyyyMMdd}", "Material Requirements Planning (MRP)", $"As of {r.AsOf:dd MMM yyyy}",
            ["Item", "Name", "UOM", "Level", "BOM", "Sales demand", "BOM demand", "For released orders", "Reorder", "Gross req.", "On hand", "On PO", "On MO", "Shortage", "Action", "For"],
            r.Rows.Select(x => new object?[] { x.ItemCode, x.ItemName, x.Uom, x.Level, x.BomCode ?? "", x.SalesDemand, x.BomComponentDemand, x.ProductionComponentDemand, x.ReorderTarget,
                x.GrossRequirement, x.OnHand, x.OnOrderPurchase, x.OnOrderProduction, x.NetShortage, x.SuggestedAction, string.Join(", ", x.DrivenBy ?? []) }));
    }
}

// -------------------- Warehouse Bins (SAP WM) --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/warehouse-bins")]
public class WarehouseBinsController(WarehouseBinService svc) : PurchasingControllerBase
{
    public record AssignItemBinBody(Guid? BinId);

    [HttpGet]
    public Task<List<WarehouseBinView>> List(Guid companyId, [FromQuery] Guid? warehouseId, CancellationToken ct) => svc.ListAsync(Actor, warehouseId, ct);

    [HttpPost]
    public Task<WarehouseBinView> Create(Guid companyId, WarehouseBinInput body, CancellationToken ct) => svc.SaveAsync(Actor, null, body, ct);

    [HttpPut("{id:guid}")]
    public Task<WarehouseBinView> Update(Guid companyId, Guid id, WarehouseBinInput body, CancellationToken ct) => svc.SaveAsync(Actor, id, body, ct);

    [HttpPost("assign-item/{itemId:guid}")]
    public async Task<IActionResult> AssignItem(Guid companyId, Guid itemId, AssignItemBinBody body, CancellationToken ct)
    {
        await svc.AssignItemBinAsync(Actor, itemId, body.BinId, ct);
        return NoContent();
    }

    [HttpGet("stock")]
    public Task<List<BinStockRow>> Stock(Guid companyId, [FromQuery] Guid? warehouseId, [FromQuery] Guid? binId, [FromQuery] Guid? itemId, CancellationToken ct) =>
        svc.ListBinStockAsync(Actor, warehouseId, binId, itemId, ct);

    [HttpGet("unbinned")]
    public Task<List<UnbinnedStockRow>> Unbinned(Guid companyId, [FromQuery] Guid? warehouseId, CancellationToken ct) =>
        svc.ListUnbinnedAsync(Actor, warehouseId, ct);

    [HttpGet("movements")]
    public Task<List<BinMovementView>> Movements(Guid companyId, [FromQuery] Guid? warehouseId, [FromQuery] Guid? binId, [FromQuery] Guid? itemId, [FromQuery] int limit = 100, CancellationToken ct = default) =>
        svc.ListMovementsAsync(Actor, warehouseId, binId, itemId, limit, ct);

    [HttpPost("putaway")]
    public Task<BinMovementView> Putaway(Guid companyId, BinPutawayInput body, CancellationToken ct) => svc.PutawayAsync(Actor, body, ct);

    [HttpPost("transfer")]
    public Task<BinMovementView> Transfer(Guid companyId, BinTransferInput body, CancellationToken ct) => svc.TransferAsync(Actor, body, ct);

    [HttpPost("adjust")]
    public Task<BinMovementView> Adjust(Guid companyId, BinAdjustInput body, CancellationToken ct) => svc.AdjustAsync(Actor, body, ct);
}

// -------------------- Approval chains --------------------

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/workflows")]
public class WorkflowsController(WorkflowService svc, ApprovalInboxService inbox, Rajex.Infrastructure.Services.Purchasing.PaymentProposalService proposals) : PurchasingControllerBase
{
    [HttpGet]
    public Task<List<ApprovalWorkflowView>> List(Guid companyId, [FromQuery] string? documentType, CancellationToken ct) => svc.ListAsync(Actor, documentType, ct);

    [HttpPost]
    public Task<ApprovalWorkflowView> Create(Guid companyId, ApprovalWorkflowInput body, CancellationToken ct) => svc.SaveAsync(Actor, null, body, ct);

    [HttpPut("{id:guid}")]
    public Task<ApprovalWorkflowView> Update(Guid companyId, Guid id, ApprovalWorkflowInput body, CancellationToken ct) => svc.SaveAsync(Actor, id, body, ct);

    [HttpGet("delegations")]
    public Task<List<ApprovalDelegationView>> ListDelegations(Guid companyId, CancellationToken ct) => svc.ListDelegationsAsync(Actor, ct);

    [HttpPost("delegations")]
    public Task<ApprovalDelegationView> CreateDelegation(Guid companyId, ApprovalDelegationInput body, CancellationToken ct) => svc.CreateDelegationAsync(Actor, body, ct);

    [HttpPost("delegations/{id:guid}/revoke")]
    public Task<ApprovalDelegationView> RevokeDelegation(Guid companyId, Guid id, CancellationToken ct) => svc.RevokeDelegationAsync(Actor, id, ct);

    /// <summary>The chain of one document: Journal, PurchaseRequisition, PurchaseOrder, PurchaseOrderAmendment, SupplierInvoice, PaymentProposal, SalesOrder, StockAdjustment or ProductionOrder.</summary>
    [HttpGet("document/{entityType}/{entityId:guid}")]
    public Task<DocumentWorkflowStatus> Status(Guid companyId, string entityType, Guid entityId, CancellationToken ct) => svc.StatusAsync(Actor, entityType, entityId, ct);

    /// <summary>Decides on the document itself, like its own approve and reject addresses: the last approval makes it effective.</summary>
    [HttpPost("document/{entityType}/{entityId:guid}/decide")]
    public async Task<DocumentWorkflowStatus> Decide(Guid companyId, string entityType, Guid entityId, RecordWorkflowDecisionInput body, CancellationToken ct)
    {
        if (entityType == nameof(Rajex.Domain.Purchasing.PaymentProposal))
        {
            if (body.Decision == Rajex.Domain.Workflows.ApprovalDecision.Approved) await proposals.ApproveAsync(Actor, entityId, body.Comment, ct);
            else await proposals.RejectAsync(Actor, entityId, body.Comment ?? "", ct);
            return await svc.StatusAsync(Actor, entityType, entityId, ct);
        }
        var kind = ApprovalInboxService.KindOf(entityType);
        if (body.Decision == Rajex.Domain.Workflows.ApprovalDecision.Approved) await inbox.ApproveAsync(Actor, kind, entityId, new(body.Comment), ct);
        else await inbox.RejectAsync(Actor, kind, entityId, body.Comment, ct);
        return await svc.StatusAsync(Actor, entityType, entityId, ct);
    }
}
