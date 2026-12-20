using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Manufacturing;

public record JobWorkLineInput(Guid ItemId, [Range(0.0001, 999999999)] decimal Quantity, [MaxLength(500)] string? Notes = null);
public record JobWorkCreateInput(Guid BranchId, Guid SupplierId, Guid SourceWarehouseId, Guid TargetWarehouseId,
    Guid FinishedItemId, [Range(0.0001, 999999999)] decimal PlannedOutputQty, DateOnly DispatchDate,
    [Required, MinLength(1), MaxLength(100)] List<JobWorkLineInput> Lines,
    JobWorkMaterialKind MaterialKind = JobWorkMaterialKind.Input, Guid? ProcessingExpenseAccountId = null, [MaxLength(2000)] string? Notes = null);
public record JobWorkReceiveInput(DateOnly ReceiptDate, [Range(0.0001, 999999999)] decimal ReceivedQuantity,
    [Range(0, 999999999)] decimal ScrapQuantity = 0m, [Range(0, 999999999)] decimal ProcessingCharges = 0m, [MaxLength(1000)] string? Notes = null);

public record JobWorkLineView(Guid Id, int LineNo, Guid ItemId, string ItemCode, string ItemName, decimal Quantity, decimal UnitCost, decimal TotalCost, string? Notes);
public record JobWorkReceiptView(Guid Id, string ReceiptNumber, DateOnly ReceiptDate, decimal ReceivedQuantity, decimal ScrapQuantity,
    decimal ProcessingCharges, decimal UnitCost, decimal TotalCost, Guid? JournalId, string? Notes);
public record JobWorkOrderView(Guid Id, string Number, Guid BranchId, Guid SupplierId, string SupplierName, string? SupplierGstin,
    Guid SourceWarehouseId, string SourceWarehouseName, Guid TargetWarehouseId, string TargetWarehouseName,
    Guid FinishedItemId, string FinishedItemCode, string FinishedItemName, decimal PlannedOutputQty, decimal ReceivedOutputQty,
    DateOnly DispatchDate, JobWorkMaterialKind MaterialKind, DateOnly StatutoryReturnBy, bool IsOverdue,
    JobWorkStatus Status, Guid? DispatchJournalId, decimal TotalDispatchedCost, decimal TotalReceivedCost, decimal TotalProcessingCharges,
    Guid? ProcessingExpenseAccountId, string? Notes, IReadOnlyList<JobWorkLineView> Lines, IReadOnlyList<JobWorkReceiptView> Receipts);

public record Itc04Row(string ChallanNumber, DateOnly DispatchDate, string JobWorkerName, string? JobWorkerGstin,
    JobWorkMaterialKind MaterialKind, DateOnly StatutoryReturnBy, bool IsOverdue, string FinishedItem,
    decimal DispatchedValue, decimal PlannedOutputQty, decimal ReceivedOutputQty, decimal PendingOutputQty,
    decimal ReceivedValue, decimal ProcessingCharges, JobWorkStatus Status);
public record Itc04Report(DateOnly From, DateOnly To, int TotalChallans, int OverdueChallans,
    decimal TotalDispatchedValue, decimal TotalReceivedValue, decimal PendingValueWithJobWorkers, IReadOnlyList<Itc04Row> Rows);

