using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Quality;
using Rajex.Infrastructure.Persistence;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Quality;

public record CharacteristicInput([Required, MaxLength(200)] string Name, CharacteristicKind Kind, decimal? LowerLimit, decimal? UpperLimit, [MaxLength(20)] string? Unit);
public record InspectionPlanInput([Required, MaxLength(50)] List<CharacteristicInput> Characteristics);
public record InspectionPlanView(Guid ItemId, string ItemCode, string ItemName, IReadOnlyList<CharacteristicInput> Characteristics);

public record InspectionLotInput(InspectionOrigin Origin, Guid ItemId, Guid? BranchId, Guid? GoodsReceiptId, Guid? ProductionOrderId, decimal Quantity, decimal SampleSize,
    DateOnly InspectionDate, [MaxLength(1000)] string? Notes, [MaxLength(50)] List<CharacteristicInput>? Characteristics);
public record ResultInput(Guid CharacteristicId, decimal? MeasuredValue, bool? Passed, [MaxLength(500)] string? Remarks);
public record ResultsInput([Required, MaxLength(50)] List<ResultInput> Results);
public record DecisionInput(decimal AcceptedQuantity, decimal RejectedQuantity, [MaxLength(500)] string? Note);
public record ReleaseBlockedInput(decimal Quantity, [Required, MaxLength(500)] string Note);

public record CharacteristicView(Guid Id, int LineNo, string Name, CharacteristicKind Kind, decimal? LowerLimit, decimal? UpperLimit, string? Unit,
    decimal? MeasuredValue, bool? Passed, CharacteristicResult Result, string? Remarks);
public record InspectionLotView(Guid Id, string? Number, Guid BranchId, InspectionOrigin Origin, Guid? GoodsReceiptId, string? ReceiptNumber, Guid? ProductionOrderId,
    string? ProductionOrderNumber, Guid ItemId, string ItemCode, string ItemName, decimal Quantity, decimal SampleSize, DateOnly InspectionDate, InspectionStatus Status,
    decimal AcceptedQuantity, decimal RejectedQuantity, string? DecisionNote, DateTimeOffset? DecidedAt, string? Notes, int Failed, int Pending,
    IReadOnlyList<CharacteristicView> Characteristics, IReadOnlyList<Guid> NonConformanceIds,
    Guid? WarehouseId = null, string? WarehouseCode = null, bool Automatic = false, decimal HeldQuantity = 0, decimal BlockedQuantity = 0, decimal ReleasedFromBlocked = 0,
    IReadOnlyList<LotNcrView>? NonConformances = null);
/// <summary>A non-conformance raised from an inspection lot, as the lot shows it.</summary>
public record LotNcrView(Guid Id, string? Number, NcrStatus Status);

public record NcrInput(Guid? InspectionLotId, Guid? ItemId, Guid? SupplierId, Guid? BranchId, decimal? Quantity, DateOnly ReportedDate, [Required, MaxLength(200)] string Title,
    [MaxLength(2000)] string? Description, NcrSeverity Severity);
public record NcrUpdateInput([MaxLength(2000)] string? Description, NcrSeverity Severity, NcrDisposition Disposition, [MaxLength(2000)] string? RootCause);
public record CapaInput(CapaKind Kind, [Required, MaxLength(1000)] string Description, [MaxLength(100)] string? Owner, DateOnly? DueDate);
public record CapaDoneInput([Required, MaxLength(1000)] string Outcome);
public record CloseNcrInput([MaxLength(1000)] string? Note);
public record CapaView(Guid Id, int LineNo, CapaKind Kind, string Description, string? Owner, DateOnly? DueDate, CapaStatus Status, string? Outcome, DateTimeOffset? CompletedAt, bool Overdue);
public record NcrView(Guid Id, string? Number, Guid BranchId, Guid? InspectionLotId, string? LotNumber, Guid? ItemId, string? ItemCode, Guid? SupplierId, string? SupplierName,
    decimal? Quantity, DateOnly ReportedDate, string Title, string? Description, NcrSeverity Severity, NcrStatus Status, NcrDisposition Disposition, string? RootCause,
    string? ClosureNote, DateTimeOffset? ClosedAt, DateTimeOffset CreatedAt, IReadOnlyList<CapaView> Actions);

public record GaugeInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, [MaxLength(100)] string? Location,
    int IntervalDays, [MaxLength(1000)] string? Notes, bool Retired = false);
public record CalibrationInput(DateOnly CalibrationDate, bool Passed, [MaxLength(60)] string? CertificateNo, [MaxLength(100)] string? PerformedBy, [MaxLength(500)] string? Notes);
public record CalibrationView(Guid Id, DateOnly CalibrationDate, bool Passed, string? CertificateNo, string? PerformedBy, string? Notes, DateTimeOffset CreatedAt);
public record GaugeView(Guid Id, string Code, string Name, string? Location, int IntervalDays, DateOnly? LastCalibrated, DateOnly? NextDue, GaugeStatus Status,
    bool Due, string? Notes, IReadOnlyList<CalibrationView> History);

public record QualitySummary(int OpenLots, int LotsDecided, decimal AcceptedQuantity, decimal RejectedQuantity, decimal? AcceptancePercent, int OpenNcrs, int OverdueActions,
    int GaugesDue, IReadOnlyList<SupplierQuality> Suppliers);
public record SupplierQuality(Guid SupplierId, string SupplierName, int Lots, decimal Accepted, decimal Rejected, decimal? RejectPercent, int Ncrs);

/// <summary>
/// Quality management: inspection plans per item, inspection lots with results and a usage decision, non-conformance reports with
/// CAPA actions, and gauge calibration.
/// Stock: receipts of inspection-required items land in quality stock with an automatic lot; the usage decision releases the accepted
/// quantity and moves the rejected quantity to blocked stock (for any lot tied to a warehouse). Quantity and value on hand do not change,
/// so the ledger is untouched; blocked goods leave by a supplier debit note, a scrap stock adjustment, or a quality release.
/// </summary>
public class QualityService(RajexDbContext db, PurchasingSupport support, AuditWriter audit, StockEngine stock)
{
    public const string LotDocType = "INSPECTION_LOT";
    public const string NcrDocType = "NCR";

