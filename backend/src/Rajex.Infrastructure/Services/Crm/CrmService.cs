using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Crm;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services.Crm;

public record LeadInput(
    [Required, MaxLength(200)] string Name,
    [MaxLength(40)] string? Code = null,
    [MaxLength(200)] string? CompanyName = null,
    [MaxLength(150)] string? ContactName = null,
    [MaxLength(254)] string? Email = null,
    [MaxLength(30)] string? Phone = null,
    [MaxLength(2)] string? StateCode = null,
    [MaxLength(15)] string? Gstin = null,
    [MaxLength(60)] string? Source = null,
    LeadStage Stage = LeadStage.New,
    [Range(0, 999999999999)] decimal ExpectedValue = 0m,
    [Range(0, 100)] int ProbabilityPercent = 25,
    DateOnly? ExpectedCloseDate = null,
    Guid? SalespersonId = null,
    [MaxLength(500)] string? LostReason = null,
    [MaxLength(2000)] string? Notes = null);

public record LeadActivityInput([Required, MaxLength(30)] string Kind, [Required, MaxLength(1000)] string Summary, DateOnly? NextFollowUp = null);
public record LeadActivityView(Guid Id, DateTimeOffset ActivityAt, string Kind, string Summary, DateOnly? NextFollowUp, Guid? LoggedBy);
public record LeadView(Guid Id, string Code, string Name, string? CompanyName, string? ContactName, string? Email, string? Phone,
    string? StateCode, string? Gstin, string? Source, LeadStage Stage, decimal ExpectedValue, int ProbabilityPercent, decimal WeightedValue,
    DateOnly? ExpectedCloseDate, Guid? SalespersonId, string? SalespersonName, Guid? ConvertedCustomerId, string? LostReason, string? Notes,
    DateTimeOffset CreatedAt, IReadOnlyList<LeadActivityView> Activities);

public record PipelineStageSummary(LeadStage Stage, int Count, decimal ExpectedValue, decimal WeightedValue);
public record PipelineSummary(int TotalLeads, int OpenLeads, int WonLeads, decimal TotalOpenValue, decimal WeightedOpenValue, IReadOnlyList<PipelineStageSummary> ByStage);

public record ServiceTicketInput(
    Guid CustomerId,
    [Required, MaxLength(200)] string Subject,
    DateOnly OpenedOn,
    Guid? ItemId = null,
    [MaxLength(100)] string? SerialNumber = null,
    [MaxLength(2000)] string? Description = null,
    [MaxLength(100)] string? ContractRef = null,
    TicketPriority Priority = TicketPriority.Medium,
    TicketStatus Status = TicketStatus.Open,
    DateOnly? DueOn = null,
    DateOnly? ResolvedOn = null,
    [MaxLength(2000)] string? ResolutionNotes = null,
    Guid? AssignedToUserId = null,
    Guid? ServiceContractId = null);

public record ServiceTicketView(Guid Id, string Number, Guid CustomerId, string CustomerName, Guid? ItemId, string? ItemCode,
    string? SerialNumber, string Subject, string? Description, string? ContractRef, TicketPriority Priority, TicketStatus Status,
    DateOnly OpenedOn, DateOnly? DueOn, DateOnly? ResolvedOn, string? ResolutionNotes, Guid? AssignedToUserId, DateTimeOffset CreatedAt, Guid? ServiceContractId = null);

