using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Workflows;
using Rajex.Infrastructure.Persistence;
using WorkflowDecision = Rajex.Domain.Workflows.ApprovalDecision;

namespace Rajex.Infrastructure.Services;

public record WorkflowStepInput([Range(1, 20)] int StepOrder, Guid RoleId, [Required, MaxLength(100)] string Label);
public record ApprovalWorkflowInput([Required, MaxLength(40)] string DocumentType, [Required, MaxLength(120)] string Name,
    [Range(0, 999999999999)] decimal MinAmount, decimal? MaxAmount, bool IsActive,
    [Required, MinLength(1), MaxLength(10)] List<WorkflowStepInput> Steps);

public record WorkflowStepView(Guid Id, int StepOrder, Guid RoleId, string RoleName, string Label);
public record ApprovalWorkflowView(Guid Id, string DocumentType, string Name, decimal MinAmount, decimal? MaxAmount, bool IsActive, IReadOnlyList<WorkflowStepView> Steps);

public record DocumentStepStatus(int StepOrder, Guid RoleId, string RoleName, string Label, string Status, Guid? DecidedBy, string? DecidedByName, DateTimeOffset? DecidedAt, string? Comment);
public record DocumentWorkflowStatus(Guid? WorkflowId, string? WorkflowName, bool AllStepsApproved, int? NextPendingStepOrder, IReadOnlyList<DocumentStepStatus> Steps);
public record RecordWorkflowDecisionInput(decimal DocumentAmount, WorkflowDecision Decision, [MaxLength(500)] string? Comment);

/// <summary>
/// SAP-style multi-level release strategy / approval workflows by document type and amount band,
/// backed by an append-only PostgreSQL-guarded decision log.
/// </summary>
public class WorkflowService(RajexDbContext db, AuditWriter audit)
{
    public static readonly HashSet<string> SupportedDocuments = new(StringComparer.Ordinal)
    {
        "Journal", "PurchaseOrder", "SupplierInvoice", "SalesOrder", "ProductionOrder"
    };

    public async Task<List<ApprovalWorkflowView>> ListAsync(Actor actor, string? documentType, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var q = db.ApprovalWorkflows.AsNoTracking().Include(w => w.Steps).Where(w => w.CompanyId == actor.CompanyId);
        if (!string.IsNullOrWhiteSpace(documentType)) q = q.Where(w => w.DocumentType == documentType);
        var list = await q.OrderBy(w => w.DocumentType).ThenBy(w => w.MinAmount).ToListAsync(ct);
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

        var roleIds = input.Steps.Select(s => s.RoleId).Distinct().ToList();
        var validRoles = await db.Roles.CountAsync(r => r.CompanyId == actor.CompanyId && roleIds.Contains(r.Id), ct);
        if (validRoles != roleIds.Count) throw new BusinessRuleException("workflow.role", "One or more selected roles were not found.");
        if (input.Steps.Select(s => s.StepOrder).Distinct().Count() != input.Steps.Count)
            throw new BusinessRuleException("workflow.order", "Each step must have a unique step order.");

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
        foreach (var s in input.Steps.OrderBy(x => x.StepOrder))
            wf.Steps.Add(new ApprovalWorkflowStep { WorkflowId = wf.Id, StepOrder = s.StepOrder, RoleId = s.RoleId, Label = s.Label.Trim() });

        audit.Add(actor.CompanyId, id is null ? "workflow.created" : "workflow.updated", nameof(ApprovalWorkflow), wf.Id, new { wf.DocumentType, wf.Name, steps = wf.Steps.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor.CompanyId, [wf], ct))[0];
    }

    public async Task<DocumentWorkflowStatus> StatusAsync(Actor actor, string entityType, Guid entityId, decimal amount, CancellationToken ct = default)
    {
        var wf = await MatchWorkflowAsync(actor.CompanyId, entityType, amount, ct);
        if (wf is null) return new(null, null, true, null, []);

        var records = await db.DocumentApprovalRecords.AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId && r.EntityType == entityType && r.EntityId == entityId && r.WorkflowId == wf.Id)
            .OrderBy(r => r.DecidedAt).ToListAsync(ct);
        // Latest cycle starts after the last rejection (if any).
        var lastRej = records.FindLastIndex(r => r.Decision == WorkflowDecision.Rejected);
        var activeRecords = lastRej >= 0 ? records.Skip(lastRej + 1).ToList() : records;
        var byStep = activeRecords.GroupBy(r => r.StepOrder).ToDictionary(g => g.Key, g => g.Last());

