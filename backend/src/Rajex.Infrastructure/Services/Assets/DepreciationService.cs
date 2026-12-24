using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Assets;

public record DepreciationRunInput(DateOnly Month);
public record DepreciationLineView(Guid AssetId, string AssetCode, string AssetName, Guid BranchId, DateOnly FromMonth, int Months, decimal OpeningNbv,
    decimal Amount);
public record DepreciationRunView(Guid Id, DateOnly Month, DepreciationRunStatus Status, decimal Total, IReadOnlyList<Guid> JournalIds, Guid? CreatedBy,
    DateTimeOffset CreatedAt, Guid? PostedBy, DateTimeOffset? PostedAt, string? ReversalReason, IReadOnlyList<DepreciationLineView> Lines);
public record DepreciationRunListItem(Guid Id, DateOnly Month, DepreciationRunStatus Status, decimal Total, int Assets, DateTimeOffset CreatedAt);
public record ReverseRunInput([Required, MaxLength(500)] string Reason);

public record RegisterRow(Guid AssetId, string Code, string Name, string CategoryCode, Guid BranchId, string? Location, string? CustodianName,
    DateOnly? CapitalisationDate, decimal Cost, decimal AccumulatedDepreciation, decimal Impairment, decimal NetBookValue, string Status);
public record AssetRegisterView(DateOnly AsOf, IReadOnlyList<RegisterRow> Rows, decimal Cost, decimal AccumulatedDepreciation, decimal Impairment, decimal NetBookValue);

public record MovementRow(Guid AssetId, string Code, string Name, string CategoryCode, decimal OpeningCost, decimal OpeningAccumulated, decimal Additions,
    decimal BroughtIn, decimal Depreciation, decimal Impairment, decimal DisposalCost, decimal DisposalAccumulated, decimal ClosingCost, decimal ClosingAccumulated)
{
    public decimal OpeningNbv => OpeningCost - OpeningAccumulated;
    public decimal ClosingNbv => ClosingCost - ClosingAccumulated;
}
public record DepreciationReportView(DateOnly From, DateOnly To, IReadOnlyList<MovementRow> Rows, MovementRow Totals);

public record TaxBlockRow(Guid CategoryId, string Code, string Name, decimal? Rate, decimal Opening, decimal Additions, decimal AdditionsHalfRate,
    decimal Deletions, decimal Base, decimal Depreciation, decimal Closing, [property: ServerText] string? Note);
public record TaxDepreciationView(DateOnly YearStart, DateOnly YearEnd, IReadOnlyList<TaxBlockRow> Rows, decimal Depreciation);

/// <summary>
/// Monthly book depreciation runs (prepared with assets.manage, posted by a different user with assets.approve, reversible while they are the
/// latest), the asset register and depreciation reports from the asset book entries, and the tax block depreciation schedule, which is
/// worked out separately from the books and posts nothing.
/// </summary>
public class DepreciationService(RajexDbContext db, JournalService journals, AuditWriter audit)
{
    public const string RunSource = "DepreciationRun";
    private static DateOnly MonthEnd(DateOnly m) => m.AddMonths(1).AddDays(-1);

    private static void RequireCompanyWide(Actor actor)
    {
        if (actor.BranchScope is not null) throw new ForbiddenException("Depreciation runs cover every branch; they need a user without a branch restriction.");
    }