    // ---------------------------------------------------------------- inspection plans

    public async Task<InspectionPlanView> PlanAsync(Actor actor, Guid itemId, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Item not found.");
        var chars = await db.InspectionPlanCharacteristics.AsNoTracking().Where(c => c.ItemId == itemId).OrderBy(c => c.Sequence)
            .Select(c => new CharacteristicInput(c.Name, c.Kind, c.LowerLimit, c.UpperLimit, c.Unit)).ToListAsync(ct);
        return new InspectionPlanView(item.Id, item.Code, item.Name, chars);
    }

    public async Task<InspectionPlanView> SavePlanAsync(Actor actor, Guid itemId, InspectionPlanInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Item not found.");
        var chars = ValidateCharacteristics(input.Characteristics ?? []);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.InspectionPlanCharacteristics.Where(c => c.ItemId == itemId).ExecuteDeleteAsync(ct);
        var n = 0;
        foreach (var c in chars)
            db.InspectionPlanCharacteristics.Add(new InspectionPlanCharacteristic { CompanyId = actor.CompanyId, ItemId = itemId, Sequence = ++n, Name = c.Name, Kind = c.Kind,
                LowerLimit = c.LowerLimit, UpperLimit = c.UpperLimit, Unit = c.Unit });
        audit.Add(actor.CompanyId, "inspection_plan.saved", "Item", itemId, new { item.Code, Characteristics = n });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await PlanAsync(actor, itemId, ct);
    }

    private static List<CharacteristicInput> ValidateCharacteristics(IEnumerable<CharacteristicInput> list)
    {
        var result = new List<CharacteristicInput>();
        foreach (var c in list)
        {
            var name = PurchasingSupport.Clean(c.Name, 200) ?? throw new BusinessRuleException("inspection.characteristic", "Each characteristic needs a name.");
            if (!Enum.IsDefined(c.Kind)) throw new BusinessRuleException("inspection.characteristic", $"{name}: unknown kind.");
            if (c.Kind == CharacteristicKind.Measured)
            {
                if (c.LowerLimit is null && c.UpperLimit is null) throw new BusinessRuleException("inspection.limits", $"{name}: a measured characteristic needs a lower or upper limit.");
                if (c.LowerLimit is { } lo && c.UpperLimit is { } hi && lo > hi) throw new BusinessRuleException("inspection.limits", $"{name}: the lower limit is above the upper limit.");
                result.Add(c with { Name = name, Unit = PurchasingSupport.Clean(c.Unit, 20) });
            }
            else result.Add(new CharacteristicInput(name, c.Kind, null, null, null));
        }
        if (result.Select(r => r.Name.ToUpperInvariant()).Distinct().Count() != result.Count) throw new BusinessRuleException("inspection.characteristic", "Characteristic names must be different.");
        return result;
    }

    // ---------------------------------------------------------------- inspection lots

