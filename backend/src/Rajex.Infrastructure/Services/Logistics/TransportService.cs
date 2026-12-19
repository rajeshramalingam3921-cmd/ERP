using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Logistics;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Logistics;

public record CarrierInput([Required, RegularExpression("^[A-Za-z0-9_-]{1,20}$")] string Code, [Required, MaxLength(200)] string Name, TransportMode Mode,
    [MaxLength(15)] string? Gstin, [MaxLength(30)] string? Phone, bool IsActive = true);
public record CarrierView(Guid Id, string Code, string Name, TransportMode Mode, string? Gstin, string? Phone, bool IsActive);

public record ShipmentInput(Guid BranchId, Guid CarrierId, DateOnly PlannedDate, DateOnly ExpectedDeliveryDate, [MaxLength(20)] string? VehicleNumber,
    [MaxLength(100)] string? DriverName, [MaxLength(30)] string? DriverPhone, [MaxLength(50)] string? LrNumber, decimal FreightAmount, FreightTerms FreightTerms,
    [MaxLength(1000)] string? Notes, [Required] IReadOnlyList<Guid> DeliveryIds);
public record PodInput(DateOnly DeliveredOn, [Required, MaxLength(100)] string ReceivedBy, [MaxLength(500)] string? Note);
public record ShipmentDeliveryView(Guid DeliveryId, string? Number, DateOnly DeliveryDate, string CustomerName, DeliveryStatus Status, string? ShippingAddress);
public record ShipmentView(Guid Id, string? Number, Guid BranchId, Guid CarrierId, string CarrierName, TransportMode Mode, DateOnly PlannedDate, DateOnly ExpectedDeliveryDate,
    string? VehicleNumber, string? DriverName, string? DriverPhone, string? LrNumber, decimal FreightAmount, FreightTerms FreightTerms, ShipmentStatus Status,
    DateTimeOffset? DispatchedAt, DateOnly? DeliveredOn, string? PodReceivedBy, string? PodNote, string? CancelReason, string? Notes, bool Late,
    IReadOnlyList<ShipmentDeliveryView> Deliveries);
public record OpenDeliveryView(Guid Id, string? Number, Guid BranchId, DateOnly DeliveryDate, string CustomerName, string? ShippingAddress);
public record CarrierPerformanceRow(Guid CarrierId, string CarrierName, TransportMode Mode, int Shipments, int Delivered, int OnTime, decimal? OnTimePercent,
    decimal? AverageTransitDays, decimal Freight, int Deliveries, decimal? FreightPerDelivery);
public record TransportReport(DateOnly From, DateOnly To, IReadOnlyList<CarrierPerformanceRow> Carriers, int InTransit, int LateInTransit, decimal Freight, string Explanation);