        var roleIds = wf.Steps.Select(s => s.RoleId).Distinct().ToList();
        var roles = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var userIds = activeRecords.Select(r => r.DecidedBy).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var steps = new List<DocumentStepStatus>();
        int? nextPending = null;
        foreach (var s in wf.Steps.OrderBy(x => x.StepOrder))
        {
            if (byStep.TryGetValue(s.StepOrder, out var rec))
            {
                steps.Add(new(s.StepOrder, s.RoleId, roles.GetValueOrDefault(s.RoleId, ""), s.Label, rec.Decision.ToString(),
                    rec.DecidedBy, users.GetValueOrDefault(rec.DecidedBy), rec.DecidedAt, rec.Comment));
            }
            else
            {
                nextPending ??= s.StepOrder;
                steps.Add(new(s.StepOrder, s.RoleId, roles.GetValueOrDefault(s.RoleId, ""), s.Label, "Pending", null, null, null, null));
            }
        }
        return new(wf.Id, wf.Name, nextPending is null, nextPending, steps);
    }

    public async Task<DocumentWorkflowStatus> RecordDecisionAsync(Actor actor, string entityType, Guid entityId, RecordWorkflowDecisionInput input, CancellationToken ct = default)
    {
        var wf = await MatchWorkflowAsync(actor.CompanyId, entityType, input.DocumentAmount, ct)
            ?? throw new BusinessRuleException("workflow.none", $"No active approval workflow applies to {entityType} for amount {input.DocumentAmount:0.00}.");

        var status = await StatusAsync(actor, entityType, entityId, input.DocumentAmount, ct);
        if (status.NextPendingStepOrder is not { } nextOrder)
            throw new BusinessRuleException("workflow.completed", "All approval steps are already completed for this document.");

        var step = wf.Steps.First(s => s.StepOrder == nextOrder);
        // Check that actor holds the required role in this company (or is an Administrator with roles.manage).
        var holdsRole = await db.UserCompanyRoles.AnyAsync(u => u.CompanyId == actor.CompanyId && u.UserId == actor.UserId && u.RoleId == step.RoleId, ct);
        if (!holdsRole && !actor.Has(Permissions.RolesManage))
            throw new ForbiddenException($"Step {step.StepOrder} ({step.Label}) requires a user assigned to the configured approval role.");

        if (input.Decision == WorkflowDecision.Rejected && string.IsNullOrWhiteSpace(input.Comment))
            throw new BusinessRuleException("workflow.reason_required", "A comment is required when rejecting an approval step.");

        var rec = new DocumentApprovalRecord
        {
            CompanyId = actor.CompanyId, EntityType = entityType, EntityId = entityId, WorkflowId = wf.Id,
            StepOrder = step.StepOrder, RoleId = step.RoleId, DecidedBy = actor.UserId,
            DecidedAt = DateTimeOffset.UtcNow, Decision = input.Decision,
            Comment = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim()
        };
        db.DocumentApprovalRecords.Add(rec);
        audit.Add(actor.CompanyId, $"workflow.step_{input.Decision.ToString().ToLowerInvariant()}", entityType, entityId,
            new { workflow = wf.Name, step.StepOrder, step.Label, input.Comment });
        await db.SaveChangesAsync(ct);
        return await StatusAsync(actor, entityType, entityId, input.DocumentAmount, ct);
    }

    private async Task<ApprovalWorkflow?> MatchWorkflowAsync(Guid companyId, string documentType, decimal amount, CancellationToken ct) =>
        await db.ApprovalWorkflows.AsNoTracking().Include(w => w.Steps)
            .Where(w => w.CompanyId == companyId && w.DocumentType == documentType && w.IsActive
                && w.MinAmount <= amount && (w.MaxAmount == null || w.MaxAmount >= amount))
            .OrderByDescending(w => w.MinAmount)
            .FirstOrDefaultAsync(ct);

    private async Task<List<ApprovalWorkflowView>> ViewsAsync(Guid companyId, IReadOnlyList<ApprovalWorkflow> list, CancellationToken ct)
    {
        var roleIds = list.SelectMany(w => w.Steps).Select(s => s.RoleId).Distinct().ToList();
        var roles = await db.Roles.AsNoTracking().Where(r => r.CompanyId == companyId && roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        return list.Select(w => new ApprovalWorkflowView(w.Id, w.DocumentType, w.Name, w.MinAmount, w.MaxAmount, w.IsActive,
            w.Steps.OrderBy(s => s.StepOrder).Select(s => new WorkflowStepView(s.Id, s.StepOrder, s.RoleId, roles.GetValueOrDefault(s.RoleId, ""), s.Label)).ToList())).ToList();
    }
}
