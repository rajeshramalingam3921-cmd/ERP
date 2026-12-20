using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Crm;
using Rajex.Domain.Documents;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Enterprise;

// =========================================================================
// Module 13: CRM Campaigns, Pipeline Analytics & Customer 360 DTOs
// =========================================================================

public record CrmCampaignInput(
    [Required, MaxLength(160)] string Name,
    DateOnly StartDate,
    [MaxLength(40)] string? Code = null,
    [MaxLength(60)] string Channel = "Direct",
    [MaxLength(200)] string? AudienceSegment = null,
    DateOnly? EndDate = null,
    [Range(0, 999999999999)] decimal Budget = 0m,
    [Range(0, 999999999999)] decimal ActualSpend = 0m,
    CampaignStatus Status = CampaignStatus.Planned,
    [MaxLength(1000)] string? Notes = null);

public record CrmCampaignView(
    Guid Id,
    string Code,
    string Name,
    string Channel,
    string? AudienceSegment,
    DateOnly StartDate,
    DateOnly? EndDate,
    decimal Budget,
    decimal ActualSpend,
    CampaignStatus Status,
    string? Notes,
    int LeadsCount,
    int OpenLeadsCount,
    int WonCount,
    int LostCount,
    decimal PipelineValue,
    decimal WeightedPipelineValue,
    decimal WonValue,
    decimal ConversionRatePercent,
    decimal? RoiPercent,
    decimal? CostPerLead,
    DateTimeOffset CreatedAt);

public record AssignLeadCampaignInput(Guid? CampaignId);

public record LeadCampaignAssignmentView(
    Guid LeadId,
    string LeadCode,
    string LeadName,
    Guid? CampaignId,
    string? CampaignCode,
    string? CampaignName);

public record PipelineLeadCard(
    Guid Id,
    string Code,
    string Name,
    string? CompanyName,
    string? ContactName,
    string? Email,
    string? Phone,
    string? Source,
    LeadStage Stage,
    decimal ExpectedValue,
    int ProbabilityPercent,
    decimal WeightedValue,
    DateOnly? ExpectedCloseDate,
    Guid? SalespersonId,
    string? SalespersonName,
    Guid? CampaignId,
    string? CampaignCode,
    string? CampaignName,
    Guid? ConvertedCustomerId,
    string? LostReason,
    string? Notes,
    DateTimeOffset CreatedAt);

public record PipelineStageColumn(
    LeadStage Stage,
    int Count,
    decimal TotalValue,
    decimal WeightedForecast,
    IReadOnlyList<PipelineLeadCard> Leads);

public record LostReasonStat(
    string Reason,
    int Count,
    decimal TotalValue);

public record CrmPipelineBoardView(
    int TotalLeads,
    int OpenLeads,
    int WonLeads,
    int LostLeads,
    decimal TotalPipelineValue,
    decimal WeightedForecast,
    decimal WonValue,
    decimal LostValue,
    decimal ConversionRate,
    decimal WinRatePercent,
    IReadOnlyList<PipelineStageColumn> Stages,
    IReadOnlyList<LostReasonStat> LostReasons);

public record Customer360Profile(
    Guid Id,
    string Code,
    string Name,
    string? LegalName,
    string? Gstin,
    string? Pan,
    string? StateCode,
    CustomerGstTreatment GstTreatment,
    string? BillingAddress,
    string? ShippingAddress,
    string? Email,
    string? Phone,
    int PaymentTermsDays,
    decimal? CreditLimit,
    Guid? SalespersonId,
    string? SalespersonName,
    bool IsActive,
    DateTimeOffset CreatedAt);

public record Customer360Financials(
    decimal TotalInvoiced,
    decimal TotalReceived,
    decimal TotalCreditNotes,
    decimal TotalDebitNotes,
    decimal OutstandingBalance,
    decimal OverdueBalance,
    decimal OpenOrdersValue,
    decimal? CreditLimit,
    decimal? CreditAvailable);

public record Customer360LeadRow(
    Guid Id,
    string Code,
    string Name,
    LeadStage Stage,
    decimal ExpectedValue,
    string? Source,
    Guid? CampaignId,
    string? CampaignName,
    DateTimeOffset CreatedAt);

public record Customer360QuotationRow(
    Guid Id,
    string? Number,
    DateOnly QuoteDate,
    DateOnly? ValidUntil,
    QuotationStatus Status,
    decimal TotalAmount);

public record Customer360OrderRow(
    Guid Id,
    string? Number,
    DateOnly OrderDate,
    DateOnly? ExpectedDeliveryDate,
    string? CustomerPoNumber,
    SalesOrderStatus Status,
    decimal TotalAmount);

public record Customer360InvoiceRow(
    Guid Id,
    string? Number,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    SalesInvoiceStatus Status,
    decimal TotalAmount,
    decimal PaidAmount,
    decimal BalanceDue,
    bool IsOverdue);

public record Customer360ReceiptRow(
    Guid Id,
    string? Number,
    DateOnly ReceiptDate,
    PaymentMode Mode,
    string? Reference,
    CustomerReceiptStatus Status,
    decimal Amount,
    decimal TdsAmount);

public record Customer360TicketRow(
    Guid Id,
    string Number,
    string Subject,
    TicketPriority Priority,
    TicketStatus Status,
    DateOnly OpenedOn,
    DateOnly? DueOn,
    DateOnly? ResolvedOn,
    string? ContractRef);

public record Customer360ContractRow(
    Guid Id,
    string? Number,
    ServiceContractKind Kind,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal ContractValue,
    int? VisitsIncluded,
    ServiceContractStatus Status);

public record Customer360DocumentRow(
    Guid Id,
    string DocNumber,
    string Title,
    DocumentCategory Category,
    ControlledDocumentStatus Status,
    int CurrentVersionNo,
    DateOnly? ExpiryDate,
    DateTimeOffset CreatedAt);

public record Customer360View(
    Customer360Profile Customer,
    Customer360Financials Financials,
    IReadOnlyList<Customer360LeadRow> Leads,
    IReadOnlyList<Customer360QuotationRow> Quotations,
    IReadOnlyList<Customer360OrderRow> SalesOrders,
    IReadOnlyList<Customer360InvoiceRow> SalesInvoices,
    IReadOnlyList<Customer360ReceiptRow> Receipts,
    IReadOnlyList<Customer360TicketRow> ServiceTickets,
    IReadOnlyList<Customer360ContractRow> ServiceContracts,
    IReadOnlyList<Customer360DocumentRow> Documents);

// =========================================================================
// Module 14: Project Tasks, Risks/Issues & Project Detail Workspace DTOs
// =========================================================================

public record ProjectTaskInput(
    [Required, MaxLength(200)] string Title,
    [MaxLength(40)] string? Code = null,
    Guid? WbsElementId = null,
    [MaxLength(1000)] string? Description = null,
    Guid? AssigneeEmployeeId = null,
    Guid? DependsOnTaskId = null,
    DateOnly? StartDate = null,
    DateOnly? DueDate = null,
    [Range(0, 999999)] decimal PlannedHours = 0m,
    [Range(0, 999999)] decimal ActualHours = 0m,
    [Range(0, 100)] int PercentComplete = 0,
    ProjectPriority Priority = ProjectPriority.Medium,
    ProjectTaskStatus Status = ProjectTaskStatus.Todo);

