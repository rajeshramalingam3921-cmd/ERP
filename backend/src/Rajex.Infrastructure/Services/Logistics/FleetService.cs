using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Logistics;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Logistics;

public record VehicleInput(
    [Required, MaxLength(40)] string RegistrationNo,
    [Required, MaxLength(60)] string VehicleType,
    decimal? CapacityKg,
    bool OwnFleet,
    Guid? CarrierId,
    [MaxLength(120)] string? DriverName,
    [MaxLength(30)] string? DriverPhone,
    DateOnly? PermitExpiry,
    DateOnly? InsuranceExpiry,
    DateOnly? FitnessExpiry,
    VehicleStatus Status = VehicleStatus.Active,
    [MaxLength(1000)] string? Notes = null);

public record VehicleView(
    Guid Id,
    string RegistrationNo,
    string VehicleType,
    decimal? CapacityKg,
    bool OwnFleet,
    Guid? CarrierId,
    string? CarrierName,
    string? DriverName,
    string? DriverPhone,
    DateOnly? PermitExpiry,
    DateOnly? InsuranceExpiry,
    DateOnly? FitnessExpiry,
    string PermitStatus,
    string InsuranceStatus,
    string FitnessStatus,
    bool HasComplianceAlert,
    VehicleStatus Status,
    string? Notes);

public record TripCreateInput(
    Guid BranchId,
    Guid? VehicleId,
    Guid? CarrierId,
    [MaxLength(120)] string? DriverName,
    [MaxLength(30)] string? DriverPhone,
    DateOnly PlannedDate,
    [Required, MaxLength(160)] string Origin,
    [Required, MaxLength(160)] string Destination,
    [MaxLength(1000)] string? RouteStops,
    decimal? OdometerStart,
    IReadOnlyList<Guid>? ShipmentIds = null);

public record TripDispatchInput(decimal? OdometerStart = null);

public record TripCompleteInput(
    decimal? OdometerEnd,
    decimal FuelCost,
    decimal TollAndOtherCost,
    [MaxLength(1000)] string? DelayNotes = null);

public record TripCancelInput([MaxLength(1000)] string? Reason = null);

public record TripShipmentLinkView(Guid ShipmentId, string? Number, ShipmentStatus Status);

public record TripView(
    Guid Id,
    string Number,
    Guid BranchId,
    Guid? VehicleId,
    string? VehicleRegistrationNo,
    Guid? CarrierId,
    string? CarrierName,
    string? DriverName,
    string? DriverPhone,
    DateOnly PlannedDate,
    DateTimeOffset? DispatchedAt,
    DateTimeOffset? CompletedAt,
    string Origin,
    string Destination,
    string? RouteStops,
    decimal? OdometerStart,
    decimal? OdometerEnd,
    decimal? DistanceKm,
    decimal FuelCost,
    decimal TollAndOtherCost,
    decimal TotalCost,
    string? DelayNotes,
    TripStatus Status,
    int ShipmentCount,
    IReadOnlyList<string> ShipmentNumbers,
    IReadOnlyList<TripShipmentLinkView> Shipments);

public record FleetSummaryView(
    int TotalVehicles,
    int ActiveVehicles,
    int MaintenanceVehicles,
    int InactiveVehicles,
    int OwnFleetVehicles,
    int CarrierVehicles,
    int ExpiringComplianceCount,
    int ExpiredComplianceCount,
    int TotalTrips,
    int PlannedTrips,
    int DispatchedTrips,
    int CompletedTrips,
    int CancelledTrips,
    decimal? TripCompletionRatePercent,
    decimal TotalDistanceKm,
    decimal TotalFuelCost,
    decimal TotalTollAndOtherCost,
    decimal TotalTripCost,
    decimal? AverageCostPerKm);

/// <summary>
/// Fleet management (TM): vehicle master with permit/insurance/fitness compliance expiry tracking,
/// and route &amp; trip sheets linking vehicles, drivers, odometer distance, trip expenses and shipments.
/// </summary>
public class FleetService(RajexDbContext db, PurchasingSupport support, AuditWriter audit)
{
    public const int ComplianceWarningDays = 30;

    // -------------------- Vehicle Master & Compliance --------------------

