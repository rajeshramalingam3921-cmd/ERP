using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Workflows;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Manufacturing;
using WorkflowDecision = Rajex.Domain.Workflows.ApprovalDecision;

namespace Rajex.Infrastructure.Services;

public record WorkflowStepInput([Range(1, 20)] int StepOrder, Guid RoleId, [Required, MaxLength(100)] string Label);
public record ApprovalWorkflowInput([Required, MaxLength(40)] string DocumentType, [Required, MaxLength(120)] string Name,
    [Range(0, 999999999999)] decimal MinAmount, decimal? MaxAmount, bool IsActive,
    [Required, MinLength(1), MaxLength(10)] List<WorkflowStepInput> Steps);

public record ApprovalDelegationInput(Guid? DelegatorUserId, Guid DelegateUserId, [MaxLength(40)] string? DocumentType,
    DateOnly ValidFrom, DateOnly ValidTo, [MaxLength(300)] string? Reason);
public record ApprovalDelegationView(Guid Id, Guid DelegatorUserId, string DelegatorName, Guid DelegateUserId, string DelegateName,
    string? DocumentType, DateOnly ValidFrom, DateOnly ValidTo, string? Reason, bool IsActive);

/// <summary><see cref="People"/>: active users who hold the step's role now.</summary>
public record WorkflowStepView(Guid Id, int StepOrder, Guid RoleId, string RoleName, string Label, int People);
/// <summary><see cref="Warnings"/>: why documents could wait for nobody, because a role lost a permission, its limit or its people.</summary>
public record ApprovalWorkflowView(Guid Id, string DocumentType, string Name, decimal MinAmount, decimal? MaxAmount, bool IsActive, IReadOnlyList<WorkflowStepView> Steps,
    [property: ServerText] IReadOnlyList<string> Warnings);

public record DocumentStepStatus(int StepOrder, Guid RoleId, string RoleName, string Label, string Status, Guid? DecidedBy, string? DecidedByName, DateTimeOffset? DecidedAt, string? Comment);
/// <summary>
/// The approval chain of one document. A draft shows the chain it will take, a waiting document how far it is, a decided one who approved it.
/// Without a chain <see cref="WorkflowId"/> is null and the document takes the ordinary approval. <see cref="YourTurn"/>: the reader decides the
/// next step. <see cref="Earlier"/>: decisions that no longer count (before a rejection, or before the chain was changed), newest first.
/// </summary>
public record DocumentWorkflowStatus(Guid? WorkflowId, string? WorkflowName, bool AllStepsApproved, int? NextPendingStepOrder, IReadOnlyList<DocumentStepStatus> Steps,
    bool YourTurn, IReadOnlyList<DocumentStepStatus> Earlier);
public record RecordWorkflowDecisionInput(WorkflowDecision Decision, [MaxLength(500)] string? Comment);

/// <summary>The step of its chain a document waits for.</summary>
public record ApprovalStep(string Chain, int Number, int Of, string Label, string RoleName, bool YourTurn);
/// <summary>A document waiting for a person; <see cref="Step"/> is null when it takes the ordinary approval.</summary>
internal sealed record WaitingDocument(Guid Id, ApprovalStep? Step);
/// <summary>Who decides the next step of a document, for notifications: these people, as far as they hold the permissions and, at the last step, the approval limit.</summary>
internal sealed record StepTurn(int Number, int Of, string Label, IReadOnlySet<Guid> People, string[] Permissions, bool LimitApplies);

/// <summary>
/// Approval chains: for a document type and a range of amounts, the roles that approve one after another. An active chain decides on real
/// documents. A document it covers waits for it even where the company does not ask for approval, and becomes effective only with the last step.
/// <list type="bullet">
/// <item>The server picks the chain from the document's own amount: the highest minimum, then the lowest maximum.</item>
/// <item>A step is decided by someone who holds its role for the document's branch, may view the document, did not prepare it and has not decided
/// another step of it. The last step also needs the approval permission and limit of the ordinary approval. Nobody is exempt.</item>
/// <item>A rejection returns the document to its preparer; when it is submitted again the chain starts from the beginning.</item>
/// <item>What was approved is kept in an append-only log. It counts while the chain still has that role in that place, so a chain can be changed or
/// switched off at any time: waiting documents continue with the chain as it is now, or with the ordinary approval when none covers them.</item>
/// </list>
/// The document's own service calls this inside its transaction, with the document locked.
/// </summary>
public class WorkflowService(RajexDbContext db, AuditWriter audit, PlannedCostService plannedCost)
{
    private sealed record DocumentRule(string DocumentType, string View, string Approve);