public record ProjectTaskView(
    Guid Id,
    Guid ProjectId,
    Guid? WbsElementId,
    string? WbsCode,
    string? WbsName,
    string Code,
    string Title,
    string? Description,
    Guid? AssigneeEmployeeId,
    string? AssigneeEmployeeCode,
    string? AssigneeEmployeeName,
    Guid? DependsOnTaskId,
    string? DependsOnTaskCode,
    DateOnly? StartDate,
    DateOnly? DueDate,
    decimal PlannedHours,
    decimal ActualHours,
    int PercentComplete,
    ProjectPriority Priority,
    ProjectTaskStatus Status,
    bool IsOverdue,
    DateTimeOffset CreatedAt);

public record ProjectRiskInput(
    [Required, MaxLength(200)] string Title,
    ProjectRiskKind Kind = ProjectRiskKind.Risk,
    [MaxLength(1000)] string? Description = null,
    ProjectPriority Severity = ProjectPriority.Medium,
    [Range(1, 5)] int Likelihood = 3,
    [MaxLength(1000)] string? MitigationPlan = null,
    Guid? OwnerEmployeeId = null,
    DateOnly? DueDate = null,
    ProjectRiskStatus Status = ProjectRiskStatus.Open);

public record ProjectRiskView(
    Guid Id,
    Guid ProjectId,
    ProjectRiskKind Kind,
    string Title,
    string? Description,
    ProjectPriority Severity,
    int Likelihood,
    int RiskScore,
    string? MitigationPlan,
    Guid? OwnerEmployeeId,
    string? OwnerEmployeeCode,
    string? OwnerEmployeeName,
    DateOnly? DueDate,
    ProjectRiskStatus Status,
    DateTimeOffset CreatedAt);

public record ProjectTaskStats(
    int Total,
    int Todo,
    int InProgress,
    int Blocked,
    int Completed,
    int Cancelled,
    decimal PlannedHours,
    decimal ActualHours,
    decimal OverallProgressPercent);

public record ProjectRiskStats(
    int Total,
    int RisksCount,
    int IssuesCount,
    int OpenCount,
    int MitigatingCount,
    int EscalatedCount,
    int ClosedCount,
    int HighOrCriticalOpenCount);

public record ProjectWbsSummaryRow(
    Guid Id,
    Guid? ParentId,
    string Code,
    string Name,
    bool IsActive,
    decimal BudgetHours,
    decimal BudgetCost,
    decimal TaskPlannedHours,
    decimal TaskActualHours,
    decimal TimesheetApprovedHours,
    int TasksTotal,
    int TasksCompleted);

public record ProjectResourceRow(
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    int AssignedTasksCount,
    decimal PlannedTaskHours,
    decimal ActualTaskHours,
    decimal ApprovedTimesheetHours,
    decimal PendingTimesheetHours);

public record ProjectFinancialSummary(
    decimal ContractValue,
    decimal BudgetCost,
    decimal ActualRevenue,
    decimal ActualCost,
    decimal GrossMargin,
    decimal? MarginPercent,
    decimal BudgetVariance,
    decimal? BudgetUtilizationPercent,
    decimal ApprovedTimesheetHours,
    decimal PendingTimesheetHours,
    decimal? TimesheetLabourCost,
    decimal TotalMilestoneBilling,
    decimal CompletedMilestoneBilling);

public record ProjectSummaryView(
    ProjectView Project,
    ProjectFinancialSummary Financials,
    ProjectTaskStats TaskStats,
    ProjectRiskStats RiskStats,
    IReadOnlyList<ProjectWbsSummaryRow> WbsElements,
    IReadOnlyList<ProjectTaskView> Tasks,
    IReadOnlyList<ProjectRiskView> Risks,
    IReadOnlyList<ProjectResourceRow> Resources);

/// <summary>
/// Enterprise CRM (Module 13: Campaigns, Pipeline Analytics, Customer 360) and
/// Project Execution (Module 14: Tasks, Resource Allocation, Risks/Issues, Project Detail Workspace).
/// </summary>
public class CrmProjectsEnterpriseService(RajexDbContext db, AuditWriter audit)
{
    private static void RequireProjectWrite(Actor actor)
    {
        if (!actor.Has(Permissions.CompanyManage) && !actor.Has(Permissions.AccountsManage) && !actor.Has(Permissions.HrManage))
            actor.Require(Permissions.CompanyManage);
    }

    // =========================================================================
    // Module 13.1 — CRM Campaigns & ROI
    // =========================================================================

    public async Task<List<CrmCampaignView>> ListCampaignsAsync(
        Actor actor,
        CampaignStatus? status = null,
        string? search = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);