/// <summary>
/// SAP Subcontracting / Tally Job Work (GST Section 143 / ITC-04):
/// Dispatches raw materials to a job worker (Dr 1149 Stock with Job Worker / Cr 1140 Inventory),
/// receives finished goods back with optional processing charges (Dr 1140 / Cr 1149 + Processing),
/// tracks statutory 1-year / 3-year return deadlines, and produces the GST ITC-04 register.
/// </summary>
public class JobWorkService(
    RajexDbContext db,
    PurchasingSupport support,
    StockEngine stock,
    JournalService journals,
    AuditWriter audit,
    Quality.QualityService quality)
{
    private const string DocType = "JobWorkOrder";
    private const string Prefix = "JW";
    private const string DispatchSource = "JobWorkDispatch";
    private const string ReceiptSource = "JobWorkReceipt";

    public async Task<List<JobWorkOrderView>> ListAsync(Actor actor, JobWorkStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var q = db.JobWorkOrders.AsNoTracking().Include(x => x.Lines).Include(x => x.Receipts).Where(x => x.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        if (status is { } s) q = q.Where(x => x.Status == s);
        var list = await q.OrderByDescending(x => x.DispatchDate).ThenByDescending(x => x.CreatedAt).Take(200).ToListAsync(ct);
        return await ViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<JobWorkOrderView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryView);
        var o = await db.JobWorkOrders.AsNoTracking().Include(x => x.Lines).Include(x => x.Receipts)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Job work order not found.");
        return (await ViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    public async Task<JobWorkOrderView> CreateAsync(Actor actor, JobWorkCreateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("jw.lines", "Add at least one input material line.");
        await support.BranchAsync(actor, input.BranchId, ct);
        await support.SupplierAsync(actor.CompanyId, input.SupplierId, requireActive: true, ct);

        if (!await db.Warehouses.AnyAsync(w => w.Id == input.SourceWarehouseId && w.CompanyId == actor.CompanyId && w.IsActive, ct))
            throw new BusinessRuleException("jw.source_wh", "Source warehouse not found or inactive.");
        if (!await db.Warehouses.AnyAsync(w => w.Id == input.TargetWarehouseId && w.CompanyId == actor.CompanyId && w.IsActive, ct))
            throw new BusinessRuleException("jw.target_wh", "Target warehouse not found or inactive.");
        var fg = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.FinishedItemId && i.CompanyId == actor.CompanyId && i.IsActive && i.Type == ItemType.Stock, ct)
            ?? throw new BusinessRuleException("jw.fg", "Finished item must be an active stock item.");
        var rawIds = input.Lines.Select(l => l.ItemId).Distinct().ToList();
        var rawCount = await db.Items.CountAsync(i => i.CompanyId == actor.CompanyId && rawIds.Contains(i.Id) && i.IsActive && i.Type == ItemType.Stock, ct);
        if (rawCount != rawIds.Count) throw new BusinessRuleException("jw.raw", "All input lines must be active stock items.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var number = await support.NumberAsync(actor.CompanyId, input.BranchId, input.DispatchDate, DocType, Prefix, ct);
        var deadline = input.MaterialKind == JobWorkMaterialKind.CapitalGoods ? input.DispatchDate.AddYears(3) : input.DispatchDate.AddYears(1);

        var order = new JobWorkOrder
        {
            CompanyId = actor.CompanyId, BranchId = input.BranchId, Number = number, SupplierId = input.SupplierId,
            SourceWarehouseId = input.SourceWarehouseId, TargetWarehouseId = input.TargetWarehouseId,
            FinishedItemId = fg.Id, PlannedOutputQty = input.PlannedOutputQty, DispatchDate = input.DispatchDate,
            MaterialKind = input.MaterialKind, StatutoryReturnBy = deadline, Status = JobWorkStatus.Draft,
            ProcessingExpenseAccountId = input.ProcessingExpenseAccountId, Notes = PurchasingSupport.Clean(input.Notes, 2000),
        };
        var lineNo = 0;
        foreach (var l in input.Lines)
        {
            lineNo++;
            order.Lines.Add(new JobWorkIssueLine
            {
                JobWorkOrderId = order.Id, LineNo = lineNo, ItemId = l.ItemId, Quantity = l.Quantity,
                Notes = PurchasingSupport.Clean(l.Notes, 500)
            });
        }
        db.JobWorkOrders.Add(order);
        audit.Add(actor.CompanyId, "job_work.created", nameof(JobWorkOrder), order.Id, new { order.Number, order.SupplierId });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor.CompanyId, [order], ct))[0];
    }

    /// <summary>Issues raw materials to the job worker: Dr 1149 Stock with Job Worker / Cr Inventory.</summary>
    public async Task<JobWorkOrderView> DispatchAsync(Actor actor, Guid id, DateOnly? dispatchDate, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status == JobWorkStatus.Dispatched) return (await ViewsAsync(actor.CompanyId, [o], ct))[0];
        if (o.Status != JobWorkStatus.Draft) throw new BusinessRuleException("jw.state", $"Only draft challans can be dispatched (current: {o.Status}).");

        var dt = dispatchDate ?? o.DispatchDate;
        o.DispatchDate = dt;
        o.StatutoryReturnBy = o.MaterialKind == JobWorkMaterialKind.CapitalGoods ? dt.AddYears(3) : dt.AddYears(1);

        await stock.LockAsync(actor.CompanyId, actor.UserId, o.Lines.Select(l => (l.ItemId, o.SourceWarehouseId)), ct);
        var src = new StockSource(DispatchSource, o.Id, o.Number, o.BranchId, dt);
        var invCredits = new Dictionary<Guid, decimal>();
        decimal totalCost = 0m;

        foreach (var l in o.Lines.OrderBy(x => x.LineNo))
        {
            var moves = await stock.IssueAsync(src, new StockOut(l.ItemId, o.SourceWarehouseId, l.Quantity, null, l.Id, AllowExpired: false), ct);
            var cost = -moves.Sum(m => m.Value);
            l.TotalCost = cost;
            l.UnitCost = l.Quantity > 0 ? Math.Round(cost / l.Quantity, 4, MidpointRounding.AwayFromZero) : 0m;
            totalCost += cost;
            var invAcct = stock.ItemOf(l.ItemId).InventoryAccountId!.Value;
            invCredits[invAcct] = invCredits.GetValueOrDefault(invAcct) + cost;
        }

        o.TotalDispatchedCost = totalCost;
        if (totalCost > 0)
        {
            var jwAcct = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.JobWorkStock, ct);
            var jLines = new List<JournalLineInput> { new(jwAcct, totalCost, 0, $"Materials sent for job work {o.Number}") };
            foreach (var (accId, amt) in invCredits.Where(kv => kv.Value > 0))
                jLines.Add(new(accId, 0, amt, $"Inventory dispatched on job work {o.Number}"));
            var j = await journals.PostSystemJournalAsync(actor, o.BranchId, dt, $"Job work dispatch {o.Number}", o.Number, DispatchSource, o.Id, jLines, ct);
            o.DispatchJournalId = j.Id;
        }

        o.Status = JobWorkStatus.Dispatched;
        audit.Add(actor.CompanyId, "job_work.dispatched", nameof(JobWorkOrder), o.Id, new { o.Number, o.TotalDispatchedCost });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    /// <summary>Receives processed goods back from the job worker: Dr FG Inventory / Cr 1149 Stock with Job Worker (+ Cr Processing Charges).</summary>
    public async Task<JobWorkOrderView> ReceiveAsync(Actor actor, Guid id, JobWorkReceiveInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.InventoryAdjust);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var o = await LockOrderAsync(actor, id, ct);
        if (o.Status is not (JobWorkStatus.Dispatched or JobWorkStatus.PartiallyReceived))
            throw new BusinessRuleException("jw.state", $"Dispatch materials before receiving finished goods (current: {o.Status}).");
        var remainingQty = o.PlannedOutputQty - o.ReceivedOutputQty;
        if (input.ReceivedQuantity > remainingQty)
            throw new BusinessRuleException("jw.over_receive", $"Cannot receive {input.ReceivedQuantity:0.###}; remaining planned output is {remainingQty:0.###}.");

        // Allocate proportional remaining material value (last receipt clears exact remaining balance to avoid rounding drift).
        var isFinal = input.ReceivedQuantity == remainingQty;
        var alreadyClearedMat = o.TotalReceivedCost - o.TotalProcessingCharges;
        var remainingMat = Math.Max(0m, o.TotalDispatchedCost - alreadyClearedMat);
        var matPortion = isFinal
            ? remainingMat
            : Math.Round(o.TotalDispatchedCost * (input.ReceivedQuantity / o.PlannedOutputQty), 2, MidpointRounding.AwayFromZero);
        matPortion = Math.Min(matPortion, remainingMat);
        var totalRecCost = matPortion + input.ProcessingCharges;

        var recNo = $"{o.Number}/R{o.Receipts.Count + 1}";
        var receipt = new JobWorkReceipt
        {
            JobWorkOrderId = o.Id, ReceiptNumber = recNo, ReceiptDate = input.ReceiptDate,
            ReceivedQuantity = input.ReceivedQuantity, ScrapQuantity = input.ScrapQuantity,
            ProcessingCharges = input.ProcessingCharges, TotalCost = totalRecCost,
            UnitCost = Math.Round(totalRecCost / input.ReceivedQuantity, 4, MidpointRounding.AwayFromZero),
            Notes = PurchasingSupport.Clean(input.Notes, 1000)
        };
        db.JobWorkReceipts.Add(receipt);

        await stock.LockAsync(actor.CompanyId, actor.UserId, [(o.FinishedItemId, o.TargetWarehouseId)], ct);
        var fgItem = stock.ItemOf(o.FinishedItemId);
        var src = new StockSource(ReceiptSource, receipt.Id, recNo, o.BranchId, input.ReceiptDate);
        await stock.ReceiveAsync(src, new StockIn(o.FinishedItemId, o.TargetWarehouseId, input.ReceivedQuantity, totalRecCost, null, null, receipt.Id,
            Use: fgItem.InspectionRequired ? Domain.Inventory.StockUse.Quality : Domain.Inventory.StockUse.Unrestricted), ct);
        if (fgItem.InspectionRequired)
            await quality.CreateAutomaticLotAsync(actor, o.BranchId, Domain.Quality.InspectionOrigin.Other, null, null, o.FinishedItemId, o.TargetWarehouseId,
                input.ReceivedQuantity, input.ReceiptDate, $"Opened automatically by job work receipt {recNo}.", ct);

        if (totalRecCost > 0)
        {
            var jwAcct = await support.SystemAccountAsync(actor.CompanyId, AccountSubtype.JobWorkStock, ct);
            var jLines = new List<JournalLineInput> { new(fgItem.InventoryAccountId!.Value, totalRecCost, 0, $"Job work receipt {recNo}") };
            if (matPortion > 0) jLines.Add(new(jwAcct, 0, matPortion, $"Stock cleared from job worker on {recNo}"));
            if (input.ProcessingCharges > 0)
            {
                var procAcct = o.ProcessingExpenseAccountId
                    ?? await db.Accounts.Where(a => a.CompanyId == actor.CompanyId && !a.IsGroup && a.IsActive && a.Code == "2150").Select(a => a.Id).FirstOrDefaultAsync(ct);
                if (procAcct == Guid.Empty) throw new BusinessRuleException("jw.proc_account", "Configure a processing charges ledger on the job work order.");
                jLines.Add(new(procAcct, 0, input.ProcessingCharges, $"Job work processing charges on {recNo}"));
            }
            var j = await journals.PostSystemJournalAsync(actor, o.BranchId, input.ReceiptDate, $"Job work receipt {recNo}", recNo, ReceiptSource, receipt.Id, jLines, ct);
            receipt.JournalId = j.Id;
        }

        o.ReceivedOutputQty += input.ReceivedQuantity;
        o.TotalProcessingCharges += input.ProcessingCharges;
        o.TotalReceivedCost += totalRecCost;
        o.Status = o.ReceivedOutputQty >= o.PlannedOutputQty ? JobWorkStatus.Completed : JobWorkStatus.PartiallyReceived;
        audit.Add(actor.CompanyId, "job_work.received", nameof(JobWorkOrder), o.Id, new { recNo, input.ReceivedQuantity, totalRecCost });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor.CompanyId, [o], ct))[0];
    }

    public async Task<Itc04Report> Itc04ReportAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxView);
        if (to < from) throw new BusinessRuleException("itc04.dates", "'To' date must be on or after 'from' date.");
        var q = db.JobWorkOrders.AsNoTracking().Include(x => x.Lines).Include(x => x.Receipts)
            .Where(x => x.CompanyId == actor.CompanyId && x.Status != JobWorkStatus.Draft && x.Status != JobWorkStatus.Cancelled
                && x.DispatchDate >= from && x.DispatchDate <= to);
        if (actor.BranchScope is { } scope) q = q.Where(x => scope.Contains(x.BranchId));
        var list = await q.OrderBy(x => x.DispatchDate).ThenBy(x => x.Number).ToListAsync(ct);
        var views = await ViewsAsync(actor.CompanyId, list, ct);
        var rows = views.Select(v => new Itc04Row(v.Number, v.DispatchDate, v.SupplierName, v.SupplierGstin, v.MaterialKind,
            v.StatutoryReturnBy, v.IsOverdue, $"{v.FinishedItemCode} · {v.FinishedItemName}", v.TotalDispatchedCost,
            v.PlannedOutputQty, v.ReceivedOutputQty, Math.Max(0m, v.PlannedOutputQty - v.ReceivedOutputQty),
            v.TotalReceivedCost, v.TotalProcessingCharges, v.Status)).ToList();
        var pendingVal = views.Sum(v => Math.Max(0m, v.TotalDispatchedCost - (v.TotalReceivedCost - v.TotalProcessingCharges)));
        return new(from, to, rows.Count, rows.Count(r => r.IsOverdue), rows.Sum(r => r.DispatchedValue), rows.Sum(r => r.ReceivedValue), pendingVal, rows);
    }

    private async Task<JobWorkOrder> LockOrderAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("job_work_orders", id, ct);
        var o = await db.JobWorkOrders.Include(x => x.Lines).Include(x => x.Receipts)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (o is null || !actor.CanAccessBranch(o.BranchId)) throw new NotFoundException("Job work order not found.");
        return o;
    }

    private async Task<List<JobWorkOrderView>> ViewsAsync(Guid companyId, List<JobWorkOrder> list, CancellationToken ct)
    {
        if (list.Count == 0) return [];
        var supIds = list.Select(x => x.SupplierId).Distinct().ToList();
        var whIds = list.SelectMany(x => new[] { x.SourceWarehouseId, x.TargetWarehouseId }).Distinct().ToList();
        var itemIds = list.Select(x => x.FinishedItemId).Concat(list.SelectMany(x => x.Lines.Select(l => l.ItemId))).Distinct().ToList();
        var sups = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Name, ct);
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        return list.Select(o =>
        {
            sups.TryGetValue(o.SupplierId, out var sup);
            items.TryGetValue(o.FinishedItemId, out var fg);
            var open = o.Status is JobWorkStatus.Dispatched or JobWorkStatus.PartiallyReceived;
            return new JobWorkOrderView(o.Id, o.Number, o.BranchId, o.SupplierId, sup?.Name ?? "", sup?.Gstin,
                o.SourceWarehouseId, whs.GetValueOrDefault(o.SourceWarehouseId, ""),
                o.TargetWarehouseId, whs.GetValueOrDefault(o.TargetWarehouseId, ""),
                o.FinishedItemId, fg?.Code ?? "", fg?.Name ?? "", o.PlannedOutputQty, o.ReceivedOutputQty,
                o.DispatchDate, o.MaterialKind, o.StatutoryReturnBy, open && today > o.StatutoryReturnBy,
                o.Status, o.DispatchJournalId, o.TotalDispatchedCost, o.TotalReceivedCost, o.TotalProcessingCharges,
                o.ProcessingExpenseAccountId, o.Notes,
                o.Lines.OrderBy(l => l.LineNo).Select(l =>
                {
                    items.TryGetValue(l.ItemId, out var it);
                    return new JobWorkLineView(l.Id, l.LineNo, l.ItemId, it?.Code ?? "", it?.Name ?? "", l.Quantity, l.UnitCost, l.TotalCost, l.Notes);
                }).ToList(),
                o.Receipts.OrderBy(r => r.ReceiptDate).Select(r =>
                    new JobWorkReceiptView(r.Id, r.ReceiptNumber, r.ReceiptDate, r.ReceivedQuantity, r.ScrapQuantity, r.ProcessingCharges, r.UnitCost, r.TotalCost, r.JournalId, r.Notes)).ToList());
        }).ToList();
    }
}