/// <summary>SAP SD / CRM: Sales Leads, Opportunity Pipeline, Lead-to-Customer conversion, and AMC/Warranty Service Tickets.</summary>
public class CrmService(RajexDbContext db, CustomerService customers, ServiceContractService contracts, AuditWriter audit)
{
    public async Task<List<LeadView>> ListLeadsAsync(Actor actor, LeadStage? stage, string? search, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.Leads.AsNoTracking().Include(l => l.Activities).Where(l => l.CompanyId == actor.CompanyId);
        if (stage is { } s) q = q.Where(l => l.Stage == s);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            q = q.Where(l => EF.Functions.ILike(l.Code, term) || EF.Functions.ILike(l.Name, term) || (l.CompanyName != null && EF.Functions.ILike(l.CompanyName, term)));
        }
        var list = await q.OrderByDescending(l => l.CreatedAt).Take(200).ToListAsync(ct);
        return await LeadViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<PipelineSummary> PipelineAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var leads = await db.Leads.AsNoTracking().Where(l => l.CompanyId == actor.CompanyId).ToListAsync(ct);
        var stages = Enum.GetValues<LeadStage>().Select(st =>
        {
            var g = leads.Where(l => l.Stage == st).ToList();
            return new PipelineStageSummary(st, g.Count, g.Sum(x => x.ExpectedValue), g.Sum(x => Math.Round(x.ExpectedValue * x.ProbabilityPercent / 100m, 2)));
        }).ToList();
        var open = leads.Where(l => l.Stage is not (LeadStage.Won or LeadStage.Lost)).ToList();
        return new(leads.Count, open.Count, leads.Count(l => l.Stage == LeadStage.Won),
            open.Sum(x => x.ExpectedValue), open.Sum(x => Math.Round(x.ExpectedValue * x.ProbabilityPercent / 100m, 2)), stages);
    }

    public async Task<LeadView> SaveLeadAsync(Actor actor, Guid? id, LeadInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        var code = string.IsNullOrWhiteSpace(input.Code)
            ? $"LD-{DateTime.UtcNow:yyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}"
            : input.Code.Trim().ToUpperInvariant();
        if (await db.Leads.AnyAsync(l => l.CompanyId == actor.CompanyId && l.Code == code && l.Id != id, ct))
            throw new BusinessRuleException("lead.duplicate_code", $"Lead code '{code}' already exists.");
        if (input.Stage == LeadStage.Lost && string.IsNullOrWhiteSpace(input.LostReason))
            throw new BusinessRuleException("lead.lost_reason", "Give a lost reason when marking a lead as Lost.");

        Lead lead;
        if (id is null)
        {
            lead = new Lead { CompanyId = actor.CompanyId };
            db.Leads.Add(lead);
        }
        else
        {
            lead = await db.Leads.Include(l => l.Activities).FirstOrDefaultAsync(l => l.Id == id && l.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Lead not found.");
        }
        lead.Code = code;
        lead.Name = input.Name.Trim();
        lead.CompanyName = PurchasingSupport.Clean(input.CompanyName, 200);
        lead.ContactName = PurchasingSupport.Clean(input.ContactName, 150);
        lead.Email = PurchasingSupport.Clean(input.Email, 254);
        lead.Phone = PurchasingSupport.Clean(input.Phone, 30);
        lead.StateCode = PurchasingSupport.Clean(input.StateCode, 2);
        lead.Gstin = PurchasingSupport.Clean(input.Gstin, 15)?.ToUpperInvariant();
        lead.Source = PurchasingSupport.Clean(input.Source, 60);
        lead.Stage = input.Stage;
        lead.ExpectedValue = input.ExpectedValue;
        lead.ProbabilityPercent = input.Stage == LeadStage.Won ? 100 : (input.Stage == LeadStage.Lost ? 0 : input.ProbabilityPercent);
        lead.ExpectedCloseDate = input.ExpectedCloseDate;
        lead.SalespersonId = input.SalespersonId;
        lead.LostReason = PurchasingSupport.Clean(input.LostReason, 500);
        lead.Notes = PurchasingSupport.Clean(input.Notes, 2000);
        audit.Add(actor.CompanyId, id is null ? "lead.created" : "lead.updated", nameof(Lead), lead.Id, new { lead.Code, lead.Stage, lead.ExpectedValue });
        await db.SaveChangesAsync(ct);
        return (await LeadViewsAsync(actor.CompanyId, [lead], ct))[0];
    }

    public async Task<LeadView> AddActivityAsync(Actor actor, Guid leadId, LeadActivityInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        var lead = await db.Leads.Include(l => l.Activities).FirstOrDefaultAsync(l => l.Id == leadId && l.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Lead not found.");
        var act = new LeadActivity
        {
            LeadId = lead.Id, ActivityAt = DateTimeOffset.UtcNow, Kind = input.Kind.Trim(),
            Summary = input.Summary.Trim(), NextFollowUp = input.NextFollowUp, LoggedBy = actor.UserId
        };
        db.LeadActivities.Add(act);
        audit.Add(actor.CompanyId, "lead.activity_added", nameof(Lead), lead.Id, new { input.Kind });
        await db.SaveChangesAsync(ct);
        return (await LeadViewsAsync(actor.CompanyId, [lead], ct))[0];
    }

    /// <summary>Converts a CRM lead into an ERP Customer master record via CustomerService and marks the lead Won.</summary>
    public async Task<(LeadView Lead, CustomerView Customer)> ConvertToCustomerAsync(Actor actor, Guid leadId, string? customerCode, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lead = await db.Leads.Include(l => l.Activities).FirstOrDefaultAsync(l => l.Id == leadId && l.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Lead not found.");
        if (lead.ConvertedCustomerId is not null)
            throw new BusinessRuleException("lead.already_converted", "This lead has already been converted to a customer.");

        var code = string.IsNullOrWhiteSpace(customerCode)
            ? $"C-{lead.Code.Replace("LD-", "")}".Truncate(20)
            : customerCode.Trim().ToUpperInvariant();
        var cust = await customers.SaveAsync(actor, null, new CustomerInput(
            code, lead.CompanyName ?? lead.Name, lead.CompanyName ?? lead.Name, lead.Gstin, null, lead.StateCode,
            null, null, lead.Email, lead.Phone, 30, null, null, lead.SalespersonId), ct);

        lead.ConvertedCustomerId = cust.Id;
        lead.Stage = LeadStage.Won;
        lead.ProbabilityPercent = 100;
        audit.Add(actor.CompanyId, "lead.converted", nameof(Lead), lead.Id, new { customerId = cust.Id, customerCode = cust.Code });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ((await LeadViewsAsync(actor.CompanyId, [lead], ct))[0], cust);
    }

    // -------------------- Service / AMC Tickets --------------------

    public async Task<List<ServiceTicketView>> ListTicketsAsync(Actor actor, TicketStatus? status, Guid? customerId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.ServiceTickets.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId);
        if (status is { } s) q = q.Where(t => t.Status == s);
        if (customerId is { } cid) q = q.Where(t => t.CustomerId == cid);
        var list = await q.OrderByDescending(t => t.OpenedOn).ThenByDescending(t => t.CreatedAt).Take(200).ToListAsync(ct);
        return await TicketViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<ServiceTicketView> SaveTicketAsync(Actor actor, Guid? id, ServiceTicketInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);
        if (!await db.Customers.AnyAsync(c => c.Id == input.CustomerId && c.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("ticket.customer", "Customer not found.");
        if (input.ItemId is { } iid && !await db.Items.AnyAsync(i => i.Id == iid && i.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("ticket.item", "Item not found.");

        ServiceTicket t;
        if (id is null)
        {
            var count = await db.ServiceTickets.CountAsync(x => x.CompanyId == actor.CompanyId, ct);
            t = new ServiceTicket { CompanyId = actor.CompanyId, Number = $"SRV-{DateTime.UtcNow:yyyy}-{count + 1:D5}" };
            db.ServiceTickets.Add(t);
        }
        else
        {
            t = await db.ServiceTickets.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Service ticket not found.");
        }
        var linkUnchanged = id is not null && t.ServiceContractId == input.ServiceContractId && t.CustomerId == input.CustomerId && t.ItemId == input.ItemId
            && t.SerialNumber == PurchasingSupport.Clean(input.SerialNumber, 100) && t.OpenedOn == input.OpenedOn;
        t.CustomerId = input.CustomerId;
        t.ItemId = input.ItemId;
        t.SerialNumber = PurchasingSupport.Clean(input.SerialNumber, 100);
        t.Subject = input.Subject.Trim();
        t.Description = PurchasingSupport.Clean(input.Description, 2000);
        t.ContractRef = PurchasingSupport.Clean(input.ContractRef, 100);
        if (input.ServiceContractId is { } contractId)
        {
            // Raised under a warranty or AMC: the contract must cover the customer, item and serial on the day, with visits left.
            t.ContractRef = linkUnchanged
                ? await db.ServiceContracts.Where(c => c.Id == contractId).Select(c => c.Number).FirstAsync(ct)
                : await contracts.CheckTicketAsync(actor.CompanyId, contractId, input.CustomerId, input.ItemId, input.SerialNumber, input.OpenedOn, id, ct);
        }
        t.ServiceContractId = input.ServiceContractId;
        t.Priority = input.Priority;
        t.Status = input.Status;
        t.OpenedOn = input.OpenedOn;
        t.DueOn = input.DueOn;
        t.ResolvedOn = input.Status is TicketStatus.Resolved or TicketStatus.Closed ? (input.ResolvedOn ?? DateOnly.FromDateTime(DateTime.UtcNow)) : null;
        t.ResolutionNotes = PurchasingSupport.Clean(input.ResolutionNotes, 2000);
        t.AssignedToUserId = input.AssignedToUserId;
        audit.Add(actor.CompanyId, id is null ? "ticket.created" : "ticket.updated", nameof(ServiceTicket), t.Id, new { t.Number, t.Status, t.Priority });
        await db.SaveChangesAsync(ct);
        return (await TicketViewsAsync(actor.CompanyId, [t], ct))[0];
    }

    private async Task<List<LeadView>> LeadViewsAsync(Guid companyId, IReadOnlyList<Lead> list, CancellationToken ct)
    {
        var spIds = list.Where(l => l.SalespersonId is not null).Select(l => l.SalespersonId!.Value).Distinct().ToList();
        var sps = await db.Salespersons.AsNoTracking().Where(s => s.CompanyId == companyId && spIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return list.Select(l => new LeadView(l.Id, l.Code, l.Name, l.CompanyName, l.ContactName, l.Email, l.Phone, l.StateCode, l.Gstin, l.Source,
            l.Stage, l.ExpectedValue, l.ProbabilityPercent, Math.Round(l.ExpectedValue * l.ProbabilityPercent / 100m, 2),
            l.ExpectedCloseDate, l.SalespersonId, l.SalespersonId is { } sp ? sps.GetValueOrDefault(sp) : null,
            l.ConvertedCustomerId, l.LostReason, l.Notes, l.CreatedAt,
            l.Activities.OrderByDescending(a => a.ActivityAt)
                .Select(a => new LeadActivityView(a.Id, a.ActivityAt, a.Kind, a.Summary, a.NextFollowUp, a.LoggedBy)).ToList())).ToList();
    }

    private async Task<List<ServiceTicketView>> TicketViewsAsync(Guid companyId, IReadOnlyList<ServiceTicket> list, CancellationToken ct)
    {
        var cids = list.Select(t => t.CustomerId).Distinct().ToList();
        var custs = await db.Customers.AsNoTracking().Where(c => c.CompanyId == companyId && cids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var iids = list.Where(t => t.ItemId is not null).Select(t => t.ItemId!.Value).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && iids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code, ct);
        return list.Select(t => new ServiceTicketView(t.Id, t.Number, t.CustomerId, custs.GetValueOrDefault(t.CustomerId, ""),
            t.ItemId, t.ItemId is { } iid ? items.GetValueOrDefault(iid) : null, t.SerialNumber, t.Subject, t.Description, t.ContractRef,
            t.Priority, t.Status, t.OpenedOn, t.DueOn, t.ResolvedOn, t.ResolutionNotes, t.AssignedToUserId, t.CreatedAt, t.ServiceContractId)).ToList();
    }
}
