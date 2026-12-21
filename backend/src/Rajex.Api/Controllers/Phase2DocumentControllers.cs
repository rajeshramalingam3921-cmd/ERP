using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Maintenance;
using Rajex.Domain.Quality;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Services.Maintenance;
using Rajex.Infrastructure.Services.Quality;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Api.Controllers;

public record EnquiryQuoteResult(SalesEnquiryView Enquiry, QuotationView Quotation);

/// <summary>Sales enquiries (5.2): requests for prices recorded before a quotation.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/sales-enquiries")]
public class SalesEnquiriesController(SalesEnquiryService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<SalesEnquiryList> List(Guid companyId, [FromQuery] EnquiryStatus? status, [FromQuery] Guid? customerId, [FromQuery] string? q, CancellationToken ct) =>
        svc.ListAsync(Actor, status, customerId, q, ct);

    [HttpGet("{id:guid}")] public Task<SalesEnquiryView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<SalesEnquiryView>> Create(Guid companyId, SalesEnquiryInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<SalesEnquiryView> Update(Guid companyId, Guid id, SalesEnquiryInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/lost")] public Task<SalesEnquiryView> Lost(Guid companyId, Guid id, SalesEnquiryCloseInput b, CancellationToken ct) => svc.LostAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<SalesEnquiryView> Cancel(Guid companyId, Guid id, SalesEnquiryCloseInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);

    [HttpPost("{id:guid}/quotation")]
    public async Task<EnquiryQuoteResult> Quote(Guid companyId, Guid id, QuotationInput b, CancellationToken ct)
    {
        var (e, q) = await svc.QuoteAsync(Actor, id, b, ct);
        return new EnquiryQuoteResult(e, q);
    }
}

/// <summary>Quality complaints (8.9) from customers or against suppliers.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/quality/complaints")]
public class QualityComplaintsController(QualityComplaintService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<QualityComplaintList> List(Guid companyId, [FromQuery] ComplaintStatus? status, [FromQuery] ComplaintParty? party,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => svc.ListAsync(Actor, status, party, from, to, ct);

    [HttpGet("parties")] public Task<ComplaintPartyChoices> Parties(Guid companyId, CancellationToken ct) => svc.PartiesAsync(Actor, ct);
    [HttpGet("{id:guid}")] public Task<QualityComplaintView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<QualityComplaintView>> Create(Guid companyId, QualityComplaintInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPut("{id:guid}")] public Task<QualityComplaintView> Update(Guid companyId, Guid id, QualityComplaintInput b, CancellationToken ct) => svc.UpdateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/investigate")]
    public Task<QualityComplaintView> Investigate(Guid companyId, Guid id, ComplaintInvestigateInput b, CancellationToken ct) => svc.InvestigateAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/ncr")] public Task<QualityComplaintView> RaiseNcr(Guid companyId, Guid id, CancellationToken ct) => svc.RaiseNcrAsync(Actor, id, ct);
    [HttpPost("{id:guid}/resolve")]
    public Task<QualityComplaintView> Resolve(Guid companyId, Guid id, ComplaintResolveInput b, CancellationToken ct) => svc.ResolveAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")]
    public Task<QualityComplaintView> Cancel(Guid companyId, Guid id, ComplaintCancelInput b, CancellationToken ct) => svc.CancelAsync(Actor, id, b, ct);
}

/// <summary>Maintenance requests (9.2): raised by anyone in the company, approved into work orders by maintenance.</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/maintenance/requests")]
public class MaintenanceRequestsController(MaintenanceRequestService svc) : PurchasingControllerBase
{
    [HttpGet]
    public Task<MaintenanceRequestList> List(Guid companyId, [FromQuery] string? view, [FromQuery] MaintenanceRequestStatus? status, CancellationToken ct) =>
        svc.ListAsync(Actor, view, status, ct);

    [HttpGet("equipment")] public Task<IReadOnlyList<RequestEquipmentChoice>> Equipment(Guid companyId, CancellationToken ct) => svc.EquipmentAsync(Actor, ct);
    [HttpGet("{id:guid}")] public Task<MaintenanceRequestView> Get(Guid companyId, Guid id, CancellationToken ct) => svc.GetAsync(Actor, id, ct);

    [HttpPost]
    public async Task<ActionResult<MaintenanceRequestView>> Create(Guid companyId, MaintenanceRequestInput b, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var (v, replayed) = await svc.CreateAsync(Actor, b, Key(key), ct);
        return Created(nameof(Get), companyId, v.Id, v, replayed);
    }

    [HttpPost("{id:guid}/approve")]
    public Task<MaintenanceRequestView> Approve(Guid companyId, Guid id, MaintenanceRequestApproveInput b, CancellationToken ct) => svc.ApproveAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/reject")]
    public Task<MaintenanceRequestView> Reject(Guid companyId, Guid id, MaintenanceRequestRejectInput b, CancellationToken ct) => svc.RejectAsync(Actor, id, b, ct);
    [HttpPost("{id:guid}/cancel")] public Task<MaintenanceRequestView> Cancel(Guid companyId, Guid id, CancellationToken ct) => svc.CancelAsync(Actor, id, ct);
}
