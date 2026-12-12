using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Banking;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Services;
using Rajex.Infrastructure.Services.Banking;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/supplier-debit-notes")]
public class SupplierDebitNotesController(SupplierDebitNoteService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<SupplierDebitNoteView>> List(Guid companyId, [FromQuery] DebitNoteStatus? status, [FromQuery] Guid? supplierId, [FromQuery] Guid? invoiceId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, supplierId, invoiceId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<SupplierDebitNoteView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SupplierDebitNoteView>> Create(Guid companyId, SupplierDebitNoteInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SupplierDebitNoteView> Update(Guid companyId, Guid id, SupplierDebitNoteInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<SupplierDebitNoteView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<SupplierDebitNoteView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<SupplierDebitNoteView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SupplierDebitNoteView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/supplier-quotations")]
public class SupplierQuotationsController(SupplierQuotationService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<SupplierQuotationView>> List(Guid companyId, [FromQuery] SupplierQuotationStatus? status, [FromQuery] Guid? requisitionId, [FromQuery] Guid? supplierId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, requisitionId, supplierId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<SupplierQuotationView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpGet("comparison/{requisitionId:guid}")]
    public Task<QuotationComparison> Compare(Guid companyId, Guid requisitionId, CancellationToken ct) => svc.CompareAsync(Actor, requisitionId, ct);

    [HttpPost]
    public async Task<ActionResult<SupplierQuotationView>> Create(Guid companyId, SupplierQuotationInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SupplierQuotationView> Update(Guid companyId, Guid id, SupplierQuotationInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/select")] public Task<SupplierQuotationView> Select(Guid companyId, Guid id, SelectQuotationInput b, CancellationToken ct) => svc.SelectAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SupplierQuotationView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/contra-vouchers")]
public class ContraVouchersController(ContraVoucherService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<ContraVoucherView>> List(Guid companyId, [FromQuery] ContraStatus? status, [FromQuery] ContraKind? kind, [FromQuery] Guid? accountId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, kind, accountId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<ContraVoucherView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<ContraVoucherView>> Create(Guid companyId, ContraVoucherInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<ContraVoucherView> Update(Guid companyId, Guid id, ContraVoucherInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<ContraVoucherView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<ContraVoucherView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<ContraVoucherView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<ContraVoucherView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/customer-refunds")]
public class CustomerRefundsController(CustomerRefundService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<Paged<CustomerRefundView>> List(Guid companyId, [FromQuery] RefundStatus? status, [FromQuery] Guid? customerId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        svc.ListAsync(Actor, status, customerId, new PageRequest(page, pageSize), ct);

    [HttpGet("{id:guid}")] public Task<CustomerRefundView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpGet("refundable/{customerId:guid}")]
    public Task<RefundableView> Refundable(Guid companyId, Guid customerId, CancellationToken ct) => svc.RefundableAsync(Actor, customerId, ct);

    [HttpPost]
    public async Task<ActionResult<CustomerRefundView>> Create(Guid companyId, CustomerRefundInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<CustomerRefundView> Update(Guid companyId, Guid id, CustomerRefundInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/submit")] public Task<CustomerRefundView> Submit(Guid companyId, Guid id, CancellationToken ct) => svc.SubmitAsync(Actor, id, ct);
    [HttpPost("{id:guid}/approve")] public Task<CustomerRefundView> Approve(Guid companyId, Guid id, CancellationToken ct) => svc.ApproveAsync(Actor, id, ct);
    [HttpPost("{id:guid}/reject")] public Task<CustomerRefundView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => svc.RejectAsync(Actor, id, b.Reason, ct);
    [HttpPost("{id:guid}/cancel")] public Task<CustomerRefundView> Cancel(Guid companyId, Guid id, CancelBody b, CancellationToken ct) => svc.CancelAsync(Actor, id, b.ReversalDate, b.Reason, ct);
}
