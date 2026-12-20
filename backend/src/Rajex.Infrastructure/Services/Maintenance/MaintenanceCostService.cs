using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Maintenance;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Maintenance;

public record MaintenanceCostRow(Guid WorkOrderId, string? Number, Guid BranchId, string EquipmentCode, string EquipmentName, MaintenanceType Type, DateOnly? CompletedDate,
    decimal OutsideCost, decimal LabourHours, decimal SparesCost, Guid? CostJournalId, string? JournalNumber, JournalStatus? JournalStatus, decimal? JournalAmount, bool Open);
public record MaintenanceCostList(DateOnly From, DateOnly To, IReadOnlyList<MaintenanceCostRow> Rows, decimal OutsideCost, decimal LabourHours, decimal SparesCost);

/// <param name="IncludeOutsideCost">Book the parts / services cost noted on the work order. Leave off when that cost is already booked through a supplier invoice.</param>
/// <param name="LabourRate">Internal labour rate per hour; hours × rate are absorbed to the labour credit account. Zero or empty to leave labour out.</param>
public record MaintenanceCostJournalInput(DateOnly JournalDate, Guid ExpenseAccountId, Guid? CostCentreId, bool IncludeOutsideCost, Guid? OutsideCreditAccountId,
    [Range(0, 999999999)] decimal? LabourRate, Guid? LabourCreditAccountId);

/// <summary>
/// Carries a completed work order's cost to the ledger. Spares already post through their stock issues, so only the outside parts / services
/// cost noted on the order and internal labour (hours × rate) are booked. The service raises a draft manual journal linked to the order; it is
/// submitted, approved and posted through the normal journal workflow, so a person approves every posting.
/// </summary>
public class MaintenanceCostService(RajexDbContext db, JournalService journals, AuditWriter audit)
{
    public const int MaxRows = 2000;
    private static readonly AccountSubtype[] SubledgerControls = [AccountSubtype.Payable, AccountSubtype.Receivable, AccountSubtype.Bank, AccountSubtype.Cash];

    public async Task<MaintenanceCostList> ListAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, bool openOnly, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a period of up to a year.");
        if (branchId is { } b && !actor.CanAccessBranch(b)) throw new ForbiddenException("You do not have access to this branch.");
        var q = db.MaintenanceWorkOrders.AsNoTracking()
            .Where(w => w.CompanyId == actor.CompanyId && w.Status == MaintenanceStatus.Completed && w.CompletedDate >= from && w.CompletedDate <= to);
        if (branchId is { } br) q = q.Where(w => w.BranchId == br);
        else if (actor.BranchScope is { } scope) q = q.Where(w => scope.Contains(w.BranchId));
        var wos = await q.OrderBy(w => w.CompletedDate).ThenBy(w => w.Number).Take(MaxRows).ToListAsync(ct);
        var ids = wos.Select(w => w.Id).ToList();
        var eqIds = wos.Select(w => w.EquipmentId).Distinct().ToList();
        var eqs = await db.Equipment.AsNoTracking().Where(e => eqIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var spares = await db.StockAdjustments.AsNoTracking()
            .Where(a => a.MaintenanceWorkOrderId != null && ids.Contains(a.MaintenanceWorkOrderId!.Value) && a.Status == StockAdjustmentStatus.Posted)
            .GroupBy(a => a.MaintenanceWorkOrderId!.Value).Select(g => new { g.Key, Cost = -g.Sum(a => a.TotalValue) }).ToDictionaryAsync(x => x.Key, x => x.Cost, ct);
        var jIds = wos.Where(w => w.CostJournalId != null).Select(w => w.CostJournalId!.Value).ToList();
        var js = await db.Journals.AsNoTracking().Where(j => jIds.Contains(j.Id)).ToDictionaryAsync(j => j.Id, ct);
        var rows = wos.Select(w =>
        {
            var j = w.CostJournalId is { } jid ? js.GetValueOrDefault(jid) : null;
            var open = (w.PartsCost > 0 || w.LabourHours > 0) && (j is null || j.Status is JournalStatus.Cancelled or JournalStatus.Reversed);
            return new MaintenanceCostRow(w.Id, w.Number, w.BranchId, eqs[w.EquipmentId].Code, eqs[w.EquipmentId].Name, w.Type, w.CompletedDate, w.PartsCost, w.LabourHours,
                spares.GetValueOrDefault(w.Id), j?.Id, j?.Number, j?.Status, j?.TotalDebit, open);
        }).Where(r => !openOnly || r.Open).ToList();
        return new MaintenanceCostList(from, to, rows, rows.Sum(r => r.OutsideCost), rows.Sum(r => r.LabourHours), rows.Sum(r => r.SparesCost));
    }

