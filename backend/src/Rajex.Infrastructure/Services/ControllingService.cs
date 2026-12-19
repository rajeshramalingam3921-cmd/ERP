using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record ProfitCentreInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name,
    [MaxLength(200)] string? ResponsiblePerson, [MaxLength(1000)] string? Description, bool IsActive = true);
public record ProfitCentreView(Guid Id, string Code, string Name, string? ResponsiblePerson, string? Description, bool IsActive, int CostCentreCount);

public record InternalOrderInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name,
    InternalOrderType OrderType, Guid? CostCentreId, decimal Budget, DateOnly? StartDate, DateOnly? EndDate, [MaxLength(1000)] string? Description);
public record InternalOrderView(Guid Id, string Code, string Name, InternalOrderType OrderType, Guid? CostCentreId, string? CostCentreCode,
    decimal Budget, DateOnly? StartDate, DateOnly? EndDate, InternalOrderStatus Status, string? Description,
    decimal ActualCost, decimal ActualRevenue, decimal NetCost, decimal Remaining, decimal? UtilisationPercent, DateTimeOffset CreatedAt,
    DateTimeOffset? ReleasedAt, DateTimeOffset? ClosedAt);
public record InternalOrderPosting(Guid JournalId, string? JournalNumber, DateOnly JournalDate, string AccountCode, string AccountName, decimal Debit, decimal Credit, string? Description);
public record InternalOrderDetail(InternalOrderView Order, IReadOnlyList<InternalOrderPosting> Postings);

public record ProfitCentreAccountLine(string AccountCode, string AccountName, AccountType Type, decimal Amount);
public record ProfitCentreSummary(Guid? ProfitCentreId, string Code, string Name, decimal Income, decimal Expense, decimal NetProfit, decimal? MarginPercent,
    IReadOnlyList<string> CostCentres, IReadOnlyList<ProfitCentreAccountLine> Lines);
public record ProfitCentreReport(DateOnly From, DateOnly To, Guid? BranchId, decimal TotalIncome, decimal TotalExpense, decimal NetProfit,
    IReadOnlyList<ProfitCentreSummary> ProfitCentres, string Method);

/// <summary>
/// Enterprise controlling: profit centres (derived from the cost centre on each posting) and internal orders (cost collectors with a budget).
/// Every figure is read from posted journals, so it reconciles to the profit and loss statement.
/// </summary>
public class ControllingService(RajexDbContext db, AuditWriter audit)
{
    public const string ProfitCentreMethod =
        "Each posted income or expense line is assigned to the profit centre of its cost centre, using the cost centre's current assignment. " +
        "Lines with no cost centre, or a cost centre without a profit centre, are shown as Unassigned so the totals still agree with the profit and loss statement.";

    // ---------------------------------------------------------------- profit centres

