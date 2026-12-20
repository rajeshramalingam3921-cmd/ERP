using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record StandardCostRollUpInput(Guid ItemId, Guid? BomId, DateOnly EffectiveFrom, decimal LotSize, [MaxLength(1000)] string? Notes);
public record StandardCostManualInput(Guid ItemId, DateOnly EffectiveFrom, decimal MaterialCost, decimal ConversionCost, decimal OverheadCost, [MaxLength(1000)] string? Notes);
public record StandardCostLineView(int LineNo, StandardCostLineKind Kind, Guid? ComponentItemId, string? ComponentCode, Guid? WorkCentreId, string Description,
    decimal Quantity, decimal UnitCost, decimal Amount, string CostSource);
public record StandardCostView(Guid Id, Guid ItemId, string ItemCode, string ItemName, Guid? BomId, string? BomCode, DateOnly EffectiveFrom, StandardCostStatus Status,
    StandardCostSource Source, decimal LotSize, decimal MaterialCost, decimal ConversionCost, decimal OverheadCost, decimal TotalCost, string? Notes,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? ReleasedBy, DateTimeOffset? ReleasedAt, bool HasMissingCosts, IReadOnlyList<StandardCostLineView> Lines);
public record StandardCostVarianceRow(Guid ItemId, string ItemCode, string ItemName, string Kind, decimal Quantity, decimal ActualValue, decimal StandardValue,
    decimal Variance, decimal? VariancePercent);
public record StandardCostVarianceReport(DateOnly From, DateOnly To, IReadOnlyList<StandardCostVarianceRow> Rows, decimal PurchasePriceVariance,
    decimal ProductionVariance, int ItemsWithoutStandard);

/// <summary>
/// Standard costs: rolled up from the BOM and routing (components at their own released standard, else rolled up from their BOM, else the
/// moving-average cost on hand, else the last receipt cost), or entered by hand. Release needs inventory.approve and a different person from
/// the preparer. Standards are benchmarks — stock stays valued at moving average and nothing is posted — and the variance report compares
/// receipts and production output in a period with the standard in force on each day.
/// </summary>
public class StandardCostService(RajexDbContext db, AuditWriter audit)
{
    public const int MaxLevels = 25;

    public async Task<IReadOnlyList<StandardCostView>> ListAsync(Actor actor, Guid? itemId, StandardCostStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.StandardCosts.AsNoTracking().Include(s => s.Lines).Where(s => s.CompanyId == actor.CompanyId);
        if (itemId is { } i) q = q.Where(s => s.ItemId == i);
        if (status is { } st) q = q.Where(s => s.Status == st);
        var list = await q.OrderByDescending(s => s.EffectiveFrom).ThenByDescending(s => s.CreatedAt).Take(500).ToListAsync(ct);
        return await ViewsAsync(list, ct);
    }

