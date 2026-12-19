using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;

namespace Rajex.Infrastructure.Services.Purchasing;

public record PurchaseContractLineInput([Required, MaxLength(500)] string Description, Guid? ItemId, Guid? AccountId, [MaxLength(20)] string? Uom,
    decimal Quantity, decimal Rate, decimal GstRate);
public record PurchaseContractInput(Guid BranchId, Guid SupplierId, DateOnly ContractDate, DateOnly ValidFrom, DateOnly ValidTo,
    [MaxLength(100)] string? SupplierReference, [MaxLength(2000)] string? Terms, [MaxLength(1000)] string? Notes,
    [Required, MinLength(1), MaxLength(200)] List<PurchaseContractLineInput> Lines);

public record PurchaseContractLineView(Guid Id, int LineNo, Guid? ItemId, string Description, Guid? AccountId, string Uom, decimal Quantity, decimal Rate,
    decimal GstRate, decimal ReleasedQuantity, decimal RemainingQuantity);
public record PurchaseContractView(Guid Id, string? Number, Guid BranchId, Guid SupplierId, string SupplierName, DateOnly ContractDate, DateOnly ValidFrom,
    DateOnly ValidTo, string? SupplierReference, PurchaseContractStatus Status, string? Terms, string? Notes, decimal TotalValue, decimal ReleasedValue,
    string? RejectionReason, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt,
    IReadOnlyList<PurchaseContractLineView> Lines, IReadOnlyList<ContractReleaseView> Releases);
public record ContractReleaseView(Guid PurchaseOrderId, string? PoNumber, DateOnly OrderDate, PurchaseOrderStatus Status, int ContractLineNo, decimal Quantity);

/// <summary>
/// Purchase contracts (framework agreements). Approval follows the company's purchase-approval setting with maker-checker. Purchase orders
/// release quantity against active contracts: <see cref="PurchaseOrderService"/> checks supplier, validity, item, unit and rate when the
/// order is saved, and reserves the quantity under a lock when it is approved.
/// </summary>
public class PurchaseContractService(RajexDbContext db, PurchasingSupport support, InventorySupport inventory, AuditWriter audit, Tax.TaxPolicy tax)
{
    public const string DocType = "PURCHASE_CONTRACT";
    public const string Prefix = "PC";

