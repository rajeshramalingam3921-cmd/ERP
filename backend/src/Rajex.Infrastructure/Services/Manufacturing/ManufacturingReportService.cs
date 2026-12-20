using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Quality;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services.Manufacturing;

public enum GenealogyDirection { Backward, Forward }
public enum YieldGroupBy { Item, Order }
public enum RejectionGroupBy { Supplier, Item, Origin }

public record GenealogyEvent(DateOnly Date, string SourceType, Guid SourceId, string? Number, decimal Quantity, string? Party);
public record GenealogyNode(string Key, Guid ItemId, string ItemCode, string ItemName, string? BatchNo, int Level, bool Traced, decimal QuantityIn, decimal QuantityOut,
    IReadOnlyList<GenealogyEvent> Events);
/// <summary>A production order that consumed <see cref="FromKey"/> (component) and produced <see cref="ToKey"/> (finished batch).</summary>
public record GenealogyLink(string FromKey, string ToKey, Guid ProductionOrderId, string? OrderNumber, DateOnly Date, decimal ComponentQuantity, decimal FinishedQuantity);
public record GenealogyReport(Guid ItemId, string ItemCode, string ItemName, string BatchNo, GenealogyDirection Direction, IReadOnlyList<GenealogyNode> Nodes,
    IReadOnlyList<GenealogyLink> Links, bool Truncated);

public record YieldRow(string Key, Guid? OrderId, string Code, string Name, int Orders, decimal Planned, decimal Good, decimal Scrap, decimal? YieldPercent,
    decimal? AttainmentPercent, decimal MaterialCost, decimal TotalCost, decimal? CostPerGoodUnit);
public record WipRow(Guid OrderId, string? Number, string ItemCode, string ItemName, DateOnly OrderDate, DateOnly? PlannedDate, decimal Planned, decimal MaterialCost,
    int DaysOpen, bool OnHold);
public record YieldReport(DateOnly From, DateOnly To, Guid? BranchId, YieldGroupBy GroupBy, IReadOnlyList<YieldRow> Rows, int Orders, decimal Planned, decimal Good,
    decimal Scrap, decimal? YieldPercent, decimal? AttainmentPercent, decimal MaterialCost, decimal TotalCost, IReadOnlyList<WipRow> Wip, decimal WipValue,
    decimal? WipLedgerBalance, DateOnly AsOf);

public record RejectionRow(string Key, string Code, string Name, int Lots, int LotsRejected, int LotsPartial, decimal Inspected, decimal Accepted, decimal Rejected,
    decimal? RejectionPercent, int Ncrs);
public record RejectionReport(DateOnly From, DateOnly To, Guid? BranchId, RejectionGroupBy GroupBy, IReadOnlyList<RejectionRow> Rows, int Lots, decimal Inspected,
    decimal Accepted, decimal Rejected, decimal? RejectionPercent, int Ncrs);

/// <summary>
/// Read-only manufacturing and quality reports: batch genealogy from the stock ledger, production yield with work in progress, and
/// inspection rejection rates. Nothing here posts or changes data.
/// </summary>
public class ManufacturingReportService(RajexDbContext db)
{
    public const int MaxNodes = 300;
    public const int MaxDepth = 12;
    public const int MaxOrders = 50_000;
    public const int MaxLots = 50_000;

    private sealed class Move
    {
        public Guid Id { get; set; }
        public Guid ItemId { get; set; }
        public string? BatchNo { get; set; }
        public DateOnly Date { get; set; }
        public decimal Quantity { get; set; }
        public string SourceType { get; set; } = "";
        public Guid SourceId { get; set; }
        public string? SourceNumber { get; set; }
        public Guid? ReversalOfId { get; set; }
    }