    public async Task<JournalCreateResult> RaiseJournalAsync(Actor actor, Guid workOrderId, MaintenanceCostJournalInput input, string? idempotencyKey, CancellationToken ct = default)
    {
        actor.Require(Permissions.JournalCreate);
        if (idempotencyKey is not null)
        {
            var replay = await db.Journals.AsNoTracking().Include(j => j.Lines).FirstOrDefaultAsync(j => j.CompanyId == actor.CompanyId && j.IdempotencyKey == idempotencyKey, ct);
            if (replay is not null) return new JournalCreateResult(replay, true);
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM maintenance_work_orders WHERE id = {workOrderId} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var wo = await db.MaintenanceWorkOrders.FirstOrDefaultAsync(w => w.Id == workOrderId && w.CompanyId == actor.CompanyId, ct);
        if (wo is null || !actor.CanAccessBranch(wo.BranchId)) throw new NotFoundException("Work order not found.");
        if (wo.Status != MaintenanceStatus.Completed) throw new BusinessRuleException("maintenance_cost.state", "Cost is booked once the work order is completed.");
        if (wo.CostJournalId is { } existing)
        {
            var status = await db.Journals.Where(j => j.Id == existing).Select(j => j.Status).FirstAsync(ct);
            if (status is not (JournalStatus.Cancelled or JournalStatus.Reversed))
                throw new BusinessRuleException("maintenance_cost.exists", $"This work order already has a cost journal ({status}); cancel or reverse it before raising another.");
        }
        if (input.JournalDate < wo.CompletedDate) throw new BusinessRuleException("maintenance_cost.date", "The journal date is before the work order was completed.");

        var outside = input.IncludeOutsideCost ? wo.PartsCost : 0m;
        var rate = input.LabourRate ?? 0m;
        if (rate < 0 || decimal.Round(rate, 2) != rate) throw new BusinessRuleException("maintenance_cost.rate", "The labour rate must be zero or more with at most 2 decimals.");
        var labour = Math.Round(wo.LabourHours * rate, 2, MidpointRounding.AwayFromZero);
        if (outside + labour <= 0) throw new BusinessRuleException("maintenance_cost.nothing", "There is no outside cost or labour to book on this work order.");

        var accIds = new[] { input.ExpenseAccountId, input.OutsideCreditAccountId, input.LabourCreditAccountId }.Where(x => x is not null).Select(x => x!.Value).ToList();
        var accs = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        if (!accs.TryGetValue(input.ExpenseAccountId, out var expense) || expense.Type != AccountType.Expense)
            throw new BusinessRuleException("maintenance_cost.expense_account", "Choose an expense account for the maintenance cost.");
        Account Credit(Guid? id, string what)
        {
            if (id is not { } cid || !accs.TryGetValue(cid, out var a)) throw new BusinessRuleException("maintenance_cost.credit_account", $"Choose the account to credit for {what}.");
            if (a.Id == expense.Id) throw new BusinessRuleException("maintenance_cost.credit_account", $"The {what} credit account must differ from the expense account.");
            if (SubledgerControls.Contains(a.Subtype) || a.Type == AccountType.Expense)
                throw new BusinessRuleException("maintenance_cost.credit_account",
                    $"{a.Code} {a.Name} cannot take the {what} credit here: supplier, customer, bank and cash entries go through their own documents; use an accrual or absorption account.");
            return a;
        }

        var lines = new List<JournalLineInput>();
        var equipment = await db.Equipment.AsNoTracking().Where(e => e.Id == wo.EquipmentId).Select(e => e.Code).FirstAsync(ct);
        if (outside > 0)
        {
            var cr = Credit(input.OutsideCreditAccountId, "outside parts and services");
            lines.Add(new JournalLineInput(expense.Id, outside, 0, $"{wo.Number} {equipment}: outside parts and services", input.CostCentreId));
            lines.Add(new JournalLineInput(cr.Id, 0, outside, $"{wo.Number}: outside parts and services"));
        }
        if (labour > 0)
        {
            var cr = Credit(input.LabourCreditAccountId, "labour");
            lines.Add(new JournalLineInput(expense.Id, labour, 0, $"{wo.Number} {equipment}: labour {wo.LabourHours:0.##} h × {rate:0.00}", input.CostCentreId));
            lines.Add(new JournalLineInput(cr.Id, 0, labour, $"{wo.Number}: labour absorbed"));
        }

        var result = await journals.CreateDraftAsync(actor, new JournalInput(wo.BranchId, input.JournalDate, $"Maintenance cost of work order {wo.Number} ({equipment})",
            wo.Number, JournalType.Manual, lines), idempotencyKey, ct);
        if (result.Replayed) return result;
        wo.CostJournalId = result.Journal.Id;
        wo.UpdatedAt = DateTimeOffset.UtcNow; wo.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "maintenance_cost.journal_raised", nameof(MaintenanceWorkOrder), wo.Id,
            new { wo.Number, journalId = result.Journal.Id, outside, labour, labourRate = rate });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