/// <summary>
/// Transport management (TM): carriers and shipments that carry dispatched deliveries from planning, through transit, to proof of delivery.
/// Freight is recorded for planning and carrier comparison only; the transporter's bill is booked through purchasing, so nothing is posted here.
/// </summary>
public class TransportService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const string DocType = "SHIPMENT";
    private static readonly Regex GstinPattern = new("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$", RegexOptions.Compiled);

    // -------------------- Carriers --------------------

    public async Task<List<CarrierView>> CarriersAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        return await db.Carriers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code)
            .Select(c => new CarrierView(c.Id, c.Code, c.Name, c.Mode, c.Gstin, c.Phone, c.IsActive)).ToListAsync(ct);
    }

    public async Task<CarrierView> SaveCarrierAsync(Actor actor, Guid? id, CarrierInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("carrier.mode", "Unknown transport mode.");
        var gstin = PurchasingSupport.Clean(input.Gstin, 15)?.ToUpperInvariant();
        if (gstin is not null && !GstinPattern.IsMatch(gstin)) throw new BusinessRuleException("carrier.gstin", "GSTIN is 15 characters, like 33ABCDE1234F1Z5.");
        var code = input.Code.Trim().ToUpperInvariant();
        Carrier c;
        if (id is null) { c = new Carrier { CompanyId = actor.CompanyId }; db.Carriers.Add(c); }
        else c = await db.Carriers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Carrier not found.");
        c.Code = code; c.Name = PurchasingSupport.Clean(input.Name, 200) ?? throw new BusinessRuleException("carrier.name", "Name is required.");
        c.Mode = input.Mode; c.Gstin = gstin; c.Phone = PurchasingSupport.Clean(input.Phone, 30); c.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "carrier.created" : "carrier.updated", nameof(Carrier), c.Id, new { c.Code, c.Mode });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex)) { throw new BusinessRuleException("carrier.duplicate_code", $"Carrier code '{code}' already exists."); }
        return new(c.Id, c.Code, c.Name, c.Mode, c.Gstin, c.Phone, c.IsActive);
    }

    // -------------------- Shipments --------------------

    /// <summary>Dispatched deliveries that are not on a planned or moving shipment yet.</summary>
    public async Task<List<OpenDeliveryView>> OpenDeliveriesAsync(Actor actor, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.Deliveries.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId && d.Status == DeliveryStatus.Dispatched
            && !db.ShipmentDeliveries.Any(s => s.DeliveryId == d.Id && s.Active));
        if (actor.BranchScope is { } scope) q = q.Where(d => scope.Contains(d.BranchId));
        if (branchId is { } b) q = q.Where(d => d.BranchId == b);
        return await (from d in q.OrderBy(d => d.DeliveryDate).ThenBy(d => d.Number).Take(300)
                      join c in db.Customers on d.CustomerId equals c.Id
                      select new OpenDeliveryView(d.Id, d.Number, d.BranchId, d.DeliveryDate, c.Name, d.ShippingAddress)).ToListAsync(ct);
    }

    public async Task<Paged<ShipmentView>> ListAsync(Actor actor, ShipmentStatus? status, Guid? carrierId, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var q = db.Shipments.AsNoTracking().Include(s => s.Deliveries).Where(s => s.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(s => scope.Contains(s.BranchId));
        if (status is { } st) q = q.Where(s => s.Status == st);
        if (carrierId is { } c) q = q.Where(s => s.CarrierId == c);
        var total = await q.CountAsync(ct);
        var list = await q.OrderByDescending(s => s.PlannedDate).ThenByDescending(s => s.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new(await ViewsAsync(list, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<ShipmentView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        return (await ViewsAsync([await LoadAsync(actor, id, false, ct)], ct))[0];
    }

    public async Task<(ShipmentView View, bool Replayed)> CreateAsync(Actor actor, ShipmentInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        if (key is not null && await db.Shipments.AsNoTracking().Include(s => s.Deliveries).FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId && s.IdempotencyKey == key, ct) is { } prior)
            return ((await ViewsAsync([prior], ct))[0], true);
        var branch = await support.BranchAsync(actor, input.BranchId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = new Shipment { CompanyId = actor.CompanyId, BranchId = branch.Id, Status = ShipmentStatus.Planned, IdempotencyKey = key };
        await ApplyAsync(actor, s, input, ct);
        s.Number = await support.NumberAsync(actor.CompanyId, s.BranchId, input.PlannedDate, DocType, "SHP", ct);
        db.Shipments.Add(s);
        audit.Add(actor.CompanyId, "shipment.created", nameof(Shipment), s.Id, new { s.Number, s.CarrierId, deliveries = s.Deliveries.Count, s.FreightAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.Shipments.AsNoTracking().Include(x => x.Deliveries).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } again)
                return ((await ViewsAsync([again], ct))[0], true);
            throw new ConflictException("shipment.delivery_taken", "A delivery was put on another shipment meanwhile; reload and try again.");
        }
        return ((await ViewsAsync([s], ct))[0], false);
    }

    public async Task<ShipmentView> UpdateAsync(Actor actor, Guid id, ShipmentInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LoadAsync(actor, id, true, ct);
        if (s.Status != ShipmentStatus.Planned) throw new BusinessRuleException("shipment.state", $"A shipment {Label(s.Status)} cannot be edited.");
        if (input.BranchId != s.BranchId) throw new BusinessRuleException("shipment.branch", "The branch of a shipment cannot change.");
        await ApplyAsync(actor, s, input, ct);
        audit.Add(actor.CompanyId, "shipment.updated", nameof(Shipment), s.Id, new { s.Number, deliveries = s.Deliveries.Count, s.FreightAmount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("shipment.concurrent", "The shipment was changed meanwhile; reload it."); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        { throw new ConflictException("shipment.delivery_taken", "A delivery was put on another shipment meanwhile; reload and try again."); }
        return (await ViewsAsync([s], ct))[0];
    }

    /// <summary>The vehicle leaves: the shipment is in transit, and each delivery records the transporter, vehicle and LR number when it has none.</summary>
    public async Task<ShipmentView> DispatchAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LoadAsync(actor, id, true, ct);
        if (s.Status == ShipmentStatus.InTransit) return (await ViewsAsync([s], ct))[0];
        if (s.Status != ShipmentStatus.Planned) throw new BusinessRuleException("shipment.state", $"A shipment {Label(s.Status)} cannot be dispatched.");
        if (string.IsNullOrWhiteSpace(s.VehicleNumber) && string.IsNullOrWhiteSpace(s.LrNumber))
            throw new BusinessRuleException("shipment.vehicle", "Record the vehicle number or the LR / docket number before dispatch.");
        var ids = s.Deliveries.Where(d => d.Active).Select(d => d.DeliveryId).ToList();
        var deliveries = await db.Deliveries.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        if (deliveries.FirstOrDefault(d => d.Status != DeliveryStatus.Dispatched) is { } bad)
            throw new BusinessRuleException("shipment.delivery_state", $"Delivery {bad.Number} is {bad.Status}; take it off the shipment first.");
        var carrier = await db.Carriers.AsNoTracking().FirstAsync(c => c.Id == s.CarrierId, ct);
        foreach (var d in deliveries)
        {
            d.Transporter ??= carrier.Name.Truncate(100);
            d.VehicleNumber ??= s.VehicleNumber;
            d.TrackingNumber ??= s.LrNumber;
        }
        s.Status = ShipmentStatus.InTransit; s.DispatchedAt = DateTimeOffset.UtcNow;
        audit.Add(actor.CompanyId, "shipment.dispatched", nameof(Shipment), s.Id, new { s.Number, s.VehicleNumber, s.LrNumber });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("shipment.concurrent", "The shipment was changed meanwhile; reload it."); }
        return (await ViewsAsync([s], ct))[0];
    }

    /// <summary>Proof of delivery for the whole consignment; every delivery on it is confirmed delivered with the same date and receiver.</summary>
    public async Task<ShipmentView> DeliverAsync(Actor actor, Guid id, PodInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LoadAsync(actor, id, true, ct);
        if (s.Status != ShipmentStatus.InTransit) throw new BusinessRuleException("shipment.state", $"Only a shipment in transit can be delivered; this one is {Label(s.Status)}.");
        if (input.DeliveredOn < s.PlannedDate) throw new BusinessRuleException("shipment.dates", "Delivered-on cannot be before the planned dispatch date.");
        if (input.DeliveredOn > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) throw new BusinessRuleException("shipment.dates", "Delivered-on cannot be in the future.");
        var receiver = PurchasingSupport.Clean(input.ReceivedBy, 100) ?? throw new BusinessRuleException("shipment.pod", "Record who received the goods.");
        var ids = s.Deliveries.Where(d => d.Active).Select(d => d.DeliveryId).ToList();
        foreach (var d in await db.Deliveries.Where(d => ids.Contains(d.Id) && d.Status == DeliveryStatus.Dispatched).ToListAsync(ct))
        {
            if (input.DeliveredOn < d.DeliveryDate) throw new BusinessRuleException("shipment.dates", $"Delivery {d.Number} was dispatched on {d.DeliveryDate:dd-MMM-yyyy}.");
            d.Status = DeliveryStatus.Delivered; d.DeliveredOn = input.DeliveredOn; d.ReceivedBy = receiver;
            audit.Add(actor.CompanyId, "delivery.delivered", nameof(Delivery), d.Id, new { d.DeliveredOn, d.ReceivedBy, shipment = s.Number });
        }
        s.Status = ShipmentStatus.Delivered; s.DeliveredOn = input.DeliveredOn; s.PodReceivedBy = receiver; s.PodNote = PurchasingSupport.Clean(input.Note, 500);
        audit.Add(actor.CompanyId, "shipment.delivered", nameof(Shipment), s.Id, new { s.Number, s.DeliveredOn, s.PodReceivedBy });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("shipment.concurrent", "The shipment was changed meanwhile; reload it."); }
        return (await ViewsAsync([s], ct))[0];
    }

    /// <summary>A planned or moving shipment is cancelled; its deliveries are freed for another shipment and stay dispatched.</summary>
    public async Task<ShipmentView> CancelAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await LoadAsync(actor, id, true, ct);
        if (s.Status is ShipmentStatus.Delivered or ShipmentStatus.Cancelled) throw new BusinessRuleException("shipment.state", $"A shipment {Label(s.Status)} cannot be cancelled.");
        s.CancelReason = PurchasingSupport.Clean(reason, 500) ?? throw new BusinessRuleException("shipment.reason", "Give a reason.");
        s.Status = ShipmentStatus.Cancelled;
        foreach (var d in s.Deliveries) d.Active = false;
        audit.Add(actor.CompanyId, "shipment.cancelled", nameof(Shipment), s.Id, new { s.Number, s.CancelReason });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("shipment.concurrent", "The shipment was changed meanwhile; reload it."); }
        return (await ViewsAsync([s], ct))[0];
    }

    // -------------------- Report --------------------

    public async Task<TransportReport> ReportAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        if (to < from || to.DayNumber - from.DayNumber > 731) throw new BusinessRuleException("transport.period", "Choose a period of up to two years.");
        var q = db.Shipments.AsNoTracking().Include(s => s.Deliveries).Where(s => s.CompanyId == actor.CompanyId && s.Status != ShipmentStatus.Cancelled);
        if (actor.BranchScope is { } scope) q = q.Where(s => scope.Contains(s.BranchId));
        var all = await q.Where(s => (s.PlannedDate >= from && s.PlannedDate <= to) || s.Status == ShipmentStatus.InTransit).ToListAsync(ct);
        var inPeriod = all.Where(s => s.PlannedDate >= from && s.PlannedDate <= to).ToList();
        var carriers = await db.Carriers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).ToDictionaryAsync(c => c.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rows = inPeriod.GroupBy(s => s.CarrierId).Select(g =>
        {
            var delivered = g.Where(s => s.Status == ShipmentStatus.Delivered).ToList();
            var onTime = delivered.Count(s => s.DeliveredOn <= s.ExpectedDeliveryDate);
            var deliveries = g.Sum(s => s.Deliveries.Count(d => d.Active));
            var freight = g.Sum(s => s.FreightAmount);
            var c = carriers[g.Key];
            return new CarrierPerformanceRow(c.Id, c.Name, c.Mode, g.Count(), delivered.Count, onTime,
                delivered.Count == 0 ? null : Math.Round(100m * onTime / delivered.Count, 1),
                delivered.Count == 0 ? null : Math.Round((decimal)delivered.Average(s => s.DeliveredOn!.Value.DayNumber - s.PlannedDate.DayNumber), 1),
                freight, deliveries, deliveries == 0 ? null : Math.Round(freight / deliveries, 2));
        }).OrderByDescending(r => r.Freight).ThenBy(r => r.CarrierName).ToList();
        var moving = all.Where(s => s.Status == ShipmentStatus.InTransit).ToList();
        return new(from, to, rows, moving.Count, moving.Count(s => s.ExpectedDeliveryDate < today), inPeriod.Sum(s => s.FreightAmount),
            "Shipments planned in the period, by carrier. On time means delivered on or before the expected date; transit days run from the planned " +
            "dispatch date to proof of delivery. Freight is as recorded on the shipments; the transporter's bills are booked in purchasing.");
    }

    // -------------------- Helpers --------------------

    private async Task ApplyAsync(Actor actor, Shipment s, ShipmentInput input, CancellationToken ct)
    {
        var carrier = await db.Carriers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CarrierId && c.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("shipment.carrier", "Carrier not found.");
        if (!carrier.IsActive && carrier.Id != s.CarrierId) throw new BusinessRuleException("shipment.carrier", $"{carrier.Name} is inactive.");
        if (input.ExpectedDeliveryDate < input.PlannedDate) throw new BusinessRuleException("shipment.dates", "Expected delivery cannot be before the planned dispatch.");
        if (input.FreightAmount < 0 || decimal.Round(input.FreightAmount, 2) != input.FreightAmount || input.FreightAmount > 99_99_99_999m)
            throw new BusinessRuleException("shipment.freight", "Freight is a non-negative amount with at most 2 decimals.");
        if (!Enum.IsDefined(input.FreightTerms)) throw new BusinessRuleException("shipment.freight_terms", "Unknown freight terms.");
        var ids = (input.DeliveryIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > 100) throw new BusinessRuleException("shipment.deliveries", "Put 1 to 100 dispatched deliveries on a shipment.");
        foreach (var dId in ids.Order()) await support.LockAsync("deliveries", dId, ct);
        var deliveries = await db.Deliveries.AsNoTracking().Where(d => ids.Contains(d.Id) && d.CompanyId == actor.CompanyId).ToListAsync(ct);
        if (deliveries.Count != ids.Count) throw new BusinessRuleException("shipment.deliveries", "A delivery was not found.");
        foreach (var d in deliveries)
        {
            if (d.BranchId != s.BranchId) throw new BusinessRuleException("shipment.branch", $"Delivery {d.Number} belongs to another branch.");
            if (d.Status != DeliveryStatus.Dispatched) throw new BusinessRuleException("shipment.delivery_state", $"Delivery {d.Number} is {d.Status}; only dispatched deliveries are shipped.");
            if (d.DeliveryDate > input.PlannedDate) throw new BusinessRuleException("shipment.dates", $"Delivery {d.Number} is dated after the planned dispatch.");
        }
        var taken = await db.ShipmentDeliveries.AsNoTracking().Where(x => ids.Contains(x.DeliveryId) && x.Active && x.ShipmentId != s.Id).Select(x => x.DeliveryId).ToListAsync(ct);
        if (taken.Count > 0)
            throw new BusinessRuleException("shipment.delivery_taken", $"Delivery {deliveries.First(d => d.Id == taken[0]).Number} is already on another shipment.");

        s.CarrierId = carrier.Id; s.PlannedDate = input.PlannedDate; s.ExpectedDeliveryDate = input.ExpectedDeliveryDate;
        s.VehicleNumber = PurchasingSupport.Clean(input.VehicleNumber, 20)?.ToUpperInvariant().Replace(" ", "");
        s.DriverName = PurchasingSupport.Clean(input.DriverName, 100); s.DriverPhone = PurchasingSupport.Clean(input.DriverPhone, 30);
        s.LrNumber = PurchasingSupport.Clean(input.LrNumber, 50); s.FreightAmount = input.FreightAmount; s.FreightTerms = input.FreightTerms;
        s.Notes = PurchasingSupport.Clean(input.Notes, 1000);

        foreach (var gone in s.Deliveries.Where(x => !ids.Contains(x.DeliveryId)).ToList())
        {
            s.Deliveries.Remove(gone);
            db.ShipmentDeliveries.Remove(gone);
        }
        foreach (var dId in ids.Where(i => s.Deliveries.All(x => x.DeliveryId != i)))
        {
            var link = new ShipmentDelivery { ShipmentId = s.Id, DeliveryId = dId };
            db.ShipmentDeliveries.Add(link);
            if (!s.Deliveries.Contains(link)) s.Deliveries.Add(link);
        }
    }

    private async Task<Shipment> LoadAsync(Actor actor, Guid id, bool track, CancellationToken ct)
    {
        if (track) await support.LockAsync("shipments", id, ct);
        var q = db.Shipments.Include(s => s.Deliveries).Where(s => s.Id == id && s.CompanyId == actor.CompanyId);
        var s = await (track ? q : q.AsNoTracking()).FirstOrDefaultAsync(ct);
        if (s is null || !actor.CanAccessBranch(s.BranchId)) throw new NotFoundException("Shipment not found.");
        return s;
    }

    private static string Label(ShipmentStatus s) => s switch
    {
        ShipmentStatus.InTransit => "in transit", ShipmentStatus.Delivered => "already delivered", ShipmentStatus.Cancelled => "that is cancelled", _ => "being planned",
    };

    private async Task<List<ShipmentView>> ViewsAsync(IReadOnlyList<Shipment> list, CancellationToken ct)
    {
        var carrierIds = list.Select(s => s.CarrierId).Distinct().ToList();
        var carriers = await db.Carriers.AsNoTracking().Where(c => carrierIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var dIds = list.SelectMany(s => s.Deliveries.Select(d => d.DeliveryId)).Distinct().ToList();
        var deliveries = await (from d in db.Deliveries.AsNoTracking().Where(d => dIds.Contains(d.Id))
                                join c in db.Customers on d.CustomerId equals c.Id
                                select new ShipmentDeliveryView(d.Id, d.Number, d.DeliveryDate, c.Name, d.Status, d.ShippingAddress)).ToDictionaryAsync(d => d.DeliveryId, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return list.Select(s =>
        {
            var c = carriers[s.CarrierId];
            var late = s.Status == ShipmentStatus.Delivered ? s.DeliveredOn > s.ExpectedDeliveryDate
                : s.Status is ShipmentStatus.Planned or ShipmentStatus.InTransit && s.ExpectedDeliveryDate < today;
            var shown = s.Status == ShipmentStatus.Cancelled ? s.Deliveries : s.Deliveries.Where(d => d.Active);
            return new ShipmentView(s.Id, s.Number, s.BranchId, s.CarrierId, c.Name, c.Mode, s.PlannedDate, s.ExpectedDeliveryDate, s.VehicleNumber, s.DriverName,
                s.DriverPhone, s.LrNumber, s.FreightAmount, s.FreightTerms, s.Status, s.DispatchedAt, s.DeliveredOn, s.PodReceivedBy, s.PodNote, s.CancelReason, s.Notes, late,
                shown.Where(d => deliveries.ContainsKey(d.DeliveryId)).Select(d => deliveries[d.DeliveryId]).OrderBy(d => d.Number).ToList());
        }).ToList();
    }
}