    private static void RequireRange(DateOnly from, DateOnly to)
    {
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > 366) throw new BusinessRuleException("report.range", "Choose a period of up to a year.");
    }

    private static void RequireBranch(Actor actor, Guid? branchId)
    {
        if (branchId is { } b && !actor.CanAccessBranch(b)) throw new ForbiddenException("You do not have access to this branch.");
    }

    private static decimal? Pct(decimal part, decimal whole) => whole == 0 ? null : Math.Round(part * 100m / whole, 2, MidpointRounding.AwayFromZero);

    // ---------------------------------------------------------------- genealogy

    private IQueryable<StockMovement> Movements(Actor actor)
    {
        var q = db.StockMovements.AsNoTracking().Where(m => m.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(m => scope.Contains(m.BranchId));
        return q;
    }

    private static IQueryable<Move> Project(IQueryable<StockMovement> q) => q.Select(m => new Move
    {
        Id = m.Id, ItemId = m.ItemId, BatchNo = m.BatchNo, Date = m.MovementDate, Quantity = m.Quantity, SourceType = m.SourceType, SourceId = m.SourceId,
        SourceNumber = m.SourceNumber, ReversalOfId = m.ReversalOfId,
    });

    /// <summary>Drops movements that were reversed (cancelled documents) and the reversal rows themselves.</summary>
    private async Task<List<Move>> EffectiveAsync(Actor actor, List<Move> rows, CancellationToken ct)
    {
        var ids = rows.Where(r => r.ReversalOfId == null).Select(r => r.Id).ToList();
        if (ids.Count == 0) return [];
        var reversed = new HashSet<Guid>();
        foreach (var chunk in ids.Chunk(2000))
            reversed.UnionWith(await db.StockMovements.AsNoTracking()
                .Where(m => m.CompanyId == actor.CompanyId && m.ReversalOfId != null && chunk.Contains(m.ReversalOfId.Value))
                .Select(m => m.ReversalOfId!.Value).ToListAsync(ct));
        return rows.Where(r => r.ReversalOfId == null && !reversed.Contains(r.Id)).ToList();
    }

    private static string KeyOf(Guid itemId, string? batch) => $"{itemId:N}|{batch ?? ""}";

    public async Task<GenealogyReport> GenealogyAsync(Actor actor, Guid itemId, string batchNo, GenealogyDirection direction, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        actor.Require(Permissions.InventoryView);
        if (!Enum.IsDefined(direction)) throw new BusinessRuleException("report.direction", "Unknown direction.");
        var batch = PurchasingSupport.Clean(batchNo, 40) ?? throw new BusinessRuleException("genealogy.batch", "Enter a batch number.");
        var root = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct)
                   ?? throw new NotFoundException("Item not found.");
        if (!root.TrackBatch) throw new BusinessRuleException("genealogy.untracked", $"{root.Code} is not batch-tracked; genealogy follows batch numbers.");

        var items = new Dictionary<Guid, Item> { [root.Id] = root };
        var nodes = new Dictionary<string, (Guid Item, string? Batch, int Level, bool Traced, List<Move> Moves)>();
        var links = new List<GenealogyLink>();
        var queue = new Queue<(Guid Item, string Batch, int Level)>();
        var truncated = false;
        queue.Enqueue((root.Id, batch, 0));
        nodes[KeyOf(root.Id, batch)] = (root.Id, batch, 0, true, []);

        while (queue.Count > 0)
        {
            var (item, b, level) = queue.Dequeue();
            var key = KeyOf(item, b);
            var moves = await EffectiveAsync(actor, await Project(Movements(actor).Where(m => m.ItemId == item && m.BatchNo == b)).ToListAsync(ct), ct);
            nodes[key] = nodes[key] with { Moves = moves };

            // Backward: production receipts of this batch → the orders' component issues. Forward: production issues of this batch → the orders' receipts.
            var orderSource = direction == GenealogyDirection.Backward ? ManufacturingService.ReceiptSource : ManufacturingService.IssueSource;
            var otherSource = direction == GenealogyDirection.Backward ? ManufacturingService.IssueSource : ManufacturingService.ReceiptSource;
            var orderIds = moves.Where(m => m.SourceType == orderSource).Select(m => m.SourceId).Distinct().ToList();
            if (orderIds.Count == 0) continue;
            if (level >= MaxDepth) { truncated = true; continue; }
            var orders = await db.ProductionOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id) && o.CompanyId == actor.CompanyId)
                .Select(o => new { o.Id, o.Number, o.CompletedDate, o.OrderDate }).ToDictionaryAsync(o => o.Id, ct);
            var other = await EffectiveAsync(actor, await Project(Movements(actor).Where(m => m.SourceType == otherSource && orderIds.Contains(m.SourceId))).ToListAsync(ct), ct);
            var mine = moves.Where(m => m.SourceType == orderSource).GroupBy(m => m.SourceId).ToDictionary(g => g.Key, g => Math.Abs(g.Sum(m => m.Quantity)));
            foreach (var g in other.GroupBy(m => new { m.SourceId, m.ItemId, m.BatchNo }))
            {
                var qty = Math.Abs(g.Sum(m => m.Quantity));
                if (qty == 0) continue;
                var nextKey = KeyOf(g.Key.ItemId, g.Key.BatchNo);
                var o = orders.GetValueOrDefault(g.Key.SourceId);
                var date = g.Max(m => m.Date);
                links.Add(direction == GenealogyDirection.Backward
                    ? new GenealogyLink(nextKey, key, g.Key.SourceId, o?.Number, date, qty, mine.GetValueOrDefault(g.Key.SourceId))
                    : new GenealogyLink(key, nextKey, g.Key.SourceId, o?.Number, date, mine.GetValueOrDefault(g.Key.SourceId), qty));
                if (nodes.ContainsKey(nextKey)) continue;
                if (nodes.Count >= MaxNodes) { truncated = true; continue; }
                // Items without a batch number cannot be followed further: shown as an untraced end of the chain.
                var traced = g.Key.BatchNo is not null;
                nodes[nextKey] = (g.Key.ItemId, g.Key.BatchNo, level + 1, traced, []);
                if (traced) queue.Enqueue((g.Key.ItemId, g.Key.BatchNo!, level + 1));
            }
        }

        var allItemIds = nodes.Values.Select(n => n.Item).Distinct().Where(i => !items.ContainsKey(i)).ToList();
        foreach (var i in await db.Items.AsNoTracking().Where(i => allItemIds.Contains(i.Id)).ToListAsync(ct)) items[i.Id] = i;

        // Party names for receipts and deliveries.
        var allMoves = nodes.Values.SelectMany(n => n.Moves).ToList();
        var grnIds = allMoves.Where(m => m.SourceType == GoodsReceiptService.Source).Select(m => m.SourceId).Distinct().ToList();
        var dlvIds = allMoves.Where(m => m.SourceType == DeliveryService.Source).Select(m => m.SourceId).Distinct().ToList();
        var parties = new Dictionary<Guid, string>();
        foreach (var x in await (from g in db.GoodsReceipts.AsNoTracking() join s in db.Suppliers.AsNoTracking() on g.SupplierId equals s.Id
                                 where grnIds.Contains(g.Id) select new { g.Id, s.Name }).ToListAsync(ct)) parties[x.Id] = x.Name;
        foreach (var x in await (from d in db.Deliveries.AsNoTracking() join c in db.Customers.AsNoTracking() on d.CustomerId equals c.Id
                                 where dlvIds.Contains(d.Id) select new { d.Id, c.Name }).ToListAsync(ct)) parties[x.Id] = x.Name;

        var outNodes = nodes.Select(kv =>
        {
            var (item, b, level, traced, moves) = kv.Value;
            var events = moves.GroupBy(m => new { m.SourceType, m.SourceId })
                .Select(g => new GenealogyEvent(g.Min(m => m.Date), g.Key.SourceType, g.Key.SourceId, g.First().SourceNumber, g.Sum(m => m.Quantity),
                    parties.GetValueOrDefault(g.Key.SourceId)))
                .Where(e => e.Quantity != 0).OrderBy(e => e.Date).ThenBy(e => e.Number).ToList();
            var it = items[item];
            return new GenealogyNode(kv.Key, item, it.Code, it.Name, b, level, traced, moves.Where(m => m.Quantity > 0).Sum(m => m.Quantity),
                -moves.Where(m => m.Quantity < 0).Sum(m => m.Quantity), events);
        }).OrderBy(n => n.Level).ThenBy(n => n.ItemCode).ThenBy(n => n.BatchNo).ToList();
        return new GenealogyReport(root.Id, root.Code, root.Name, batch, direction, outNodes,
            links.OrderBy(l => l.Date).ThenBy(l => l.OrderNumber).ToList(), truncated);
    }

    // ---------------------------------------------------------------- yield and WIP

    public async Task<YieldReport> YieldAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, YieldGroupBy groupBy, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        actor.Require(Permissions.InventoryView);
        RequireRange(from, to);
        RequireBranch(actor, branchId);
        if (!Enum.IsDefined(groupBy)) throw new BusinessRuleException("report.group", "Unknown grouping.");

        var orders = db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == actor.CompanyId);
        if (branchId is { } br) orders = orders.Where(o => o.BranchId == br);
        else if (actor.BranchScope is { } scope) orders = orders.Where(o => scope.Contains(o.BranchId));

        var done = orders.Where(o => o.Status == ProductionOrderStatus.Completed && o.CompletedDate >= from && o.CompletedDate <= to);
        var count = await done.CountAsync(ct);
        if (count > MaxOrders) throw new BusinessRuleException("report.too_large", $"{count:N0} orders in the period; the limit is {MaxOrders:N0}. Choose a shorter period.");
        var rows = await done.Select(o => new
        {
            o.Id, o.Number, o.FinishedItemId, o.PlannedQuantity, o.CompletedQuantity, o.ScrapQuantity, o.ActualMaterialCost, o.TotalProductionCost,
        }).ToListAsync(ct);
        var wip = await orders.Where(o => o.Status == ProductionOrderStatus.InProgress)
            .Select(o => new { o.Id, o.Number, o.FinishedItemId, o.OrderDate, o.PlannedDate, o.PlannedQuantity, o.ActualMaterialCost, o.OnHold })
            .OrderBy(o => o.OrderDate).ThenBy(o => o.Number).Take(MaxOrders).ToListAsync(ct);
        var itemIds = rows.Select(r => r.FinishedItemId).Concat(wip.Select(w => w.FinishedItemId)).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);

        var grouped = groupBy == YieldGroupBy.Item
            ? rows.GroupBy(r => r.FinishedItemId).Select(g => Make(g.Key.ToString(), null, items[g.Key].Code, items[g.Key].Name,
                g.Count(), g.Sum(r => r.PlannedQuantity), g.Sum(r => r.CompletedQuantity), g.Sum(r => r.ScrapQuantity), g.Sum(r => r.ActualMaterialCost), g.Sum(r => r.TotalProductionCost)))
            : rows.Select(r => Make(r.Id.ToString(), r.Id, r.Number ?? "", $"{items[r.FinishedItemId].Code} · {items[r.FinishedItemId].Name}",
                1, r.PlannedQuantity, r.CompletedQuantity, r.ScrapQuantity, r.ActualMaterialCost, r.TotalProductionCost));
        var list = grouped.OrderBy(r => r.Code).ToList();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var wipRows = wip.Select(w => new WipRow(w.Id, w.Number, items[w.FinishedItemId].Code, items[w.FinishedItemId].Name, w.OrderDate, w.PlannedDate, w.PlannedQuantity,
            w.ActualMaterialCost, Math.Max(0, today.DayNumber - w.OrderDate.DayNumber), w.OnHold)).ToList();

        // The WIP ledger is company-wide, so it is compared only on an all-branch view.
        decimal? ledger = null;
        if (branchId is null && actor.BranchScope is null)
        {
            ledger = await (from l in db.JournalLines.AsNoTracking()
                            join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                            join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                            where l.CompanyId == actor.CompanyId && j.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.WorkInProgress
                                  && Journal.LedgerStatuses.Contains(j.Status)
                            select l.Debit - l.Credit).SumAsync(ct);
        }

        var planned = rows.Sum(r => r.PlannedQuantity);
        var good = rows.Sum(r => r.CompletedQuantity);
        var scrap = rows.Sum(r => r.ScrapQuantity);
        return new YieldReport(from, to, branchId, groupBy, list, rows.Count, planned, good, scrap, Pct(good, good + scrap), Pct(good, planned),
            rows.Sum(r => r.ActualMaterialCost), rows.Sum(r => r.TotalProductionCost), wipRows, wipRows.Sum(w => w.MaterialCost), ledger, today);

        static YieldRow Make(string key, Guid? orderId, string code, string name, int n, decimal planned, decimal good, decimal scrap, decimal material, decimal total) =>
            new(key, orderId, code, name, n, planned, good, scrap, Pct(good, good + scrap), Pct(good, planned), material, total,
                good == 0 ? null : Math.Round(total / good, 2, MidpointRounding.AwayFromZero));
    }

    // ---------------------------------------------------------------- rejection rate

    public async Task<RejectionReport> RejectionAsync(Actor actor, DateOnly from, DateOnly to, Guid? branchId, RejectionGroupBy groupBy, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        actor.Require(Permissions.QualityView);
        RequireRange(from, to);
        RequireBranch(actor, branchId);
        if (!Enum.IsDefined(groupBy)) throw new BusinessRuleException("report.group", "Unknown grouping.");

        var decided = new[] { InspectionStatus.Accepted, InspectionStatus.PartiallyAccepted, InspectionStatus.Rejected };
        var lots = db.InspectionLots.AsNoTracking()
            .Where(l => l.CompanyId == actor.CompanyId && decided.Contains(l.Status) && l.InspectionDate >= from && l.InspectionDate <= to);
        var ncrs = db.NonConformances.AsNoTracking()
            .Where(n => n.CompanyId == actor.CompanyId && n.Status != NcrStatus.Cancelled && n.ReportedDate >= from && n.ReportedDate <= to);
        if (branchId is { } br) { lots = lots.Where(l => l.BranchId == br); ncrs = ncrs.Where(n => n.BranchId == br); }
        else if (actor.BranchScope is { } scope) { lots = lots.Where(l => scope.Contains(l.BranchId)); ncrs = ncrs.Where(n => scope.Contains(n.BranchId)); }

        var count = await lots.CountAsync(ct);
        if (count > MaxLots) throw new BusinessRuleException("report.too_large", $"{count:N0} inspection lots in the period; the limit is {MaxLots:N0}. Choose a shorter period.");
        var lotRows = await (from l in lots
                             join g in db.GoodsReceipts.AsNoTracking() on l.GoodsReceiptId equals g.Id into gs
                             from g in gs.DefaultIfEmpty()
                             select new { l.Id, l.ItemId, l.Origin, l.Status, l.AcceptedQuantity, l.RejectedQuantity, SupplierId = g == null ? (Guid?)null : g.SupplierId })
            .ToListAsync(ct);
        var ncrRows = await ncrs.Select(n => new { n.InspectionLotId, n.ItemId, n.SupplierId }).Take(MaxLots).ToListAsync(ct);
        var lotById = lotRows.ToDictionary(l => l.Id);
        // NCRs raised against a lot outside the period still count by their own reported date; their grouping comes from that lot.
        var outsideIds = ncrRows.Where(n => n.InspectionLotId is { } id && !lotById.ContainsKey(id)).Select(n => n.InspectionLotId!.Value).Distinct().ToList();
        var outside = await (from l in db.InspectionLots.AsNoTracking()
                             join g in db.GoodsReceipts.AsNoTracking() on l.GoodsReceiptId equals g.Id into gs
                             from g in gs.DefaultIfEmpty()
                             where outsideIds.Contains(l.Id) && l.CompanyId == actor.CompanyId
                             select new { l.Id, l.ItemId, l.Origin, SupplierId = g == null ? (Guid?)null : g.SupplierId }).ToDictionaryAsync(l => l.Id, ct);

        string KeyFor(Guid? itemId, InspectionOrigin? origin, Guid? supplierId) => groupBy switch
        {
            RejectionGroupBy.Supplier => supplierId?.ToString() ?? "-",
            RejectionGroupBy.Item => itemId?.ToString() ?? "-",
            _ => origin?.ToString() ?? "-",
        };
        var lotKeys = lotRows.Select(l => (Lot: l, Key: KeyFor(l.ItemId, l.Origin, l.SupplierId))).ToList();
        var ncrKeys = ncrRows.Select(n =>
        {
            if (n.InspectionLotId is { } id && lotById.TryGetValue(id, out var l)) return KeyFor(l.ItemId, l.Origin, l.SupplierId);
            if (n.InspectionLotId is { } oid && outside.TryGetValue(oid, out var o)) return KeyFor(o.ItemId, o.Origin, o.SupplierId);
            return KeyFor(n.ItemId, null, n.SupplierId);
        }).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());

        var keys = lotKeys.Select(x => x.Key).Concat(ncrKeys.Keys).Distinct().ToList();
        var guids = keys.Where(k => Guid.TryParse(k, out _)).Select(Guid.Parse).ToList();
        var names = groupBy switch
        {
            RejectionGroupBy.Supplier => await db.Suppliers.AsNoTracking().Where(s => guids.Contains(s.Id)).ToDictionaryAsync(s => s.Id.ToString(), s => (s.Code, s.Name), ct),
            RejectionGroupBy.Item => await db.Items.AsNoTracking().Where(i => guids.Contains(i.Id)).ToDictionaryAsync(i => i.Id.ToString(), i => (i.Code, i.Name), ct),
            _ => Enum.GetValues<InspectionOrigin>().ToDictionary(o => o.ToString(), o => (o.ToString(), o switch
            {
                InspectionOrigin.Incoming => "Incoming (goods receipts)",
                InspectionOrigin.InProcess => "In-process",
                InspectionOrigin.Final => "Final (finished goods)",
                _ => "Other",
            })),
        };
        var none = groupBy switch
        {
            RejectionGroupBy.Supplier => ("—", "No supplier (in-process, final or other)"),
            RejectionGroupBy.Item => ("—", "No item"),
            _ => ("—", "Not linked to a lot"),
        };

        var result = keys.Select(k =>
        {
            var ls = lotKeys.Where(x => x.Key == k).Select(x => x.Lot).ToList();
            var acc = ls.Sum(l => l.AcceptedQuantity);
            var rej = ls.Sum(l => l.RejectedQuantity);
            var (code, name) = names.TryGetValue(k, out var nm) ? nm : none;
            return new RejectionRow(k, code, name, ls.Count, ls.Count(l => l.Status == InspectionStatus.Rejected), ls.Count(l => l.Status == InspectionStatus.PartiallyAccepted),
                acc + rej, acc, rej, Pct(rej, acc + rej), ncrKeys.GetValueOrDefault(k));
        }).OrderByDescending(r => r.RejectionPercent ?? -1).ThenByDescending(r => r.Rejected).ThenBy(r => r.Code).ToList();

        var tAcc = lotRows.Sum(l => l.AcceptedQuantity);
        var tRej = lotRows.Sum(l => l.RejectedQuantity);
        return new RejectionReport(from, to, branchId, groupBy, result, lotRows.Count, tAcc + tRej, tAcc, tRej, Pct(tRej, tAcc + tRej), ncrRows.Count);
    }
}
