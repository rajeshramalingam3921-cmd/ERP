using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rajex.Api.Contracts;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Controllers;

[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/journals")]
public class JournalsController(JournalService journals, RajexDbContext db) : ControllerBase
{
    private Actor Actor => HttpContext.GetActor();

    [HttpGet]
    public async Task<Paged<JournalSummary>> List(Guid companyId, [FromQuery] JournalStatus? status, [FromQuery] Guid? branchId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, [FromQuery] string? search, [FromQuery] Guid? accountId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        var r = await journals.ListAsync(Actor, new JournalFilter(status, branchId, from, to, search, accountId), new PageRequest(page, pageSize), ct);
        return new Paged<JournalSummary>(r.Items.Select(j => new JournalSummary(j.Id, j.Number, j.BranchId, j.JournalDate, j.Type, j.Status, j.Narration,
            j.Reference, j.TotalDebit, j.CreatedBy, j.CreatedAt)).ToList(), r.Page, r.PageSize, r.Total);
    }

    [HttpGet("{id:guid}")]
    public async Task<JournalView> Get(Guid companyId, Guid id, CancellationToken ct) => await ViewAsync(await journals.GetAsync(Actor, id, ct), ct);

    /// <summary>Send an Idempotency-Key header so retries and double-clicks never create duplicates.</summary>
    [HttpPost]
    public async Task<ActionResult<JournalView>> Create(Guid companyId, JournalBody b, [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
    {
        if (idempotencyKey is { Length: > 100 }) throw new BusinessRuleException("idempotency.key_too_long", "Idempotency-Key must be at most 100 characters.");
        var r = await journals.CreateDraftAsync(Actor, Map(b), string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey, ct);
        var view = await ViewAsync(r.Journal, ct);
        if (r.Replayed) { Response.Headers["Idempotent-Replayed"] = "true"; return Ok(view); }
        return CreatedAtAction(nameof(Get), new { companyId, id = r.Journal.Id }, view);
    }

    [HttpPut("{id:guid}")]
    public async Task<JournalView> Update(Guid companyId, Guid id, JournalBody b, CancellationToken ct) => await ViewAsync(await journals.UpdateDraftAsync(Actor, id, Map(b), ct), ct);

    [HttpPost("{id:guid}/submit")]
    public async Task<JournalView> Submit(Guid companyId, Guid id, CancellationToken ct) => await ViewAsync(await journals.SubmitAsync(Actor, id, ct), ct);

    [HttpPost("{id:guid}/approve")]
    public async Task<JournalView> Approve(Guid companyId, Guid id, CancellationToken ct) => await ViewAsync(await journals.ApproveAsync(Actor, id, ct: ct), ct);

    [HttpPost("{id:guid}/reject")]
    public async Task<JournalView> Reject(Guid companyId, Guid id, ReasonBody b, CancellationToken ct) => await ViewAsync(await journals.RejectAsync(Actor, id, b.Reason, ct), ct);

    [HttpPost("{id:guid}/post")]
    public async Task<JournalView> Post(Guid companyId, Guid id, CancellationToken ct) => await ViewAsync(await journals.PostAsync(Actor, id, ct), ct);

    [HttpPost("{id:guid}/cancel")]
    public async Task<JournalView> Cancel(Guid companyId, Guid id, CancellationToken ct) => await ViewAsync(await journals.CancelAsync(Actor, id, ct), ct);

    /// <summary>Returns the new reversing journal.</summary>
    [HttpPost("{id:guid}/reverse")]
    public async Task<JournalView> Reverse(Guid companyId, Guid id, ReverseBody b, CancellationToken ct) => await ViewAsync(await journals.ReverseAsync(Actor, id, b.ReversalDate, b.Reason, ct), ct);

    /// <summary>Accruals: posted journals marked to reverse, with those due on or before <paramref name="asOf"/> (default today) flagged.</summary>
    [HttpGet("auto-reversals")]
    public Task<IReadOnlyList<AutoReversalRow>> AutoReversals(Guid companyId, [FromQuery] DateOnly? asOf, CancellationToken ct) =>
        journals.PendingAutoReversalsAsync(Actor, asOf ?? CompanyClock.Today, ct);

    /// <summary>Posts the reversal of every accrual due on or before the given date (default today), each dated on its own reversal date.</summary>
    [HttpPost("auto-reversals/run")]
    public Task<AutoReversalRun> RunAutoReversals(Guid companyId, AutoReversalRunBody b, CancellationToken ct) =>
        journals.RunAutoReversalsAsync(Actor, b.AsOf ?? CompanyClock.Today, ct);

    private static JournalInput Map(JournalBody b) => new(b.BranchId, b.JournalDate, b.Narration, b.Reference, b.Type,
        b.Lines.Select(l => new JournalLineInput(l.AccountId, l.Debit, l.Credit, l.Description, l.CostCentreId, l.PartyType, l.PartyId, l.InternalOrderId)).ToList(),
        b.AutoReverseOn);

    private async Task<JournalView> ViewAsync(Journal j, CancellationToken ct)
    {
        var accIds = j.Lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var userIds = new[] { j.CreatedBy, j.ApprovedBy, j.PostedBy }.Where(x => x is not null).Select(x => x!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var branch = await db.Branches.AsNoTracking().Where(b => b.Id == j.BranchId).Select(b => b.Code).FirstAsync(ct);
        string? N(Guid? id) => id is { } v ? names.GetValueOrDefault(v) : null;
        var partyIds = j.Lines.Where(l => l.PartyId is not null).Select(l => l.PartyId!.Value).Distinct().ToList();
        var parties = await db.Suppliers.AsNoTracking().Where(s => partyIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        foreach (var c in await db.Customers.AsNoTracking().Where(c => partyIds.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync(ct)) parties[c.Id] = c.Name;
        foreach (var e in await db.Employees.AsNoTracking().Where(e => partyIds.Contains(e.Id)).Select(e => new { e.Id, e.Name }).ToListAsync(ct)) parties[e.Id] = e.Name;
        return new JournalView(j.Id, j.Number, j.BranchId, branch, j.JournalDate, j.Type, j.Status, j.Narration, j.Reference, j.SourceType, j.SourceId,
            j.TotalDebit, j.TotalCredit, j.ReversalOfId, j.ReversedById, j.RejectionReason, j.CreatedBy, N(j.CreatedBy), j.CreatedAt,
            j.SubmittedBy, j.SubmittedAt, j.ApprovedBy, N(j.ApprovedBy), j.ApprovedAt, j.PostedBy, N(j.PostedBy), j.PostedAt,
            j.Lines.OrderBy(l => l.LineNo).Select(l => new JournalLineView(l.Id, l.LineNo, l.AccountId, accounts[l.AccountId].Code, accounts[l.AccountId].Name,
                l.CostCentreId, l.Debit, l.Credit, l.Description, l.PartyType, l.PartyId,
                l.PartyId is { } pid ? parties.GetValueOrDefault(pid) : null, l.InternalOrderId)).ToList(), j.AutoReverseOn);
    }
}