    public async Task<StandardCostView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var s = await db.StandardCosts.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Standard cost not found.");
        return (await ViewsAsync([s], ct))[0];
    }

    /// <summary>The released standard unit cost of each item in force on <paramref name="date"/>.</summary>
    private async Task<Dictionary<Guid, decimal>> CurrentAsync(Guid companyId, DateOnly date, CancellationToken ct) =>
        (await db.StandardCosts.AsNoTracking().Where(s => s.CompanyId == companyId && s.Status == StandardCostStatus.Released && s.EffectiveFrom <= date)
            .Select(s => new { s.ItemId, s.EffectiveFrom, s.TotalCost }).ToListAsync(ct))
        .GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.EffectiveFrom).First().TotalCost);

    public async Task<StandardCostView> RollUpAsync(Actor actor, StandardCostRollUpInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        if (input.LotSize <= 0 || decimal.Round(input.LotSize, 3) != input.LotSize)
            throw new BusinessRuleException("standard_cost.lot_size", "The lot size must be a positive quantity.");
        var item = await ItemAsync(actor, input.ItemId, ct);
        var boms = await db.Boms.AsNoTracking().Include(b => b.Lines).Where(b => b.CompanyId == actor.CompanyId && b.IsActive).ToListAsync(ct);
        Bom bom;
        if (input.BomId is { } bid)
            bom = boms.FirstOrDefault(b => b.Id == bid && b.FinishedItemId == item.Id) ?? throw new BusinessRuleException("standard_cost.bom", "That BOM is not an active BOM of this item.");
        else
        {
            var own = boms.Where(b => b.FinishedItemId == item.Id).ToList();
            if (own.Count == 0) throw new BusinessRuleException("standard_cost.no_bom", $"{item.Code} has no active BOM; enter its standard cost by hand.");
            if (own.Count > 1) throw new BusinessRuleException("standard_cost.bom_choice", $"{item.Code} has {own.Count} active BOMs; choose one.");
            bom = own[0];
        }
        var standards = await CurrentAsync(actor.CompanyId, input.EffectiveFrom, ct);
        Dictionary<Guid, decimal> averages = (await db.StockBalances.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && b.Quantity > 0)
                .GroupBy(b => b.ItemId).Select(g => new { g.Key, Q = g.Sum(x => x.Quantity), V = g.Sum(x => x.Value) }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.V / x.Q);
        Dictionary<Guid, decimal> lastReceipts = (await db.StockMovements.AsNoTracking()
                .Where(m => m.CompanyId == actor.CompanyId && m.Quantity > 0 && m.ReversalOfId == null && m.MovementDate <= input.EffectiveFrom)
                .GroupBy(m => m.ItemId).Select(g => new { g.Key, Last = g.OrderByDescending(m => m.Sequence).Select(m => m.UnitCost).First() }).ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Last);
        List<RoutingOperation> ops = await db.RoutingOperations.AsNoTracking().Where(o => o.CompanyId == actor.CompanyId).ToListAsync(ct);
        Dictionary<Guid, WorkCentre> rates = await db.WorkCentres.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId).ToDictionaryAsync(w => w.Id, ct);
        Dictionary<Guid, Item> items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId).ToDictionaryAsync(i => i.Id, ct);

        // Unit cost of a component for the roll-up, and where it came from.
        var memo = new Dictionary<Guid, (decimal Cost, string Source)>();
        (decimal Cost, string Source) CostOf(Guid itemId, int depth)
        {
            if (memo.TryGetValue(itemId, out var hit)) return hit;
            (decimal, string) r;
            if (standards.TryGetValue(itemId, out var std)) r = (std, "Standard");
            else if (depth < MaxLevels && boms.Where(b => b.FinishedItemId == itemId).OrderBy(b => b.Code).FirstOrDefault() is { } sub)
            {
                var (total, missing) = Roll(sub, 1m, depth + 1, null);
                r = missing ? (total, "None") : (total, "RollUp");
            }
            else if (averages.TryGetValue(itemId, out var avg)) r = (decimal.Round(avg, 4), "MovingAverage");
            else if (lastReceipts.TryGetValue(itemId, out var last)) r = (last, "LastReceipt");
            else r = (0m, "None");
            memo[itemId] = r;
            return r;
        }
        // Per-unit cost of a BOM; when lines is given, records each element.
        (decimal Total, bool Missing) Roll(Bom b, decimal lot, int depth, List<StandardCostLine>? lines)
        {
            var output = b.OutputQuantity <= 0 ? 1m : b.OutputQuantity;
            decimal total = 0; var missing = false; var n = lines?.Count ?? 0;
            foreach (var l in b.Lines.OrderBy(x => x.LineNo))
            {
                var qty = decimal.Round(l.Quantity * (1 + l.ScrapPercent / 100m) / output, 6);
                var (cost, source) = CostOf(l.ComponentItemId, depth);
                missing |= source == "None";
                var amount = decimal.Round(qty * cost, 4);
                total += amount;
                lines?.Add(new StandardCostLine { LineNo = ++n, Kind = StandardCostLineKind.Material, ComponentItemId = l.ComponentItemId,
                    Description = items.TryGetValue(l.ComponentItemId, out var ci) ? $"{ci.Code} {ci.Name}" : "Component", Quantity = qty, UnitCost = cost, Amount = amount, CostSource = source });
            }
            foreach (var o in ops.Where(o => o.BomId == b.Id).OrderBy(o => o.Sequence))
            {
                var minutes = decimal.Round(o.SetupMinutes / lot + o.RunMinutesPerUnit, 6);
                var rate = rates.TryGetValue(o.WorkCentreId, out var wc) ? wc.CostRatePerHour : 0m;
                var amount = decimal.Round(minutes * rate / 60m, 4);
                total += amount;
                lines?.Add(new StandardCostLine { LineNo = ++n, Kind = StandardCostLineKind.Operation, WorkCentreId = o.WorkCentreId,
                    Description = $"{o.Sequence} {o.Description}", Quantity = minutes, UnitCost = decimal.Round(rate / 60m, 4), Amount = amount, CostSource = "Rate" });
            }
            if (b.StandardOverhead > 0)
            {
                var amount = decimal.Round(b.StandardOverhead / output, 4);
                total += amount;
                lines?.Add(new StandardCostLine { LineNo = ++n, Kind = StandardCostLineKind.Overhead, Description = "BOM standard overhead", Quantity = 1,
                    UnitCost = amount, Amount = amount, CostSource = "Rate" });
            }
            return (total, missing);
        }

        var lines = new List<StandardCostLine>();
        Roll(bom, input.LotSize, 0, lines);
        var s = new StandardCost
        {
            CompanyId = actor.CompanyId, ItemId = item.Id, BomId = bom.Id, EffectiveFrom = input.EffectiveFrom, Status = StandardCostStatus.Draft,
            Source = StandardCostSource.RollUp, LotSize = input.LotSize, Notes = PurchasingSupport.Clean(input.Notes, 1000),
            MaterialCost = lines.Where(l => l.Kind == StandardCostLineKind.Material).Sum(l => l.Amount),
            ConversionCost = lines.Where(l => l.Kind == StandardCostLineKind.Operation).Sum(l => l.Amount),
            OverheadCost = lines.Where(l => l.Kind == StandardCostLineKind.Overhead).Sum(l => l.Amount),
        };
        s.TotalCost = s.MaterialCost + s.ConversionCost + s.OverheadCost;
        foreach (var l in lines) { l.StandardCostId = s.Id; s.Lines.Add(l); }
        db.StandardCosts.Add(s);
        audit.Add(actor.CompanyId, "standard_cost.rolled_up", nameof(StandardCost), s.Id, new { item = item.Code, s.EffectiveFrom, s.TotalCost });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, s.Id, ct);
    }

    public async Task<StandardCostView> CreateManualAsync(Actor actor, StandardCostManualInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var item = await ItemAsync(actor, input.ItemId, ct);
        foreach (var v in new[] { input.MaterialCost, input.ConversionCost, input.OverheadCost })
            if (v < 0 || decimal.Round(v, 4) != v || v > 1_000_000_000m) throw new BusinessRuleException("standard_cost.amount", "Costs must be zero or positive amounts.");
        var s = new StandardCost
        {
            CompanyId = actor.CompanyId, ItemId = item.Id, EffectiveFrom = input.EffectiveFrom, Status = StandardCostStatus.Draft, Source = StandardCostSource.Manual,
            MaterialCost = input.MaterialCost, ConversionCost = input.ConversionCost, OverheadCost = input.OverheadCost,
            TotalCost = input.MaterialCost + input.ConversionCost + input.OverheadCost, Notes = PurchasingSupport.Clean(input.Notes, 1000),
        };
        if (s.TotalCost <= 0) throw new BusinessRuleException("standard_cost.amount", "Enter the standard cost.");
        db.StandardCosts.Add(s);
        audit.Add(actor.CompanyId, "standard_cost.created", nameof(StandardCost), s.Id, new { item = item.Code, s.EffectiveFrom, s.TotalCost });
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, s.Id, ct);
    }

    public async Task<StandardCostView> ReleaseAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == StandardCostStatus.Released) return await GetAsync(actor, id, ct);
        if (s.Status != StandardCostStatus.Draft) throw new BusinessRuleException("standard_cost.state", $"This standard is {s.Status}.");
        if (s.CreatedBy == actor.UserId) throw new BusinessRuleException("standard_cost.self_release", "Another person must release a standard cost you prepared.");
        if (s.Lines.Any(l => l.CostSource == "None"))
            throw new BusinessRuleException("standard_cost.missing_cost", "Some components have no cost (no standard, BOM, stock or receipt); set their standard first.");
        if (await db.StandardCosts.AnyAsync(x => x.ItemId == s.ItemId && x.EffectiveFrom == s.EffectiveFrom && x.Status == StandardCostStatus.Released, ct))
            throw new BusinessRuleException("standard_cost.duplicate", "A released standard already exists for this item from that date.");
        s.Status = StandardCostStatus.Released; s.ReleasedBy = actor.UserId; s.ReleasedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "standard_cost.released", nameof(StandardCost), s.Id, new { s.ItemId, s.EffectiveFrom, s.TotalCost });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    public async Task<StandardCostView> CancelAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LockAsync(actor, id, ct);
        if (s.Status == StandardCostStatus.Cancelled) return await GetAsync(actor, id, ct);
        if (s.Status != StandardCostStatus.Draft)
            throw new BusinessRuleException("standard_cost.state", "A released standard stays on record; release a newer one to replace it.");
        s.Status = StandardCostStatus.Cancelled;
        audit.Add(actor.CompanyId, "standard_cost.cancelled", nameof(StandardCost), s.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, id, ct);
    }

    /// <summary>Purchase price variance (receipts) and production variance (finished output) against the standard in force each day.</summary>
    public async Task<StandardCostVarianceReport> VarianceAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId = null, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        actor.Require(Permissions.InventoryView);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a period of up to a year.");
        if (branchId is { } bid && !actor.CanAccessBranch(bid)) throw new ForbiddenException("You do not have access to this branch.");
        var released = await db.StandardCosts.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.Status == StandardCostStatus.Released && s.EffectiveFrom <= to)
            .Select(s => new { s.ItemId, s.EffectiveFrom, s.TotalCost }).ToListAsync(ct);
        var byItem = released.GroupBy(s => s.ItemId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.EffectiveFrom).ToList());
        decimal? StdOn(Guid item, DateOnly d) => byItem.TryGetValue(item, out var l) ? l.FirstOrDefault(x => x.EffectiveFrom <= d)?.TotalCost : null;

        var sources = new[] { Purchasing.GoodsReceiptService.Source, ManufacturingService.ReceiptSource };
        var q = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId && sources.Contains(m.SourceType) && m.MovementDate >= from && m.MovementDate <= to);
        if (actor.BranchScope is { } scope) q = q.Where(m => scope.Contains(m.BranchId));
        if (branchId is { } b) q = q.Where(m => m.BranchId == b);
        var moves = await q.Select(m => new { m.ItemId, m.SourceType, m.MovementDate, m.Quantity, m.Value }).ToListAsync(ct);
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId).ToDictionaryAsync(i => i.Id, ct);
        var rows = new List<StandardCostVarianceRow>();
        var without = new HashSet<Guid>();
        foreach (var g in moves.GroupBy(m => (m.ItemId, m.SourceType)))
        {
            decimal qty = 0, actual = 0, standard = 0;
            foreach (var m in g)
            {
                if (StdOn(m.ItemId, m.MovementDate) is not { } std) { without.Add(m.ItemId); continue; }
                qty += m.Quantity; actual += m.Value; standard += decimal.Round(m.Quantity * std, 2, MidpointRounding.AwayFromZero);
            }
            if (qty == 0 && actual == 0) continue;
            var it = items[g.Key.ItemId];
            var variance = actual - standard;
            rows.Add(new StandardCostVarianceRow(it.Id, it.Code, it.Name, g.Key.SourceType == ManufacturingService.ReceiptSource ? "Production" : "Purchase",
                qty, actual, standard, variance, standard == 0 ? null : decimal.Round(variance * 100m / standard, 2)));
        }
        rows = rows.OrderBy(r => r.Kind).ThenByDescending(r => Math.Abs(r.Variance)).ToList();
        return new StandardCostVarianceReport(from, to, rows, rows.Where(r => r.Kind == "Purchase").Sum(r => r.Variance),
            rows.Where(r => r.Kind == "Production").Sum(r => r.Variance), without.Count(i => !rows.Any(r => r.ItemId == i)));
    }

    private async Task<Item> ItemAsync(Actor actor, Guid itemId, CancellationToken ct)
    {
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("standard_cost.item", "Item not found.");
        if (item.Type != ItemType.Stock) throw new BusinessRuleException("standard_cost.item", "Standard costs are for stock items.");
        return item;
    }

    private async Task<StandardCost> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM standard_costs WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        return await db.StandardCosts.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Standard cost not found.");
    }

    private async Task<List<StandardCostView>> ViewsAsync(List<StandardCost> list, CancellationToken ct)
    {
        var itemIds = list.Select(s => s.ItemId).Concat(list.SelectMany(s => s.Lines).Where(l => l.ComponentItemId != null).Select(l => l.ComponentItemId!.Value)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var bomIds = list.Where(s => s.BomId != null).Select(s => s.BomId!.Value).Distinct().ToList();
        var boms = await db.Boms.AsNoTracking().Where(b => bomIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Code, ct);
        return list.Select(s => new StandardCostView(s.Id, s.ItemId, items[s.ItemId].Code, items[s.ItemId].Name, s.BomId,
            s.BomId is { } b && boms.TryGetValue(b, out var bc) ? bc : null, s.EffectiveFrom, s.Status, s.Source, s.LotSize, s.MaterialCost, s.ConversionCost,
            s.OverheadCost, s.TotalCost, s.Notes, s.CreatedBy, s.CreatedAt, s.ReleasedBy, s.ReleasedAt, s.Lines.Any(l => l.CostSource == "None"),
            s.Lines.OrderBy(l => l.LineNo).Select(l => new StandardCostLineView(l.LineNo, l.Kind, l.ComponentItemId,
                l.ComponentItemId is { } c && items.TryGetValue(c, out var ci) ? ci.Code : null, l.WorkCentreId, l.Description, l.Quantity, l.UnitCost, l.Amount,
                l.CostSource)).ToList())).ToList();
    }
}
