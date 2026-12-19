using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Crm;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Crm;

public record ServiceContractItemInput(Guid ItemId, [MaxLength(100)] string? SerialNumber);
public record ServiceContractInput(Guid BranchId, Guid CustomerId, ServiceContractKind Kind, DateOnly StartDate, DateOnly EndDate, decimal ContractValue,
    int? VisitsIncluded, int? ResponseHours, [MaxLength(1000)] string? Notes, IReadOnlyList<ServiceContractItemInput>? Items);
public record ServiceContractItemView(Guid ItemId, string ItemCode, string ItemName, string? SerialNumber);
public record ServiceContractView(Guid Id, string? Number, Guid BranchId, Guid CustomerId, string CustomerName, ServiceContractKind Kind, DateOnly StartDate,
    DateOnly EndDate, decimal ContractValue, int? VisitsIncluded, int VisitsUsed, int? VisitsLeft, int? ResponseHours, ServiceContractStatus Status,
    string State, int DaysToExpiry, DateTimeOffset? ActivatedAt, string? CancelReason, Guid? RenewedFromId, string? RenewedFromNumber, Guid? RenewedById,
    string? RenewedByNumber, string? Notes, DateTimeOffset CreatedAt, IReadOnlyList<ServiceContractItemView> Items);

/// <summary>
/// Warranty and AMC contracts (CRM service management). A contract is drafted, then activated by someone with sales approval;
/// service tickets are raised under an active contract that covers the customer, item and serial on the ticket date, and use up its visits.
/// The contract value is for reference only: the customer is billed through a sales invoice, so nothing is posted here.
/// </summary>
public class ServiceContractService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "SERVICE_CONTRACT";

    public async Task<List<ServiceContractView>> ListAsync(Actor actor, ServiceContractStatus? status, Guid? customerId, DateOnly? expiringBy, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.ServiceContracts.AsNoTracking().Include(c => c.Items).Where(c => c.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (customerId is { } cid) q = q.Where(c => c.CustomerId == cid);
        if (expiringBy is { } by)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            q = q.Where(c => c.Status == ServiceContractStatus.Active && c.EndDate >= today && c.EndDate <= by);
        }
        return await ViewsAsync(await q.OrderBy(c => c.EndDate).ThenBy(c => c.Number).Take(500).ToListAsync(ct), ct);
    }

    public async Task<ServiceContractView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        return (await ViewsAsync([await LoadAsync(actor, id, false, ct)], ct))[0];
    }

    /// <summary>Active contracts that cover the customer (and item and serial, when given) on the date: what a new ticket can be raised under.</summary>
    public async Task<List<ServiceContractView>> CoverageAsync(Actor actor, Guid customerId, Guid? itemId, string? serial, DateOnly on, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var list = await db.ServiceContracts.AsNoTracking().Include(c => c.Items)
            .Where(c => c.CompanyId == actor.CompanyId && c.CustomerId == customerId && c.Status == ServiceContractStatus.Active && c.StartDate <= on && c.EndDate >= on)
            .ToListAsync(ct);
        return await ViewsAsync(list.Where(c => Covers(c, itemId, serial)).OrderBy(c => c.EndDate).ToList(), ct);
    }

    public async Task<ServiceContractView> CreateAsync(Actor actor, ServiceContractInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = new ServiceContract { CompanyId = actor.CompanyId, BranchId = branch.Id, Status = ServiceContractStatus.Draft };
        await ApplyAsync(actor, c, input, ct);
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, DraftDate(), DocType, c.Kind == ServiceContractKind.Warranty ? "WTY" : "AMC", ct);
        db.ServiceContracts.Add(c);
        audit.Add(actor.CompanyId, "service_contract.created", nameof(ServiceContract), c.Id, new { c.Number, c.Kind, c.CustomerId, c.ContractValue });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<ServiceContractView> UpdateAsync(Actor actor, Guid id, ServiceContractInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LoadAsync(actor, id, true, ct);
        if (c.Status != ServiceContractStatus.Draft) throw new BusinessRuleException("service_contract.state", $"A {c.Status} contract cannot be edited; renew it instead.");
        if (input.BranchId != c.BranchId) throw new BusinessRuleException("service_contract.branch", "The branch of a contract cannot change.");
        await ApplyAsync(actor, c, input, ct);
        audit.Add(actor.CompanyId, "service_contract.updated", nameof(ServiceContract), c.Id, new { c.Number });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("service_contract.concurrent", "The contract was changed meanwhile; reload it."); }
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>Activation is approval: someone with sales approval, not the person who drafted it, puts the contract in force.</summary>
    public async Task<ServiceContractView> ActivateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LoadAsync(actor, id, true, ct);
        if (c.Status == ServiceContractStatus.Active) return (await ViewsAsync([c], ct))[0];
        if (c.Status != ServiceContractStatus.Draft) throw new BusinessRuleException("service_contract.state", $"A {c.Status} contract cannot be activated.");
        if (c.CreatedBy == actor.UserId) throw new BusinessRuleException("service_contract.self_approval", "Someone other than the person who drafted the contract must activate it.");
        await OverlapCheckAsync(c, ct);
        c.Status = ServiceContractStatus.Active; c.ActivatedBy = actor.UserId; c.ActivatedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "service_contract.activated", nameof(ServiceContract), c.Id, new { c.Number });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("service_contract.concurrent", "The contract was changed meanwhile; reload it."); }
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<ServiceContractView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LoadAsync(actor, id, true, ct);
        if (c.Status == ServiceContractStatus.Cancelled) throw new BusinessRuleException("service_contract.state", "The contract is already cancelled.");
        c.CancelReason = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("service_contract.reason", "Give a reason.");
        c.Status = ServiceContractStatus.Cancelled;
        audit.Add(actor.CompanyId, "service_contract.cancelled", nameof(ServiceContract), c.Id, new { c.Number, c.CancelReason });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("service_contract.concurrent", "The contract was changed meanwhile; reload it."); }
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>Drafts the next period of an active contract: same customer, cover and terms, starting the day after it ends and running as long.</summary>
    public async Task<ServiceContractView> RenewAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var old = await LoadAsync(actor, id, true, ct);
        if (old.Status != ServiceContractStatus.Active) throw new BusinessRuleException("service_contract.state", "Only an active contract can be renewed.");
        if (await db.ServiceContracts.AnyAsync(x => x.RenewedFromId == old.Id && x.Status != ServiceContractStatus.Cancelled, ct))
            throw new BusinessRuleException("service_contract.renewed", "This contract has already been renewed.");
        var months = (old.EndDate.Year - old.StartDate.Year) * 12 + old.EndDate.Month - old.StartDate.Month + 1;
        var start = old.EndDate.AddDays(1);
        var input = new ServiceContractInput(old.BranchId, old.CustomerId, old.Kind, start, start.AddMonths(Math.Max(1, months)).AddDays(-1), old.ContractValue,
            old.VisitsIncluded, old.ResponseHours, old.Notes, old.Items.Select(i => new ServiceContractItemInput(i.ItemId, i.SerialNumber)).ToList());
        var c = new ServiceContract { CompanyId = actor.CompanyId, BranchId = old.BranchId, Status = ServiceContractStatus.Draft, RenewedFromId = old.Id };
        await ApplyAsync(actor, c, input, ct);
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, DraftDate(), DocType, c.Kind == ServiceContractKind.Warranty ? "WTY" : "AMC", ct);
        db.ServiceContracts.Add(c);
        audit.Add(actor.CompanyId, "service_contract.renewed", nameof(ServiceContract), c.Id, new { c.Number, from = old.Number });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>
    /// Checks a ticket against the contract it is raised under and returns the contract number for the ticket's reference.
    /// Called by the ticket service inside its own save.
    /// </summary>
    public async Task<string> CheckTicketAsync(Guid companyId, Guid contractId, Guid customerId, Guid? itemId, string? serial, DateOnly openedOn, Guid? ticketId,
        CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM service_contracts WHERE id = {contractId} FOR UPDATE", ct);
        var c = await db.ServiceContracts.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == contractId && x.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("ticket.contract", "Service contract not found.");
        if (c.CustomerId != customerId) throw new BusinessRuleException("ticket.contract", $"Contract {c.Number} belongs to another customer.");
        if (c.Status != ServiceContractStatus.Active) throw new BusinessRuleException("ticket.contract", $"Contract {c.Number} is {c.Status}, not active.");
        if (openedOn < c.StartDate || openedOn > c.EndDate)
            throw new BusinessRuleException("ticket.contract_period", $"Contract {c.Number} runs {c.StartDate:dd-MMM-yyyy} to {c.EndDate:dd-MMM-yyyy}.");
        if (!Covers(c, itemId, serial)) throw new BusinessRuleException("ticket.contract_cover", $"Contract {c.Number} does not cover this item or serial number.");
        if (c.VisitsIncluded is { } max && await db.ServiceTickets.CountAsync(t => t.ServiceContractId == c.Id && t.Id != ticketId, ct) >= max)
            throw new BusinessRuleException("ticket.contract_visits", $"All {max} visits of contract {c.Number} are used; bill this visit separately or renew the contract.");
        return c.Number!;
    }

    /// <summary>Contracts are numbered in the year they are drafted, which is open even when the contract starts in a later year.</summary>
    private static DateOnly DraftDate() => DateOnly.FromDateTime(DateTime.UtcNow);

    private static bool Covers(ServiceContract c, Guid? itemId, string? serial)
    {
        if (c.Items.Count == 0) return true;
        if (itemId is null) return false;
        return c.Items.Any(i => i.ItemId == itemId && (i.SerialNumber is null || string.Equals(i.SerialNumber, serial?.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    private async Task OverlapCheckAsync(ServiceContract c, CancellationToken ct)
    {
        // Two active contracts over the same equipment for the same days would make it unclear which one a visit uses.
        var others = await db.ServiceContracts.AsNoTracking().Include(x => x.Items)
            .Where(x => x.CompanyId == c.CompanyId && x.CustomerId == c.CustomerId && x.Id != c.Id && x.Status == ServiceContractStatus.Active
                        && x.StartDate <= c.EndDate && x.EndDate >= c.StartDate).ToListAsync(ct);
        foreach (var o in others)
        {
            var clash = o.Items.Count == 0 || c.Items.Count == 0
                || o.Items.Any(a => c.Items.Any(b => a.ItemId == b.ItemId && (a.SerialNumber is null || b.SerialNumber is null
                    || string.Equals(a.SerialNumber, b.SerialNumber, StringComparison.OrdinalIgnoreCase))));
            if (clash) throw new BusinessRuleException("service_contract.overlap", $"Contract {o.Number} already covers this equipment from {o.StartDate:dd-MMM-yyyy} to {o.EndDate:dd-MMM-yyyy}.");
        }
    }

    private async Task ApplyAsync(Actor actor, ServiceContract c, ServiceContractInput input, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(x => x.Id == input.CustomerId && x.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("service_contract.customer", "Customer not found.");
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("service_contract.kind", "Unknown contract kind.");
        if (input.EndDate < input.StartDate || input.EndDate.DayNumber - input.StartDate.DayNumber > 366 * 5)
            throw new BusinessRuleException("service_contract.period", "The contract ends after it starts and runs at most five years.");
        if (input.ContractValue < 0 || decimal.Round(input.ContractValue, 2) != input.ContractValue || input.ContractValue > 99_99_99_999m)
            throw new BusinessRuleException("service_contract.value", "Contract value is a non-negative amount with at most 2 decimals.");
        if (input.VisitsIncluded is < 0 or > 1000) throw new BusinessRuleException("service_contract.visits", "Visits included is 0 to 1000, or blank for unlimited.");
        if (input.ResponseHours is < 1 or > 720) throw new BusinessRuleException("service_contract.response", "Response time is 1 to 720 hours.");
        var items = (input.Items ?? []).Select(i => (i.ItemId, Serial: PurchasingSupport.Clean(i.SerialNumber, 100))).ToList();
        if (items.Count > 200) throw new BusinessRuleException("service_contract.items", "Cover at most 200 items or serials.");
        if (items.Distinct().Count() != items.Count) throw new BusinessRuleException("service_contract.items", "Each item or serial once.");
        var ids = items.Select(i => i.ItemId).Distinct().ToList();
        if (await db.Items.CountAsync(i => ids.Contains(i.Id) && i.CompanyId == actor.CompanyId, ct) != ids.Count)
            throw new BusinessRuleException("service_contract.items", "An item was not found.");

        c.CustomerId = input.CustomerId; c.Kind = input.Kind; c.StartDate = input.StartDate; c.EndDate = input.EndDate; c.ContractValue = input.ContractValue;
        c.VisitsIncluded = input.VisitsIncluded; c.ResponseHours = input.ResponseHours; c.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        foreach (var gone in c.Items.ToList()) { c.Items.Remove(gone); db.ServiceContractItems.Remove(gone); }
        foreach (var (itemId, serial) in items)
        {
            var line = new ServiceContractItem { ServiceContractId = c.Id, ItemId = itemId, SerialNumber = serial };
            db.ServiceContractItems.Add(line);
            if (!c.Items.Contains(line)) c.Items.Add(line);
        }
    }

    private async Task<ServiceContract> LoadAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        if (track) await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM service_contracts WHERE id = {id} FOR UPDATE", ct);
        var q = db.ServiceContracts.Include(c => c.Items).Where(c => c.Id == id && c.CompanyId == actor.CompanyId);
        var c = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("Service contract not found.");
        return c;
    }

    private async Task<List<ServiceContractView>> ViewsAsync(IReadOnlyList<ServiceContract> list, CancellationToken ct)
    {
        var ids = list.Select(c => c.Id).ToList();
        var used = await db.ServiceTickets.AsNoTracking().Where(t => t.ServiceContractId != null && ids.Contains(t.ServiceContractId.Value))
            .GroupBy(t => t.ServiceContractId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var custIds = list.Select(c => c.CustomerId).Distinct().ToList();
        var customers = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var itemIds = list.SelectMany(c => c.Items.Select(i => i.ItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        var fromIds = list.Where(c => c.RenewedFromId != null).Select(c => c.RenewedFromId!.Value).ToList();
        var from = await db.ServiceContracts.AsNoTracking().Where(c => fromIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Number, ct);
        var renewals = await db.ServiceContracts.AsNoTracking().Where(c => c.RenewedFromId != null && ids.Contains(c.RenewedFromId.Value) && c.Status != ServiceContractStatus.Cancelled)
            .Select(c => new { From = c.RenewedFromId!.Value, c.Id, c.Number }).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return list.Select(c =>
        {
            var n = used.GetValueOrDefault(c.Id);
            var state = c.Status switch
            {
                ServiceContractStatus.Draft => "Draft", ServiceContractStatus.Cancelled => "Cancelled",
                _ when today < c.StartDate => "Upcoming", _ when today > c.EndDate => "Expired", _ when c.EndDate.DayNumber - today.DayNumber <= 30 => "Expiring", _ => "Active",
            };
            var renewal = renewals.FirstOrDefault(r => r.From == c.Id);
            return new ServiceContractView(c.Id, c.Number, c.BranchId, c.CustomerId, customers.GetValueOrDefault(c.CustomerId, ""), c.Kind, c.StartDate, c.EndDate,
                c.ContractValue, c.VisitsIncluded, n, c.VisitsIncluded is { } max ? Math.Max(0, max - n) : null, c.ResponseHours, c.Status, state,
                c.EndDate.DayNumber - today.DayNumber, c.ActivatedAt, c.CancelReason, c.RenewedFromId, c.RenewedFromId is { } f ? from.GetValueOrDefault(f) : null,
                renewal?.Id, renewal?.Number, c.Notes, c.CreatedAt,
                c.Items.Select(i => new ServiceContractItemView(i.ItemId, items.GetValueOrDefault(i.ItemId).Code ?? "", items.GetValueOrDefault(i.ItemId).Name ?? "", i.SerialNumber))
                    .OrderBy(i => i.ItemCode).ThenBy(i => i.SerialNumber).ToList());
        }).ToList();
    }
}