    public static string ComputeComplianceStatus(DateOnly? expiry, DateOnly today)
    {
        if (expiry is null) return "Valid";
        if (expiry.Value < today) return "Expired";
        if (expiry.Value <= today.AddDays(ComplianceWarningDays)) return "ExpiringSoon";
        return "Valid";
    }

    public async Task<List<VehicleView>> ListVehiclesAsync(
        Actor actor,
        bool? ownFleet = null,
        VehicleStatus? status = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);

        var q = db.Vehicles.AsNoTracking().Where(v => v.CompanyId == actor.CompanyId);
        if (ownFleet is { } own) q = q.Where(v => v.OwnFleet == own);
        if (status is { } st) q = q.Where(v => v.Status == st);

        var vehicles = await q.OrderBy(v => v.RegistrationNo).ToListAsync(ct);
        var carrierIds = vehicles.Where(v => v.CarrierId.HasValue).Select(v => v.CarrierId!.Value).Distinct().ToList();
        var carriers = carrierIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Carriers.AsNoTracking()
                .Where(c => c.CompanyId == actor.CompanyId && carrierIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return vehicles.Select(v => ToVehicleView(v, v.CarrierId.HasValue ? carriers.GetValueOrDefault(v.CarrierId.Value) : null, today)).ToList();
    }

    public async Task<VehicleView> SaveVehicleAsync(Actor actor, Guid? id, VehicleInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);

        var regNo = PurchasingSupport.Clean(input.RegistrationNo, 40)?.ToUpperInvariant()
            ?? throw new BusinessRuleException("vehicle.registration", "Registration number is required.");
        var vehicleType = PurchasingSupport.Clean(input.VehicleType, 60)
            ?? throw new BusinessRuleException("vehicle.type", "Vehicle type is required.");

        if (!Enum.IsDefined(input.Status))
            throw new BusinessRuleException("vehicle.status", "Unknown vehicle status.");

        if (input.CapacityKg is { } cap && (cap < 0 || cap > 999_999_999.99m || decimal.Round(cap, 2) != cap))
            throw new BusinessRuleException("vehicle.capacity", "Capacity must be a non-negative number with at most 2 decimals.");

        string? carrierName = null;
        if (input.CarrierId is { } carrierId)
        {
            var carrier = await db.Carriers.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == carrierId && c.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("vehicle.carrier", "Carrier not found.");
            carrierName = carrier.Name;
        }

        var duplicate = await db.Vehicles.AsNoTracking()
            .AnyAsync(v => v.CompanyId == actor.CompanyId && v.RegistrationNo == regNo && v.Id != (id ?? Guid.Empty), ct);
        if (duplicate)
            throw new BusinessRuleException("vehicle.duplicate_registration", $"Vehicle registration '{regNo}' already exists.");

        Vehicle vehicle;
        if (id is null)
        {
            vehicle = new Vehicle { CompanyId = actor.CompanyId };
            db.Vehicles.Add(vehicle);
        }
        else
        {
            vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == id && v.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Vehicle not found.");
        }

        vehicle.RegistrationNo = regNo;
        vehicle.VehicleType = vehicleType;
        vehicle.CapacityKg = input.CapacityKg;
        vehicle.OwnFleet = input.OwnFleet;
        vehicle.CarrierId = input.CarrierId;
        vehicle.DriverName = PurchasingSupport.Clean(input.DriverName, 120);
        vehicle.DriverPhone = PurchasingSupport.Clean(input.DriverPhone, 30);
        vehicle.PermitExpiry = input.PermitExpiry;
        vehicle.InsuranceExpiry = input.InsuranceExpiry;
        vehicle.FitnessExpiry = input.FitnessExpiry;
        vehicle.Status = input.Status;
        vehicle.Notes = PurchasingSupport.Clean(input.Notes, 1000);

