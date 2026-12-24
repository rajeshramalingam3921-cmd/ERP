using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Logistics;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Phase3;

public record BoardDelivery(Guid Id, string? Number, Guid BranchId, DateOnly DeliveryDate, int AgeDays, string CustomerName, string? ShippingAddress);
public record BoardShipment(Guid Id, string? Number, Guid BranchId, string CarrierName, DateOnly PlannedDate, DateOnly ExpectedDeliveryDate, ShipmentStatus Status,
    string? VehicleNumber, int Deliveries, decimal FreightAmount, bool OnTrip, bool Late);
public record BoardTrip(Guid Id, string Number, Guid BranchId, string? Vehicle, string? DriverName, DateOnly PlannedDate, TripStatus Status, string Origin,
    string Destination, int Shipments);
/// <summary>The dispatch planning board (17): what is waiting to ship, what is planned, and what is on the road.</summary>
public record DispatchBoardView(DateOnly Today, IReadOnlyList<BoardDelivery> AwaitingShipment, IReadOnlyList<BoardShipment> Shipments,
    IReadOnlyList<BoardTrip> Trips, string Explanation);

public record FreightMonthRow(string Month, decimal Freight, decimal Fuel, decimal TollAndOther, decimal Total, int Shipments, int Trips);
public record FreightCarrierRow(Guid CarrierId, string CarrierName, TransportMode Mode, int Shipments, decimal Freight, decimal? FreightPerShipment);
public record FreightVehicleRow(Guid? VehicleId, [property: ServerText] string Vehicle, int Trips, decimal Fuel, decimal TollAndOther, decimal? DistanceKm, decimal? CostPerKm);
public record FreightCostView(DateOnly From, DateOnly To, decimal Freight, decimal Fuel, decimal TollAndOther, decimal Total, IReadOnlyList<FreightMonthRow> Months,
    IReadOnlyList<FreightCarrierRow> Carriers, IReadOnlyList<FreightVehicleRow> Vehicles, string Explanation);

/// <summary>
/// Dispatch planning board and freight &amp; transport cost report (17), read from deliveries, shipments and trip sheets. Planning itself
/// (creating shipments and trips) stays on the existing shipment and trip pages, which keep their own permission checks. Needs <c>sales.view</c>.
/// </summary>
public class DispatchPlanningService(RajexDbContext db)
{
    public async Task<DispatchBoardView> BoardAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var scope = actor.BranchScope;

        var dq = db.Deliveries.AsNoTracking().Where(d => d.CompanyId == actor.CompanyId && d.Status == DeliveryStatus.Dispatched
            && !db.ShipmentDeliveries.Any(s => s.DeliveryId == d.Id && s.Active));
        if (scope is not null) dq = dq.Where(d => scope.Contains(d.BranchId));
        var deliveries = await (from d in dq.OrderBy(d => d.DeliveryDate).Take(300)
                                join c in db.Customers on d.CustomerId equals c.Id
                                select new { d.Id, d.Number, d.BranchId, d.DeliveryDate, c.Name, d.ShippingAddress }).ToListAsync(ct);

