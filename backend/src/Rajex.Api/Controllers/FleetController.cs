using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Rajex.Api.Infrastructure;
using Rajex.Domain.Logistics;
using Rajex.Infrastructure.Services.Logistics;

namespace Rajex.Api.Controllers;

/// <summary>Fleet management: vehicle master with compliance expiry tracking, route &amp; trip sheets, and fleet KPIs (TM module).</summary>
[ApiController, Authorize, CompanyAccess]
[Route("api/v1/companies/{companyId:guid}/transport")]
public class FleetController(FleetService svc) : PurchasingControllerBase
{
    [HttpGet("vehicles")]
    public Task<List<VehicleView>> ListVehicles(
        Guid companyId,
        [FromQuery] bool? ownFleet = null,
        [FromQuery] VehicleStatus? status = null,
        CancellationToken ct = default) =>
        svc.ListVehiclesAsync(Actor, ownFleet, status, ct);

    [HttpPost("vehicles")]
    public async Task<ActionResult<VehicleView>> CreateVehicle(
        Guid companyId,
        VehicleInput b,
        CancellationToken ct = default) =>
        StatusCode(StatusCodes.Status201Created, await svc.SaveVehicleAsync(Actor, null, b, ct));

    [HttpPut("vehicles/{id:guid}")]
    public Task<VehicleView> UpdateVehicle(
        Guid companyId,
        Guid id,
        VehicleInput b,
        CancellationToken ct = default) =>
        svc.SaveVehicleAsync(Actor, id, b, ct);

    [HttpGet("trips")]
    public async Task<IActionResult> ListTrips(
        Guid companyId,
        [FromQuery] TripStatus? status = null,
        [FromQuery] Guid? vehicleId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string? format = null,
        CancellationToken ct = default)
    {
        var trips = await svc.ListTripsAsync(Actor, status, vehicleId, branchId, from, to, ct);
        if (!CsvExport.IsCsv(format)) return Ok(trips);

        return CsvExport.File(
            this,
            "trip-sheets.csv",
            [
                "Trip #", "Planned Date", "Status", "Vehicle", "Carrier", "Driver", "Origin", "Destination",
                "Route Stops", "Odometer Start", "Odometer End", "Distance (km)", "Fuel Cost", "Toll & Other",
                "Total Cost", "Shipments", "Delay Notes"
            ],
            trips.Select(t => new object?[]
            {
                t.Number,
                t.PlannedDate,
                t.Status,
                t.VehicleRegistrationNo ?? "",
                t.CarrierName ?? "",
                t.DriverName ?? "",
                t.Origin,
                t.Destination,
                t.RouteStops ?? "",
                t.OdometerStart,
                t.OdometerEnd,
                t.DistanceKm,
                t.FuelCost,
                t.TollAndOtherCost,
                t.TotalCost,
                string.Join("; ", t.ShipmentNumbers),
                t.DelayNotes ?? "",
            }));
    }

    [HttpPost("trips")]
    public async Task<ActionResult<TripView>> CreateTrip(
        Guid companyId,
        TripCreateInput b,
        CancellationToken ct = default) =>
        StatusCode(StatusCodes.Status201Created, await svc.CreateTripAsync(Actor, b, ct));

    [HttpPost("trips/{id:guid}/dispatch")]
    public Task<TripView> DispatchTrip(
        Guid companyId,
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] TripDispatchInput? b = null,
        CancellationToken ct = default) =>
        svc.DispatchTripAsync(Actor, id, b, ct);

    [HttpPost("trips/{id:guid}/complete")]
    public Task<TripView> CompleteTrip(
        Guid companyId,
        Guid id,
        TripCompleteInput b,
        CancellationToken ct = default) =>
        svc.CompleteTripAsync(Actor, id, b, ct);

    [HttpPost("trips/{id:guid}/cancel")]
    public Task<TripView> CancelTrip(
        Guid companyId,
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] TripCancelInput? b = null,
        CancellationToken ct = default) =>
        svc.CancelTripAsync(Actor, id, b?.Reason, ct);

    [HttpGet("fleet-summary")]
    public Task<FleetSummaryView> FleetSummary(Guid companyId, CancellationToken ct = default) =>
        svc.GetFleetSummaryAsync(Actor, ct);
}