        audit.Add(actor.CompanyId, id is null ? "vehicle.created" : "vehicle.updated", nameof(Vehicle), vehicle.Id,
            new { vehicle.RegistrationNo, vehicle.VehicleType, vehicle.OwnFleet, vehicle.CarrierId, vehicle.Status });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new BusinessRuleException("vehicle.duplicate_registration", $"Vehicle registration '{regNo}' already exists.");
        }

        return ToVehicleView(vehicle, carrierName, DateOnly.FromDateTime(DateTime.UtcNow));
    }

    // -------------------- Route & Trip Sheets --------------------

    public async Task<List<TripView>> ListTripsAsync(
        Actor actor,
        TripStatus? status = null,
        Guid? vehicleId = null,
        Guid? branchId = null,
        DateOnly? from = null,
        DateOnly? to = null,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);

        var q = db.TripSheets.AsNoTracking()
            .Include(t => t.Shipments)
            .Where(t => t.CompanyId == actor.CompanyId);

        if (actor.BranchScope is { } scope) q = q.Where(t => scope.Contains(t.BranchId));
        if (branchId is { } b) q = q.Where(t => t.BranchId == b);
        if (status is { } st) q = q.Where(t => t.Status == st);
        if (vehicleId is { } v) q = q.Where(t => t.VehicleId == v);
        if (from is { } f) q = q.Where(t => t.PlannedDate >= f);
        if (to is { } tDate) q = q.Where(t => t.PlannedDate <= tDate);

        var trips = await q
            .OrderByDescending(t => t.PlannedDate)
            .ThenByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        return await BuildTripViewsAsync(actor.CompanyId, trips, ct);
    }

    public async Task<TripView> CreateTripAsync(Actor actor, TripCreateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);

        var branch = await support.BranchAsync(actor, input.BranchId, ct);

        var origin = PurchasingSupport.Clean(input.Origin, 160)
            ?? throw new BusinessRuleException("trip.origin", "Origin is required.");
        var destination = PurchasingSupport.Clean(input.Destination, 160)
            ?? throw new BusinessRuleException("trip.destination", "Destination is required.");

        ValidateOdometer(input.OdometerStart, "Starting odometer");

        Vehicle? vehicle = null;
        if (input.VehicleId is { } vid)
        {
            vehicle = await db.Vehicles.AsNoTracking()
                .FirstOrDefaultAsync(v => v.Id == vid && v.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("trip.vehicle", "Vehicle not found.");
        }

        var carrierId = input.CarrierId ?? vehicle?.CarrierId;
        if (carrierId is { } cid)
        {
            var carrierExists = await db.Carriers.AsNoTracking()
                .AnyAsync(c => c.Id == cid && c.CompanyId == actor.CompanyId, ct);
            if (!carrierExists)
                throw new BusinessRuleException("trip.carrier", "Carrier not found.");
        }

        var shipmentIds = (input.ShipmentIds ?? []).Distinct().ToList();
        if (shipmentIds.Count > 100)
            throw new BusinessRuleException("trip.shipments", "A trip sheet can link at most 100 shipments.");

        if (shipmentIds.Count > 0)
        {
            var shipments = await db.Shipments.AsNoTracking()
                .Where(s => shipmentIds.Contains(s.Id) && s.CompanyId == actor.CompanyId)
                .Select(s => new { s.Id, s.BranchId })
                .ToListAsync(ct);

            if (shipments.Count != shipmentIds.Count)
                throw new BusinessRuleException("trip.shipments", "One or more shipments were not found in this company.");

            if (shipments.Any(s => !actor.CanAccessBranch(s.BranchId)))
                throw new BusinessRuleException("trip.shipment_branch", "A selected shipment belongs to a branch outside your scope.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext('trip_sheet'), hashtext({actor.CompanyId.ToString()}))", ct);

        var tripNumber = await NextTripNumberAsync(actor.CompanyId, ct);

        var trip = new TripSheet
        {
            CompanyId = actor.CompanyId,
            BranchId = branch.Id,
            Number = tripNumber,
            VehicleId = vehicle?.Id,
            CarrierId = carrierId,
            DriverName = PurchasingSupport.Clean(input.DriverName, 120) ?? vehicle?.DriverName,
            DriverPhone = PurchasingSupport.Clean(input.DriverPhone, 30) ?? vehicle?.DriverPhone,
            PlannedDate = input.PlannedDate,
            Origin = origin,
            Destination = destination,
            RouteStops = PurchasingSupport.Clean(input.RouteStops, 1000),
            OdometerStart = input.OdometerStart,
            Status = TripStatus.Planned,
        };

        foreach (var sid in shipmentIds)
        {
            trip.Shipments.Add(new TripShipment { TripSheetId = trip.Id, ShipmentId = sid });
        }

        db.TripSheets.Add(trip);
        audit.Add(actor.CompanyId, "trip.created", nameof(TripSheet), trip.Id,
            new { trip.Number, trip.BranchId, trip.VehicleId, trip.CarrierId, trip.Origin, trip.Destination, shipments = trip.Shipments.Count });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return (await BuildTripViewsAsync(actor.CompanyId, [trip], ct))[0];
    }

    public async Task<TripView> DispatchTripAsync(Actor actor, Guid id, TripDispatchInput? input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);

        var trip = await LoadTripForUpdateAsync(actor, id, ct);
        if (trip.Status != TripStatus.Planned)
            throw new BusinessRuleException("trip.state", $"Only a planned trip can be dispatched; this trip is {trip.Status}.");

        if (input?.OdometerStart is { } odoStart)
        {
            ValidateOdometer(odoStart, "Starting odometer");
            trip.OdometerStart = odoStart;
        }

        trip.Status = TripStatus.Dispatched;
        trip.DispatchedAt = DateTimeOffset.UtcNow;

        audit.Add(actor.CompanyId, "trip.dispatched", nameof(TripSheet), trip.Id,
            new { trip.Number, trip.OdometerStart, trip.DispatchedAt });

        await db.SaveChangesAsync(ct);
        return (await BuildTripViewsAsync(actor.CompanyId, [trip], ct))[0];
    }

    public async Task<TripView> CompleteTripAsync(Actor actor, Guid id, TripCompleteInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);

        var trip = await LoadTripForUpdateAsync(actor, id, ct);
        if (trip.Status != TripStatus.Dispatched)
            throw new BusinessRuleException("trip.state", $"Only a dispatched trip can be completed; this trip is {trip.Status}.");

        ValidateOdometer(input.OdometerEnd, "Ending odometer");
        if (input.OdometerEnd is { } odoEnd && trip.OdometerStart is { } odoStart && odoEnd < odoStart)
            throw new BusinessRuleException("trip.odometer", $"Ending odometer ({odoEnd}) cannot be less than starting odometer ({odoStart}).");

        ValidateCost(input.FuelCost, "Fuel cost");
        ValidateCost(input.TollAndOtherCost, "Toll and other cost");

        if (input.OdometerEnd.HasValue)
            trip.OdometerEnd = input.OdometerEnd;
        trip.FuelCost = input.FuelCost;
        trip.TollAndOtherCost = input.TollAndOtherCost;
        trip.DelayNotes = PurchasingSupport.Clean(input.DelayNotes, 1000);
        trip.CompletedAt = DateTimeOffset.UtcNow;
        trip.Status = TripStatus.Completed;

        audit.Add(actor.CompanyId, "trip.completed", nameof(TripSheet), trip.Id,
            new { trip.Number, trip.OdometerStart, trip.OdometerEnd, trip.FuelCost, trip.TollAndOtherCost });

        await db.SaveChangesAsync(ct);
        return (await BuildTripViewsAsync(actor.CompanyId, [trip], ct))[0];
    }

    public async Task<TripView> CancelTripAsync(Actor actor, Guid id, string? reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesDeliver);

        var trip = await LoadTripForUpdateAsync(actor, id, ct);
        if (trip.Status != TripStatus.Planned)
            throw new BusinessRuleException("trip.state", $"Only a planned trip can be cancelled; this trip is {trip.Status}.");

        trip.Status = TripStatus.Cancelled;
        var cleanReason = PurchasingSupport.Clean(reason, 1000);
        if (cleanReason is not null)
            trip.DelayNotes = cleanReason;

        audit.Add(actor.CompanyId, "trip.cancelled", nameof(TripSheet), trip.Id,
            new { trip.Number, reason = cleanReason });

        await db.SaveChangesAsync(ct);
        return (await BuildTripViewsAsync(actor.CompanyId, [trip], ct))[0];
    }

    // -------------------- Fleet Summary --------------------

    public async Task<FleetSummaryView> GetFleetSummaryAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => v.CompanyId == actor.CompanyId)
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var activeVehicles = 0;
        var maintenanceVehicles = 0;
        var inactiveVehicles = 0;
        var ownFleet = 0;
        var carrierFleet = 0;
        var expiringCompliance = 0;
        var expiredCompliance = 0;

        foreach (var v in vehicles)
        {
            switch (v.Status)
            {
                case VehicleStatus.Active: activeVehicles++; break;
                case VehicleStatus.Maintenance: maintenanceVehicles++; break;
                case VehicleStatus.Inactive: inactiveVehicles++; break;
            }
            if (v.OwnFleet) ownFleet++; else carrierFleet++;

            if (v.Status != VehicleStatus.Inactive)
            {
                var p = ComputeComplianceStatus(v.PermitExpiry, today);
                var i = ComputeComplianceStatus(v.InsuranceExpiry, today);
                var f = ComputeComplianceStatus(v.FitnessExpiry, today);
                if (p == "Expired" || i == "Expired" || f == "Expired")
                {
                    expiredCompliance++;
                    expiringCompliance++;
                }
                else if (p == "ExpiringSoon" || i == "ExpiringSoon" || f == "ExpiringSoon")
                {
                    expiringCompliance++;
                }
            }
        }

        var tripQuery = db.TripSheets.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) tripQuery = tripQuery.Where(t => scope.Contains(t.BranchId));
        var trips = await tripQuery.ToListAsync(ct);

        var plannedTrips = trips.Count(t => t.Status == TripStatus.Planned);
        var dispatchedTrips = trips.Count(t => t.Status == TripStatus.Dispatched);
        var completedTrips = trips.Count(t => t.Status == TripStatus.Completed);
        var cancelledTrips = trips.Count(t => t.Status == TripStatus.Cancelled);

        var nonCancelled = trips.Count - cancelledTrips;
        decimal? completionRate = nonCancelled == 0
            ? null
            : Math.Round(100m * completedTrips / nonCancelled, 1);

        var completedList = trips.Where(t => t.Status == TripStatus.Completed).ToList();
        var totalDistanceKm = Math.Round(
            completedList
                .Where(t => t.OdometerStart.HasValue && t.OdometerEnd.HasValue && t.OdometerEnd.Value >= t.OdometerStart.Value)
                .Sum(t => t.OdometerEnd!.Value - t.OdometerStart!.Value),
            1);

        var totalFuelCost = completedList.Sum(t => t.FuelCost);
        var totalTollCost = completedList.Sum(t => t.TollAndOtherCost);
        var totalTripCost = totalFuelCost + totalTollCost;
        decimal? avgCostPerKm = totalDistanceKm > 0
            ? Math.Round(totalTripCost / totalDistanceKm, 2)
            : null;

        return new FleetSummaryView(
            TotalVehicles: vehicles.Count,
            ActiveVehicles: activeVehicles,
            MaintenanceVehicles: maintenanceVehicles,
            InactiveVehicles: inactiveVehicles,
            OwnFleetVehicles: ownFleet,
            CarrierVehicles: carrierFleet,
            ExpiringComplianceCount: expiringCompliance,
            ExpiredComplianceCount: expiredCompliance,
            TotalTrips: trips.Count,
            PlannedTrips: plannedTrips,
            DispatchedTrips: dispatchedTrips,
            CompletedTrips: completedTrips,
            CancelledTrips: cancelledTrips,
            TripCompletionRatePercent: completionRate,
            TotalDistanceKm: totalDistanceKm,
            TotalFuelCost: totalFuelCost,
            TotalTollAndOtherCost: totalTollCost,
            TotalTripCost: totalTripCost,
            AverageCostPerKm: avgCostPerKm);
    }

    // -------------------- Helpers --------------------

    private static VehicleView ToVehicleView(Vehicle v, string? carrierName, DateOnly today)
    {
        var permit = ComputeComplianceStatus(v.PermitExpiry, today);
        var insurance = ComputeComplianceStatus(v.InsuranceExpiry, today);
        var fitness = ComputeComplianceStatus(v.FitnessExpiry, today);
        var alert = permit != "Valid" || insurance != "Valid" || fitness != "Valid";
        return new VehicleView(
            v.Id, v.RegistrationNo, v.VehicleType, v.CapacityKg, v.OwnFleet,
            v.CarrierId, carrierName, v.DriverName, v.DriverPhone,
            v.PermitExpiry, v.InsuranceExpiry, v.FitnessExpiry,
            permit, insurance, fitness, alert, v.Status, v.Notes);
    }

    private async Task<string> NextTripNumberAsync(Guid companyId, CancellationToken ct)
    {
        var numbers = await db.TripSheets.AsNoTracking()
            .Where(t => t.CompanyId == companyId && t.Number.StartsWith("TRIP-"))
            .Select(t => t.Number)
            .ToListAsync(ct);

        var max = 0;
        foreach (var number in numbers)
        {
            if (number.Length > 5 && int.TryParse(number.AsSpan(5), out var parsed) && parsed > max)
                max = parsed;
        }

        return $"TRIP-{max + 1:D4}";
    }

    private async Task<TripSheet> LoadTripForUpdateAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var trip = await db.TripSheets
            .Include(t => t.Shipments)
            .FirstOrDefaultAsync(t => t.Id == id && t.CompanyId == actor.CompanyId, ct);

        if (trip is null || !actor.CanAccessBranch(trip.BranchId))
            throw new NotFoundException("Trip sheet not found.");

        return trip;
    }

    private async Task<List<TripView>> BuildTripViewsAsync(Guid companyId, IReadOnlyList<TripSheet> trips, CancellationToken ct)
    {
        if (trips.Count == 0) return [];

        var vehicleIds = trips.Where(t => t.VehicleId.HasValue).Select(t => t.VehicleId!.Value).Distinct().ToList();
        var vehicles = vehicleIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Vehicles.AsNoTracking()
                .Where(v => v.CompanyId == companyId && vehicleIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.RegistrationNo, ct);

        var carrierIds = trips.Where(t => t.CarrierId.HasValue).Select(t => t.CarrierId!.Value).Distinct().ToList();
        var carriers = carrierIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Carriers.AsNoTracking()
                .Where(c => c.CompanyId == companyId && carrierIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var shipmentIds = trips.SelectMany(t => t.Shipments.Select(s => s.ShipmentId)).Distinct().ToList();
        var shipments = shipmentIds.Count == 0
            ? new Dictionary<Guid, TripShipmentLinkView>()
            : await db.Shipments.AsNoTracking()
                .Where(s => s.CompanyId == companyId && shipmentIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, s => new TripShipmentLinkView(s.Id, s.Number, s.Status), ct);

        return trips.Select(t =>
        {
            var links = t.Shipments
                .Where(s => shipments.ContainsKey(s.ShipmentId))
                .Select(s => shipments[s.ShipmentId])
                .OrderBy(s => s.Number)
                .ToList();

            var numbers = links
                .Select(s => s.Number ?? s.ShipmentId.ToString())
                .ToList();

            decimal? distance = t.OdometerStart.HasValue && t.OdometerEnd.HasValue
                ? Math.Round(t.OdometerEnd.Value - t.OdometerStart.Value, 1)
                : null;

            return new TripView(
                t.Id,
                t.Number,
                t.BranchId,
                t.VehicleId,
                t.VehicleId.HasValue ? vehicles.GetValueOrDefault(t.VehicleId.Value) : null,
                t.CarrierId,
                t.CarrierId.HasValue ? carriers.GetValueOrDefault(t.CarrierId.Value) : null,
                t.DriverName,
                t.DriverPhone,
                t.PlannedDate,
                t.DispatchedAt,
                t.CompletedAt,
                t.Origin,
                t.Destination,
                t.RouteStops,
                t.OdometerStart,
                t.OdometerEnd,
                distance,
                t.FuelCost,
                t.TollAndOtherCost,
                t.FuelCost + t.TollAndOtherCost,
                t.DelayNotes,
                t.Status,
                links.Count,
                numbers,
                links);
        }).ToList();
    }

    private static void ValidateOdometer(decimal? value, string label)
    {
        if (value is null) return;
        if (value.Value < 0 || value.Value > 99_999_999_999.9m || decimal.Round(value.Value, 1) != value.Value)
            throw new BusinessRuleException("trip.odometer", $"{label} must be a non-negative reading with at most 1 decimal.");
    }

    private static void ValidateCost(decimal value, string label)
    {
        if (value < 0 || value > 99_99_99_999m || decimal.Round(value, 2) != value)
            throw new BusinessRuleException("trip.cost", $"{label} must be a non-negative amount with at most 2 decimals.");
    }
}