        var sq = db.Shipments.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && (s.Status == ShipmentStatus.Planned || s.Status == ShipmentStatus.InTransit));
        if (scope is not null) sq = sq.Where(s => scope.Contains(s.BranchId));
        var shipments = await (from s in sq.OrderBy(s => s.PlannedDate).Take(300)
                               join c in db.Carriers on s.CarrierId equals c.Id
                               select new
                               {
                                   s.Id, s.Number, s.BranchId, Carrier = c.Name, s.PlannedDate, s.ExpectedDeliveryDate, s.Status, s.VehicleNumber, s.FreightAmount,
                                   Deliveries = db.ShipmentDeliveries.Count(x => x.ShipmentId == s.Id && x.Active),
                                   OnTrip = db.TripShipments.Any(t => t.ShipmentId == s.Id
                                       && db.TripSheets.Any(ts => ts.Id == t.TripSheetId && ts.Status != TripStatus.Cancelled)),
                               }).ToListAsync(ct);

        var tq = db.TripSheets.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId && (t.Status == TripStatus.Planned || t.Status == TripStatus.Dispatched));
        if (scope is not null) tq = tq.Where(t => scope.Contains(t.BranchId));
        var trips = await (from t in tq.OrderBy(t => t.PlannedDate).Take(300)
                           join v in db.Vehicles on t.VehicleId equals v.Id into vj
                           from v in vj.DefaultIfEmpty()
                           select new
                           {
                               t.Id, t.Number, t.BranchId, Vehicle = v == null ? null : v.RegistrationNo, t.DriverName, t.PlannedDate, t.Status, t.Origin, t.Destination,
                               Shipments = db.TripShipments.Count(x => x.TripSheetId == t.Id),
                           }).ToListAsync(ct);

        return new DispatchBoardView(today,
            deliveries.Select(d => new BoardDelivery(d.Id, d.Number, d.BranchId, d.DeliveryDate, Math.Max(0, today.DayNumber - d.DeliveryDate.DayNumber), d.Name, d.ShippingAddress)).ToList(),
            shipments.Select(s => new BoardShipment(s.Id, s.Number, s.BranchId, s.Carrier, s.PlannedDate, s.ExpectedDeliveryDate, s.Status, s.VehicleNumber, s.Deliveries,
                s.FreightAmount, s.OnTrip, s.ExpectedDeliveryDate < today)).ToList(),
            trips.Select(t => new BoardTrip(t.Id, t.Number, t.BranchId, t.Vehicle, t.DriverName, t.PlannedDate, t.Status, t.Origin, t.Destination, t.Shipments)).ToList(),
            "Awaiting shipment: dispatched deliveries not yet on an active shipment. Shipments: planned or in transit (late = past the expected delivery date). " +
            "Trips: planned or on the road. Create shipments and trips on the Shipments and Trip sheets pages.");
    }

    /// <summary>
    /// Freight charged on shipments (by planned date) plus fuel, toll and other cost recorded on trip sheets (by planned date), excluding cancelled
    /// ones. These are recorded amounts for planning; the transporter's bill and fuel purchases are booked in accounts separately.
    /// </summary>
    public async Task<FreightCostView> FreightCostAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        if (to < from) (from, to) = (to, from);
        if (to.DayNumber - from.DayNumber > 731) from = to.AddDays(-731);
        var scope = actor.BranchScope;

        var sq = db.Shipments.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.Status != ShipmentStatus.Cancelled && s.PlannedDate >= from && s.PlannedDate <= to);
        if (scope is not null) sq = sq.Where(s => scope.Contains(s.BranchId));
        var ships = await (from s in sq
                           join c in db.Carriers on s.CarrierId equals c.Id
                           select new { s.PlannedDate, s.FreightAmount, s.CarrierId, c.Name, c.Mode }).ToListAsync(ct);

        var tq = db.TripSheets.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId && t.Status != TripStatus.Cancelled && t.PlannedDate >= from && t.PlannedDate <= to);
        if (scope is not null) tq = tq.Where(t => scope.Contains(t.BranchId));
        var trips = await (from t in tq
                           join v in db.Vehicles on t.VehicleId equals v.Id into vj
                           from v in vj.DefaultIfEmpty()
                           select new { t.PlannedDate, t.VehicleId, Reg = v == null ? null : v.RegistrationNo, t.FuelCost, t.TollAndOtherCost, t.OdometerStart, t.OdometerEnd })
            .ToListAsync(ct);

        static string Month(DateOnly d) => $"{d.Year:D4}-{d.Month:D2}";
        var months = new List<FreightMonthRow>();
        for (var m = new DateOnly(from.Year, from.Month, 1); m <= to; m = m.AddMonths(1))
        {
            var key = Month(m);
            var s = ships.Where(x => Month(x.PlannedDate) == key).ToList();
            var t = trips.Where(x => Month(x.PlannedDate) == key).ToList();
            decimal fr = s.Sum(x => x.FreightAmount), fu = t.Sum(x => x.FuelCost), to2 = t.Sum(x => x.TollAndOtherCost);
            months.Add(new FreightMonthRow(key, fr, fu, to2, fr + fu + to2, s.Count, t.Count));
        }
        var carriers = ships.GroupBy(x => x.CarrierId).Select(g => new FreightCarrierRow(g.Key, g.First().Name, g.First().Mode, g.Count(), g.Sum(x => x.FreightAmount),
            Math.Round(g.Sum(x => x.FreightAmount) / g.Count(), 2))).OrderByDescending(c => c.Freight).ToList();
        var vehicles = trips.GroupBy(x => x.VehicleId).Select(g =>
        {
            var cost = g.Sum(x => x.FuelCost + x.TollAndOtherCost);
            var measured = g.Where(x => x.OdometerStart is not null && x.OdometerEnd is not null && x.OdometerEnd > x.OdometerStart).ToList();
            decimal? km = measured.Count == 0 ? null : measured.Sum(x => x.OdometerEnd!.Value - x.OdometerStart!.Value);
            var measuredCost = measured.Sum(x => x.FuelCost + x.TollAndOtherCost);
            return new FreightVehicleRow(g.Key, g.First().Reg ?? "Hired / no vehicle", g.Count(), g.Sum(x => x.FuelCost), g.Sum(x => x.TollAndOtherCost), km,
                km is > 0 ? Math.Round(measuredCost / km.Value, 2) : null);
        }).OrderByDescending(v => v.Fuel + v.TollAndOther).ToList();
        decimal freight = ships.Sum(x => x.FreightAmount), fuel = trips.Sum(x => x.FuelCost), toll = trips.Sum(x => x.TollAndOtherCost);
        return new FreightCostView(from, to, freight, fuel, toll, freight + fuel + toll, months, carriers, vehicles,
            "Freight is the amount recorded on shipments (not cancelled), by planned date. Fuel, toll and other costs are those recorded on trip sheets " +
            "(not cancelled), by planned date. Cost per km uses only trips with both odometer readings. These are recorded amounts, not posted accounting entries.");
    }
}