    public async Task<Paged<InspectionLotView>> LotsAsync(Actor actor, InspectionStatus? status, Guid? itemId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var q = db.InspectionLots.AsNoTracking().Include(l => l.Characteristics).Where(l => l.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(l => scope.Contains(l.BranchId));
        if (status is { } s) q = q.Where(l => l.Status == s);
        if (itemId is { } i) q = q.Where(l => l.ItemId == i);
        var total = await q.CountAsync(ct);
        var list = await q.OrderByDescending(l => l.InspectionDate).ThenByDescending(l => l.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new(await LotViewsAsync(list, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<InspectionLotView> LotAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        return (await LotViewsAsync([await LoadLotAsync(actor, id, track: false, ct)], ct))[0];
    }

    public async Task<(InspectionLotView View, bool Replayed)> CreateLotAsync(Actor actor, InspectionLotInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        if (key is not null && await db.InspectionLots.AsNoTracking().Include(l => l.Characteristics).FirstOrDefaultAsync(l => l.CompanyId == actor.CompanyId && l.IdempotencyKey == key, ct) is { } prior)
            return ((await LotViewsAsync([prior], ct))[0], true);
        if (!Enum.IsDefined(input.Origin)) throw new BusinessRuleException("inspection.origin", "Unknown inspection origin.");
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == input.ItemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("inspection.item", "Item not found.");
        if (input.Quantity <= 0 || decimal.Round(input.Quantity, 3) != input.Quantity) throw new BusinessRuleException("inspection.quantity", "The lot quantity must be more than zero (up to 3 decimals).");
        if (input.SampleSize <= 0 || input.SampleSize > input.Quantity || decimal.Round(input.SampleSize, 3) != input.SampleSize)
            throw new BusinessRuleException("inspection.sample", "The sample must be more than zero and not more than the lot.");
        Guid branchId;
        Guid? warehouseId = null;
        if (input.GoodsReceiptId is { } grnId)
        {
            if (input.Origin != InspectionOrigin.Incoming) throw new BusinessRuleException("inspection.origin", "A goods receipt is inspected as an incoming lot.");
            var grn = await db.GoodsReceipts.AsNoTracking().FirstOrDefaultAsync(g => g.Id == grnId && g.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("inspection.receipt", "Goods receipt not found.");
            if (grn.Status != ReceiptStatus.Posted) throw new BusinessRuleException("inspection.receipt", "Only posted goods receipts can be inspected.");
            var received = (await (from l in db.GoodsReceiptLines.AsNoTracking()
                                   join pl in db.PurchaseOrderLines.AsNoTracking() on l.PurchaseOrderLineId equals pl.Id
                                   where l.GoodsReceiptId == grnId && pl.ItemId == item.Id
                                   select new { l.Quantity, pl.UnitFactor }).ToListAsync(ct))
                .Sum(x => InventoryRules.StockQuantity(x.Quantity, x.UnitFactor));
            if (received == 0) throw new BusinessRuleException("inspection.receipt_item", $"{item.Code} is not on that goods receipt.");
            var already = await db.InspectionLots.Where(l => l.GoodsReceiptId == grnId && l.ItemId == item.Id && l.Status != InspectionStatus.Cancelled).SumAsync(l => (decimal?)l.Quantity, ct) ?? 0;
            if (already + input.Quantity > received)
                throw new BusinessRuleException("inspection.receipt_quantity", $"Only {received - already} of {item.Code} on that receipt is left to inspect.");
            branchId = grn.BranchId;
            warehouseId = item.Type == ItemType.Stock ? grn.WarehouseId : null;
        }
        else if (input.ProductionOrderId is { } poId)
        {
            if (input.Origin is not (InspectionOrigin.InProcess or InspectionOrigin.Final)) throw new BusinessRuleException("inspection.origin", "A production order is inspected in process or as final inspection.");
            var po = await db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == poId && o.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("inspection.production_order", "Production order not found.");
            if (po.FinishedItemId != item.Id) throw new BusinessRuleException("inspection.production_item", "The item is not the order's finished item.");
            if (po.Status is Domain.Manufacturing.ProductionOrderStatus.Draft or Domain.Manufacturing.ProductionOrderStatus.PendingApproval or Domain.Manufacturing.ProductionOrderStatus.Cancelled)
                throw new BusinessRuleException("inspection.production_order", $"A {po.Status} production order cannot be inspected.");
            branchId = po.BranchId;
            if (input.Origin == InspectionOrigin.Final && po.Status == Domain.Manufacturing.ProductionOrderStatus.Completed) warehouseId = po.TargetWarehouseId;
        }
        else
        {
            if (input.Origin == InspectionOrigin.Incoming) throw new BusinessRuleException("inspection.receipt", "Choose the goods receipt for an incoming inspection.");
            branchId = input.BranchId ?? throw new BusinessRuleException("inspection.branch", "Choose the branch.");
        }
        actor.RequireBranch(branchId);
        var chars = input.Characteristics is { Count: > 0 } given ? ValidateCharacteristics(given)
            : await db.InspectionPlanCharacteristics.AsNoTracking().Where(c => c.ItemId == item.Id).OrderBy(c => c.Sequence)
                .Select(c => new CharacteristicInput(c.Name, c.Kind, c.LowerLimit, c.UpperLimit, c.Unit)).ToListAsync(ct);
        if (chars.Count == 0) throw new BusinessRuleException("inspection.no_characteristics", $"{item.Code} has no inspection plan; add characteristics to the lot or to the item's plan.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lot = new InspectionLot
        {
            CompanyId = actor.CompanyId, BranchId = branchId, Origin = input.Origin, GoodsReceiptId = input.GoodsReceiptId, ProductionOrderId = input.ProductionOrderId,
            ItemId = item.Id, WarehouseId = warehouseId, Quantity = input.Quantity, SampleSize = input.SampleSize, InspectionDate = input.InspectionDate, Status = InspectionStatus.Open,
            Notes = PurchasingSupport.Clean(input.Notes, 1000), IdempotencyKey = key,
        };
        var n = 0;
        foreach (var c in chars)
            lot.Characteristics.Add(new InspectionCharacteristic { LotId = lot.Id, LineNo = ++n, Name = c.Name, Kind = c.Kind, LowerLimit = c.LowerLimit, UpperLimit = c.UpperLimit,
                Unit = c.Unit, Result = CharacteristicResult.Pending });
        lot.Number = await support.NumberAsync(actor.CompanyId, branchId, input.InspectionDate, LotDocType, "QL", ct);
        db.InspectionLots.Add(lot);
        audit.Add(actor.CompanyId, "inspection_lot.created", nameof(InspectionLot), lot.Id, new { lot.Number, item.Code, lot.Quantity });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.InspectionLots.AsNoTracking().Include(l => l.Characteristics).FirstAsync(l => l.CompanyId == actor.CompanyId && l.IdempotencyKey == key, ct);
            return ((await LotViewsAsync([winner], ct))[0], true);
        }
        return ((await LotViewsAsync([lot], ct))[0], false);
    }

    public async Task<InspectionLotView> RecordResultsAsync(Actor actor, Guid id, ResultsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var lot = await LoadLotAsync(actor, id, track: true, ct);
        if (lot.Status != InspectionStatus.Open) throw new BusinessRuleException("inspection.decided", "Results cannot change after the usage decision.");
        foreach (var r in input.Results ?? [])
        {
            var c = lot.Characteristics.FirstOrDefault(x => x.Id == r.CharacteristicId) ?? throw new BusinessRuleException("inspection.characteristic", "A characteristic does not belong to this lot.");
            c.Remarks = PurchasingSupport.Clean(r.Remarks, 500);
            if (c.Kind == CharacteristicKind.Measured)
            {
                if (r.Passed is not null) throw new BusinessRuleException("inspection.result", $"{c.Name}: enter the measured value; the result follows from the limits.");
                c.MeasuredValue = r.MeasuredValue is { } v ? decimal.Round(v, 4) : null;
                c.Passed = null;
                c.Result = c.MeasuredValue is not { } m ? CharacteristicResult.Pending
                    : (c.LowerLimit is { } lo && m < lo) || (c.UpperLimit is { } hi && m > hi) ? CharacteristicResult.Fail : CharacteristicResult.Pass;
            }
            else
            {
                if (r.MeasuredValue is not null) throw new BusinessRuleException("inspection.result", $"{c.Name}: record pass or fail.");
                c.Passed = r.Passed;
                c.Result = r.Passed switch { true => CharacteristicResult.Pass, false => CharacteristicResult.Fail, null => CharacteristicResult.Pending };
            }
        }
        lot.UpdatedAt = DateTimeOffset.UtcNow; lot.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "inspection_lot.results", nameof(InspectionLot), lot.Id, new { Failed = lot.Characteristics.Count(c => c.Result == CharacteristicResult.Fail) });
        await db.SaveChangesAsync(ct);
        return (await LotViewsAsync([lot], ct))[0];
    }

    /// <summary>The usage decision: how much of the lot is accepted and rejected. Accepting a lot that failed a check needs a note.</summary>
    public async Task<InspectionLotView> DecideAsync(Actor actor, Guid id, DecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var lot = await LoadLotAsync(actor, id, track: true, ct);
        if (lot.Status != InspectionStatus.Open) throw new BusinessRuleException("inspection.decided", "This lot already has a usage decision.");
        if (lot.Characteristics.Any(c => c.Result == CharacteristicResult.Pending)) throw new BusinessRuleException("inspection.pending", "Record every characteristic before deciding.");
        if (input.AcceptedQuantity < 0 || input.RejectedQuantity < 0 || input.AcceptedQuantity + input.RejectedQuantity != lot.Quantity
            || decimal.Round(input.AcceptedQuantity, 3) != input.AcceptedQuantity)
            throw new BusinessRuleException("inspection.decision_quantity", $"Accepted and rejected quantities must add up to the lot quantity ({lot.Quantity}).");
        var note = PurchasingSupport.Clean(input.Note, 500);
        if (lot.Characteristics.Any(c => c.Result == CharacteristicResult.Fail) && input.AcceptedQuantity > 0 && note is null)
            throw new BusinessRuleException("inspection.deviation_note", "A check failed: explain why any quantity is accepted (deviation or concession).");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await support.LockAsync("inspection_lots", lot.Id, ct);
        await db.Entry(lot).ReloadAsync(ct);
        if (lot.Status != InspectionStatus.Open) throw new BusinessRuleException("inspection.decided", "This lot already has a usage decision.");
        lot.AcceptedQuantity = input.AcceptedQuantity; lot.RejectedQuantity = input.RejectedQuantity; lot.DecisionNote = note;
        lot.Status = input.RejectedQuantity == 0 ? InspectionStatus.Accepted : input.AcceptedQuantity == 0 ? InspectionStatus.Rejected : InspectionStatus.PartiallyAccepted;
        lot.DecidedBy = actor.UserId; lot.DecidedAt = DateTimeOffset.UtcNow;
        if (lot.WarehouseId is { } wh)
        {
            // Accepted quantity leaves quality stock first; rejected quantity is blocked, from quality stock and then from free stock
            // (a lot raised after the goods were already free). What has been used meanwhile cannot be blocked; the lot records what was.
            await stock.LockAsync(actor.CompanyId, actor.UserId, [(lot.ItemId, wh)], ct);
            var b = stock.LockedBalance(lot.ItemId, wh);
            var held = Math.Min(lot.HeldQuantity, b.QualityQuantity);
            var release = Math.Min(input.AcceptedQuantity, held);
            stock.ChangeUse(lot.ItemId, wh, release, StockUse.Quality, StockUse.Unrestricted);
            var blockFromHeld = Math.Min(input.RejectedQuantity, held - release);
            stock.ChangeUse(lot.ItemId, wh, blockFromHeld, StockUse.Quality, StockUse.Blocked);
            stock.ChangeUse(lot.ItemId, wh, held - release - blockFromHeld, StockUse.Quality, StockUse.Unrestricted);
            var blockFree = Math.Min(input.RejectedQuantity - blockFromHeld, b.UnrestrictedQuantity);
            stock.ChangeUse(lot.ItemId, wh, blockFree, StockUse.Unrestricted, StockUse.Blocked);
            lot.BlockedQuantity = blockFromHeld + blockFree;
            lot.HeldQuantity = 0;
        }
        audit.Add(actor.CompanyId, "inspection_lot.decided", nameof(InspectionLot), lot.Id,
            new { lot.Number, lot.Status, lot.AcceptedQuantity, lot.RejectedQuantity, lot.BlockedQuantity });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await LotViewsAsync([lot], ct))[0];
    }

    /// <summary>Quality releases rejected goods from blocked stock (used as is, or reworked). Needs a reason; recorded on the lot and the audit log.</summary>
    public async Task<InspectionLotView> ReleaseBlockedAsync(Actor actor, Guid id, ReleaseBlockedInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var note = PurchasingSupport.Clean(input.Note, 500) ?? throw new BusinessRuleException("inspection.release_note", "Give the reason for releasing blocked stock.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var lot = await LoadLotAsync(actor, id, track: true, ct);
        await support.LockAsync("inspection_lots", lot.Id, ct);
        await db.Entry(lot).ReloadAsync(ct);
        if (lot.WarehouseId is not { } wh || lot.BlockedQuantity == 0) throw new BusinessRuleException("inspection.not_blocked", "This lot put no stock in blocked stock.");
        var left = lot.BlockedQuantity - lot.ReleasedFromBlocked;
        if (input.Quantity <= 0 || input.Quantity > left || decimal.Round(input.Quantity, 3) != input.Quantity)
            throw new BusinessRuleException("inspection.release_quantity", $"Release between 0 and {left:0.###}.");
        await stock.LockAsync(actor.CompanyId, actor.UserId, [(lot.ItemId, wh)], ct);
        stock.ChangeUse(lot.ItemId, wh, input.Quantity, StockUse.Blocked, StockUse.Unrestricted);
        lot.ReleasedFromBlocked += input.Quantity;
        lot.UpdatedAt = DateTimeOffset.UtcNow; lot.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "inspection_lot.blocked_released", nameof(InspectionLot), lot.Id, new { lot.Number, input.Quantity, Note = note });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await LotViewsAsync([lot], ct))[0];
    }

    /// <summary>
    /// Opens a lot for stock that a posting just received into quality stock (inspection-required items). Called inside the posting's
    /// transaction; the posting has already checked the user's rights. Characteristics come from the item's plan (none is allowed: the
    /// decision is still a person's).
    /// </summary>
    public async Task CreateAutomaticLotAsync(Actor actor, Guid branchId, InspectionOrigin origin, Guid? goodsReceiptId, Guid? productionOrderId, Guid itemId,
        Guid warehouseId, decimal quantity, DateOnly date, string? notes, CancellationToken ct)
    {
        var chars = await db.InspectionPlanCharacteristics.AsNoTracking().Where(c => c.ItemId == itemId && c.CompanyId == actor.CompanyId).OrderBy(c => c.Sequence).ToListAsync(ct);
        var lot = new InspectionLot
        {
            CompanyId = actor.CompanyId, BranchId = branchId, Origin = origin, GoodsReceiptId = goodsReceiptId, ProductionOrderId = productionOrderId, ItemId = itemId,
            WarehouseId = warehouseId, HeldQuantity = quantity, Automatic = true, Quantity = quantity, SampleSize = Math.Min(1, quantity), InspectionDate = date,
            Status = InspectionStatus.Open, Notes = notes,
        };
        var n = 0;
        foreach (var c in chars)
            lot.Characteristics.Add(new InspectionCharacteristic { LotId = lot.Id, LineNo = ++n, Name = c.Name, Kind = c.Kind, LowerLimit = c.LowerLimit,
                UpperLimit = c.UpperLimit, Unit = c.Unit, Result = CharacteristicResult.Pending });
        lot.Number = await support.NumberAsync(actor.CompanyId, branchId, date, LotDocType, "QL", ct);
        db.InspectionLots.Add(lot);
        audit.Add(actor.CompanyId, "inspection_lot.created", nameof(InspectionLot), lot.Id, new { lot.Number, ItemId = itemId, lot.Quantity, Automatic = true });
    }

    /// <summary>
    /// Before a receipt or production completion is cancelled: cancels its open automatic lots (their stock is reversed out of quality
    /// stock by the caller). Lots are never deleted. A lot with a usage decision, results or an NCR stops the cancellation.
    /// </summary>
    public async Task CancelAutomaticLotsAsync(Guid companyId, Guid? goodsReceiptId, Guid? productionOrderId, string reason, CancellationToken ct)
    {
        var lots = await db.InspectionLots.Include(l => l.Characteristics)
            .Where(l => l.CompanyId == companyId && l.Automatic && l.Status != InspectionStatus.Cancelled
                        && ((goodsReceiptId != null && l.GoodsReceiptId == goodsReceiptId) || (productionOrderId != null && l.ProductionOrderId == productionOrderId)))
            .ToListAsync(ct);
        foreach (var l in lots)
        {
            if (l.Status != InspectionStatus.Open)
                throw new BusinessRuleException("inspection.decided_lot", $"Inspection lot {l.Number} already has a usage decision; this document can no longer be cancelled.");
            if (l.Characteristics.Any(c => c.Result != CharacteristicResult.Pending))
                throw new BusinessRuleException("inspection.results_recorded", $"Inspection lot {l.Number} has results recorded; this document can no longer be cancelled.");
            if (await db.NonConformances.AnyAsync(n => n.InspectionLotId == l.Id, ct))
                throw new BusinessRuleException("inspection.lot_has_ncr", $"Inspection lot {l.Number} has a non-conformance report; this document can no longer be cancelled.");
            l.Status = InspectionStatus.Cancelled;
            l.HeldQuantity = 0;
            l.DecisionNote = PurchasingSupport.Clean($"Cancelled with its source document: {reason}", 500);
            l.DecidedAt = DateTimeOffset.UtcNow;
            l.UpdatedAt = DateTimeOffset.UtcNow;
            audit.Add(companyId, "inspection_lot.cancelled", nameof(InspectionLot), l.Id, new { l.Number, Reason = reason });
        }
    }

    private async Task<InspectionLot> LoadLotAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        var q = db.InspectionLots.Include(l => l.Characteristics).Where(l => l.Id == id && l.CompanyId == actor.CompanyId);
        var lot = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (lot is null || !actor.CanAccessBranch(lot.BranchId)) throw new NotFoundException("Inspection lot not found.");
        return lot;
    }

    private async Task<List<InspectionLotView>> LotViewsAsync(IReadOnlyList<InspectionLot> list, CancellationToken ct)
    {
        var itemIds = list.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var grnIds = list.Where(l => l.GoodsReceiptId != null).Select(l => l.GoodsReceiptId!.Value).ToList();
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => grnIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Number, ct);
        var poIds = list.Where(l => l.ProductionOrderId != null).Select(l => l.ProductionOrderId!.Value).ToList();
        var pos = await db.ProductionOrders.AsNoTracking().Where(o => poIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number, ct);
        var whIds = list.Where(l => l.WarehouseId != null).Select(l => l.WarehouseId!.Value).Distinct().ToList();
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.Code, ct);
        var lotIds = list.Select(l => l.Id).ToList();
        var ncrs = (await db.NonConformances.AsNoTracking().Where(n => n.InspectionLotId != null && lotIds.Contains(n.InspectionLotId!.Value))
            .OrderBy(n => n.CreatedAt).Select(n => new { Lot = n.InspectionLotId!.Value, View = new LotNcrView(n.Id, n.Number, n.Status) }).ToListAsync(ct)).ToLookup(x => x.Lot, x => x.View);
        return list.Select(l => new InspectionLotView(l.Id, l.Number, l.BranchId, l.Origin, l.GoodsReceiptId, l.GoodsReceiptId is { } g ? grns.GetValueOrDefault(g) : null,
            l.ProductionOrderId, l.ProductionOrderId is { } p ? pos.GetValueOrDefault(p) : null, l.ItemId, items[l.ItemId].Code, items[l.ItemId].Name, l.Quantity, l.SampleSize,
            l.InspectionDate, l.Status, l.AcceptedQuantity, l.RejectedQuantity, l.DecisionNote, l.DecidedAt, l.Notes,
            l.Characteristics.Count(c => c.Result == CharacteristicResult.Fail), l.Characteristics.Count(c => c.Result == CharacteristicResult.Pending),
            l.Characteristics.OrderBy(c => c.LineNo).Select(c => new CharacteristicView(c.Id, c.LineNo, c.Name, c.Kind, c.LowerLimit, c.UpperLimit, c.Unit, c.MeasuredValue,
                c.Passed, c.Result, c.Remarks)).ToList(), ncrs[l.Id].Select(n => n.Id).ToList(),
            l.WarehouseId, l.WarehouseId is { } w ? whs.GetValueOrDefault(w) : null, l.Automatic, l.HeldQuantity, l.BlockedQuantity, l.ReleasedFromBlocked,
            ncrs[l.Id].ToList())).ToList();
    }

    // ---------------------------------------------------------------- non-conformance and CAPA

    public async Task<List<NcrView>> NcrsAsync(Actor actor, NcrStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var q = db.NonConformances.AsNoTracking().Include(n => n.Actions).Where(n => n.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(n => scope.Contains(n.BranchId));
        if (status is { } s) q = q.Where(n => n.Status == s);
        return await NcrViewsAsync(await q.OrderByDescending(n => n.ReportedDate).ThenByDescending(n => n.CreatedAt).Take(500).ToListAsync(ct), ct);
    }

    public async Task<NcrView> NcrAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        return (await NcrViewsAsync([await LoadNcrAsync(actor, id, false, ct)], ct))[0];
    }

    public async Task<NcrView> CreateNcrAsync(Actor actor, NcrInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var title = PurchasingSupport.Clean(input.Title, 200) ?? throw new BusinessRuleException("ncr.title", "Give the non-conformance a title.");
        if (!Enum.IsDefined(input.Severity)) throw new BusinessRuleException("ncr.severity", "Unknown severity.");
        if (input.Quantity is { } q && (q <= 0 || decimal.Round(q, 3) != q)) throw new BusinessRuleException("ncr.quantity", "The quantity must be more than zero.");
        Guid branchId; Guid? itemId = input.ItemId; Guid? supplierId = input.SupplierId;
        if (input.InspectionLotId is { } lotId)
        {
            var lot = await LoadLotAsync(actor, lotId, false, ct);
            if (itemId is { } i && i != lot.ItemId) throw new BusinessRuleException("ncr.item", "The item does not match the inspection lot.");
            itemId = lot.ItemId; branchId = lot.BranchId;
            if (lot.GoodsReceiptId is { } grnId && supplierId is null)
                supplierId = await db.GoodsReceipts.Where(g => g.Id == grnId).Select(g => (Guid?)g.SupplierId).FirstAsync(ct);
        }
        else branchId = input.BranchId ?? throw new BusinessRuleException("ncr.branch", "Choose the branch.");
        actor.RequireBranch(branchId);
        if (itemId is { } it && !await db.Items.AnyAsync(x => x.Id == it && x.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("ncr.item", "Item not found.");
        if (supplierId is { } sp && !await db.Suppliers.AnyAsync(x => x.Id == sp && x.CompanyId == actor.CompanyId, ct)) throw new BusinessRuleException("ncr.supplier", "Supplier not found.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var n = new NonConformance
        {
            CompanyId = actor.CompanyId, BranchId = branchId, InspectionLotId = input.InspectionLotId, ItemId = itemId, SupplierId = supplierId, Quantity = input.Quantity,
            ReportedDate = input.ReportedDate, Title = title, Description = PurchasingSupport.Clean(input.Description, 2000), Severity = input.Severity, Status = NcrStatus.Open,
        };
        n.Number = await support.NumberAsync(actor.CompanyId, branchId, input.ReportedDate, NcrDocType, "NCR", ct);
        db.NonConformances.Add(n);
        audit.Add(actor.CompanyId, "ncr.created", nameof(NonConformance), n.Id, new { n.Number, n.Severity });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await NcrViewsAsync([n], ct))[0];
    }

    public async Task<NcrView> UpdateNcrAsync(Actor actor, Guid id, NcrUpdateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var n = await LoadNcrAsync(actor, id, true, ct);
        EnsureOpen(n);
        if (!Enum.IsDefined(input.Severity) || !Enum.IsDefined(input.Disposition)) throw new BusinessRuleException("ncr.value", "Unknown severity or disposition.");
        n.Description = PurchasingSupport.Clean(input.Description, 2000); n.Severity = input.Severity; n.Disposition = input.Disposition;
        n.RootCause = PurchasingSupport.Clean(input.RootCause, 2000);
        n.UpdatedAt = DateTimeOffset.UtcNow; n.UpdatedBy = actor.UserId;
        audit.Add(actor.CompanyId, "ncr.updated", nameof(NonConformance), n.Id, new { n.Severity, n.Disposition });
        await db.SaveChangesAsync(ct);
        return (await NcrViewsAsync([n], ct))[0];
    }

    public async Task<NcrView> AddActionAsync(Actor actor, Guid id, CapaInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var n = await LoadNcrAsync(actor, id, true, ct);
        EnsureOpen(n);
        if (!Enum.IsDefined(input.Kind)) throw new BusinessRuleException("capa.kind", "Unknown action kind.");
        var a = new CapaAction
        {
            NcrId = n.Id, LineNo = n.Actions.Count == 0 ? 1 : n.Actions.Max(x => x.LineNo) + 1, Kind = input.Kind, Status = CapaStatus.Open,
            Description = PurchasingSupport.Clean(input.Description, 1000) ?? throw new BusinessRuleException("capa.description", "Describe the action."),
            Owner = PurchasingSupport.Clean(input.Owner, 100), DueDate = input.DueDate,
        };
        db.CapaActions.Add(a);
        audit.Add(actor.CompanyId, "capa.added", nameof(NonConformance), n.Id, new { a.Kind, a.Owner, a.DueDate });
        await db.SaveChangesAsync(ct);
        return await NcrAsync(actor, id, ct);
    }

    public async Task<NcrView> CompleteActionAsync(Actor actor, Guid id, Guid actionId, CapaDoneInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var n = await LoadNcrAsync(actor, id, true, ct);
        EnsureOpen(n);
        var a = n.Actions.FirstOrDefault(x => x.Id == actionId) ?? throw new NotFoundException("Action not found.");
        if (a.Status == CapaStatus.Done) return (await NcrViewsAsync([n], ct))[0];
        a.Outcome = PurchasingSupport.Clean(input.Outcome, 1000) ?? throw new BusinessRuleException("capa.outcome", "Record what was done.");
        a.Status = CapaStatus.Done; a.CompletedBy = actor.UserId; a.CompletedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "capa.completed", nameof(NonConformance), n.Id, new { a.LineNo });
        await db.SaveChangesAsync(ct);
        return (await NcrViewsAsync([n], ct))[0];
    }

    /// <summary>Closing needs a root cause, a disposition, at least one corrective action, and every action done.</summary>
    public async Task<NcrView> CloseNcrAsync(Actor actor, Guid id, CloseNcrInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var n = await LoadNcrAsync(actor, id, true, ct);
        if (n.Status == NcrStatus.Closed) return (await NcrViewsAsync([n], ct))[0];
        EnsureOpen(n);
        if (n.RootCause is null) throw new BusinessRuleException("ncr.root_cause", "Record the root cause before closing.");
        if (n.Disposition == NcrDisposition.None) throw new BusinessRuleException("ncr.disposition", "Decide what happens to the goods before closing.");
        if (!n.Actions.Any(a => a.Kind == CapaKind.Corrective)) throw new BusinessRuleException("ncr.no_corrective_action", "Add at least one corrective action.");
        if (n.Actions.Any(a => a.Status != CapaStatus.Done)) throw new BusinessRuleException("ncr.open_actions", "Complete every CAPA action before closing.");
        n.Status = NcrStatus.Closed; n.ClosureNote = PurchasingSupport.Clean(input.Note, 1000); n.ClosedBy = actor.UserId; n.ClosedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "ncr.closed", nameof(NonConformance), n.Id, new { n.Number });
        await db.SaveChangesAsync(ct);
        return (await NcrViewsAsync([n], ct))[0];
    }

    public async Task<NcrView> CancelNcrAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var n = await LoadNcrAsync(actor, id, true, ct);
        if (n.Status == NcrStatus.Cancelled) return (await NcrViewsAsync([n], ct))[0];
        EnsureOpen(n);
        n.Status = NcrStatus.Cancelled; n.ClosureNote = PurchasingSupport.Clean(reason, 1000) ?? throw new BusinessRuleException("ncr.reason_required", "Give a reason.");
        n.ClosedBy = actor.UserId; n.ClosedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "ncr.cancelled", nameof(NonConformance), n.Id, new { n.Number });
        await db.SaveChangesAsync(ct);
        return (await NcrViewsAsync([n], ct))[0];
    }

    private static void EnsureOpen(NonConformance n)
    {
        if (n.Status != NcrStatus.Open) throw new BusinessRuleException("ncr.closed", $"A {n.Status.ToString().ToLowerInvariant()} non-conformance cannot change.");
    }

    private async Task<NonConformance> LoadNcrAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        var q = db.NonConformances.Include(n => n.Actions).Where(n => n.Id == id && n.CompanyId == actor.CompanyId);
        var n = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (n is null || !actor.CanAccessBranch(n.BranchId)) throw new NotFoundException("Non-conformance not found.");
        return n;
    }

    private async Task<List<NcrView>> NcrViewsAsync(IReadOnlyList<NonConformance> list, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var lotIds = list.Where(n => n.InspectionLotId != null).Select(n => n.InspectionLotId!.Value).ToList();
        var lots = await db.InspectionLots.AsNoTracking().Where(l => lotIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Number, ct);
        var itemIds = list.Where(n => n.ItemId != null).Select(n => n.ItemId!.Value).ToList();
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code, ct);
        var supIds = list.Where(n => n.SupplierId != null).Select(n => n.SupplierId!.Value).ToList();
        var sups = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        return list.Select(n => new NcrView(n.Id, n.Number, n.BranchId, n.InspectionLotId, n.InspectionLotId is { } l ? lots.GetValueOrDefault(l) : null, n.ItemId,
            n.ItemId is { } i ? items.GetValueOrDefault(i) : null, n.SupplierId, n.SupplierId is { } s ? sups.GetValueOrDefault(s) : null, n.Quantity, n.ReportedDate, n.Title,
            n.Description, n.Severity, n.Status, n.Disposition, n.RootCause, n.ClosureNote, n.ClosedAt, n.CreatedAt,
            n.Actions.OrderBy(a => a.LineNo).Select(a => new CapaView(a.Id, a.LineNo, a.Kind, a.Description, a.Owner, a.DueDate, a.Status, a.Outcome, a.CompletedAt,
                a.Status == CapaStatus.Open && a.DueDate is { } d && d < today)).ToList())).ToList();
    }

    // ---------------------------------------------------------------- gauges and calibration

    public async Task<List<GaugeView>> GaugesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var gauges = await db.Gauges.AsNoTracking().Where(g => g.CompanyId == actor.CompanyId).OrderBy(g => g.Code).ToListAsync(ct);
        var ids = gauges.Select(g => g.Id).ToList();
        var history = (await db.CalibrationRecords.AsNoTracking().Where(r => ids.Contains(r.GaugeId)).OrderByDescending(r => r.CalibrationDate).ThenByDescending(r => r.CreatedAt)
            .ToListAsync(ct)).ToLookup(r => r.GaugeId);
        return gauges.Select(g => GaugeView(g, history[g.Id])).ToList();
    }

    public async Task<GaugeView> SaveGaugeAsync(Actor actor, Guid? id, GaugeInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (input.IntervalDays is < 1 or > 3650) throw new BusinessRuleException("gauge.interval", "The calibration interval is 1 to 3650 days.");
        if (await db.Gauges.AnyAsync(g => g.CompanyId == actor.CompanyId && g.Code == code && g.Id != id, ct))
            throw new ConflictException("gauge.duplicate_code", $"Gauge code '{code}' is already used.");
        Gauge g;
        if (id is null) { g = new Gauge { CompanyId = actor.CompanyId, Status = GaugeStatus.OutOfCalibration }; db.Gauges.Add(g); }
        else g = await db.Gauges.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Gauge not found.");
        g.Code = code; g.Name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("gauge.name", "Name is required.");
        g.Location = PurchasingSupport.Clean(input.Location, 100); g.IntervalDays = input.IntervalDays; g.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        if (input.Retired) g.Status = GaugeStatus.Retired;
        else if (g.Status == GaugeStatus.Retired) g.Status = GaugeStatus.OutOfCalibration; // returning to use needs a fresh calibration
        audit.Add(actor.CompanyId, id is null ? "gauge.created" : "gauge.updated", nameof(Gauge), g.Id, new { g.Code, g.IntervalDays, g.Status });
        await db.SaveChangesAsync(ct);
        return GaugeView(g, await db.CalibrationRecords.AsNoTracking().Where(r => r.GaugeId == g.Id).OrderByDescending(r => r.CalibrationDate).ToListAsync(ct));
    }

    /// <summary>A pass resets the due date; a fail puts the gauge out of calibration until a later pass.</summary>
    public async Task<GaugeView> CalibrateAsync(Actor actor, Guid id, CalibrationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityManage);
        var g = await db.Gauges.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Gauge not found.");
        if (g.Status == GaugeStatus.Retired) throw new BusinessRuleException("gauge.retired", "A retired gauge is not calibrated.");
        if (input.CalibrationDate > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1)) throw new BusinessRuleException("gauge.date", "A calibration cannot be dated in the future.");
        if (g.LastCalibrated is { } last && input.CalibrationDate < last) throw new BusinessRuleException("gauge.date", "A later calibration is already recorded.");
        db.CalibrationRecords.Add(new CalibrationRecord { CompanyId = actor.CompanyId, GaugeId = g.Id, CalibrationDate = input.CalibrationDate, Passed = input.Passed,
            CertificateNo = PurchasingSupport.Clean(input.CertificateNo, 60), PerformedBy = PurchasingSupport.Clean(input.PerformedBy, 100), Notes = PurchasingSupport.Clean(input.Notes, 500) });
        if (input.Passed) { g.LastCalibrated = input.CalibrationDate; g.Status = GaugeStatus.Active; }
        else g.Status = GaugeStatus.OutOfCalibration;
        audit.Add(actor.CompanyId, "gauge.calibrated", nameof(Gauge), g.Id, new { input.CalibrationDate, input.Passed, input.CertificateNo });
        await db.SaveChangesAsync(ct);
        return GaugeView(g, await db.CalibrationRecords.AsNoTracking().Where(r => r.GaugeId == g.Id).OrderByDescending(r => r.CalibrationDate).ThenByDescending(r => r.CreatedAt).ToListAsync(ct));
    }

    private static GaugeView GaugeView(Gauge g, IEnumerable<CalibrationRecord> history)
    {
        var next = g.LastCalibrated?.AddDays(g.IntervalDays);
        var due = g.Status != GaugeStatus.Retired && (g.Status == GaugeStatus.OutOfCalibration || next is null || next <= DateOnly.FromDateTime(DateTime.UtcNow));
        return new GaugeView(g.Id, g.Code, g.Name, g.Location, g.IntervalDays, g.LastCalibrated, next, g.Status, due, g.Notes,
            history.Select(r => new CalibrationView(r.Id, r.CalibrationDate, r.Passed, r.CertificateNo, r.PerformedBy, r.Notes, r.CreatedAt)).ToList());
    }

    // ---------------------------------------------------------------- summary

    public async Task<QualitySummary> SummaryAsync(Actor actor, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        actor.Require(Permissions.QualityView);
        var lots = db.InspectionLots.AsNoTracking().Where(l => l.CompanyId == actor.CompanyId);
        var ncrs = db.NonConformances.AsNoTracking().Where(n => n.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) { lots = lots.Where(l => scope.Contains(l.BranchId)); ncrs = ncrs.Where(n => scope.Contains(n.BranchId)); }
        var openLots = await lots.CountAsync(l => l.Status == InspectionStatus.Open, ct);
        var decided = await lots.Where(l => l.Status != InspectionStatus.Open && l.Status != InspectionStatus.Cancelled && l.InspectionDate >= start && l.InspectionDate <= end)
            .Select(l => new { l.AcceptedQuantity, l.RejectedQuantity, l.GoodsReceiptId }).ToListAsync(ct);
        var acc = decided.Sum(d => d.AcceptedQuantity); var rej = decided.Sum(d => d.RejectedQuantity);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var openNcrs = await ncrs.CountAsync(n => n.Status == NcrStatus.Open, ct);
        var overdue = await ncrs.Where(n => n.Status == NcrStatus.Open).SelectMany(n => n.Actions).CountAsync(a => a.Status == CapaStatus.Open && a.DueDate < today, ct);
        var gauges = await GaugesAsync(actor, ct);
        var supplierLots = await (from l in lots
                                  join g in db.GoodsReceipts.AsNoTracking() on l.GoodsReceiptId equals g.Id
                                  join s in db.Suppliers.AsNoTracking() on g.SupplierId equals s.Id
                                  where l.Status != InspectionStatus.Open && l.Status != InspectionStatus.Cancelled && l.InspectionDate >= start && l.InspectionDate <= end
                                  select new { s.Id, s.Name, l.AcceptedQuantity, l.RejectedQuantity }).ToListAsync(ct);
        var supplierNcrs = await ncrs.Where(n => n.SupplierId != null && n.ReportedDate >= start && n.ReportedDate <= end)
            .GroupBy(n => n.SupplierId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var suppliers = supplierLots.GroupBy(x => (x.Id, x.Name)).Select(g =>
        {
            decimal a = g.Sum(x => x.AcceptedQuantity), r = g.Sum(x => x.RejectedQuantity);
            return new SupplierQuality(g.Key.Id, g.Key.Name, g.Count(), a, r, a + r == 0 ? null : decimal.Round(r * 100m / (a + r), 2), supplierNcrs.GetValueOrDefault(g.Key.Id));
        }).OrderByDescending(s => s.RejectPercent).ToList();
        return new QualitySummary(openLots, decided.Count, acc, rej, acc + rej == 0 ? null : decimal.Round(acc * 100m / (acc + rej), 2), openNcrs, overdue,
            gauges.Count(g => g.Due), suppliers);
    }
}
