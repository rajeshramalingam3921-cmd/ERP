using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record SalesContractInput(Guid BranchId, Guid CustomerId, Guid? SalespersonId, [MaxLength(2)] string? PlaceOfSupply, DateOnly ContractDate,
    DateOnly ValidFrom, DateOnly ValidTo, [MaxLength(100)] string? CustomerReference, [MaxLength(2000)] string? Terms, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<SalesLineInput> Lines);
public record SalesContractLineView(SalesLineView Line, decimal ReleasedQuantity, decimal RemainingQuantity);
public record SalesContractReleaseView(Guid SalesOrderId, string? OrderNumber, DateOnly OrderDate, SalesOrderStatus Status, int ContractLineNo, decimal Quantity);
public record SalesContractView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, Guid? SalespersonId, DateOnly ContractDate, DateOnly ValidFrom,
    DateOnly ValidTo, string? CustomerReference, SalesContractStatus Status, string? PlaceOfSupply, bool IsInterState, decimal TaxableAmount,
    decimal TotalAmount, decimal ReleasedValue, string? Terms, string? Notes, string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt,
    Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IReadOnlyList<SalesContractLineView> Lines, IReadOnlyList<SalesContractReleaseView> Releases);

/// <summary>
/// Sales contracts: agreed quantities and prices for a customer over a period. Approval follows the company's sales-order approval
/// setting with maker-checker. <see cref="SalesOrderService"/> checks releases on save and reserves contract quantity on approval.
/// </summary>
public class SalesContractService(RajexDbContext db, SalesSupport support, AuditWriter audit)
{
    public const string DocType = "SALES_CONTRACT";
    public const string Prefix = "SC";