    /// <summary>By the entity that is approved. A change to an approved purchase order takes the chain of purchase orders.</summary>
    private static readonly Dictionary<string, DocumentRule> Rules = new(StringComparer.Ordinal)
    {
        [nameof(Journal)] = new(nameof(Journal), Permissions.JournalView, Permissions.JournalApprove),
        [nameof(PurchaseRequisition)] = new(nameof(PurchaseRequisition), Permissions.PurchaseView, Permissions.PurchaseApprove),
        [nameof(PurchaseOrder)] = new(nameof(PurchaseOrder), Permissions.PurchaseView, Permissions.PurchaseApprove),
        [nameof(PurchaseOrderAmendment)] = new(nameof(PurchaseOrder), Permissions.PurchaseView, Permissions.PurchaseApprove),
        [nameof(SupplierInvoice)] = new(nameof(SupplierInvoice), Permissions.PurchaseView, Permissions.PurchaseApprove),
        [nameof(PaymentProposal)] = new(nameof(PaymentProposal), Permissions.PurchaseView, Permissions.PaymentsApprove),
        [nameof(SalesOrder)] = new(nameof(SalesOrder), Permissions.SalesView, Permissions.SalesApprove),
        [nameof(StockAdjustment)] = new(nameof(StockAdjustment), Permissions.InventoryView, Permissions.InventoryApprove),
        [nameof(ProductionOrder)] = new(nameof(ProductionOrder), Permissions.InventoryView, Permissions.InventoryApprove),
    };

    public static readonly IReadOnlyList<string> SupportedDocuments = Rules.Values.Select(r => r.DocumentType).Distinct().ToList();

    // ------------------------------------------------------------------ setting up chains