        var q = db.CrmCampaigns.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId);
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            q = q.Where(c =>
                EF.Functions.ILike(c.Code, term) ||
                EF.Functions.ILike(c.Name, term) ||
                EF.Functions.ILike(c.Channel, term) ||
                (c.AudienceSegment != null && EF.Functions.ILike(c.AudienceSegment, term)));
        }

        var campaigns = await q.OrderByDescending(c => c.StartDate).ThenBy(c => c.Code).Take(200).ToListAsync(ct);
        return await BuildCampaignViewsAsync(actor.CompanyId, campaigns, ct);
    }

    public async Task<CrmCampaignView> SaveCampaignAsync(
        Actor actor,
        Guid? id,
        CrmCampaignInput input,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);

        if (string.IsNullOrWhiteSpace(input.Name))
            throw new BusinessRuleException("campaign.name", "Campaign name is required.");
        if (!Enum.IsDefined(input.Status))
            throw new BusinessRuleException("campaign.status", "Unknown campaign status.");
        if (input.Budget < 0m || input.ActualSpend < 0m)
            throw new BusinessRuleException("campaign.amounts", "Budget and actual spend cannot be negative.");
        if (input.EndDate is { } end && end < input.StartDate)
            throw new BusinessRuleException("campaign.dates", "End date must be on or after start date.");

        var code = string.IsNullOrWhiteSpace(input.Code)
            ? $"CMP-{DateTime.UtcNow:yyMM}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}"
            : input.Code.Trim().ToUpperInvariant();

        if (await db.CrmCampaigns.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code && c.Id != id, ct))
            throw new ConflictException("campaign.duplicate_code", $"Campaign code '{code}' already exists.");

        CrmCampaign campaign;
        if (id is null)
        {
            campaign = new CrmCampaign { CompanyId = actor.CompanyId };
            db.CrmCampaigns.Add(campaign);
        }
        else
        {
            campaign = await db.CrmCampaigns.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Campaign not found.");
        }

        campaign.Code = code;
        campaign.Name = input.Name.Trim();
        campaign.Channel = PurchasingSupport.Clean(input.Channel, 60) ?? "Direct";
        campaign.AudienceSegment = PurchasingSupport.Clean(input.AudienceSegment, 200);
        campaign.StartDate = input.StartDate;
        campaign.EndDate = input.EndDate;
        campaign.Budget = decimal.Round(input.Budget, 2);
        campaign.ActualSpend = decimal.Round(input.ActualSpend, 2);
        campaign.Status = input.Status;
        campaign.Notes = PurchasingSupport.Clean(input.Notes, 1000);

        audit.Add(actor.CompanyId, id is null ? "crm.campaign_created" : "crm.campaign_updated", nameof(CrmCampaign), campaign.Id,
            new { campaign.Code, campaign.Name, campaign.Status, campaign.Budget, campaign.ActualSpend });
        await db.SaveChangesAsync(ct);

        return (await BuildCampaignViewsAsync(actor.CompanyId, [campaign], ct))[0];
    }

    public async Task<LeadCampaignAssignmentView> AssignLeadCampaignAsync(
        Actor actor,
        Guid leadId,
        Guid? campaignId,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesCreate);

        var lead = await db.Leads.FirstOrDefaultAsync(l => l.Id == leadId && l.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Lead not found.");

        CrmCampaign? campaign = null;
        if (campaignId is { } cid)
        {
            campaign = await db.CrmCampaigns.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cid && c.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("lead.campaign", "Campaign not found.");
        }

        lead.CampaignId = campaignId;
        audit.Add(actor.CompanyId, "lead.campaign_assigned", nameof(Lead), lead.Id,
            new { lead.Code, campaignId, campaignCode = campaign?.Code });
        await db.SaveChangesAsync(ct);

        return new LeadCampaignAssignmentView(lead.Id, lead.Code, lead.Name, campaign?.Id, campaign?.Code, campaign?.Name);
    }

    private async Task<List<CrmCampaignView>> BuildCampaignViewsAsync(
        Guid companyId,
        IReadOnlyList<CrmCampaign> campaigns,
        CancellationToken ct)
    {
        if (campaigns.Count == 0) return [];

        var ids = campaigns.Select(c => c.Id).ToList();
        var leads = await db.Leads.AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.CampaignId != null && ids.Contains(l.CampaignId.Value))
            .Select(l => new { l.CampaignId, l.Stage, l.ExpectedValue, l.ProbabilityPercent })
            .ToListAsync(ct);

        var byCampaign = leads.GroupBy(l => l.CampaignId!.Value).ToDictionary(g => g.Key, g => g.ToList());

        return campaigns.Select(c =>
        {
            var list = byCampaign.TryGetValue(c.Id, out var found) ? found : [];
            var leadsCount = list.Count;
            var open = list.Where(l => l.Stage is not (LeadStage.Won or LeadStage.Lost)).ToList();
            var won = list.Where(l => l.Stage == LeadStage.Won).ToList();
            var lostCount = list.Count(l => l.Stage == LeadStage.Lost);

            var pipelineValue = open.Sum(l => l.ExpectedValue);
            var weightedPipeline = open.Sum(l => Math.Round(l.ExpectedValue * l.ProbabilityPercent / 100m, 2));
            var wonValue = won.Sum(l => l.ExpectedValue);
            var conversionRate = leadsCount > 0 ? Math.Round(won.Count * 100m / leadsCount, 2) : 0m;
            decimal? roiPercent = c.ActualSpend > 0m ? Math.Round((wonValue - c.ActualSpend) / c.ActualSpend * 100m, 2) : null;
            decimal? costPerLead = c.ActualSpend > 0m && leadsCount > 0 ? Math.Round(c.ActualSpend / leadsCount, 2) : null;

            return new CrmCampaignView(
                c.Id, c.Code, c.Name, c.Channel, c.AudienceSegment, c.StartDate, c.EndDate,
                c.Budget, c.ActualSpend, c.Status, c.Notes,
                leadsCount, open.Count, won.Count, lostCount,
                pipelineValue, weightedPipeline, wonValue, conversionRate, roiPercent, costPerLead, c.CreatedAt);
        }).ToList();
    }

    // =========================================================================
    // Module 13.2 — CRM Pipeline Board & Analytics
    // =========================================================================

    public async Task<CrmPipelineBoardView> GetPipelineAsync(
        Actor actor,
        Guid? campaignId = null,
        Guid? salespersonId = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);

        var q = db.Leads.AsNoTracking().Where(l => l.CompanyId == actor.CompanyId);
        if (campaignId is { } cid) q = q.Where(l => l.CampaignId == cid);
        if (salespersonId is { } spid) q = q.Where(l => l.SalespersonId == spid);

        var leads = await q.OrderByDescending(l => l.ExpectedValue).ThenByDescending(l => l.CreatedAt).ToListAsync(ct);

        var spIds = leads.Where(l => l.SalespersonId.HasValue).Select(l => l.SalespersonId!.Value).Distinct().ToList();
        var sps = spIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Salespersons.AsNoTracking()
                .Where(s => s.CompanyId == actor.CompanyId && spIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        var campIds = leads.Where(l => l.CampaignId.HasValue).Select(l => l.CampaignId!.Value).Distinct().ToList();
        var camps = campIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.CrmCampaigns.AsNoTracking()
                .Where(c => c.CompanyId == actor.CompanyId && campIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => (c.Code, c.Name), ct);

        var cards = leads.Select(l =>
        {
            string? cmpCode = null, cmpName = null;
            if (l.CampaignId is { } cmpId && camps.TryGetValue(cmpId, out var cmp))
            {
                cmpCode = cmp.Code;
                cmpName = cmp.Name;
            }
            var weighted = Math.Round(l.ExpectedValue * l.ProbabilityPercent / 100m, 2);
            return new PipelineLeadCard(
                l.Id, l.Code, l.Name, l.CompanyName, l.ContactName, l.Email, l.Phone, l.Source,
                l.Stage, l.ExpectedValue, l.ProbabilityPercent, weighted, l.ExpectedCloseDate,
                l.SalespersonId, l.SalespersonId is { } sp ? sps.GetValueOrDefault(sp) : null,
                l.CampaignId, cmpCode, cmpName,
                l.ConvertedCustomerId, l.LostReason, l.Notes, l.CreatedAt);
        }).ToList();

        var stages = Enum.GetValues<LeadStage>().Select(st =>
        {
            var stageCards = cards.Where(c => c.Stage == st).ToList();
            return new PipelineStageColumn(
                st,
                stageCards.Count,
                stageCards.Sum(x => x.ExpectedValue),
                stageCards.Sum(x => x.WeightedValue),
                stageCards);
        }).ToList();

        var openCards = cards.Where(c => c.Stage is not (LeadStage.Won or LeadStage.Lost)).ToList();
        var wonCards = cards.Where(c => c.Stage == LeadStage.Won).ToList();
        var lostCards = cards.Where(c => c.Stage == LeadStage.Lost).ToList();

        var closedCount = wonCards.Count + lostCards.Count;
        var conversionRate = cards.Count > 0 ? Math.Round(wonCards.Count * 100m / cards.Count, 2) : 0m;
        var winRatePercent = closedCount > 0 ? Math.Round(wonCards.Count * 100m / closedCount, 2) : 0m;

        var lostReasons = lostCards
            .GroupBy(c => string.IsNullOrWhiteSpace(c.LostReason) ? "Unspecified" : c.LostReason.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new LostReasonStat(g.First().LostReason?.Trim() is { Length: > 0 } r ? r : "Unspecified", g.Count(), g.Sum(x => x.ExpectedValue)))
            .OrderByDescending(x => x.Count)
            .ThenByDescending(x => x.TotalValue)
            .ToList();

        return new CrmPipelineBoardView(
            cards.Count,
            openCards.Count,
            wonCards.Count,
            lostCards.Count,
            openCards.Sum(x => x.ExpectedValue),
            openCards.Sum(x => x.WeightedValue),
            wonCards.Sum(x => x.ExpectedValue),
            lostCards.Sum(x => x.ExpectedValue),
            conversionRate,
            winRatePercent,
            stages,
            lostReasons);
    }

    // =========================================================================
    // Module 13.3 — Customer 360 Unified View
    // =========================================================================

    public async Task<Customer360View> GetCustomer360Async(Actor actor, Guid customerId, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.CustomersView) && !actor.Has(Permissions.SalesView))
            actor.Require(Permissions.CustomersView);

        var customer = await db.Customers.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == customerId && c.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Customer not found.");

        string? salespersonName = null;
        if (customer.SalespersonId is { } spId)
        {
            salespersonName = await db.Salespersons.AsNoTracking()
                .Where(s => s.Id == spId && s.CompanyId == actor.CompanyId)
                .Select(s => s.Name)
                .FirstOrDefaultAsync(ct);
        }

        var profile = new Customer360Profile(
            customer.Id, customer.Code, customer.Name, customer.LegalName, customer.Gstin, customer.Pan,
            customer.StateCode, customer.GstTreatment, customer.BillingAddress, customer.ShippingAddress,
            customer.Email, customer.Phone, customer.PaymentTermsDays, customer.CreditLimit,
            customer.SalespersonId, salespersonName, customer.IsActive, customer.CreatedAt);

        // Linked leads
        var rawLeads = await db.Leads.AsNoTracking()
            .Where(l => l.CompanyId == actor.CompanyId && l.ConvertedCustomerId == customerId)
            .OrderByDescending(l => l.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        var leadCampIds = rawLeads.Where(l => l.CampaignId.HasValue).Select(l => l.CampaignId!.Value).Distinct().ToList();
        var leadCamps = leadCampIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.CrmCampaigns.AsNoTracking()
                .Where(c => c.CompanyId == actor.CompanyId && leadCampIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var leads = rawLeads.Select(l => new Customer360LeadRow(
            l.Id, l.Code, l.Name, l.Stage, l.ExpectedValue, l.Source,
            l.CampaignId, l.CampaignId is { } cid ? leadCamps.GetValueOrDefault(cid) : null, l.CreatedAt)).ToList();

        // Quotations
        var quotations = await db.SalesQuotations.AsNoTracking()
            .Where(q => q.CompanyId == actor.CompanyId && q.CustomerId == customerId)
            .OrderByDescending(q => q.QuoteDate).ThenByDescending(q => q.CreatedAt)
            .Take(50)
            .Select(q => new Customer360QuotationRow(q.Id, q.Number, q.QuoteDate, q.ValidUntil, q.Status, q.TotalAmount))
            .ToListAsync(ct);

        // Sales Orders
        var orders = await db.SalesOrders.AsNoTracking()
            .Where(o => o.CompanyId == actor.CompanyId && o.CustomerId == customerId)
            .OrderByDescending(o => o.OrderDate).ThenByDescending(o => o.CreatedAt)
            .Take(50)
            .Select(o => new Customer360OrderRow(o.Id, o.Number, o.OrderDate, o.ExpectedDeliveryDate, o.CustomerPoNumber, o.Status, o.TotalAmount))
            .ToListAsync(ct);

        var openOrdersValue = await db.SalesOrders.AsNoTracking()
            .Where(o => o.CompanyId == actor.CompanyId && o.CustomerId == customerId && o.Status == SalesOrderStatus.Approved)
            .SumAsync(o => o.TotalAmount, ct);

        // Sales Invoices + Allocations + Notes
        var rawInvoices = await db.SalesInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.CustomerId == customerId)
            .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        var invoiceIds = rawInvoices.Select(i => i.Id).ToList();
        var allocByInv = invoiceIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await (from a in db.ReceiptAllocations.AsNoTracking()
                     join r in db.CustomerReceipts.AsNoTracking() on a.ReceiptId equals r.Id
                     where r.CompanyId == actor.CompanyId && r.Status == CustomerReceiptStatus.Posted && invoiceIds.Contains(a.SalesInvoiceId)
                     group a.Amount by a.SalesInvoiceId into g
                     select new { InvoiceId = g.Key, Paid = g.Sum() })
                .ToDictionaryAsync(x => x.InvoiceId, x => x.Paid, ct);

        var notesByInv = invoiceIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await db.CustomerNotes.AsNoTracking()
                .Where(n => n.CompanyId == actor.CompanyId && n.Status == NoteStatus.Posted && invoiceIds.Contains(n.SalesInvoiceId))
                .GroupBy(n => n.SalesInvoiceId)
                .Select(g => new
                {
                    InvoiceId = g.Key,
                    NetDelta = g.Sum(n => n.Kind == NoteKind.CreditNote ? -n.TotalAmount : n.TotalAmount)
                })
                .ToDictionaryAsync(x => x.InvoiceId, x => x.NetDelta, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var invoices = rawInvoices.Select(i =>
        {
            var paid = allocByInv.GetValueOrDefault(i.Id, 0m);
            var noteDelta = notesByInv.GetValueOrDefault(i.Id, 0m);
            var effectiveTotal = i.TotalAmount + i.TcsAmount + noteDelta;
            var balanceDue = i.Status == SalesInvoiceStatus.Posted ? Math.Max(0m, effectiveTotal - paid) : 0m;
            var isOverdue = i.Status == SalesInvoiceStatus.Posted && balanceDue > 0m && i.DueDate < today;
            return new Customer360InvoiceRow(i.Id, i.Number, i.InvoiceDate, i.DueDate, i.Status, i.TotalAmount + i.TcsAmount, paid, balanceDue, isOverdue);
        }).ToList();

        // Customer Receipts
        var receipts = await db.CustomerReceipts.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.CustomerId == customerId)
            .OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.CreatedAt)
            .Take(100)
            .Select(r => new Customer360ReceiptRow(r.Id, r.Number, r.ReceiptDate, r.Mode, r.Reference, r.Status, r.Amount, r.TdsAmount))
            .ToListAsync(ct);

        // Totals & GL Ledger Balance (reconciled receivables)
        var totalInvoiced = await db.SalesInvoices.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.CustomerId == customerId && i.Status == SalesInvoiceStatus.Posted)
            .SumAsync(i => i.TotalAmount + i.TcsAmount, ct);

        var totalReceived = await db.CustomerReceipts.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.CustomerId == customerId && r.Status == CustomerReceiptStatus.Posted)
            .SumAsync(r => r.Amount + r.TdsAmount, ct);

        var totalCreditNotes = await db.CustomerNotes.AsNoTracking()
            .Where(n => n.CompanyId == actor.CompanyId && n.CustomerId == customerId && n.Status == NoteStatus.Posted && n.Kind == NoteKind.CreditNote)
            .SumAsync(n => n.TotalAmount, ct);

        var totalDebitNotes = await db.CustomerNotes.AsNoTracking()
            .Where(n => n.CompanyId == actor.CompanyId && n.CustomerId == customerId && n.Status == NoteStatus.Posted && n.Kind == NoteKind.DebitNote)
            .SumAsync(n => n.TotalAmount, ct);

        var ledgerBalance = await (from l in db.JournalLines.AsNoTracking()
                                   join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                                   join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                                   where l.CompanyId == actor.CompanyId
                                         && l.PartyType == PartyType.Customer
                                         && l.PartyId == customerId
                                         && a.Subtype == AccountSubtype.Receivable
                                         && Journal.LedgerStatuses.Contains(j.Status)
                                   select l.Debit - l.Credit).SumAsync(ct);

        var overdueBalance = invoices.Where(i => i.IsOverdue).Sum(i => i.BalanceDue);
        decimal? creditAvailable = customer.CreditLimit is { } cl ? cl - ledgerBalance : null;

        var financials = new Customer360Financials(
            totalInvoiced, totalReceived, totalCreditNotes, totalDebitNotes,
            ledgerBalance, overdueBalance, openOrdersValue, customer.CreditLimit, creditAvailable);

        // Service Tickets
        var tickets = await db.ServiceTickets.AsNoTracking()
            .Where(t => t.CompanyId == actor.CompanyId && t.CustomerId == customerId)
            .OrderByDescending(t => t.OpenedOn).ThenByDescending(t => t.CreatedAt)
            .Take(50)
            .Select(t => new Customer360TicketRow(t.Id, t.Number, t.Subject, t.Priority, t.Status, t.OpenedOn, t.DueOn, t.ResolvedOn, t.ContractRef))
            .ToListAsync(ct);

        // Service Contracts
        var contracts = await db.ServiceContracts.AsNoTracking()
            .Where(c => c.CompanyId == actor.CompanyId && c.CustomerId == customerId)
            .OrderByDescending(c => c.EndDate).ThenByDescending(c => c.CreatedAt)
            .Take(50)
            .Select(c => new Customer360ContractRow(c.Id, c.Number, c.Kind, c.StartDate, c.EndDate, c.ContractValue, c.VisitsIncluded, c.Status))
            .ToListAsync(ct);

        // Controlled Documents linked to this customer (strictly enforcing DMS access control)
        var documents = new List<Customer360DocumentRow>();
        if (actor.Has(Permissions.DocumentsView))
        {
            var rawDocs = await db.ControlledDocuments.AsNoTracking()
                .Where(d => d.CompanyId == actor.CompanyId
                            && d.LinkedEntityId == customerId
                            && d.LinkedEntityType != null
                            && d.LinkedEntityType.ToLower() == "customer")
                .OrderByDescending(d => d.CreatedAt)
                .Take(50)
                .ToListAsync(ct);

            foreach (var doc in rawDocs)
            {
                if (!CanAccessDocument(actor, doc)) continue;
                documents.Add(new Customer360DocumentRow(
                    doc.Id, doc.DocNumber, doc.Title, doc.Category, doc.Status, doc.CurrentVersionNo, doc.ExpiryDate, doc.CreatedAt));
            }
        }

        return new Customer360View(profile, financials, leads, quotations, orders, invoices, receipts, tickets, contracts, documents);
    }

    private static bool CanAccessDocument(Actor actor, ControlledDocument doc)
    {
        if (!actor.Has(Permissions.DocumentsView)) return false;
        if (doc.AccessScope == DocumentAccessScope.Confidential)
            return actor.Has(Permissions.DocumentsApprove) || doc.CreatedBy == actor.UserId;
        if (doc.AccessScope == DocumentAccessScope.RoleRestricted && !string.IsNullOrWhiteSpace(doc.RequiredPermission))
        {
            if (actor.Has(Permissions.DocumentsApprove) || doc.CreatedBy == actor.UserId) return true;
            var required = doc.RequiredPermission.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return required.Any(actor.Has);
        }
        return true;
    }

    // =========================================================================
    // Module 14.1 — Project Tasks & Resource Allocation
    // =========================================================================

    public async Task<List<ProjectTaskView>> ListTasksAsync(
        Actor actor,
        Guid projectId,
        ProjectTaskStatus? status = null,
        Guid? wbsElementId = null,
        Guid? assigneeEmployeeId = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);

        var q = db.ProjectTasks.AsNoTracking()
            .Where(t => t.CompanyId == actor.CompanyId && t.ProjectId == projectId);
        if (status is { } s) q = q.Where(t => t.Status == s);
        if (wbsElementId is { } wid) q = q.Where(t => t.WbsElementId == wid);
        if (assigneeEmployeeId is { } eid) q = q.Where(t => t.AssigneeEmployeeId == eid);

        var tasks = await q.OrderBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.Code).ToListAsync(ct);
        return await BuildTaskViewsAsync(actor.CompanyId, projectId, tasks, ct);
    }

    public async Task<ProjectTaskView> CreateTaskAsync(
        Actor actor,
        Guid projectId,
        ProjectTaskInput input,
        CancellationToken ct = default)
    {
        RequireProjectWrite(actor);
        var project = await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);
        ValidateTaskInput(input);

        var code = string.IsNullOrWhiteSpace(input.Code)
            ? $"TSK-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}"
            : input.Code.Trim().ToUpperInvariant();

        if (await db.ProjectTasks.AnyAsync(t => t.CompanyId == actor.CompanyId && t.ProjectId == projectId && t.Code == code, ct))
            throw new ConflictException("task.duplicate_code", $"Task code '{code}' already exists in this project.");

        await ValidateTaskReferencesAsync(actor.CompanyId, projectId, null, input, ct);

        var pct = input.Status == ProjectTaskStatus.Completed && input.PercentComplete == 0 ? 100 : input.PercentComplete;
        var task = new ProjectTask
        {
            CompanyId = actor.CompanyId,
            ProjectId = projectId,
            WbsElementId = input.WbsElementId,
            Code = code,
            Title = input.Title.Trim(),
            Description = PurchasingSupport.Clean(input.Description, 1000),
            AssigneeEmployeeId = input.AssigneeEmployeeId,
            DependsOnTaskId = input.DependsOnTaskId,
            StartDate = input.StartDate,
            DueDate = input.DueDate,
            PlannedHours = decimal.Round(input.PlannedHours, 2),
            ActualHours = decimal.Round(input.ActualHours, 2),
            PercentComplete = pct,
            Priority = input.Priority,
            Status = input.Status,
        };
        db.ProjectTasks.Add(task);
        audit.Add(actor.CompanyId, "project.task_created", nameof(ProjectTask), task.Id,
            new { project = project.Code, task.Code, task.Title, task.Status });
        await db.SaveChangesAsync(ct);

        return (await BuildTaskViewsAsync(actor.CompanyId, projectId, [task], ct))[0];
    }

    public async Task<ProjectTaskView> UpdateTaskAsync(
        Actor actor,
        Guid projectId,
        Guid taskId,
        ProjectTaskInput input,
        CancellationToken ct = default)
    {
        RequireProjectWrite(actor);
        var project = await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);
        ValidateTaskInput(input);

        var task = await db.ProjectTasks.FirstOrDefaultAsync(
            t => t.Id == taskId && t.ProjectId == projectId && t.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project task not found.");

        var code = string.IsNullOrWhiteSpace(input.Code) ? task.Code : input.Code.Trim().ToUpperInvariant();
        if (await db.ProjectTasks.AnyAsync(t => t.CompanyId == actor.CompanyId && t.ProjectId == projectId && t.Code == code && t.Id != taskId, ct))
            throw new ConflictException("task.duplicate_code", $"Task code '{code}' already exists in this project.");

        await ValidateTaskReferencesAsync(actor.CompanyId, projectId, taskId, input, ct);

        task.Code = code;
        task.WbsElementId = input.WbsElementId;
        task.Title = input.Title.Trim();
        task.Description = PurchasingSupport.Clean(input.Description, 1000);
        task.AssigneeEmployeeId = input.AssigneeEmployeeId;
        task.DependsOnTaskId = input.DependsOnTaskId;
        task.StartDate = input.StartDate;
        task.DueDate = input.DueDate;
        task.PlannedHours = decimal.Round(input.PlannedHours, 2);
        task.ActualHours = decimal.Round(input.ActualHours, 2);
        task.PercentComplete = input.Status == ProjectTaskStatus.Completed && input.PercentComplete == 0 ? 100 : input.PercentComplete;
        task.Priority = input.Priority;
        task.Status = input.Status;

        audit.Add(actor.CompanyId, "project.task_updated", nameof(ProjectTask), task.Id,
            new { project = project.Code, task.Code, task.Status, task.PercentComplete, task.ActualHours });
        await db.SaveChangesAsync(ct);

        return (await BuildTaskViewsAsync(actor.CompanyId, projectId, [task], ct))[0];
    }

    public async Task DeleteTaskAsync(Actor actor, Guid projectId, Guid taskId, CancellationToken ct = default)
    {
        RequireProjectWrite(actor);
        var project = await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);
        var task = await db.ProjectTasks.FirstOrDefaultAsync(
            t => t.Id == taskId && t.ProjectId == projectId && t.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project task not found.");

        db.ProjectTasks.Remove(task);
        audit.Add(actor.CompanyId, "project.task_deleted", nameof(ProjectTask), task.Id,
            new { project = project.Code, task.Code, task.Title });
        await db.SaveChangesAsync(ct);
    }

    private static void ValidateTaskInput(ProjectTaskInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Title))
            throw new BusinessRuleException("task.title", "Task title is required.");
        if (!Enum.IsDefined(input.Priority))
            throw new BusinessRuleException("task.priority", "Unknown task priority.");
        if (!Enum.IsDefined(input.Status))
            throw new BusinessRuleException("task.status", "Unknown task status.");
        if (input.PlannedHours < 0m || input.ActualHours < 0m)
            throw new BusinessRuleException("task.hours", "Planned and actual hours cannot be negative.");
        if (input.PercentComplete < 0 || input.PercentComplete > 100)
            throw new BusinessRuleException("task.percent", "Percent complete must be between 0 and 100.");
        if (input.StartDate is { } s && input.DueDate is { } d && d < s)
            throw new BusinessRuleException("task.dates", "Due date must be on or after start date.");
    }

    private async Task ValidateTaskReferencesAsync(
        Guid companyId,
        Guid projectId,
        Guid? selfTaskId,
        ProjectTaskInput input,
        CancellationToken ct)
    {
        if (input.WbsElementId is { } wid)
        {
            var exists = await db.WbsElements.AsNoTracking()
                .AnyAsync(w => w.Id == wid && w.ProjectId == projectId && w.CompanyId == companyId, ct);
            if (!exists)
                throw new BusinessRuleException("task.wbs", "WBS element not found in this project.");
        }

        if (input.AssigneeEmployeeId is { } eid)
        {
            var exists = await db.Employees.AsNoTracking()
                .AnyAsync(e => e.Id == eid && e.CompanyId == companyId, ct);
            if (!exists)
                throw new BusinessRuleException("task.assignee", "Assigned employee not found in this company.");
        }

        if (input.DependsOnTaskId is { } depId)
        {
            if (selfTaskId == depId)
                throw new BusinessRuleException("task.self_dependency", "A task cannot depend on itself.");

            var projectTasks = await db.ProjectTasks.AsNoTracking()
                .Where(t => t.CompanyId == companyId && t.ProjectId == projectId)
                .Select(t => new { t.Id, t.DependsOnTaskId })
                .ToDictionaryAsync(t => t.Id, t => t.DependsOnTaskId, ct);

            if (!projectTasks.ContainsKey(depId))
                throw new BusinessRuleException("task.dependency", "Dependency task not found in this project.");

            if (selfTaskId is { } sid)
            {
                var visited = new HashSet<Guid> { sid };
                Guid? cur = depId;
                while (cur is { } c)
                {
                    if (!visited.Add(c))
                        throw new BusinessRuleException("task.dependency_cycle", "Task dependency creates a circular dependency.");
                    cur = projectTasks.TryGetValue(c, out var next) ? next : null;
                }
            }
        }
    }

    private async Task<List<ProjectTaskView>> BuildTaskViewsAsync(
        Guid companyId,
        Guid projectId,
        IReadOnlyList<ProjectTask> tasks,
        CancellationToken ct)
    {
        if (tasks.Count == 0) return [];

        var wbsIds = tasks.Where(t => t.WbsElementId.HasValue).Select(t => t.WbsElementId!.Value).Distinct().ToList();
        var wbs = wbsIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.WbsElements.AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.ProjectId == projectId && wbsIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, w => (w.Code, w.Name), ct);

        var empIds = tasks.Where(t => t.AssigneeEmployeeId.HasValue).Select(t => t.AssigneeEmployeeId!.Value).Distinct().ToList();
        var emps = empIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.Employees.AsNoTracking()
                .Where(e => e.CompanyId == companyId && empIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => (e.Code, e.Name), ct);

        var depIds = tasks.Where(t => t.DependsOnTaskId.HasValue).Select(t => t.DependsOnTaskId!.Value).Distinct().ToList();
        var deps = depIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.ProjectTasks.AsNoTracking()
                .Where(t => t.CompanyId == companyId && t.ProjectId == projectId && depIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Code, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return tasks.Select(t =>
        {
            var hasWbs = t.WbsElementId is { } wid && wbs.TryGetValue(wid, out _);
            var hasEmp = t.AssigneeEmployeeId is { } eid && emps.TryGetValue(eid, out _);
            var isOverdue = t.DueDate is { } due && due < today && t.Status is not (ProjectTaskStatus.Completed or ProjectTaskStatus.Cancelled);
            return new ProjectTaskView(
                t.Id, t.ProjectId,
                t.WbsElementId, hasWbs ? wbs[t.WbsElementId!.Value].Code : null, hasWbs ? wbs[t.WbsElementId!.Value].Name : null,
                t.Code, t.Title, t.Description,
                t.AssigneeEmployeeId, hasEmp ? emps[t.AssigneeEmployeeId!.Value].Code : null, hasEmp ? emps[t.AssigneeEmployeeId!.Value].Name : null,
                t.DependsOnTaskId, t.DependsOnTaskId is { } did ? deps.GetValueOrDefault(did) : null,
                t.StartDate, t.DueDate, t.PlannedHours, t.ActualHours, t.PercentComplete, t.Priority, t.Status, isOverdue, t.CreatedAt);
        }).ToList();
    }

    // =========================================================================
    // Module 14.2 — Project Risks & Issues Register
    // =========================================================================

    public async Task<List<ProjectRiskView>> ListRisksAsync(
        Actor actor,
        Guid projectId,
        ProjectRiskKind? kind = null,
        ProjectRiskStatus? status = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);

        var q = db.ProjectRiskIssues.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.ProjectId == projectId);
        if (kind is { } k) q = q.Where(r => r.Kind == k);
        if (status is { } s) q = q.Where(r => r.Status == s);

        var risks = await q.OrderByDescending(r => r.Severity).ThenByDescending(r => r.Likelihood).ThenByDescending(r => r.CreatedAt).ToListAsync(ct);
        return await BuildRiskViewsAsync(actor.CompanyId, risks, ct);
    }

    public async Task<ProjectRiskView> CreateRiskAsync(
        Actor actor,
        Guid projectId,
        ProjectRiskInput input,
        CancellationToken ct = default)
    {
        RequireProjectWrite(actor);
        var project = await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);
        await ValidateRiskInputAsync(actor.CompanyId, input, ct);

        var risk = new ProjectRiskIssue
        {
            CompanyId = actor.CompanyId,
            ProjectId = projectId,
            Kind = input.Kind,
            Title = input.Title.Trim(),
            Description = PurchasingSupport.Clean(input.Description, 1000),
            Severity = input.Severity,
            Likelihood = input.Likelihood,
            MitigationPlan = PurchasingSupport.Clean(input.MitigationPlan, 1000),
            OwnerEmployeeId = input.OwnerEmployeeId,
            DueDate = input.DueDate,
            Status = input.Status,
        };
        db.ProjectRiskIssues.Add(risk);
        audit.Add(actor.CompanyId, "project.risk_created", nameof(ProjectRiskIssue), risk.Id,
            new { project = project.Code, risk.Kind, risk.Title, risk.Severity, risk.Status });
        await db.SaveChangesAsync(ct);

        return (await BuildRiskViewsAsync(actor.CompanyId, [risk], ct))[0];
    }

    public async Task<ProjectRiskView> UpdateRiskAsync(
        Actor actor,
        Guid projectId,
        Guid riskId,
        ProjectRiskInput input,
        CancellationToken ct = default)
    {
        RequireProjectWrite(actor);
        var project = await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);
        await ValidateRiskInputAsync(actor.CompanyId, input, ct);

        var risk = await db.ProjectRiskIssues.FirstOrDefaultAsync(
            r => r.Id == riskId && r.ProjectId == projectId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project risk or issue not found.");

        risk.Kind = input.Kind;
        risk.Title = input.Title.Trim();
        risk.Description = PurchasingSupport.Clean(input.Description, 1000);
        risk.Severity = input.Severity;
        risk.Likelihood = input.Likelihood;
        risk.MitigationPlan = PurchasingSupport.Clean(input.MitigationPlan, 1000);
        risk.OwnerEmployeeId = input.OwnerEmployeeId;
        risk.DueDate = input.DueDate;
        risk.Status = input.Status;

        audit.Add(actor.CompanyId, "project.risk_updated", nameof(ProjectRiskIssue), risk.Id,
            new { project = project.Code, risk.Kind, risk.Title, risk.Severity, risk.Status });
        await db.SaveChangesAsync(ct);

        return (await BuildRiskViewsAsync(actor.CompanyId, [risk], ct))[0];
    }

    public async Task DeleteRiskAsync(Actor actor, Guid projectId, Guid riskId, CancellationToken ct = default)
    {
        RequireProjectWrite(actor);
        var project = await EnsureProjectExistsAsync(actor.CompanyId, projectId, ct);
        var risk = await db.ProjectRiskIssues.FirstOrDefaultAsync(
            r => r.Id == riskId && r.ProjectId == projectId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project risk or issue not found.");

        db.ProjectRiskIssues.Remove(risk);
        audit.Add(actor.CompanyId, "project.risk_deleted", nameof(ProjectRiskIssue), risk.Id,
            new { project = project.Code, risk.Title });
        await db.SaveChangesAsync(ct);
    }

    private async Task ValidateRiskInputAsync(Guid companyId, ProjectRiskInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.Title))
            throw new BusinessRuleException("risk.title", "Title is required.");
        if (!Enum.IsDefined(input.Kind))
            throw new BusinessRuleException("risk.kind", "Unknown risk/issue kind.");
        if (!Enum.IsDefined(input.Severity))
            throw new BusinessRuleException("risk.severity", "Unknown severity.");
        if (!Enum.IsDefined(input.Status))
            throw new BusinessRuleException("risk.status", "Unknown status.");
        if (input.Likelihood is < 1 or > 5)
            throw new BusinessRuleException("risk.likelihood", "Likelihood must be between 1 and 5.");
        if (input.OwnerEmployeeId is { } oid)
        {
            var exists = await db.Employees.AsNoTracking()
                .AnyAsync(e => e.Id == oid && e.CompanyId == companyId, ct);
            if (!exists)
                throw new BusinessRuleException("risk.owner", "Owner employee not found in this company.");
        }
    }

    private async Task<List<ProjectRiskView>> BuildRiskViewsAsync(
        Guid companyId,
        IReadOnlyList<ProjectRiskIssue> risks,
        CancellationToken ct)
    {
        if (risks.Count == 0) return [];

        var empIds = risks.Where(r => r.OwnerEmployeeId.HasValue).Select(r => r.OwnerEmployeeId!.Value).Distinct().ToList();
        var emps = empIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.Employees.AsNoTracking()
                .Where(e => e.CompanyId == companyId && empIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => (e.Code, e.Name), ct);

        return risks.Select(r =>
        {
            var hasEmp = r.OwnerEmployeeId is { } oid && emps.TryGetValue(oid, out _);
            var score = SeverityWeight(r.Severity) * r.Likelihood;
            return new ProjectRiskView(
                r.Id, r.ProjectId, r.Kind, r.Title, r.Description, r.Severity, r.Likelihood, score,
                r.MitigationPlan, r.OwnerEmployeeId,
                hasEmp ? emps[r.OwnerEmployeeId!.Value].Code : null,
                hasEmp ? emps[r.OwnerEmployeeId!.Value].Name : null,
                r.DueDate, r.Status, r.CreatedAt);
        }).ToList();
    }

    private static int SeverityWeight(ProjectPriority p) => p switch
    {
        ProjectPriority.Low => 1,
        ProjectPriority.Medium => 2,
        ProjectPriority.High => 3,
        ProjectPriority.Critical => 4,
        _ => 1,
    };

    // =========================================================================
    // Module 14.3 — Project Detail Workspace Summary
    // =========================================================================

    public async Task<ProjectSummaryView> GetProjectSummaryAsync(Actor actor, Guid projectId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);

        var project = await db.Projects.AsNoTracking()
            .Include(p => p.Milestones)
            .FirstOrDefaultAsync(p => p.Id == projectId && p.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Project not found.");

        string? customerName = null;
        if (project.CustomerId is { } custId)
        {
            customerName = await db.Customers.AsNoTracking()
                .Where(c => c.Id == custId && c.CompanyId == actor.CompanyId)
                .Select(c => c.Name)
                .FirstOrDefaultAsync(ct);
        }

        CostCentre? costCentre = null;
        if (project.CostCentreId is { } ccId)
        {
            costCentre = await db.CostCentres.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == ccId && c.CompanyId == actor.CompanyId, ct);
        }

        var milestones = project.Milestones
            .OrderBy(m => m.DueDate)
            .Select(m => new MilestoneView(m.Id, m.Title, m.DueDate, m.BillingAmount, m.IsCompleted, m.CompletedOn, m.SalesInvoiceId, m.Notes))
            .ToList();

        var projectView = new ProjectView(
            project.Id, project.Code, project.Name, project.BranchId,
            project.CustomerId, customerName,
            project.CostCentreId, costCentre?.Code, costCentre?.Name,
            project.Status, project.StartDate, project.TargetEndDate, project.ActualEndDate,
            project.ContractValue, project.BudgetCost, project.Notes, milestones);

        // Tasks & Risks
        var rawTasks = await db.ProjectTasks.AsNoTracking()
            .Where(t => t.CompanyId == actor.CompanyId && t.ProjectId == projectId)
            .OrderBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.Code)
            .ToListAsync(ct);
        var tasks = await BuildTaskViewsAsync(actor.CompanyId, projectId, rawTasks, ct);

        var rawRisks = await db.ProjectRiskIssues.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.ProjectId == projectId)
            .OrderByDescending(r => r.Severity).ThenByDescending(r => r.Likelihood).ThenByDescending(r => r.CreatedAt)
            .ToListAsync(ct);
        var risks = await BuildRiskViewsAsync(actor.CompanyId, rawRisks, ct);

        // WBS Elements
        var wbsElements = await db.WbsElements.AsNoTracking()
            .Where(w => w.CompanyId == actor.CompanyId && w.ProjectId == projectId)
            .OrderBy(w => w.Code)
            .ToListAsync(ct);

        // Timesheets booked to this project
        var tsEntries = await (from e in db.TimesheetEntries.AsNoTracking()
                               join t in db.Timesheets.AsNoTracking() on e.TimesheetId equals t.Id
                               where t.CompanyId == actor.CompanyId
                                     && e.ProjectId == projectId
                                     && (t.Status == TimesheetStatus.Approved || t.Status == TimesheetStatus.Submitted)
                               select new { e.WbsElementId, e.Hours, e.WorkDate, t.EmployeeId, t.Status })
            .ToListAsync(ct);

        var approvedTs = tsEntries.Where(x => x.Status == TimesheetStatus.Approved).ToList();
        var pendingTs = tsEntries.Where(x => x.Status == TimesheetStatus.Submitted).ToList();
        var approvedTsHours = approvedTs.Sum(x => x.Hours);
        var pendingTsHours = pendingTs.Sum(x => x.Hours);

        decimal? timesheetLabourCost = null;
        if (actor.Has(Permissions.PayrollView))
        {
            var tsEmpIds = approvedTs.Select(x => x.EmployeeId).Distinct().ToList();
            if (tsEmpIds.Count == 0)
            {
                timesheetLabourCost = 0m;
            }
            else
            {
                var rates = await db.EmployeeCostRates.AsNoTracking()
                    .Where(r => r.CompanyId == actor.CompanyId && tsEmpIds.Contains(r.EmployeeId))
                    .ToListAsync(ct);

                decimal? RateFor(Guid empId, DateOnly workDate) => rates
                    .Where(r => r.EmployeeId == empId && r.EffectiveFrom <= workDate)
                    .OrderByDescending(r => r.EffectiveFrom)
                    .FirstOrDefault()?.RatePerHour;

                timesheetLabourCost = approvedTs.Sum(e =>
                    RateFor(e.EmployeeId, e.WorkDate) is { } rate ? decimal.Round(e.Hours * rate, 2) : 0m);
            }
        }

        // GL actual revenue & actual cost via project's linked CostCentreId
        decimal actualRevenue = 0m;
        decimal actualCost = 0m;
        if (project.CostCentreId is { } linkedCcId)
        {
            var gl = await (from l in db.JournalLines.AsNoTracking()
                            join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                            join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                            where j.CompanyId == actor.CompanyId
                                  && Journal.LedgerStatuses.Contains(j.Status)
                                  && j.SourceType != "YearEndClosing"
                                  && l.CostCentreId == linkedCcId
                                  && (a.Type == AccountType.Income || a.Type == AccountType.Expense)
                            select new { a.Type, l.Debit, l.Credit })
                .ToListAsync(ct);

            actualRevenue = gl.Where(x => x.Type == AccountType.Income).Sum(x => x.Credit - x.Debit);
            actualCost = gl.Where(x => x.Type == AccountType.Expense).Sum(x => x.Debit - x.Credit);
        }

        var grossMargin = actualRevenue - actualCost;
        decimal? marginPercent = actualRevenue > 0m ? Math.Round(grossMargin * 100m / actualRevenue, 2) : null;
        var budgetVariance = project.BudgetCost - actualCost;
        decimal? budgetUtilizationPercent = project.BudgetCost > 0m ? Math.Round(actualCost * 100m / project.BudgetCost, 2) : null;

        var financials = new ProjectFinancialSummary(
            project.ContractValue,
            project.BudgetCost,
            actualRevenue,
            actualCost,
            grossMargin,
            marginPercent,
            budgetVariance,
            budgetUtilizationPercent,
            approvedTsHours,
            pendingTsHours,
            timesheetLabourCost,
            milestones.Sum(m => m.BillingAmount),
            milestones.Where(m => m.IsCompleted).Sum(m => m.BillingAmount));

        var activeTasks = rawTasks.Where(t => t.Status != ProjectTaskStatus.Cancelled).ToList();
        var overallProgress = activeTasks.Count > 0 ? Math.Round((decimal)activeTasks.Average(t => t.PercentComplete), 1) : 0m;
        var taskStats = new ProjectTaskStats(
            rawTasks.Count,
            rawTasks.Count(t => t.Status == ProjectTaskStatus.Todo),
            rawTasks.Count(t => t.Status == ProjectTaskStatus.InProgress),
            rawTasks.Count(t => t.Status == ProjectTaskStatus.Blocked),
            rawTasks.Count(t => t.Status == ProjectTaskStatus.Completed),
            rawTasks.Count(t => t.Status == ProjectTaskStatus.Cancelled),
            rawTasks.Sum(t => t.PlannedHours),
            rawTasks.Sum(t => t.ActualHours),
            overallProgress);

        var riskStats = new ProjectRiskStats(
            rawRisks.Count,
            rawRisks.Count(r => r.Kind == ProjectRiskKind.Risk),
            rawRisks.Count(r => r.Kind == ProjectRiskKind.Issue),
            rawRisks.Count(r => r.Status == ProjectRiskStatus.Open),
            rawRisks.Count(r => r.Status == ProjectRiskStatus.Mitigating),
            rawRisks.Count(r => r.Status == ProjectRiskStatus.Escalated),
            rawRisks.Count(r => r.Status == ProjectRiskStatus.Closed),
            rawRisks.Count(r => r.Status != ProjectRiskStatus.Closed && r.Severity is ProjectPriority.High or ProjectPriority.Critical));

        var wbsRows = wbsElements.Select(w =>
        {
            var wt = rawTasks.Where(t => t.WbsElementId == w.Id).ToList();
            var wTsHours = approvedTs.Where(e => e.WbsElementId == w.Id).Sum(e => e.Hours);
            return new ProjectWbsSummaryRow(
                w.Id, w.ParentId, w.Code, w.Name, w.IsActive, w.BudgetHours, w.BudgetCost,
                wt.Sum(t => t.PlannedHours), wt.Sum(t => t.ActualHours), wTsHours,
                wt.Count, wt.Count(t => t.Status == ProjectTaskStatus.Completed));
        }).ToList();

        // Resource Allocation Summary across assigned tasks + booked timesheets
        var resourceEmpIds = rawTasks.Where(t => t.AssigneeEmployeeId.HasValue).Select(t => t.AssigneeEmployeeId!.Value)
            .Concat(tsEntries.Select(e => e.EmployeeId))
            .Distinct()
            .ToList();

        var resourceEmps = resourceEmpIds.Count == 0
            ? new Dictionary<Guid, (string Code, string Name)>()
            : await db.Employees.AsNoTracking()
                .Where(e => e.CompanyId == actor.CompanyId && resourceEmpIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => (e.Code, e.Name), ct);

        var resources = resourceEmpIds
            .Where(resourceEmps.ContainsKey)
            .Select(eid =>
            {
                var (empCode, empName) = resourceEmps[eid];
                var empTasks = rawTasks.Where(t => t.AssigneeEmployeeId == eid).ToList();
                var empApproved = approvedTs.Where(e => e.EmployeeId == eid).Sum(e => e.Hours);
                var empPending = pendingTs.Where(e => e.EmployeeId == eid).Sum(e => e.Hours);
                return new ProjectResourceRow(
                    eid, empCode, empName, empTasks.Count,
                    empTasks.Sum(t => t.PlannedHours), empTasks.Sum(t => t.ActualHours),
                    empApproved, empPending);
            })
            .OrderByDescending(r => r.PlannedTaskHours + r.ApprovedTimesheetHours)
            .ThenBy(r => r.EmployeeName)
            .ToList();

        return new ProjectSummaryView(projectView, financials, taskStats, riskStats, wbsRows, tasks, risks, resources);
    }

    private async Task<Project> EnsureProjectExistsAsync(Guid companyId, Guid projectId, CancellationToken ct) =>
        await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId && p.CompanyId == companyId, ct)
            ?? throw new NotFoundException("Project not found.");
}
