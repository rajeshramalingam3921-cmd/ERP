using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Accounting;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/purchase-contracts")]
public class PurchaseContractsController(PurchaseContractService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<PurchaseContractView>> List(Guid companyId, [FromQuery] PurchaseContractStatus? status, [FromQuery] Guid? supplierId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, supplierId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<PurchaseContractView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<PurchaseContractView>> Create(Guid companyId, PurchaseContractInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<PurchaseContractView> Update(Guid companyId, Guid id, PurchaseContractInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<PurchaseContractView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<PurchaseContractView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<PurchaseContractView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/close")] public Task<PurchaseContractView> Close(Guid companyId, Guid id, CancellationToken ct) => svc.CloseAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<PurchaseContractView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}")]
public class ControllingController(ControllingService svc) : PurchasingControllerBase
{
    [HttpGet("profit-centres")] public Task<List<ProfitCentreView>> ProfitCentres(Guid companyId, CancellationToken ct) => svc.ProfitCentresAsync(Actor, ct);
    [HttpPost("profit-centres")] public Task<ProfitCentreView> CreateProfitCentre(Guid companyId, ProfitCentreInput b, CancellationToken ct) => svc.SaveProfitCentreAsync(Actor, null, b, ct);
    [HttpPut("profit-centres/{id:guid}")] public Task<ProfitCentreView> UpdateProfitCentre(Guid companyId, Guid id, ProfitCentreInput b, CancellationToken ct) => svc.SaveProfitCentreAsync(Actor, id, b, ct);

    [HttpGet("reports/profit-centres")]
    public async Task<IActionResult> ProfitCentrePnl(Guid companyId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? branchId,
        [FromQuery] string? format, CancellationToken ct)
    {
        var r = await svc.ProfitCentrePnlAsync(Actor, from, to, branchId, ct);
        if (!ReportExport.IsExport(format)) return Ok(r);
        return await ReportExport.FileAsync(this, format, $"profit-centre-pnl_{from:yyyyMMdd}_{to:yyyyMMdd}", "Profit centre P&L",
            $"{from:dd MMM yyyy} to {to:dd MMM yyyy} · {r.Method}",
            ["Profit centre", "Name", "Cost centres", "Income", "Expense", "Net profit", "Margin %"],
            r.ProfitCentres.Select(x => new object?[] { x.Code, x.Name, string.Join(", ", x.CostCentres), x.Income, x.Expense, x.NetProfit,
                x.MarginPercent?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "" }));
    }

    [HttpGet("internal-orders")]
    public Task<List<InternalOrderView>> InternalOrders(Guid companyId, [FromQuery] InternalOrderStatus? status, CancellationToken ct) => svc.InternalOrdersAsync(Actor, status, ct);
    [HttpGet("internal-orders/{id:guid}")] public Task<InternalOrderDetail> InternalOrder(Guid companyId, Guid id, CancellationToken ct) => svc.InternalOrderAsync(Actor, id, ct);
    [HttpPost("internal-orders")] public Task<InternalOrderView> CreateInternalOrder(Guid companyId, InternalOrderInput b, CancellationToken ct) => svc.CreateInternalOrderAsync(Actor, b, ct);
    [HttpPut("internal-orders/{id:guid}")] public Task<InternalOrderView> UpdateInternalOrder(Guid companyId, Guid id, InternalOrderInput b, CancellationToken ct) => svc.UpdateInternalOrderAsync(Actor, id, b, ct);
    [HttpPost("internal-orders/{id:guid}/release")] public Task<InternalOrderView> Release(Guid companyId, Guid id, CancellationToken ct) => svc.ChangeStatusAsync(Actor, id, InternalOrderStatus.Released, ct);
    [HttpPost("internal-orders/{id:guid}/complete")] public Task<InternalOrderView> Complete(Guid companyId, Guid id, CancellationToken ct) => svc.ChangeStatusAsync(Actor, id, InternalOrderStatus.TechnicallyComplete, ct);
    [HttpPost("internal-orders/{id:guid}/reopen")] public Task<InternalOrderView> Reopen(Guid companyId, Guid id, CancellationToken ct) => svc.ChangeStatusAsync(Actor, id, InternalOrderStatus.Released, ct);
    [HttpPost("internal-orders/{id:guid}/close")] public Task<InternalOrderView> Close(Guid companyId, Guid id, CancellationToken ct) => svc.ChangeStatusAsync(Actor, id, InternalOrderStatus.Closed, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sales-contracts")]
public class SalesContractsController(Rajex.Infrastructure.Services.Sales.SalesContractService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<Rajex.Infrastructure.Services.Sales.SalesContractView>> List(Guid companyId, [FromQuery] Rajex.Domain.Sales.SalesContractStatus? status,
        [FromQuery] Guid? customerId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, customerId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Sales.SalesContractView>> Create(Guid companyId, Rajex.Infrastructure.Services.Sales.SalesContractInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Update(Guid companyId, Guid id, Rajex.Infrastructure.Services.Sales.SalesContractInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/close")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Close(Guid companyId, Guid id, CancellationToken ct) => svc.CloseAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<Rajex.Infrastructure.Services.Sales.SalesContractView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/cycle-counts")]
public class CycleCountsController(Rajex.Infrastructure.Services.Inventory.CycleCountService svc) : PurchasingControllerBase
{
    [HttpGet("plans")] public Task<List<Rajex.Infrastructure.Services.Inventory.CycleCountPlanView>> Plans(Guid companyId, CancellationToken ct) => svc.PlansAsync(Actor, ct);

    [HttpPut("plans/{warehouseId:guid}")]
    public Task<Rajex.Infrastructure.Services.Inventory.CycleCountPlanView> SavePlan(Guid companyId, Guid warehouseId, Rajex.Infrastructure.Services.Inventory.CycleCountPlanInput b, CancellationToken ct) =>
        svc.SavePlanAsync(Actor, warehouseId, b, ct);

    [HttpGet("due")]
    public Task<Rajex.Infrastructure.Services.Inventory.CycleCountDueList> Due(Guid companyId, [FromQuery] Guid warehouseId, [FromQuery] DateOnly? asOf, CancellationToken ct) =>
        svc.DueAsync(Actor, warehouseId, asOf, ct);

    [HttpGet]
    public Task<Paged<Rajex.Infrastructure.Services.Inventory.CycleCountView>> List(Guid companyId, [FromQuery] Rajex.Domain.Inventory.CycleCountStatus? status,
        [FromQuery] Guid? warehouseId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, warehouseId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<Rajex.Infrastructure.Services.Inventory.CycleCountView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<Rajex.Infrastructure.Services.Inventory.CycleCountView>> Create(Guid companyId, Rajex.Infrastructure.Services.Inventory.CycleCountCreateInput b,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}/counts")]
    public Task<Rajex.Infrastructure.Services.Inventory.CycleCountView> Record(Guid companyId, Guid id, Rajex.Infrastructure.Services.Inventory.CycleCountEntriesInput b, CancellationToken ct) =>
        svc.RecordAsync(Actor, id, b, ct);

    [HttpPost("{id:guid}/submit")] public Task<Rajex.Infrastructure.Services.Inventory.CycleCountView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/cancel")] public Task<Rajex.Infrastructure.Services.Inventory.CycleCountView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}