    public async Task<List<ApprovalWorkflowView>> ListAsync(Actor actor, string? documentType, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var q = db.ApprovalWorkflows.AsNoTracking().Include(w => w.Steps).Where(w => w.CompanyId == actor.CompanyId);
        if (!string.IsNullOrWhiteSpace(documentType)) q = q.Where(w => w.DocumentType == documentType);
        var list = await q.OrderBy(w => w.DocumentType).ThenBy(w => w.MinAmount).ThenBy(w => w.Name).ToListAsync(ct);
        return await ViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<ApprovalWorkflowView> SaveAsync(Actor actor, Guid? id, ApprovalWorkflowInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        if (!SupportedDocuments.Contains(input.DocumentType))
            throw new BusinessRuleException("workflow.document_type", $"Supported document types: {string.Join(", ", SupportedDocuments)}.");
        if (input.MaxAmount is { } max && max < input.MinAmount)
            throw new BusinessRuleException("workflow.range", "Maximum amount cannot be less than minimum amount.");
        if (input.Steps is not { Count: > 0 })
            throw new BusinessRuleException("workflow.steps", "Define at least one approval step.");
        if (input.Steps.Select(s => s.StepOrder).Distinct().Count() != input.Steps.Count)
            throw new BusinessRuleException("workflow.order", "Each step must have a unique step order.");
        var roles = await RolesAsync(actor.CompanyId, input.Steps.Select(s => s.RoleId), ct);
        if (input.Steps.Any(s => !roles.ContainsKey(s.RoleId))) throw new BusinessRuleException("workflow.role", "One or more selected roles were not found.");

        var name = input.Name.Trim();
        if (await db.ApprovalWorkflows.AnyAsync(w => w.CompanyId == actor.CompanyId && w.DocumentType == input.DocumentType && w.Name == name && w.Id != id, ct))
            throw new BusinessRuleException("workflow.duplicate", $"Workflow '{name}' already exists for {input.DocumentType}.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        ApprovalWorkflow wf;
        if (id is null)
        {
            wf = new ApprovalWorkflow { CompanyId = actor.CompanyId };
            db.ApprovalWorkflows.Add(wf);
        }
        else
        {
            wf = await db.ApprovalWorkflows.Include(w => w.Steps).FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Approval workflow not found.");
            db.ApprovalWorkflowSteps.RemoveRange(wf.Steps);
            await db.SaveChangesAsync(ct);
            wf.Steps.Clear();
        }

        wf.DocumentType = input.DocumentType;
        wf.Name = name;
        wf.MinAmount = input.MinAmount;
        wf.MaxAmount = input.MaxAmount;
        wf.IsActive = input.IsActive;
        var order = 0;
        foreach (var s in input.Steps.OrderBy(x => x.StepOrder))        // added to the set, not to wf.Steps: there EF would take it for a changed row
            db.ApprovalWorkflowSteps.Add(new ApprovalWorkflowStep { WorkflowId = wf.Id, StepOrder = ++order, RoleId = s.RoleId, Label = s.Label.Trim() });
        // A chain can always be switched off; it cannot be used while its roles could not finish it.
        if (wf.IsActive && Unusable(wf, roles) is { } problem) throw new BusinessRuleException("workflow.role_rights", problem);

        audit.Add(actor.CompanyId, id is null ? "workflow.created" : "workflow.updated", nameof(ApprovalWorkflow), wf.Id, new
        {
            wf.DocumentType, wf.Name, wf.MinAmount, wf.MaxAmount, wf.IsActive,
            steps = wf.Steps.Select(s => new { s.StepOrder, s.Label, role = roles[s.RoleId].Name }).ToList(),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor.CompanyId, [wf], ct))[0];
    }

    private sealed record RoleFacts(string Name, decimal? Limit, HashSet<string> Permissions, int People);

    private async Task<Dictionary<Guid, RoleFacts>> RolesAsync(Guid company, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        var roles = await db.Roles.AsNoTracking().Include(r => r.Permissions).Where(r => r.CompanyId == company && wanted.Contains(r.Id)).ToListAsync(ct);
        var people = await (from g in db.UserCompanyRoles join u in db.Users on g.UserId equals u.Id
                            where g.CompanyId == company && wanted.Contains(g.RoleId) && u.IsActive
                            select new { g.RoleId, g.UserId }).Distinct().GroupBy(x => x.RoleId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return roles.ToDictionary(r => r.Id, r => new RoleFacts(r.Name, r.ApprovalLimit, r.Permissions.Select(p => p.Permission).ToHashSet(), people.GetValueOrDefault(r.Id)));
    }

    /// <summary>What the chain's roles lack to bring a document to its end, or null.</summary>
    private static string? Unusable(ApprovalWorkflow w, Dictionary<Guid, RoleFacts> roles)
    {
        var rule = Rules[w.DocumentType];
        var steps = w.Steps.OrderBy(s => s.StepOrder).Select(s => roles[s.RoleId]).ToList();
        if (steps.FirstOrDefault(r => !r.Permissions.Contains(rule.View)) is { } blind)
            return $"The role '{blind.Name}' cannot open these documents: it needs the permission '{rule.View}'.";
        if (!steps[^1].Permissions.Contains(rule.Approve))
            return $"The role '{steps[^1].Name}' decides the last step: it needs the permission '{rule.Approve}'.";
        if (steps[^1].Limit is { } limit && (w.MaxAmount is not { } max || max > limit))
            return $"The role '{steps[^1].Name}' decides the last step, but its approval limit {limit:0.00} is lower than the amounts of this chain.";
        return null;
    }

    private async Task<List<ApprovalWorkflowView>> ViewsAsync(Guid companyId, IReadOnlyList<ApprovalWorkflow> list, CancellationToken ct)
    {
        var roles = await RolesAsync(companyId, list.SelectMany(w => w.Steps).Select(s => s.RoleId), ct);
        return list.Select(w =>
        {
            var warnings = new List<string>();
            if (Unusable(w, roles) is { } problem) warnings.Add(problem);
            foreach (var g in w.Steps.GroupBy(s => s.RoleId).Where(g => roles[g.Key].People < g.Count()))
                warnings.Add($"The role '{roles[g.Key].Name}' decides {g.Count()} step(s), but only {roles[g.Key].People} active user(s) hold it.");
            return new ApprovalWorkflowView(w.Id, w.DocumentType, w.Name, w.MinAmount, w.MaxAmount, w.IsActive,
                w.Steps.OrderBy(s => s.StepOrder).Select(s => new WorkflowStepView(s.Id, s.StepOrder, s.RoleId, roles[s.RoleId].Name, s.Label, roles[s.RoleId].People)).ToList(), warnings);
        }).ToList();
    }

    // ------------------------------------------------------------------ the chain of a document

    /// <summary>What a chain needs to know about a document of any type.</summary>
    private sealed class ChainDocument
    {
        public Guid Id { get; init; }
        public Guid BranchId { get; init; }
        public decimal Amount { get; init; }
        /// <summary>When it was last sent for approval: earlier decisions belong to an earlier round.</summary>
        public DateTimeOffset Since { get; init; }
        public Guid? CreatedBy { get; init; }
        public Guid? SubmittedBy { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public bool Draft { get; init; }
        public bool Waiting { get; init; }
    }

    private IQueryable<ChainDocument> Documents(Guid company, string entityType) => entityType switch
    {
        nameof(Journal) => db.Journals.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.TotalDebit, Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == JournalStatus.Draft, Waiting = x.Status == JournalStatus.PendingApproval,
        }),
        nameof(PurchaseRequisition) => db.PurchaseRequisitions.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.Lines.Sum(l => l.Quantity * l.EstimatedRate), Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == RequisitionStatus.Draft || x.Status == RequisitionStatus.Rejected, Waiting = x.Status == RequisitionStatus.PendingApproval,
        }),
        nameof(PurchaseOrder) => db.PurchaseOrders.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.TotalAmount, Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == PurchaseOrderStatus.Draft, Waiting = x.Status == PurchaseOrderStatus.PendingApproval,
        }),
        // the larger of the order's old and new value, as for the approval limit
        nameof(PurchaseOrderAmendment) => from x in db.PurchaseOrderAmendments join po in db.PurchaseOrders on x.PurchaseOrderId equals po.Id
                                          where x.CompanyId == company
                                          select new ChainDocument
                                          {
                                              Id = x.Id, BranchId = po.BranchId, Amount = x.NewTotal > x.OldTotal ? x.NewTotal : x.OldTotal, Since = x.CreatedAt, CreatedBy = x.CreatedBy,
                                              CreatedAt = x.CreatedAt, Waiting = x.Status == PurchaseOrderAmendmentStatus.PendingApproval,
                                          },
        nameof(SupplierInvoice) => db.SupplierInvoices.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.TotalAmount, Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == SupplierInvoiceStatus.Draft, Waiting = x.Status == SupplierInvoiceStatus.PendingApproval,
        }),
        nameof(PaymentProposal) => db.PaymentProposals.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.Lines.Sum(l => l.Amount), Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == PaymentProposalStatus.Draft, Waiting = x.Status == PaymentProposalStatus.PendingApproval,
        }),
        nameof(SalesOrder) => db.SalesOrders.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.TotalAmount, Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == SalesOrderStatus.Draft, Waiting = x.Status == SalesOrderStatus.PendingApproval,
        }),
        nameof(StockAdjustment) => Adjustments(company, StockAdjustmentWorth.Lines(db, company)),
        nameof(ProductionOrder) => db.ProductionOrders.Where(x => x.CompanyId == company).Select(x => new ChainDocument
        {
            Id = x.Id, BranchId = x.BranchId, Amount = x.PlannedCost ?? 0, Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
            Draft = x.Status == ProductionOrderStatus.Draft, Waiting = x.Status == ProductionOrderStatus.PendingApproval,
        }),
        _ => throw new NotFoundException("Document not found."),
    };

    private IQueryable<ChainDocument> Adjustments(Guid company, IQueryable<StockAdjustmentWorth.Line> worth) => db.StockAdjustments.Where(x => x.CompanyId == company).Select(x => new ChainDocument
    {
        Id = x.Id, BranchId = x.BranchId,
        Amount = x.TotalValue != 0m ? (x.TotalValue < 0m ? -x.TotalValue : x.TotalValue) : worth.Where(l => l.AdjustmentId == x.Id).Sum(l => l.Value),
        Since = x.SubmittedAt ?? x.CreatedAt, CreatedBy = x.CreatedBy, SubmittedBy = x.SubmittedBy, CreatedAt = x.CreatedAt,
        Draft = x.Status == StockAdjustmentStatus.Draft, Waiting = x.Status == StockAdjustmentStatus.PendingApproval,
    });

    /// <summary>A document, the chain that covers it (with its steps in order) and the approvals that count, one for each step from the first on.</summary>
    private sealed record ChainState(ChainDocument Doc, ApprovalWorkflow? Chain, List<DocumentApprovalRecord> Done)
    {
        public int Of => Chain?.Steps.Count ?? 0;
        public int Number => Done.Count + 1;
        /// <summary>The step it waits for; null without a chain, or when every step of a shortened chain is already approved.</summary>
        public ApprovalWorkflowStep? Next => Done.Count < Of ? Chain!.Steps[Done.Count] : null;
        public bool Final => Number == Of;
    }

    private Task<List<ApprovalWorkflow>> ChainsAsync(Guid company, string entityType, CancellationToken ct)
    {
        var type = Rules[entityType].DocumentType;
        return db.ApprovalWorkflows.AsNoTracking().Include(w => w.Steps.OrderBy(s => s.StepOrder))
            .Where(w => w.CompanyId == company && w.DocumentType == type && w.IsActive && w.Steps.Any()).ToListAsync(ct);
    }

    private static ApprovalWorkflow? Choose(List<ApprovalWorkflow> chains, decimal amount) =>
        chains.Where(w => w.MinAmount <= amount && (w.MaxAmount is null || amount <= w.MaxAmount))
            .OrderByDescending(w => w.MinAmount).ThenBy(w => w.MaxAmount ?? decimal.MaxValue).ThenBy(w => w.Name, StringComparer.Ordinal).FirstOrDefault();

    private async Task<List<ChainState>> StatesAsync(Guid company, string entityType, IReadOnlyList<ChainDocument> docs, CancellationToken ct)
    {
        var chains = docs.Count == 0 ? [] : await ChainsAsync(company, entityType, ct);
        var states = docs.Select(d => new ChainState(d, Choose(chains, d.Amount), [])).ToList();
        var ids = states.Where(s => s.Chain is not null && s.Doc.Waiting).Select(s => s.Doc.Id).ToList();
        if (ids.Count == 0) return states;
        var records = (await db.DocumentApprovalRecords.AsNoTracking()
            .Where(r => r.CompanyId == company && r.EntityType == entityType && ids.Contains(r.EntityId) && r.Label != null && r.Decision == WorkflowDecision.Approved)
            .OrderBy(r => r.DecidedAt).ToListAsync(ct)).ToLookup(r => r.EntityId);
        foreach (var s in states)
        {
            // In order and each by another person: the approval of a later step is worth nothing when an earlier step has to be decided again.
            var at = s.Doc.Since;
            foreach (var step in s.Chain?.Steps ?? [])
            {
                var r = records[s.Doc.Id].FirstOrDefault(r => r.WorkflowId == s.Chain!.Id && r.StepOrder == step.StepOrder && r.RoleId == step.RoleId && r.DecidedAt >= at
                    && s.Done.All(x => x.DecidedBy != r.DecidedBy));
                if (r is null) break;
                s.Done.Add(r);
                at = r.DecidedAt;
            }
        }
        return states;
    }

    private async Task<ChainState?> StateAsync(Guid company, string entityType, Guid id, CancellationToken ct) =>
        await Documents(company, entityType).FirstOrDefaultAsync(d => d.Id == id, ct) is { } doc ? (await StatesAsync(company, entityType, [doc], ct))[0] : null;

    // ------------------------------------------------------------------ whose turn it is

    private enum Turn { Yours, CannotView, Preparer, DecidedBefore, OtherRole, CannotApprove }

    private async Task<List<UserCompanyRole>> GrantsAsync(Actor actor, string entityType, CancellationToken ct)
    {
        var docType = Rules[entityType].DocumentType;
        var today = CompanyClock.Today;
        var delegatorIds = await db.ApprovalDelegations.AsNoTracking()
            .Where(d => d.CompanyId == actor.CompanyId && d.DelegateUserId == actor.UserId && d.IsActive
                        && d.ValidFrom <= today && today <= d.ValidTo
                        && (d.DocumentType == null || d.DocumentType == docType))
            .Select(d => d.DelegatorUserId).Distinct().ToListAsync(ct);
        var userIds = delegatorIds.Count == 0 ? new[] { actor.UserId } : [actor.UserId, .. delegatorIds];
        return await db.UserCompanyRoles.AsNoTracking()
            .Where(g => g.CompanyId == actor.CompanyId && userIds.Contains(g.UserId)).ToListAsync(ct);
    }

    private static Turn TurnOf(Actor actor, DocumentRule rule, ChainState s, List<UserCompanyRole> grants) =>
        !actor.Has(rule.View) ? Turn.CannotView
        : s.Doc.CreatedBy == actor.UserId || s.Doc.SubmittedBy == actor.UserId ? Turn.Preparer
        : s.Done.Any(r => r.DecidedBy == actor.UserId) ? Turn.DecidedBefore
        : !grants.Any(g => g.RoleId == s.Next!.RoleId && (g.BranchId is null || g.BranchId == s.Doc.BranchId)) ? Turn.OtherRole
        : s.Final && !actor.Has(rule.Approve) ? Turn.CannotApprove
        : Turn.Yours;

    /// <summary>Whether an active chain covers a document of this type and amount: then it waits for approval whatever the company's settings say.</summary>
    internal async Task<bool> AppliesAsync(Guid company, string entityType, decimal amount, CancellationToken ct) => Choose(await ChainsAsync(company, entityType, ct), amount) is not null;

    /// <summary>Whether the person approves documents of this type at all: by permission, or because one of their roles (or an active delegation) decides a step of an active chain.</summary>
    internal async Task<bool> IsApproverAsync(Actor actor, string entityType, CancellationToken ct)
    {
        var (type, view, approve) = Rules[entityType];
        if (actor.Has(approve)) return true;
        if (!actor.Has(view)) return false;
        var today = CompanyClock.Today;
        var delegators = await db.ApprovalDelegations.AsNoTracking()
            .Where(d => d.CompanyId == actor.CompanyId && d.DelegateUserId == actor.UserId && d.IsActive
                        && d.ValidFrom <= today && today <= d.ValidTo
                        && (d.DocumentType == null || d.DocumentType == type))
            .Select(d => d.DelegatorUserId).Distinct().ToListAsync(ct);
        var userIds = delegators.Count == 0 ? new[] { actor.UserId } : [actor.UserId, .. delegators];
        return await (from w in db.ApprovalWorkflows from s in w.Steps join g in db.UserCompanyRoles on s.RoleId equals g.RoleId
                      where w.CompanyId == actor.CompanyId && w.DocumentType == type && w.IsActive && g.CompanyId == actor.CompanyId && userIds.Contains(g.UserId)
                      select g.Id).AnyAsync(ct);
    }

    internal async Task RequireApproverAsync(Actor actor, string entityType, CancellationToken ct)
    {
        if (!await IsApproverAsync(actor, entityType, ct)) actor.Require(Rules[entityType].Approve);
    }

    /// <summary>
    /// Records that the actor approves the next step. True when nothing is left to approve but the document itself: it has no chain, or this was the
    /// last step. The caller then checks the actor's approval limit and makes the document effective; it has checked before that the document waits
    /// and that the actor did not prepare it.
    /// </summary>
    internal async Task<bool> ApproveAsync(Actor actor, string entityType, Guid id, string? note, CancellationToken ct)
    {
        var s = await NextAsync(actor, entityType, id, ct);
        if (s is null) return true;
        Record(actor, entityType, s, WorkflowDecision.Approved, note);
        return s.Final;
    }

    /// <summary>Records that the actor rejects the document at its next step; the caller returns it to its preparer.</summary>
    internal async Task RejectAsync(Actor actor, string entityType, Guid id, string reason, CancellationToken ct)
    {
        if (await NextAsync(actor, entityType, id, ct) is { } s) Record(actor, entityType, s, WorkflowDecision.Rejected, reason);
    }

    /// <summary>The state of a document whose next step the actor may decide, or null when it takes the ordinary approval and the actor may give that.</summary>
    private async Task<ChainState?> NextAsync(Actor actor, string entityType, Guid id, CancellationToken ct)
    {
        var rule = Rules[entityType];
        var s = await StateAsync(actor.CompanyId, entityType, id, ct) ?? throw new NotFoundException("Document not found.");
        if (s.Next is not { } step)
        {
            actor.Require(rule.Approve);
            return null;
        }
        switch (TurnOf(actor, rule, s, await GrantsAsync(actor, entityType, ct)))
        {
            case Turn.CannotView: actor.Require(rule.View); break;
            case Turn.CannotApprove: actor.Require(rule.Approve); break;
            case Turn.Preparer: throw new ForbiddenException("Maker-checker: you cannot decide on a document you created or submitted.");
            case Turn.DecidedBefore:
                var before = s.Done.FindIndex(r => r.DecidedBy == actor.UserId);
                throw new ForbiddenException($"You already approved step {before + 1} ({s.Done[before].Label}); another person must decide step {s.Number} ({step.Label}).");
            case Turn.OtherRole:
                var role = await db.Roles.Where(r => r.Id == step.RoleId).Select(r => r.Name).FirstAsync(ct);
                throw new ForbiddenException($"Step {s.Number} ({step.Label}) is decided by the role '{role}'.");
        }
        return s;
    }

    private void Record(Actor actor, string entityType, ChainState s, WorkflowDecision decision, string? comment)
    {
        var step = s.Next!;
        // Never before the submission or the step before it, whatever the server's clock does: the order of the decisions is read from their times.
        var at = new[] { DateTimeOffset.UtcNow, s.Doc.Since, s.Done.Count > 0 ? s.Done[^1].DecidedAt : s.Doc.Since }.Max();
        var note = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim().Truncate(500);
        db.DocumentApprovalRecords.Add(new DocumentApprovalRecord
        {
            CompanyId = actor.CompanyId, EntityType = entityType, EntityId = s.Doc.Id, WorkflowId = s.Chain!.Id, StepOrder = step.StepOrder, RoleId = step.RoleId, Label = step.Label,
            DecidedBy = actor.UserId, DecidedAt = at, Decision = decision, Comment = note,
        });
        audit.Add(actor.CompanyId, decision == WorkflowDecision.Approved ? StepApproved : "workflow.step_rejected", entityType, s.Doc.Id,
            new { workflow = s.Chain.Name, step = s.Number, of = s.Of, step.Label, amount = s.Doc.Amount, note });
    }

    /// <summary>The audit entry that tells the people of the next step (see NotificationProcessor).</summary>
    internal const string StepApproved = "workflow.step_approved";

    // ------------------------------------------------------------------ out-of-office delegations

    public async Task<List<ApprovalDelegationView>> ListDelegationsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var q = db.ApprovalDelegations.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId);
        if (!actor.Has(Permissions.CompanyManage))
            q = q.Where(d => d.DelegatorUserId == actor.UserId || d.DelegateUserId == actor.UserId);
        var list = await q.OrderByDescending(d => d.IsActive).ThenByDescending(d => d.ValidFrom).ToListAsync(ct);
        return await DelegationViewsAsync(list, ct);
    }

    public async Task<ApprovalDelegationView> CreateDelegationAsync(Actor actor, ApprovalDelegationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var delegatorId = input.DelegatorUserId ?? actor.UserId;
        if (delegatorId != actor.UserId) actor.Require(Permissions.CompanyManage);
        if (delegatorId == input.DelegateUserId)
            throw new BusinessRuleException("delegation.self", "You cannot delegate approvals to yourself.");
        if (input.ValidTo < input.ValidFrom)
            throw new BusinessRuleException("delegation.dates", "Valid-to date cannot be before valid-from date.");
        var docType = string.IsNullOrWhiteSpace(input.DocumentType) ? null : input.DocumentType.Trim();
        if (docType is not null && !SupportedDocuments.Contains(docType))
            throw new BusinessRuleException("workflow.document_type", $"Supported document types: {string.Join(", ", SupportedDocuments)}.");

        var memberIds = await (from m in db.UserCompanyRoles join u in db.Users on m.UserId equals u.Id
                               where m.CompanyId == actor.CompanyId && u.IsActive && (m.UserId == delegatorId || m.UserId == input.DelegateUserId)
                               select m.UserId).Distinct().ToListAsync(ct);
        if (!memberIds.Contains(delegatorId) || !memberIds.Contains(input.DelegateUserId))
            throw new BusinessRuleException("delegation.user", "Both delegator and delegate must be active users in this company.");

        var d = new ApprovalDelegation
        {
            CompanyId = actor.CompanyId, DelegatorUserId = delegatorId, DelegateUserId = input.DelegateUserId,
            DocumentType = docType, ValidFrom = input.ValidFrom, ValidTo = input.ValidTo,
            Reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim(), IsActive = true,
        };
        db.ApprovalDelegations.Add(d);
        audit.Add(actor.CompanyId, "workflow.delegation_created", nameof(ApprovalDelegation), d.Id,
            new { delegatorId, delegateId = input.DelegateUserId, docType, input.ValidFrom, input.ValidTo });
        await db.SaveChangesAsync(ct);
        return (await DelegationViewsAsync([d], ct))[0];
    }

    public async Task<ApprovalDelegationView> RevokeDelegationAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var d = await db.ApprovalDelegations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Approval delegation not found.");
        if (d.DelegatorUserId != actor.UserId) actor.Require(Permissions.CompanyManage);
        if (d.IsActive)
        {
            d.IsActive = false;
            d.RevokedAt = DateTimeOffset.UtcNow;
            d.RevokedBy = actor.UserId;
            audit.Add(actor.CompanyId, "workflow.delegation_revoked", nameof(ApprovalDelegation), d.Id);
            await db.SaveChangesAsync(ct);
        }
        return (await DelegationViewsAsync([d], ct))[0];
    }

    private async Task<List<ApprovalDelegationView>> DelegationViewsAsync(IReadOnlyList<ApprovalDelegation> list, CancellationToken ct)
    {
        if (list.Count == 0) return [];
        var uids = list.SelectMany(d => new[] { d.DelegatorUserId, d.DelegateUserId }).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return list.Select(d => new ApprovalDelegationView(d.Id, d.DelegatorUserId, users.GetValueOrDefault(d.DelegatorUserId, ""),
            d.DelegateUserId, users.GetValueOrDefault(d.DelegateUserId, ""), d.DocumentType, d.ValidFrom, d.ValidTo, d.Reason, d.IsActive)).ToList();
    }

    // ------------------------------------------------------------------ for the document's page, the inbox, the dashboard and notifications

    public async Task<DocumentWorkflowStatus> StatusAsync(Actor actor, string entityType, Guid id, CancellationToken ct = default)
    {
        var rule = Rules.GetValueOrDefault(entityType) ?? throw new NotFoundException("Document not found.");
        actor.Require(rule.View);
        if (entityType == nameof(ProductionOrder)) await db.RequireModuleAsync(actor.CompanyId, "PP", ct);
        var s = await StateAsync(actor.CompanyId, entityType, id, ct);
        if (s is null || !actor.CanAccessBranch(s.Doc.BranchId)) throw new NotFoundException("Document not found.");
        if (s.Doc.Draft && entityType == nameof(ProductionOrder))       // its cost is worked out when it is sent for approval
            s = s with { Chain = Choose(await ChainsAsync(actor.CompanyId, entityType, ct), (await plannedCost.ForAsync(actor.CompanyId, id, ct)).Total) };

        var records = await db.DocumentApprovalRecords.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.EntityType == entityType && r.EntityId == id && r.Label != null).OrderBy(r => r.DecidedAt).ThenBy(r => r.StepOrder).ToListAsync(ct);
        var open = s.Doc.Draft || s.Doc.Waiting;
        var shown = open ? s.Done : records.Where(r => r.DecidedAt >= s.Doc.Since).ToList();
        var chain = open ? s.Chain : null;
        var roleIds = records.Select(r => r.RoleId).Concat(chain?.Steps.Select(x => x.RoleId) ?? []).Distinct().ToList();
        var roles = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var userIds = records.Select(r => r.DecidedBy).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        DocumentStepStatus Decided(DocumentApprovalRecord r) =>
            new(r.StepOrder, r.RoleId, roles.GetValueOrDefault(r.RoleId, ""), r.Label!, r.Decision.ToString(), r.DecidedBy, users.GetValueOrDefault(r.DecidedBy), r.DecidedAt, r.Comment);

        var steps = shown.Select(Decided).ToList();
        if (chain is not null)
            steps.AddRange(chain.Steps.Skip(steps.Count).Select(x => new DocumentStepStatus(x.StepOrder, x.RoleId, roles.GetValueOrDefault(x.RoleId, ""), x.Label, "Pending", null, null, null, null)));
        var counted = shown.Select(r => r.Id).ToHashSet();
        var last = shown.Count > 0 ? shown[^1] : null;
        return new DocumentWorkflowStatus(chain?.Id ?? last?.WorkflowId,
            chain?.Name ?? (last is null ? null : await db.ApprovalWorkflows.Where(w => w.Id == last.WorkflowId).Select(w => w.Name).FirstOrDefaultAsync(ct)),
            steps.All(x => x.Status == nameof(WorkflowDecision.Approved)), s.Doc.Waiting ? s.Next?.StepOrder : null, steps,
            s.Doc.Waiting && s.Next is not null && TurnOf(actor, rule, s, await GrantsAsync(actor, entityType, ct)) == Turn.Yours,
            records.Where(r => !counted.Contains(r.Id)).Reverse().Select(Decided).ToList());
    }

    /// <summary>
    /// Documents of one type that wait for this person, oldest first: with a chain those whose next step is theirs to decide, otherwise all that wait
    /// if they may approve them. Their own documents are among the second.
    /// </summary>
    internal async Task<List<WaitingDocument>> WaitingAsync(Actor actor, string entityType, IReadOnlyCollection<Guid>? branches, CancellationToken ct)
    {
        var rule = Rules[entityType];
        if (!actor.Has(rule.View) || !await IsApproverAsync(actor, entityType, ct)) return [];
        var docs = await Documents(actor.CompanyId, entityType).Where(d => d.Waiting && (branches == null || branches.Contains(d.BranchId))).OrderBy(d => d.CreatedAt).ToListAsync(ct);
        var states = await StatesAsync(actor.CompanyId, entityType, docs, ct);
        var grants = states.Any(s => s.Next is not null) ? await GrantsAsync(actor, entityType, ct) : [];
        var mine = states.Where(s => s.Next is null ? actor.Has(rule.Approve) : TurnOf(actor, rule, s, grants) == Turn.Yours).ToList();
        var roles = await RoleNamesAsync(mine, ct);
        return mine.Select(s => new WaitingDocument(s.Doc.Id, Step(s, roles, true))).ToList();
    }

    /// <summary>The step a waiting document is at, as this person sees it; null when it does not wait or takes the ordinary approval.</summary>
    internal async Task<ApprovalStep?> StepAsync(Actor actor, string entityType, Guid id, CancellationToken ct)
    {
        if (await StateAsync(actor.CompanyId, entityType, id, ct) is not { Doc.Waiting: true, Next: not null } s) return null;
        return Step(s, await RoleNamesAsync([s], ct), TurnOf(actor, Rules[entityType], s, await GrantsAsync(actor, entityType, ct)) == Turn.Yours);
    }

    private static ApprovalStep? Step(ChainState s, Dictionary<Guid, string> roles, bool yours) =>
        s.Next is { } next ? new ApprovalStep(s.Chain!.Name, s.Number, s.Of, next.Label, roles.GetValueOrDefault(next.RoleId, ""), yours) : null;

    private async Task<Dictionary<Guid, string>> RoleNamesAsync(List<ChainState> states, CancellationToken ct)
    {
        var ids = states.Where(s => s.Next is not null).Select(s => s.Next!.RoleId).Distinct().ToList();
        return ids.Count == 0 ? [] : await db.Roles.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
    }

    /// <summary>Who decides the next step of a waiting document; null when it takes the ordinary approval.</summary>
    internal async Task<StepTurn?> TurnAsync(Guid company, string entityType, Guid id, CancellationToken ct)
    {
        if (!Rules.TryGetValue(entityType, out var rule) || await StateAsync(company, entityType, id, ct) is not { Doc.Waiting: true, Next: { } next } s) return null;
        var people = await db.UserCompanyRoles.AsNoTracking()
            .Where(g => g.CompanyId == company && g.RoleId == next.RoleId && (g.BranchId == null || g.BranchId == s.Doc.BranchId)).Select(g => g.UserId).ToListAsync(ct);
        var today = CompanyClock.Today;
        if (people.Count > 0)
        {
            var delegates = await db.ApprovalDelegations.AsNoTracking()
                .Where(d => d.CompanyId == company && d.IsActive && people.Contains(d.DelegatorUserId)
                            && d.ValidFrom <= today && today <= d.ValidTo
                            && (d.DocumentType == null || d.DocumentType == rule.DocumentType))
                .Select(d => d.DelegateUserId).ToListAsync(ct);
            people.AddRange(delegates);
        }
        return new StepTurn(s.Number, s.Of, next.Label, people.Where(u => u != s.Doc.CreatedBy && u != s.Doc.SubmittedBy && s.Done.All(r => r.DecidedBy != u)).ToHashSet(),
            s.Final ? [rule.View, rule.Approve] : [rule.View], s.Final);
    }
}