    public async Task<Paged<PurchaseContractView>> ListAsync(Actor actor, PurchaseContractStatus? status, Guid? supplierId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var q = db.PurchaseContracts.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (supplierId is { } sid) q = q.Where(c => c.SupplierId == sid);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(c => c.ContractDate).ThenByDescending(c => c.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<PurchaseContractView>(await ViewsAsync(items, withReleases: false, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<PurchaseContractView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var c = await db.PurchaseContracts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Purchase contract not found.");
        return (await ViewsAsync([c], withReleases: true, ct))[0];
    }

    public async Task<(PurchaseContractView View, bool Replayed)> CreateAsync(Actor actor, PurchaseContractInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (key is not null && await db.PurchaseContracts.AsNoTracking().Include(r => r.Lines).FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], true, ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = new PurchaseContract { CompanyId = actor.CompanyId, Status = PurchaseContractStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, c, input, ct);
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, c.ContractDate, DocType, Prefix, ct);
        db.PurchaseContracts.Add(c);
        audit.Add(actor.CompanyId, "purchase_contract.created", nameof(PurchaseContract), c.Id, new { c.Number, c.TotalValue });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.PurchaseContracts.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], true, ct))[0], true);
        }
        return ((await ViewsAsync([c], true, ct))[0], false);
    }

    public async Task<PurchaseContractView> UpdateAsync(Actor actor, Guid id, PurchaseContractInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != PurchaseContractStatus.Draft) throw new BusinessRuleException("purchase_contract.not_editable", $"A {c.Status} purchase contract cannot be edited.");
        if (input.BranchId != c.BranchId) throw new BusinessRuleException("purchase_contract.branch", "The branch of a numbered purchase contract cannot change.");
        db.PurchaseContractLines.RemoveRange(c.Lines);
        await db.SaveChangesAsync(ct);
        c.Lines.Clear();
        await ApplyAsync(actor, c, input, ct);
        audit.Add(actor.CompanyId, "purchase_contract.updated", nameof(PurchaseContract), c.Id, new { c.TotalValue });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<PurchaseContractView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status is PurchaseContractStatus.PendingApproval or PurchaseContractStatus.Active) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != PurchaseContractStatus.Draft) throw new BusinessRuleException("purchase_contract.state", $"Only drafts can be submitted (current: {c.Status}).");
        await support.SupplierAsync(actor.CompanyId, c.SupplierId, requireActive: true, ct);
        c.SubmittedBy = actor.UserId; c.SubmittedAt = DateTimeOffset.UtcNow; c.RejectionReason = null;
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePurchaseApproval) c.Status = PurchaseContractStatus.PendingApproval;
        else { c.Status = PurchaseContractStatus.Active; c.ApprovedBy = actor.UserId; c.ApprovedAt = DateTimeOffset.UtcNow; }
        audit.Add(actor.CompanyId, "purchase_contract.submitted", nameof(PurchaseContract), c.Id, new { c.Status });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<PurchaseContractView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == PurchaseContractStatus.Active && c.ApprovedBy == actor.UserId) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != PurchaseContractStatus.PendingApproval)
            throw new BusinessRuleException("purchase_contract.state", $"Only contracts awaiting approval can be approved (current: {c.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, c, "purchase contract");
        PurchasingSupport.EnsureWithinLimit(actor, c.TotalValue, "Purchase contract");
        c.Status = PurchaseContractStatus.Active; c.ApprovedBy = actor.UserId; c.ApprovedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "purchase_contract.approved", nameof(PurchaseContract), c.Id, new { c.TotalValue });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    public async Task<PurchaseContractView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("purchase_contract.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != PurchaseContractStatus.PendingApproval)
            throw new BusinessRuleException("purchase_contract.state", $"Only contracts awaiting approval can be rejected (current: {c.Status}).");
        PurchasingSupport.EnsureNotMaker(actor, c, "purchase contract");
        c.Status = PurchaseContractStatus.Draft; c.RejectionReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "purchase_contract.rejected", nameof(PurchaseContract), c.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    /// <summary>Closes an active contract: no further releases. Orders already placed are unaffected.</summary>
    public async Task<PurchaseContractView> CloseAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == PurchaseContractStatus.Closed) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status != PurchaseContractStatus.Active) throw new BusinessRuleException("purchase_contract.state", $"Only active contracts can be closed (current: {c.Status}).");
        if (await PendingReleasesAsync(c, ct))
            throw new BusinessRuleException("purchase_contract.pending_orders", "Approve, reject or cancel the purchase orders still waiting against this contract first.");
        c.Status = PurchaseContractStatus.Closed;
        audit.Add(actor.CompanyId, "purchase_contract.closed", nameof(PurchaseContract), c.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    /// <summary>Drafts and pending contracts can be cancelled; an active one only while nothing has been released against it.</summary>
    public async Task<PurchaseContractView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == PurchaseContractStatus.Cancelled) return (await ViewsAsync([c], true, ct))[0];
        if (c.Status == PurchaseContractStatus.Closed) throw new BusinessRuleException("purchase_contract.state", "A closed contract cannot be cancelled.");
        if (c.Status == PurchaseContractStatus.Active)
        {
            actor.Require(Permissions.PurchaseApprove);
            if (c.Lines.Any(l => l.ReleasedQuantity > 0) || await PendingReleasesAsync(c, ct))
                throw new BusinessRuleException("purchase_contract.released", "Purchase orders have been placed against this contract; close it instead.");
        }
        else actor.Require(Permissions.PurchaseCreate);
        c.Status = PurchaseContractStatus.Cancelled;
        audit.Add(actor.CompanyId, "purchase_contract.cancelled", nameof(PurchaseContract), c.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], true, ct))[0];
    }

    private Task<bool> PendingReleasesAsync(PurchaseContract c, CancellationToken ct)
    {
        var lineIds = c.Lines.Select(l => l.Id).ToList();
        return (from pl in db.PurchaseOrderLines
                join p in db.PurchaseOrders on pl.PurchaseOrderId equals p.Id
                where pl.ContractLineId != null && lineIds.Contains(pl.ContractLineId.Value)
                      && (p.Status == PurchaseOrderStatus.Draft || p.Status == PurchaseOrderStatus.PendingApproval)
                select p.Id).AnyAsync(ct);
    }

    private async Task<PurchaseContract> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("purchase_contracts", id, ct);
        var c = await db.PurchaseContracts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Purchase contract not found.");
        return c;
    }

    private async Task ApplyAsync(Actor actor, PurchaseContract c, PurchaseContractInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        var supplier = await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: true, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("purchase_contract.lines", "Add at least one line.");
        if (input.ValidTo < input.ValidFrom) throw new BusinessRuleException("purchase_contract.validity", "The contract ends before it starts.");
        var items = await inventory.ItemsAsync(actor.CompanyId, input.Lines.Select(l => l.ItemId), requireActive: true, ct);
        var nonStock = input.Lines.Where(l => l.ItemId is not { } i || !items[i].IsStock).ToList();
        if (nonStock.Any(l => l.AccountId is null))
            throw new BusinessRuleException("purchase_contract.account", "Lines without a stock item need an expense or asset ledger.");
        await support.PurchaseAccountsAsync(actor.CompanyId, nonStock.Select(l => l.AccountId!.Value), ct);
        if (input.Lines.Where(l => l.ItemId is not null).GroupBy(l => l.ItemId).Any(g => g.Count() > 1))
            throw new BusinessRuleException("purchase_contract.duplicate_item", "Each item can appear only once in a contract.");

        c.BranchId = input.BranchId; c.SupplierId = supplier.Id; c.ContractDate = input.ContractDate;
        c.ValidFrom = input.ValidFrom; c.ValidTo = input.ValidTo;
        c.SupplierReference = PurchasingSupport.Clean(input.SupplierReference, 100);
        c.Terms = PurchasingSupport.Clean(input.Terms, 2000); c.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var n = 0;
        decimal total = 0;
        foreach (var l in input.Lines)
        {
            n++;
            if (string.IsNullOrWhiteSpace(l.Description)) throw new BusinessRuleException("purchase_contract.description", $"Line {n}: description is required.");
            PurchaseRules.ValidateQuantity(l.Quantity, n);
            PurchaseRules.ValidateRate(l.Rate, n);
            if (l.GstRate is < 0 or > 100) throw new BusinessRuleException("purchase_contract.gst", $"Line {n}: GST rate must be between 0 and 100.");
            var item = l.ItemId is { } iid ? items[iid] : null;
            var unit = item?.Unit(l.Uom, n);
            if (item is not null) item.StockQuantity(l.Quantity, unit!.Code, unit.Factor, n);
            c.Lines.Add(new PurchaseContractLine
            {
                ContractId = c.Id, LineNo = n, ItemId = item?.Item.Id, Description = l.Description.Trim(),
                AccountId = item is { IsStock: true } ? null : l.AccountId,
                Uom = unit?.Code ?? PurchasingSupport.Clean(l.Uom, 20)?.ToUpperInvariant() ?? "NOS",
                Quantity = l.Quantity, Rate = l.Rate, GstRate = l.GstRate,
            });
            total += PurchaseRules.LineAmount(l.Quantity, l.Rate);
        }
        c.TotalValue = total;
        // Same GST rules as the purchase orders that will release it: configured rates, and only registered suppliers may charge GST.
        await tax.CheckPurchaseAsync(await support.CompanyAsync(actor.CompanyId, ct), supplier, input.ContractDate,
            c.Lines.Select(x => new Tax.TaxLine(x.LineNo, x.GstRate, null)), ct);
    }

    private async Task<List<PurchaseContractView>> ViewsAsync(IReadOnlyList<PurchaseContract> list, bool withReleases, CancellationToken ct)
    {
        var ids = list.Select(p => p.SupplierId).Distinct().ToList();
        var names = await db.Suppliers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var releases = new List<(Guid ContractId, ContractReleaseView View)>();
        if (withReleases)
        {
            var lineIds = list.SelectMany(c => c.Lines).Select(l => l.Id).ToList();
            var lineMap = list.SelectMany(c => c.Lines).ToDictionary(l => l.Id);
            var rows = await (from pl in db.PurchaseOrderLines
                              join p in db.PurchaseOrders on pl.PurchaseOrderId equals p.Id
                              where pl.ContractLineId != null && lineIds.Contains(pl.ContractLineId.Value)
                              select new { pl.ContractLineId, p.Id, p.Number, p.OrderDate, p.Status, pl.Quantity }).ToListAsync(ct);
            releases = rows.OrderBy(r => r.OrderDate).ThenBy(r => r.Number)
                .Select(r => (lineMap[r.ContractLineId!.Value].ContractId,
                    new ContractReleaseView(r.Id, r.Number, r.OrderDate, r.Status, lineMap[r.ContractLineId!.Value].LineNo, r.Quantity))).ToList();
        }
        return list.Select(c => new PurchaseContractView(c.Id, c.Number, c.BranchId, c.SupplierId, names.GetValueOrDefault(c.SupplierId, ""), c.ContractDate,
            c.ValidFrom, c.ValidTo, c.SupplierReference, c.Status, c.Terms, c.Notes, c.TotalValue,
            c.Lines.Sum(l => PurchaseRules.LineAmount(l.ReleasedQuantity, l.Rate)), c.RejectionReason, c.CreatedBy, c.CreatedAt, c.ApprovedBy, c.ApprovedAt,
            c.Lines.OrderBy(l => l.LineNo).Select(l => new PurchaseContractLineView(l.Id, l.LineNo, l.ItemId, l.Description, l.AccountId, l.Uom, l.Quantity,
                l.Rate, l.GstRate, l.ReleasedQuantity, l.Quantity - l.ReleasedQuantity)).ToList(),
            releases.Where(r => r.ContractId == c.Id).Select(r => r.View).ToList())).ToList();
    }
}