    public async Task<List<DepreciationRunListItem>> RunsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        RequireCompanyWide(actor);
        return await db.DepreciationRuns.AsNoTracking().Where(r => r.CompanyId == actor.CompanyId).OrderByDescending(r => r.Month).ThenByDescending(r => r.CreatedAt)
            .Select(r => new DepreciationRunListItem(r.Id, r.Month, r.Status, r.Total, r.Lines.Count, r.CreatedAt)).Take(240).ToListAsync(ct);
    }

    public async Task<DepreciationRunView> RunAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        RequireCompanyWide(actor);
        var r = await db.DepreciationRuns.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Depreciation run not found.");
        var ids = r.Lines.Select(l => l.AssetId).ToList();
        var assets = await db.FixedAssets.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        return new(r.Id, r.Month, r.Status, r.Total, r.JournalIds, r.CreatedBy, r.CreatedAt, r.PostedBy, r.PostedAt, r.ReversalReason,
            r.Lines.OrderBy(l => assets[l.AssetId].Code).Select(l => new DepreciationLineView(l.AssetId, assets[l.AssetId].Code, assets[l.AssetId].Name, l.BranchId,
                l.FromMonth, l.Months, l.OpeningNbv, l.Amount)).ToList());
    }

    public async Task<(DepreciationRunView View, bool Replayed)> CreateAsync(Actor actor, DepreciationRunInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        RequireCompanyWide(actor);
        if (key is not null && await db.DepreciationRuns.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } prior)
            return (await RunAsync(actor, prior.Id, ct), true);
        var month = new DateOnly(input.Month.Year, input.Month.Month, 1);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        if (await db.DepreciationRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Status == DepreciationRunStatus.Draft, ct))
            throw new ConflictException("depreciation.draft_exists", "Another depreciation run is being prepared; post or discard it first.");
        var last = await db.DepreciationRuns.Where(r => r.CompanyId == actor.CompanyId && r.Status == DepreciationRunStatus.Posted)
            .MaxAsync(r => (DateOnly?)r.Month, ct);
        if (last is { } l && month <= l) throw new BusinessRuleException("depreciation.month", $"Depreciation is already posted to {l:MMMM yyyy}; run a later month.");
        var run = new DepreciationRun { CompanyId = actor.CompanyId, Month = month, Status = DepreciationRunStatus.Draft, IdempotencyKey = key };
        db.DepreciationRuns.Add(run);
        await CalculateAsync(actor, run, ct);
        audit.Add(actor.CompanyId, "depreciation.prepared", nameof(DepreciationRun), run.Id, new { month, run.Total, assets = run.Lines.Count });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.DepreciationRuns.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } w)
                return (await RunAsync(actor, w.Id, ct), true);
            throw new ConflictException("depreciation.draft_exists", "Another depreciation run is being prepared.");
        }
        return (await RunAsync(actor, run.Id, ct), false);
    }

    /// <summary>Every capitalised asset put to use by the month's end, from its next undepreciated month to the run's month.</summary>
    private async Task CalculateAsync(Actor actor, DepreciationRun run, CancellationToken ct)
    {
        var end = MonthEnd(run.Month);
        var pending = await (from t in db.AssetTransactions
                             join a in db.FixedAssets on t.AssetId equals a.Id
                             where t.CompanyId == actor.CompanyId && t.Status == AssetTransactionStatus.Pending && t.Date <= end
                                 && t.Type != AssetTransactionType.Capitalisation && t.Type != AssetTransactionType.Revision
                             select a.Code).ToListAsync(ct);
        if (pending.Count > 0)
            throw new BusinessRuleException("depreciation.pending", $"Approve or reject the pending transactions dated in or before {run.Month:MMMM yyyy} first: {string.Join(", ", pending.Take(10))}.");
        var assets = await db.FixedAssets.Where(a => a.CompanyId == actor.CompanyId && a.Status == AssetStatus.Capitalised && a.CapitalisationDate <= end)
            .OrderBy(a => a.Code).ToListAsync(ct);
        foreach (var a in assets)
        {
            var from = a.DepreciatedTo?.AddMonths(1) ?? new DateOnly(a.CapitalisationDate!.Value.Year, a.CapitalisationDate.Value.Month, 1);
            if (from > run.Month) continue;
            var state = new DepreciationState(a.Cost, a.AccumulatedDepreciation, a.ResidualValue, a.Method, a.UsefulLifeMonths, a.WdvRate, a.MonthsDepreciated);
            var (amount, months, _) = DepreciationCalculator.Range(state, from, run.Month, a.CapitalisationDate!.Value, null);
            var line = new DepreciationLine
            {
                DepreciationRunId = run.Id, AssetId = a.Id, BranchId = a.BranchId, FromMonth = from, Months = months, OpeningNbv = state.Nbv, Amount = amount,
                PreviousDepreciatedTo = a.DepreciatedTo, PreviousMonthsDepreciated = a.MonthsDepreciated,
            };
            run.Lines.Add(line);
            db.DepreciationLines.Add(line);
        }
        run.Total = run.Lines.Sum(l => l.Amount);
    }

    public async Task<DepreciationRunView> RecalculateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockAsync(actor, id, ct);
        if (run.Status != DepreciationRunStatus.Draft) throw new BusinessRuleException("depreciation.state", $"The run is {run.Status}.");
        db.DepreciationLines.RemoveRange(run.Lines);
        run.Lines = [];
        await db.SaveChangesAsync(ct);
        await CalculateAsync(actor, run, ct);
        audit.Add(actor.CompanyId, "depreciation.recalculated", nameof(DepreciationRun), run.Id, new { run.Total });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    public async Task DiscardAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var run = await LockAsync(actor, id, ct);
        if (run.Status != DepreciationRunStatus.Draft) throw new BusinessRuleException("depreciation.state", "Only a draft run can be discarded; reverse a posted one.");
        db.DepreciationLines.RemoveRange(run.Lines);
        db.DepreciationRuns.Remove(run);
        audit.Add(actor.CompanyId, "depreciation.discarded", nameof(DepreciationRun), run.Id, new { run.Month });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Posts one journal per branch dated the month's last day (Dr depreciation expense, Cr accumulated depreciation, by category).</summary>
    public async Task<DepreciationRunView> PostAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsApprove);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var run = await LockAsync(actor, id, ct);
        if (run.Status == DepreciationRunStatus.Posted) return await RunAsync(actor, id, ct);
        if (run.Status != DepreciationRunStatus.Draft) throw new BusinessRuleException("depreciation.state", $"The run is {run.Status}.");
        if (run.CreatedBy == actor.UserId) throw new BusinessRuleException("depreciation.self_approval", "Depreciation must be posted by someone other than the person who prepared it.");
        var ids = run.Lines.Select(l => l.AssetId).ToList();
        var assets = await db.FixedAssets.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        if (run.Lines.Any(l => assets[l.AssetId].Status != AssetStatus.Capitalised || assets[l.AssetId].DepreciatedTo != l.PreviousDepreciatedTo
                || assets[l.AssetId].BranchId != l.BranchId))
            throw new BusinessRuleException("depreciation.stale", "Assets have changed since the run was prepared; recalculate it.");
        var catIds = assets.Values.Select(a => a.CategoryId).Distinct().ToList();
        var cats = await db.AssetCategories.AsNoTracking().Where(c => catIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var date = MonthEnd(run.Month);
        foreach (var branch in run.Lines.Where(l => l.Amount > 0).GroupBy(l => l.BranchId).OrderBy(g => g.Key))
        {
            var byCat = branch.GroupBy(l => assets[l.AssetId].CategoryId).OrderBy(g => cats[g.Key].Code).ToList();
            var lines = byCat.Select(g => new JournalLineInput(cats[g.Key].DepreciationExpenseAccountId, g.Sum(l => l.Amount), 0, $"Depreciation {cats[g.Key].Code}"))
                .Concat(byCat.Select(g => new JournalLineInput(cats[g.Key].AccumulatedDepreciationAccountId, 0, g.Sum(l => l.Amount), $"Depreciation {cats[g.Key].Code}")))
                .ToList();
            var j = await journals.PostSystemJournalAsync(actor, branch.Key, date, $"Depreciation for {run.Month:MMMM yyyy}", $"DEP-{run.Month:yyyy-MM}", RunSource, run.Id, lines, ct);
            run.JournalIds.Add(j.Id);
        }
        foreach (var l in run.Lines)
        {
            var a = assets[l.AssetId];
            a.AccumulatedDepreciation += l.Amount;
            a.DepreciatedTo = run.Month;
            a.MonthsDepreciated = l.PreviousMonthsDepreciated + l.Months;
            if (l.Amount != 0) Book(a, date, AssetBookEntryKind.Depreciation, l.Amount, run.Id);
        }
        run.Status = DepreciationRunStatus.Posted; run.PostedBy = actor.UserId; run.PostedAt = DateTimeOffset.UtcNow;
        db.Entry(run).Property(r => r.JournalIds).IsModified = true;
        audit.Add(actor.CompanyId, "depreciation.posted", nameof(DepreciationRun), run.Id, new { run.Month, run.Total, journals = run.JournalIds.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    /// <summary>Reverses the latest posted run, provided none of its assets has had a transaction posted since.</summary>
    public async Task<DepreciationRunView> ReverseAsync(Actor actor, Guid id, ReverseRunInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsApprove);
        RequireCompanyWide(actor);
        var reason = PurchasingSupport.Clean(input.Reason, 500) ?? throw new BusinessRuleException("depreciation.reason", "Give a reason.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR UPDATE", ct);
        var run = await LockAsync(actor, id, ct);
        if (run.Status != DepreciationRunStatus.Posted) throw new BusinessRuleException("depreciation.state", $"The run is {run.Status}.");
        if (await db.DepreciationRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Status != DepreciationRunStatus.Reversed && r.Month > run.Month, ct))
            throw new BusinessRuleException("depreciation.not_latest", "Reverse or discard later depreciation runs first.");
        var ids = run.Lines.Select(l => l.AssetId).ToList();
        if (await db.AssetTransactions.AnyAsync(t => ids.Contains(t.AssetId) && t.Status == AssetTransactionStatus.Posted && t.DecidedAt > run.PostedAt
                && t.Type != AssetTransactionType.Revision, ct))
            throw new BusinessRuleException("depreciation.later_transactions", "Assets in this run have been transferred, impaired or disposed of since; it cannot be reversed.");
        var assets = await db.FixedAssets.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        foreach (var jid in run.JournalIds)
            await journals.ReverseSystemJournalAsync(actor, jid, MonthEnd(run.Month), $"Depreciation for {run.Month:MMMM yyyy} reversed: {reason}", ct);
        foreach (var l in run.Lines)
        {
            var a = assets[l.AssetId];
            a.AccumulatedDepreciation -= l.Amount;
            a.DepreciatedTo = l.PreviousDepreciatedTo;
            a.MonthsDepreciated = l.PreviousMonthsDepreciated;
            if (l.Amount != 0)
                db.AssetBookEntries.Add(new AssetBookEntry
                {
                    CompanyId = a.CompanyId, AssetId = a.Id, Date = MonthEnd(run.Month), Kind = AssetBookEntryKind.Reversal, DepreciationChange = -l.Amount,
                    SourceType = RunSource, SourceId = run.Id, CreatedAt = DateTimeOffset.UtcNow,
                });
        }
        run.Status = DepreciationRunStatus.Reversed; run.ReversalReason = reason;
        audit.Add(actor.CompanyId, "depreciation.reversed", nameof(DepreciationRun), run.Id, new { run.Month, reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await RunAsync(actor, id, ct);
    }

    private void Book(FixedAsset a, DateOnly date, AssetBookEntryKind kind, decimal dep, Guid runId) =>
        db.AssetBookEntries.Add(new AssetBookEntry
        {
            CompanyId = a.CompanyId, AssetId = a.Id, Date = date, Kind = kind, DepreciationChange = dep, SourceType = RunSource, SourceId = runId,
            CreatedAt = DateTimeOffset.UtcNow,
        });

    private async Task<DepreciationRun> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM depreciation_runs WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        return await db.DepreciationRuns.Include(r => r.Lines).FirstOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Depreciation run not found.");
    }

    // ------------------------------------------------------------------ reports

    private IQueryable<FixedAsset> Scoped(Actor actor)
    {
        var q = db.FixedAssets.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(a => scope.Contains(a.BranchId));
        return q;
    }

    /// <summary>Asset register as at a date, from the book entries. Branch is the asset's current branch.</summary>
    public async Task<AssetRegisterView> RegisterAsync(Actor actor, DateOnly asOf, Guid? categoryId, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var q = Scoped(actor).Where(a => a.Status != AssetStatus.Draft && a.CapitalisationDate <= asOf);
        if (categoryId is { } c) q = q.Where(a => a.CategoryId == c);
        if (branchId is { } b) q = q.Where(a => a.BranchId == b);
        var assets = await q.OrderBy(a => a.Code).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).ToList();
        var sums = await db.AssetBookEntries.AsNoTracking().Where(e => ids.Contains(e.AssetId) && e.Date <= asOf).GroupBy(e => e.AssetId)
            .Select(g => new { g.Key, Cost = g.Sum(e => e.CostChange), Dep = g.Sum(e => e.DepreciationChange), Imp = g.Sum(e => e.ImpairmentChange) })
            .ToDictionaryAsync(x => x.Key, ct);
        var cats = await db.AssetCategories.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var custIds = assets.Where(a => a.CustodianId != null).Select(a => a.CustodianId!.Value).ToList();
        var custs = await db.Employees.AsNoTracking().Where(e => custIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var rows = assets.Select(a =>
        {
            var s = sums.GetValueOrDefault(a.Id);
            decimal cost = s?.Cost ?? 0, dep = s?.Dep ?? 0, imp = s?.Imp ?? 0;
            var status = a.DisposalDate is { } d && d <= asOf ? "Disposed" : "In use";
            return new RegisterRow(a.Id, a.Code, a.Name, cats[a.CategoryId], a.BranchId, a.Location, a.CustodianId is { } cu ? custs.GetValueOrDefault(cu) : null,
                a.CapitalisationDate, cost, dep, imp, cost - dep - imp, status);
        }).ToList();
        return new(asOf, rows, rows.Sum(r => r.Cost), rows.Sum(r => r.AccumulatedDepreciation), rows.Sum(r => r.Impairment), rows.Sum(r => r.NetBookValue));
    }

    /// <summary>Movement in cost and accumulated depreciation (including impairment) per asset over a period.</summary>
    public async Task<DepreciationReportView> MovementAsync(Actor actor, DateOnly from, DateOnly to, Guid? categoryId, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        if (to < from) throw new BusinessRuleException("report.range", "The end date is before the start date.");
        var q = Scoped(actor).Where(a => a.Status != AssetStatus.Draft && a.CapitalisationDate <= to);
        if (categoryId is { } c) q = q.Where(a => a.CategoryId == c);
        var assets = await q.OrderBy(a => a.Code).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).ToList();
        var entries = await db.AssetBookEntries.AsNoTracking().Where(e => ids.Contains(e.AssetId) && e.Date <= to).ToListAsync(ct);
        var cats = await db.AssetCategories.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var rows = new List<MovementRow>();
        foreach (var a in assets)
        {
            var mine = entries.Where(e => e.AssetId == a.Id).ToList();
            var before = mine.Where(e => e.Date < from).ToList();
            var during = mine.Where(e => e.Date >= from).ToList();
            decimal Acc(IEnumerable<AssetBookEntry> es) => es.Sum(e => e.DepreciationChange + e.ImpairmentChange);
            var row = new MovementRow(a.Id, a.Code, a.Name, cats[a.CategoryId],
                before.Sum(e => e.CostChange), Acc(before),
                during.Where(e => e.Kind == AssetBookEntryKind.Capitalisation).Sum(e => e.CostChange),
                during.Where(e => e.Kind == AssetBookEntryKind.OpeningDepreciation).Sum(e => e.DepreciationChange),
                during.Where(e => e.Kind is AssetBookEntryKind.Depreciation or AssetBookEntryKind.Reversal).Sum(e => e.DepreciationChange),
                during.Where(e => e.Kind == AssetBookEntryKind.Impairment).Sum(e => e.ImpairmentChange),
                -during.Where(e => e.Kind == AssetBookEntryKind.Disposal).Sum(e => e.CostChange),
                -Acc(during.Where(e => e.Kind == AssetBookEntryKind.Disposal)),
                mine.Sum(e => e.CostChange), Acc(mine));
            if (row.OpeningCost == 0 && row.ClosingCost == 0 && row.DisposalCost == 0 && row.Additions == 0) continue;
            rows.Add(row);
        }
        var totals = new MovementRow(Guid.Empty, "TOTAL", "Total", "", rows.Sum(r => r.OpeningCost), rows.Sum(r => r.OpeningAccumulated), rows.Sum(r => r.Additions),
            rows.Sum(r => r.BroughtIn), rows.Sum(r => r.Depreciation), rows.Sum(r => r.Impairment), rows.Sum(r => r.DisposalCost), rows.Sum(r => r.DisposalAccumulated),
            rows.Sum(r => r.ClosingCost), rows.Sum(r => r.ClosingAccumulated));
        return new(from, to, rows, totals);
    }

    /// <summary>
    /// Tax depreciation by block (category) for the tax year starting <paramref name="yearStart"/>, rolled forward from the earliest year with
    /// activity. Each year: opening + additions − sale proceeds = base (not below zero); the category's rate applies to the base, at half for
    /// additions used for fewer days than the category's threshold. Assets brought in part-depreciated are taken to be inside the category's
    /// opening tax value and are not added again. Nothing is posted: tax depreciation is kept apart from the books.
    /// </summary>
    public async Task<TaxDepreciationView> TaxAsync(Actor actor, DateOnly yearStart, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        RequireCompanyWide(actor);
        var cats = await db.AssetCategories.AsNoTracking().Include(c => c.TaxRates).Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code).ToListAsync(ct);
        var assets = await db.FixedAssets.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.Status != AssetStatus.Draft).ToListAsync(ct);
        var ids = assets.Select(a => a.Id).ToList();
        var broughtIn = await db.AssetBookEntries.AsNoTracking().Where(e => ids.Contains(e.AssetId) && e.Kind == AssetBookEntryKind.OpeningDepreciation)
            .Select(e => e.AssetId).Distinct().ToListAsync(ct);
        var disposals = await db.AssetTransactions.AsNoTracking()
            .Where(t => t.CompanyId == actor.CompanyId && t.Type == AssetTransactionType.Disposal && t.Status == AssetTransactionStatus.Posted).ToListAsync(ct);
        var yearEnd = yearStart.AddYears(1).AddDays(-1);
        var rows = new List<TaxBlockRow>();
        foreach (var c in cats)
        {
            var mine = assets.Where(a => a.CategoryId == c.Id).ToList();
            var mineIds = mine.Select(a => a.Id).ToHashSet();
            var sales = disposals.Where(d => mineIds.Contains(d.AssetId)).ToList();
            var dates = mine.Select(a => a.CapitalisationDate!.Value).Concat(sales.Select(s => s.Date)).ToList();
            if (c.TaxOpeningYearStart is { } o) dates.Add(o);
            if (dates.Count == 0) continue;
            // Earliest year (aligned to yearStart's day and month) with any activity.
            var first = yearStart;
            while (dates.Min() < first) first = first.AddYears(-1);
            decimal closing = 0;
            TaxBlockRow? row = null;
            for (var y = first; y <= yearStart; y = y.AddYears(1))
            {
                var ye = y.AddYears(1).AddDays(-1);
                var opening = closing + (c.TaxOpeningYearStart == y ? c.TaxOpeningWdv : 0);
                var added = mine.Where(a => !broughtIn.Contains(a.Id) && a.CapitalisationDate >= y && a.CapitalisationDate <= ye).ToList();
                var additions = added.Sum(a => a.Cost);
                var half = c.TaxHalfRateDaysThreshold is { } th
                    ? added.Where(a => ye.DayNumber - a.CapitalisationDate!.Value.DayNumber + 1 < th).Sum(a => a.Cost) : 0;
                var deletions = sales.Where(s => s.Date >= y && s.Date <= ye).Sum(s => s.Amount);
                var baseValue = Math.Max(0, opening + additions - deletions);
                var halfPart = Math.Min(half, baseValue);
                var rate = c.TaxRates.Where(r => r.EffectiveFrom <= y).OrderByDescending(r => r.EffectiveFrom).Select(r => (decimal?)r.Rate).FirstOrDefault();
                string? note = null;
                decimal dep = 0;
                if (rate is null) note = "No tax rate is set for this year.";
                else if (baseValue > 0 && mine.All(a => a.DisposalDate is { } dd && dd <= ye) && opening + additions > 0 && c.TaxOpeningWdv == 0)
                    note = "Every asset of the block has been sold; no depreciation is allowed on the remaining value.";
                else dep = decimal.Round((baseValue - halfPart) * rate.Value / 100m + halfPart * rate.Value / 200m, 2, MidpointRounding.AwayFromZero);
                closing = baseValue - dep;
                if (y == yearStart) row = new TaxBlockRow(c.Id, c.Code, c.Name, rate, opening, additions, half, deletions, baseValue, dep, closing, note);
            }
            if (row is not null) rows.Add(row);
        }
        return new(yearStart, yearEnd, rows, rows.Sum(r => r.Depreciation));
    }
}