    public async Task<List<ProfitCentreView>> ProfitCentresAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsView);
        var counts = await db.CostCentres.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.ProfitCentreId != null)
            .GroupBy(c => c.ProfitCentreId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return (await db.ProfitCentres.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId).OrderBy(p => p.Code).ToListAsync(ct))
            .Select(p => new ProfitCentreView(p.Id, p.Code, p.Name, p.ResponsiblePerson, p.Description, p.IsActive, counts.GetValueOrDefault(p.Id))).ToList();
    }

    public async Task<ProfitCentreView> SaveProfitCentreAsync(Actor actor, Guid? id, ProfitCentreInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("profit_centre.name", "Name is required.");
        if (await db.ProfitCentres.AnyAsync(p => p.CompanyId == actor.CompanyId && p.Code == code && p.Id != id, ct))
            throw new ConflictException("profit_centre.duplicate_code", $"Profit centre code '{code}' is already used.");
        ProfitCentre p;
        if (id is null) { p = new ProfitCentre { CompanyId = actor.CompanyId }; db.ProfitCentres.Add(p); }
        else p = await db.ProfitCentres.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Profit centre not found.");
        if (!input.IsActive && p.IsActive && id is not null && await db.CostCentres.AnyAsync(c => c.ProfitCentreId == p.Id && c.IsActive, ct))
            throw new BusinessRuleException("profit_centre.in_use", "Active cost centres report to this profit centre; reassign them before deactivating it.");
        p.Code = code; p.Name = input.Name.Trim(); p.IsActive = input.IsActive;
        p.ResponsiblePerson = Clean(input.ResponsiblePerson, 200); p.Description = Clean(input.Description, 1000);
        audit.Add(actor.CompanyId, id is null ? "profit_centre.created" : "profit_centre.updated", nameof(ProfitCentre), p.Id, new { p.Code, p.Name, p.IsActive });
        await db.SaveChangesAsync(ct);
        return (await ProfitCentresAsync(actor, ct)).First(x => x.Id == p.Id);
    }

    public async Task<ProfitCentreReport> ProfitCentrePnlAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (branchId is { } bid) actor.RequireBranch(bid);
        var pcs = await db.ProfitCentres.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId).ToDictionaryAsync(p => p.Id, ct);
        var ccs = await db.CostCentres.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).ToDictionaryAsync(c => c.Id, ct);

        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                where j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status)
                      && j.SourceType != "YearEndClosing" && j.JournalDate >= @from && j.JournalDate <= to
                      && (a.Type == AccountType.Income || a.Type == AccountType.Expense)
                select new { j.BranchId, l.CostCentreId, a.Code, a.Name, a.Type, l.Debit, l.Credit };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (branchId is { } b) q = q.Where(x => x.BranchId == b);
        var rows = await q.GroupBy(x => new { x.CostCentreId, x.Code, x.Name, x.Type })
            .Select(g => new { g.Key.CostCentreId, g.Key.Code, g.Key.Name, g.Key.Type, Dr = g.Sum(x => x.Debit), Cr = g.Sum(x => x.Credit) }).ToListAsync(ct);

        Guid? PcOf(Guid? ccId) => ccId is { } c && ccs.TryGetValue(c, out var cc) ? cc.ProfitCentreId : null;
        var list = new List<ProfitCentreSummary>();
        foreach (var g in rows.GroupBy(r => PcOf(r.CostCentreId)))
        {
            decimal inc = 0, exp = 0;
            var lines = g.GroupBy(r => new { r.Code, r.Name, r.Type }).Select(a =>
            {
                var amt = a.Key.Type == AccountType.Income ? a.Sum(x => x.Cr - x.Dr) : a.Sum(x => x.Dr - x.Cr);
                return new ProfitCentreAccountLine(a.Key.Code, a.Key.Name, a.Key.Type, amt);
            }).Where(x => x.Amount != 0).OrderBy(x => x.Type).ThenBy(x => x.AccountCode).ToList();
            if (lines.Count == 0) continue;
            foreach (var l in lines) { if (l.Type == AccountType.Income) inc += l.Amount; else exp += l.Amount; }
            var pc = g.Key is { } id ? pcs[id] : null;
            var centres = ccs.Values.Where(c => g.Key is not null && c.ProfitCentreId == g.Key).OrderBy(c => c.Code).Select(c => c.Code).ToList();
            list.Add(new(g.Key, pc?.Code ?? "UNASSIGNED", pc?.Name ?? "Unassigned", inc, exp, inc - exp, inc > 0 ? Math.Round((inc - exp) / inc * 100m, 2) : null, centres, lines));
        }
        list = list.OrderBy(x => x.ProfitCentreId is null ? 1 : 0).ThenBy(x => x.Code).ToList();
        var ti = list.Sum(x => x.Income); var te = list.Sum(x => x.Expense);
        return new(from, to, branchId, ti, te, ti - te, list, ProfitCentreMethod);
    }

    // ---------------------------------------------------------------- internal orders

    public async Task<List<InternalOrderView>> InternalOrdersAsync(Actor actor, InternalOrderStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsView);
        var q = db.InternalOrders.AsNoTracking().Where(o => o.CompanyId == actor.CompanyId);
        if (status is { } s) q = q.Where(o => o.Status == s);
        return await ViewsAsync(actor, await q.OrderBy(o => o.Code).ToListAsync(ct), ct);
    }

    public async Task<InternalOrderDetail> InternalOrderAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsView);
        var o = await db.InternalOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Internal order not found.");
        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                where l.InternalOrderId == id && j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status)
                orderby j.JournalDate, j.Number, l.LineNo
                select new { j.Id, j.Number, j.JournalDate, j.BranchId, a.Code, a.Name, l.Debit, l.Credit, l.Description };
        var rows = await q.ToListAsync(ct);
        if (actor.BranchScope is { } scope) rows = rows.Where(r => scope.Contains(r.BranchId)).ToList();
        return new((await ViewsAsync(actor, [o], ct))[0], rows.Select(r => new InternalOrderPosting(r.Id, r.Number, r.JournalDate, r.Code, r.Name, r.Debit, r.Credit, r.Description)).ToList());
    }

    public async Task<InternalOrderView> CreateInternalOrderAsync(Actor actor, InternalOrderInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsManage);
        var o = new InternalOrder { CompanyId = actor.CompanyId, Status = InternalOrderStatus.Created };
        await ApplyAsync(actor, o, input, ct);
        db.InternalOrders.Add(o);
        audit.Add(actor.CompanyId, "internal_order.created", nameof(InternalOrder), o.Id, new { o.Code, o.Budget });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync(actor, [o], ct))[0];
    }

    public async Task<InternalOrderView> UpdateInternalOrderAsync(Actor actor, Guid id, InternalOrderInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsManage);
        var o = await FindAsync(actor, id, ct);
        if (o.Status == InternalOrderStatus.Closed) throw new BusinessRuleException("internal_order.closed", "A closed internal order cannot be changed.");
        if (o.Code != input.Code.Trim().ToUpperInvariant() && await db.JournalLines.AnyAsync(l => l.InternalOrderId == id, ct))
            throw new BusinessRuleException("internal_order.code_locked", "The code cannot change once journals reference the order.");
        await ApplyAsync(actor, o, input, ct);
        audit.Add(actor.CompanyId, "internal_order.updated", nameof(InternalOrder), o.Id, new { o.Code, o.Budget });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync(actor, [o], ct))[0];
    }

    /// <summary>Status changes: Created → Released → Technically complete → Closed. Completing can be undone (back to Released); closing cannot.</summary>
    public async Task<InternalOrderView> ChangeStatusAsync(Actor actor, Guid id, InternalOrderStatus target, CancellationToken ct = default)
    {
        actor.Require(Permissions.AccountsManage);
        var o = await FindAsync(actor, id, ct);
        var ok = (o.Status, target) switch
        {
            (InternalOrderStatus.Created, InternalOrderStatus.Released) => true,
            (InternalOrderStatus.Released, InternalOrderStatus.TechnicallyComplete) => true,
            (InternalOrderStatus.TechnicallyComplete, InternalOrderStatus.Released) => true,
            (InternalOrderStatus.TechnicallyComplete, InternalOrderStatus.Closed) => true,
            _ => false,
        };
        if (!ok) throw new BusinessRuleException("internal_order.status", $"An order that is {o.Status} cannot move to {target}.");
        if (target == InternalOrderStatus.Closed && await (from l in db.JournalLines join j in db.Journals on l.JournalId equals j.Id
                where l.InternalOrderId == id && (j.Status == JournalStatus.Draft || j.Status == JournalStatus.PendingApproval) select l.Id).AnyAsync(ct))
            throw new BusinessRuleException("internal_order.pending_journals", "Draft or pending journals still reference this order; post or delete them first.");
        o.Status = target;
        if (target == InternalOrderStatus.Released && o.ReleasedAt is null) { o.ReleasedAt = DateTimeOffset.UtcNow; o.ReleasedBy = actor.UserId; }
        if (target == InternalOrderStatus.Closed) { o.ClosedAt = DateTimeOffset.UtcNow; o.ClosedBy = actor.UserId; }
        audit.Add(actor.CompanyId, $"internal_order.{target.ToString().ToLowerInvariant()}", nameof(InternalOrder), o.Id, new { o.Code });
        await db.SaveChangesAsync(ct);
        return (await ViewsAsync(actor, [o], ct))[0];
    }

    private async Task<InternalOrder> FindAsync(Actor actor, Guid id, CancellationToken ct) =>
        await db.InternalOrders.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Internal order not found.");

    private async Task ApplyAsync(Actor actor, InternalOrder o, InternalOrderInput input, CancellationToken ct)
    {
        var code = input.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("internal_order.name", "Name is required.");
        if (input.Budget < 0 || decimal.Round(input.Budget, 2) != input.Budget || input.Budget > 9_999_999_999_999.99m)
            throw new BusinessRuleException("internal_order.budget", "Budget must be zero or positive with at most 2 decimals.");
        if (input.StartDate is { } s && input.EndDate is { } e && e < s) throw new BusinessRuleException("internal_order.dates", "End date is before the start date.");
        if (await db.InternalOrders.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Code == code && x.Id != o.Id, ct))
            throw new ConflictException("internal_order.duplicate_code", $"Internal order code '{code}' is already used.");
        if (input.CostCentreId is { } cc && !await db.CostCentres.AnyAsync(c => c.Id == cc && c.CompanyId == actor.CompanyId && c.IsActive, ct))
            throw new BusinessRuleException("internal_order.cost_centre", "The cost centre was not found or is inactive.");
        o.Code = code; o.Name = input.Name.Trim(); o.OrderType = input.OrderType; o.CostCentreId = input.CostCentreId; o.Budget = input.Budget;
        o.StartDate = input.StartDate; o.EndDate = input.EndDate; o.Description = Clean(input.Description, 1000);
    }

    private async Task<List<InternalOrderView>> ViewsAsync(Actor actor, IReadOnlyList<InternalOrder> orders, CancellationToken ct)
    {
        var ids = orders.Select(o => o.Id).ToList();
        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                where l.InternalOrderId != null && ids.Contains(l.InternalOrderId.Value) && j.CompanyId == actor.CompanyId
                      && Journal.LedgerStatuses.Contains(j.Status)
                select new { Id = l.InternalOrderId!.Value, j.BranchId, a.Type, l.Debit, l.Credit };
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        var totals = (await q.GroupBy(x => new { x.Id, x.Type }).Select(g => new { g.Key.Id, g.Key.Type, Dr = g.Sum(x => x.Debit), Cr = g.Sum(x => x.Credit) }).ToListAsync(ct))
            .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => (
                Cost: g.Where(x => x.Type == AccountType.Expense).Sum(x => x.Dr - x.Cr),
                Revenue: g.Where(x => x.Type == AccountType.Income).Sum(x => x.Cr - x.Dr)));
        var ccIds = orders.Where(o => o.CostCentreId != null).Select(o => o.CostCentreId!.Value).ToList();
        var ccs = await db.CostCentres.AsNoTracking().Where(c => ccIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        return orders.Select(o =>
        {
            var (cost, rev) = totals.GetValueOrDefault(o.Id);
            var net = cost - rev;
            return new InternalOrderView(o.Id, o.Code, o.Name, o.OrderType, o.CostCentreId, o.CostCentreId is { } c ? ccs.GetValueOrDefault(c) : null,
                o.Budget, o.StartDate, o.EndDate, o.Status, o.Description, cost, rev, net, o.Budget - net,
                o.Budget > 0 ? Math.Round(net / o.Budget * 100m, 2) : null, o.CreatedAt, o.ReleasedAt, o.ClosedAt);
        }).ToList();
    }

    private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();
}
