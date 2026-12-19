using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record BranchInput(string Code, string Name, string? Gstin, string? StateCode, string? Address, bool IsActive = true);
public record DepartmentInput(string Code, string Name, bool IsActive = true);
public record CostCentreInput(string Code, string Name, bool IsProfitCentre, bool IsActive = true, Guid? ProfitCentreId = null);
public record AccountInput(string Code, string Name, AccountType Type, AccountSubtype Subtype, Guid? ParentId, bool IsGroup, string? Description, bool IsActive = true,
    CashFlowCategory? CashFlowCategory = null);

/// <summary>Branches, departments, cost centres and the chart of accounts.</summary>
public class MasterDataService(RajexDbContext db, AuditWriter audit)
{
    // ---------- Branches ----------
    public async Task<List<Branch>> BranchesAsync(Actor actor, CancellationToken ct = default)
    {
        var all = await db.Branches.Where(b => b.CompanyId == actor.CompanyId).OrderBy(b => b.Code).AsNoTracking().ToListAsync(ct);
        return all.Where(b => actor.CanAccessBranch(b.Id)).ToList();
    }

    public async Task<Branch> SaveBranchAsync(Actor actor, Guid? id, BranchInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Branches.AnyAsync(b => b.CompanyId == actor.CompanyId && b.Code == code && b.Id != id, ct))
            throw new ConflictException("branch.duplicate_code", $"Branch code '{code}' is already used.");
        Branch b;
        if (id is null) { b = new Branch { CompanyId = actor.CompanyId }; db.Branches.Add(b); }
        else
        {
            b = await db.Branches.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Branch not found.");
            if (b.IsHeadOffice && !input.IsActive) throw new BusinessRuleException("branch.head_office", "The head office cannot be deactivated.");
            if (b.Code != code && await db.Journals.AnyAsync(j => j.BranchId == b.Id && j.Number != null, ct))
                throw new BusinessRuleException("branch.code_in_use", "Branch code cannot change after documents have been numbered with it.");
        }
        b.Code = code; b.Name = input.Name.Trim(); b.Gstin = input.Gstin?.ToUpperInvariant(); b.StateCode = input.StateCode; b.Address = input.Address; b.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "branch.created" : "branch.updated", nameof(Branch), b.Id, input);
        await db.SaveChangesAsync(ct);
        return b;
    }

    // ---------- Departments ----------
    public Task<List<Department>> DepartmentsAsync(Guid companyId, CancellationToken ct = default) =>
        db.Departments.Where(d => d.CompanyId == companyId).OrderBy(d => d.Code).AsNoTracking().ToListAsync(ct);

    public async Task<Department> SaveDepartmentAsync(Actor actor, Guid? id, DepartmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.Departments.AnyAsync(d => d.CompanyId == actor.CompanyId && d.Code == code && d.Id != id, ct))
            throw new ConflictException("department.duplicate_code", $"Department code '{code}' is already used.");
        Department d;
        if (id is null) { d = new Department { CompanyId = actor.CompanyId }; db.Departments.Add(d); }
        else d = await db.Departments.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Department not found.");
        d.Code = code; d.Name = input.Name.Trim(); d.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "department.created" : "department.updated", nameof(Department), d.Id, input);
        await db.SaveChangesAsync(ct);
        return d;
    }

    // ---------- Cost centres ----------
    public Task<List<CostCentre>> CostCentresAsync(Guid companyId, CancellationToken ct = default) =>
        db.CostCentres.Where(c => c.CompanyId == companyId).OrderBy(c => c.Code).AsNoTracking().ToListAsync(ct);

    public async Task<CostCentre> SaveCostCentreAsync(Actor actor, Guid? id, CostCentreInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (await db.CostCentres.AnyAsync(c => c.CompanyId == actor.CompanyId && c.Code == code && c.Id != id, ct))
            throw new ConflictException("costcentre.duplicate_code", $"Cost centre code '{code}' is already used.");
        if (input.ProfitCentreId is { } pcId && !await db.ProfitCentres.AnyAsync(p => p.Id == pcId && p.CompanyId == actor.CompanyId && p.IsActive, ct))
            throw new BusinessRuleException("costcentre.profit_centre", "The profit centre was not found or is inactive.");
        CostCentre c;
        if (id is null) { c = new CostCentre { CompanyId = actor.CompanyId }; db.CostCentres.Add(c); }
        else c = await db.CostCentres.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Cost centre not found.");
        c.Code = code; c.Name = input.Name.Trim(); c.IsProfitCentre = input.IsProfitCentre; c.IsActive = input.IsActive; c.ProfitCentreId = input.ProfitCentreId;
        audit.Add(actor.CompanyId, id is null ? "costcentre.created" : "costcentre.updated", nameof(CostCentre), c.Id, input);
        await db.SaveChangesAsync(ct);
        return c;
    }

    // ---------- Chart of accounts ----------
    public Task<List<Account>> AccountsAsync(Guid companyId, CancellationToken ct = default) =>
        db.Accounts.Where(a => a.CompanyId == companyId).OrderBy(a => a.Code).AsNoTracking().ToListAsync(ct);

    public async Task<Account> SaveAccountAsync(Actor actor, Guid? id, AccountInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsManage);
        var code = input.Code.Trim();
        if (await db.Accounts.AnyAsync(a => a.CompanyId == actor.CompanyId && a.Code == code && a.Id != id, ct))
            throw new ConflictException("account.duplicate_code", $"Account code '{code}' is already used.");

        if (input.ParentId is { } pid)
        {
            var parent = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == pid && a.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("account.parent_missing", "Parent account not found.");
            if (!parent.IsGroup) throw new BusinessRuleException("account.parent_not_group", "The parent must be a group account.");
            if (parent.Type != input.Type) throw new BusinessRuleException("account.parent_type", "An account must have the same type as its parent group.");
            if (id is not null && await IsDescendantOrSelfAsync(actor.CompanyId, pid, id.Value, ct))
                throw new BusinessRuleException("account.cycle", "An account cannot be placed under itself or one of its children.");
        }

        if (input.CashFlowCategory is not null && (input.Type is AccountType.Income or AccountType.Expense || input.IsGroup
                                                   || input.Subtype is AccountSubtype.Cash or AccountSubtype.Bank))
            throw new BusinessRuleException("account.cash_flow", "A cash-flow section applies only to balance-sheet ledgers other than cash and bank.");

        Account a;
        if (id is null) { a = new Account { CompanyId = actor.CompanyId }; db.Accounts.Add(a); }
        else
        {
            a = await db.Accounts.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Account not found.");
            var used = await db.JournalLines.AnyAsync(l => l.AccountId == a.Id, ct);
            if (used && a.Type != input.Type) throw new BusinessRuleException("account.type_locked", "The account type cannot change after entries have been made to it.");
            if (used && input.IsGroup) throw new BusinessRuleException("account.group_locked", "An account with entries cannot become a group.");
            if (a.IsGroup && !input.IsGroup && await db.Accounts.AnyAsync(x => x.ParentId == a.Id, ct))
                throw new BusinessRuleException("account.has_children", "A group with child accounts cannot become a ledger.");
        }
        var before = id is null ? null : new { a.Code, a.Name, a.Type, a.IsActive };
        a.Code = code; a.Name = input.Name.Trim(); a.Type = input.Type; a.Subtype = input.Subtype; a.ParentId = input.ParentId;
        a.IsGroup = input.IsGroup; a.Description = input.Description; a.IsActive = input.IsActive; a.CashFlowCategory = input.CashFlowCategory;
        audit.Add(actor.CompanyId, id is null ? "account.created" : "account.updated", nameof(Account), a.Id, new { before, after = input });
        await db.SaveChangesAsync(ct);
        return a;
    }

    private async Task<bool> IsDescendantOrSelfAsync(Guid companyId, Guid candidate, Guid ancestor, CancellationToken ct)
    {
        var parents = await db.Accounts.Where(a => a.CompanyId == companyId).Select(a => new { a.Id, a.ParentId }).ToDictionaryAsync(a => a.Id, a => a.ParentId, ct);
        Guid? cur = candidate;
        for (var guard = 0; cur is not null && guard < 1000; guard++)
        {
            if (cur == ancestor) return true;
            cur = parents.GetValueOrDefault(cur.Value);
        }
        return false;
    }
}