    public async Task<Paged<SalesContractView>> ListAsync(Actor actor, SalesContractStatus? status, Guid? customerId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.SalesContracts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (customerId is { } cid) q = q.Where(c => c.CustomerId == cid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(c => c.ContractDate).ThenByDescending(c => c.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SalesContractView>(await ViewsAsync(items, false, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<SalesContractView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var c = await db.SalesContracts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Sales contract not found.");
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<(SalesContractView View, bool Replayed)> CreateAsync(Actor actor, SalesContractInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        if (key is not null && await db.SalesContracts.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], true, ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = new SalesContract { CompanyId = actor.CompanyId, Status = SalesContractStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, c, input, ct);
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, c.ContractDate, DocType, Prefix, ct);
        db.SalesContracts.Add(c);
        audit.Add(actor.CompanyId, "sales_contract.created", nameof(SalesContract), c.Id, new { c.Number, c.TotalAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && Purchasing.PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.SalesContracts.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], true, ct))[0], true);
        }
        return ((await ViewsAsync([c], true, ct))[0], false);
    }

    public async Task<SalesContractView> UpdateAsync(Actor actor, Guid id, SalesContractInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != SalesContractStatus.Draft) throw new BusinessRuleException("sales_contract.not_editable", $"A {c.Status} sales contract cannot be edited.");
        if (input.BranchId != c.BranchId) throw new BusinessRuleException("sales_contract.branch", "The branch of a numbered sales contract cannot change.");
        db.SalesContractLines.RemoveRange(c.Lines);
        await db.SaveChangesAsync(ct);
        c.Lines.Clear();
        await ApplyAsync(actor, c, input, ct);
        audit.Add(actor.CompanyId, "sales_contract.updated", nameof(SalesContract), c.Id, new { c.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<SalesContractView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status is SalesContractStatus.PendingApproval or SalesContractStatus.Active) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != SalesContractStatus.Draft) throw new BusinessRuleException("sales_contract.state", $"Only drafts can be submitted (current: {c.Status}).");
        await support.CustomerAsync(actor.CompanyId, c.CustomerId, requireActive: true, ct);
        c.SubmittedBy = actor.UserId; c.SubmittedAt = DateTimeOffset.UtcNow; c.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequireSalesOrderApproval) c.Status = SalesContractStatus.PendingApproval;
        else { c.Status = SalesContractStatus.Active; c.ApprovedBy = actor.UserId; c.ApprovedAt = DateTimeOffset.UtcNow; }
        audit.Add(actor.CompanyId, "sales_contract.submitted", nameof(SalesContract), c.Id, new { c.Status });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<SalesContractView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == SalesContractStatus.Active && c.ApprovedBy == actor.UserId) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != SalesContractStatus.PendingApproval)
            throw new BusinessRuleException("sales_contract.state", $"Only contracts awaiting approval can be approved (current: {c.Status}).");
        SalesSupport.EnsureNotMaker(actor, c, "sales contract");
        SalesSupport.EnsureWithinLimit(actor, c.TotalAmount, "Sales contract");
        c.Status = SalesContractStatus.Active; c.ApprovedBy = actor.UserId; c.ApprovedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "sales_contract.approved", nameof(SalesContract), c.Id, new { c.TotalAmount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<SalesContractView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("sales_contract.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != SalesContractStatus.PendingApproval)
            throw new BusinessRuleException("sales_contract.state", $"Only contracts awaiting approval can be rejected (current: {c.Status}).");
        SalesSupport.EnsureNotMaker(actor, c, "sales contract");
        c.Status = SalesContractStatus.Draft; c.RejectionReason = SalesSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "sales_contract.rejected", nameof(SalesContract), c.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<SalesContractView> CloseAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == SalesContractStatus.Closed) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != SalesContractStatus.Active) throw new BusinessRuleException("sales_contract.state", $"Only active contracts can be closed (current: {c.Status}).");
        if (await PendingReleasesAsync(c, ct))
            throw new BusinessRuleException("sales_contract.pending_orders", "Approve, reject or cancel the sales orders still waiting against this contract first.");
        c.Status = SalesContractStatus.Closed;
        audit.Add(actor.CompanyId, "sales_contract.closed", nameof(SalesContract), c.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<SalesContractView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == SalesContractStatus.Cancelled) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status == SalesContractStatus.Closed) throw new BusinessRuleException("sales_contract.state", "A closed contract cannot be cancelled.");
        if (c.Status == SalesContractStatus.Active)
        {
            actor.Require(Permissions.SalesApprove);
            if (c.Lines.Any(l => l.ReleasedQuantity > 0) || await PendingReleasesAsync(c, ct))
                throw new BusinessRuleException("sales_contract.released", "Sales orders have been placed against this contract; close it instead.");
        }
        else actor.Require(Permissions.SalesCreate);
        c.Status = SalesContractStatus.Cancelled;
        audit.Add(actor.CompanyId, "sales_contract.cancelled", nameof(SalesContract), c.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    private Task<bool> PendingReleasesAsync(SalesContract c, CancellationToken ct)
    {
        var lineIds = c.Lines.Select(l => l.Id).ToList();
        return (from ol in db.SalesOrderLines
                join o in db.SalesOrders on ol.SalesOrderId equals o.Id
                where ol.ContractLineId != null && lineIds.Contains(ol.ContractLineId.Value)
                      && (o.Status == SalesOrderStatus.Draft || o.Status == SalesOrderStatus.PendingApproval)
                select o.Id).AnyAsync(ct);
    }

    private async Task<SalesContract> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("sales_contracts", id, ct);
        var c = await db.SalesContracts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Sales contract not found.");
        return c;
    }

    private async Task ApplyAsync(Actor actor, SalesContract c, SalesContractInput input, CancellationToken ct)
    {
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        var customer = await support.CustomerAsync(actor.CompanyId, input.CustomerId, requireActive: true, ct);
        if (input.ValidTo < input.ValidFrom) throw new BusinessRuleException("sales_contract.validity", "The contract ends before it starts.");
        if (input.Lines is { Count: > 0 } && input.Lines.Where(l => l.ItemId is not null).GroupBy(l => l.ItemId).Any(g => g.Count() > 1))
            throw new BusinessRuleException("sales_contract.duplicate_item", "Each item can appear only once in a contract.");
        var (pos, inter) = await support.SupplyAsync(actor.CompanyId, branch, customer, input.PlaceOfSupply, ct);
        c.BranchId = branch.Id; c.CustomerId = customer.Id; c.SalespersonId = await support.SalespersonAsync(actor.CompanyId, input.SalespersonId ?? customer.SalespersonId, ct);
        c.PlaceOfSupply = pos; c.IsInterState = inter; c.ContractDate = input.ContractDate; c.ValidFrom = input.ValidFrom; c.ValidTo = input.ValidTo;
        c.CustomerReference = SalesSupport.Clean(input.CustomerReference, 100); c.Terms = SalesSupport.Clean(input.Terms, 2000); c.Notes = SalesSupport.Clean(input.Notes, 1000);
        var lines = await support.BuildLinesAsync(actor.CompanyId, input.Lines, inter, _ => new SalesContractLine { ContractId = c.Id }, ct);
        c.Lines.AddRange(lines);
        await support.CheckTaxAsync(actor.CompanyId, customer, input.ContractDate, lines, taxInvoice: false, ct);
        SalesSupport.Totals(c, lines);
        if (c.TotalAmount <= 0) throw new BusinessRuleException("sales_contract.zero", "The contract value must be greater than zero.");
    }

    private async Task<List<SalesContractView>> ViewsAsync(IReadOnlyList<SalesContract> list, bool withReleases, CancellationToken ct)
    {
        var names = await support.CustomerNamesAsync(list.Select(c => c.CustomerId), ct);
        var releases = new List<(Guid ContractId, SalesContractReleaseView View)>();
        if (withReleases)
        {
            var lineMap = list.SelectMany(c => c.Lines).ToDictionary(l => l.Id);
            var lineIds = lineMap.Keys.ToList();
            var rows = await (from ol in db.SalesOrderLines
                              join o in db.SalesOrders on ol.SalesOrderId equals o.Id
                              where ol.ContractLineId != null && lineIds.Contains(ol.ContractLineId.Value)
                              select new { ol.ContractLineId, o.Id, o.Number, o.OrderDate, o.Status, ol.Quantity }).ToListAsync(ct);
            releases = rows.OrderBy(r => r.OrderDate).ThenBy(r => r.Number).Select(r => (lineMap[r.ContractLineId!.Value].ContractId,
                new SalesContractReleaseView(r.Id, r.Number, r.OrderDate, r.Status, lineMap[r.ContractLineId!.Value].LineNo, r.Quantity))).ToList();
        }
        return list.Select(c => new SalesContractView(c.Id, c.Number, c.BranchId, c.CustomerId, names.GetValueOrDefault(c.CustomerId, ""), c.SalespersonId, c.ContractDate,
            c.ValidFrom, c.ValidTo, c.CustomerReference, c.Status, c.PlaceOfSupply, c.IsInterState, c.TaxableAmount, c.TotalAmount,
            Rajex.Domain.Purchasing.PurchaseRules.Money(c.Lines.Sum(l => l.TaxableAmount * l.ReleasedQuantity / l.Quantity)),
            c.Terms, c.Notes, c.RejectionReason, c.CreatedBy, c.CreatedAt, c.ApprovedBy, c.ApprovedAt,
            c.Lines.OrderBy(l => l.LineNo).Select(l => new SalesContractLineView(SalesSupport.View(l), l.ReleasedQuantity, l.Quantity - l.ReleasedQuantity)).ToList(),
            releases.Where(r => r.ContractId == c.Id).Select(r => r.View).ToList())).ToList();
    }
}
