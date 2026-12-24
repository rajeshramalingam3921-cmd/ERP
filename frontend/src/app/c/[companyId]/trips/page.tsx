"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, parseAmount, parseDecimal, qtyFmt, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Paged } from "@/lib/types";
import type { Carrier, Shipment } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

type TripStatus = "Planned" | "Dispatched" | "Completed" | "Cancelled";

type VehicleOption = {
  id: string;
  registrationNo: string;
  vehicleType: string;
  ownFleet: boolean;
  carrierId: string | null;
  driverName: string | null;
  driverPhone: string | null;
  status: "Active" | "Maintenance" | "Inactive";
};

type TripShipmentLink = {
  shipmentId: string;
  number: string | null;
  status: string;
};

type Trip = {
  id: string;
  number: string;
  branchId: string;
  vehicleId: string | null;
  vehicleRegistrationNo: string | null;
  carrierId: string | null;
  carrierName: string | null;
  driverName: string | null;
  driverPhone: string | null;
  plannedDate: string;
  dispatchedAt: string | null;
  completedAt: string | null;
  origin: string;
  destination: string;
  routeStops: string | null;
  odometerStart: number | null;
  odometerEnd: number | null;
  distanceKm: number | null;
  fuelCost: number;
  tollAndOtherCost: number;
  totalCost: number;
  delayNotes: string | null;
  status: TripStatus;
  shipmentCount: number;
  shipmentNumbers: string[];
  shipments: TripShipmentLink[];
};

type FleetSummary = {
  totalVehicles: number;
  activeVehicles: number;
  maintenanceVehicles: number;
  inactiveVehicles: number;
  ownFleetVehicles: number;
  carrierVehicles: number;
  expiringComplianceCount: number;
  expiredComplianceCount: number;
  totalTrips: number;
  plannedTrips: number;
  dispatchedTrips: number;
  completedTrips: number;
  cancelledTrips: number;
  tripCompletionRatePercent: number | null;
  totalDistanceKm: number;
  totalFuelCost: number;
  totalTollAndOtherCost: number;
  totalTripCost: number;
  averageCostPerKm: number | null;
};

type CreateForm = {
  branchId: string;
  vehicleId: string;
  carrierId: string;
  driverName: string;
  driverPhone: string;
  plannedDate: string;
  origin: string;
  destination: string;
  routeStops: string;
  odometerStart: string;
  shipmentIds: string[];
};

type DispatchForm = {
  trip: Trip;
  odometerStart: string;
};

type CompleteForm = {
  trip: Trip;
  odometerEnd: string;
  fuelCost: string;
  tollAndOtherCost: string;
  delayNotes: string;
};

type CancelForm = {
  trip: Trip;
  reason: string;
};

const TRIP_STATUS: Record<TripStatus, { label: string; tone: "neutral" | "info" | "good" | "bad" }> = {
  Planned: { label: "Planned", tone: "neutral" },
  Dispatched: { label: "Dispatched", tone: "info" },
  Completed: { label: "Completed", tone: "good" },
  Cancelled: { label: "Cancelled", tone: "bad" },
};

export default function TripsPage() {
  const tl = useT();
  const c = useCompany();
  const [statusFilter, setStatusFilter] = useState<TripStatus | "">("");
  const [vehicleFilter, setVehicleFilter] = useState<string>("");

  const query = qs({
    status: statusFilter || undefined,
    vehicleId: vehicleFilter || undefined,
  });

  const { data: trips, error, loading, reload } = useApi<Trip[]>(`${c.base}/transport/trips${query}`);
  const summary = useApi<FleetSummary>(`${c.base}/transport/fleet-summary`);
  const vehicles = useApi<VehicleOption[]>(`${c.base}/transport/vehicles`);
  const carriers = useApi<Carrier[]>(`${c.base}/transport/carriers`);

  const [createForm, setCreateForm] = useState<CreateForm | null>(null);
  const [dispatchForm, setDispatchForm] = useState<DispatchForm | null>(null);
  const [completeForm, setCompleteForm] = useState<CompleteForm | null>(null);
  const [cancelForm, setCancelForm] = useState<CancelForm | null>(null);

  const shipments = useApi<Paged<Shipment>>(createForm ? `${c.base}/transport/shipments${qs({ pageSize: 100 })}` : null);

  const act = useAction();
  const can = c.has("sales.deliver");

  const reloadAll = async () => {
    await Promise.all([reload(), summary.reload()]);
  };

  const openCreate = () => {
    act.setError(null);
    setCreateForm({
      branchId: defaultBranchId(c.branches),
      vehicleId: "",
      carrierId: "",
      driverName: "",
      driverPhone: "",
      plannedDate: todayIso(),
      origin: "",
      destination: "",
      routeStops: "",
      odometerStart: "",
      shipmentIds: [],
    });
  };

  const setCreate = (patch: Partial<CreateForm>) => createForm && setCreateForm({ ...createForm, ...patch });

  const onVehiclePicked = (vehicleId: string) => {
    if (!createForm) return;
    const v = (vehicles.data ?? []).find((x) => x.id === vehicleId);
    setCreateForm({
      ...createForm,
      vehicleId,
      carrierId: v?.carrierId ?? createForm.carrierId,
      driverName: v?.driverName ?? createForm.driverName,
      driverPhone: v?.driverPhone ?? createForm.driverPhone,
    });
  };

  const submitCreate = () =>
    act.run(async () => {
      if (!createForm) return;
      if (!createForm.origin.trim() || !createForm.destination.trim()) {
        act.setError(tl("Origin and destination are required."));
        return;
      }
      let odometerStart: number | null = null;
      if (createForm.odometerStart.trim() !== "") {
        const parsed = parseDecimal(createForm.odometerStart, 1);
        if (parsed === null || parsed < 0) {
          act.setError(tl("Starting odometer must be a non-negative reading with at most 1 decimal."));
          return;
        }
        odometerStart = parsed;
      }

      await api<Trip>(`${c.base}/transport/trips`, {
        method: "POST",
        body: {
          branchId: createForm.branchId,
          vehicleId: createForm.vehicleId || null,
          carrierId: createForm.carrierId || null,
          driverName: createForm.driverName.trim() || null,
          driverPhone: createForm.driverPhone.trim() || null,
          plannedDate: createForm.plannedDate,
          origin: createForm.origin.trim(),
          destination: createForm.destination.trim(),
          routeStops: createForm.routeStops.trim() || null,
          odometerStart,
          shipmentIds: createForm.shipmentIds,
        },
      });
      setCreateForm(null);
      await reloadAll();
    }, tl("Trip sheet created."));

  const submitDispatch = () =>
    act.run(async () => {
      if (!dispatchForm) return;
      let odometerStart: number | null = null;
      if (dispatchForm.odometerStart.trim() !== "") {
        const parsed = parseDecimal(dispatchForm.odometerStart, 1);
        if (parsed === null || parsed < 0) {
          act.setError(tl("Starting odometer must be a non-negative reading with at most 1 decimal."));
          return;
        }
        odometerStart = parsed;
      }
      await api<Trip>(`${c.base}/transport/trips/${dispatchForm.trip.id}/dispatch`, {
        method: "POST",
        body: { odometerStart },
      });
      setDispatchForm(null);
      await reloadAll();
    }, tl("Trip dispatched."));

  const submitComplete = () =>
    act.run(async () => {
      if (!completeForm) return;
      let odometerEnd: number | null = null;
      if (completeForm.odometerEnd.trim() !== "") {
        const parsed = parseDecimal(completeForm.odometerEnd, 1);
        if (parsed === null || parsed < 0) {
          act.setError(tl("Ending odometer must be a non-negative reading with at most 1 decimal."));
          return;
        }
        if (completeForm.trip.odometerStart !== null && parsed < completeForm.trip.odometerStart) {
          act.setError(tl("Ending odometer cannot be less than starting odometer ({odometerStart}).", { odometerStart: completeForm.trip.odometerStart }));
          return;
        }
        odometerEnd = parsed;
      }
      const fuelCost = parseAmount(completeForm.fuelCost);
      const tollAndOtherCost = parseAmount(completeForm.tollAndOtherCost);
      if (fuelCost === null || fuelCost < 0 || tollAndOtherCost === null || tollAndOtherCost < 0) {
        act.setError(tl("Fuel and toll costs must be non-negative amounts with at most 2 decimals."));
        return;
      }

      await api<Trip>(`${c.base}/transport/trips/${completeForm.trip.id}/complete`, {
        method: "POST",
        body: {
          odometerEnd,
          fuelCost,
          tollAndOtherCost,
          delayNotes: completeForm.delayNotes.trim() || null,
        },
      });
      setCompleteForm(null);
      await reloadAll();
    }, tl("Trip completed."));

  const submitCancel = () =>
    act.run(async () => {
      if (!cancelForm) return;
      await api<Trip>(`${c.base}/transport/trips/${cancelForm.trip.id}/cancel`, {
        method: "POST",
        body: { reason: cancelForm.reason.trim() || null },
      });
      setCancelForm(null);
      await reloadAll();
    }, tl("Trip cancelled."));

  const exportCsv = () =>
    act.run(async () => {
      const csvQuery = qs({
        status: statusFilter || undefined,
        vehicleId: vehicleFilter || undefined,
        format: "csv",
      });
      await download(`${c.base}/transport/trips${csvQuery}`, "trip-sheets.csv");
    });

  const anyModalOpen = createForm !== null || dispatchForm !== null || completeForm !== null || cancelForm !== null;
  const availableShipments = (shipments.data?.items ?? []).filter(
    (s) => s.status !== "Cancelled" && (!createForm || s.branchId === createForm.branchId),
  );
  const sum = summary.data;

  return (
    <>
      <PageHeader
        title="Route & trip sheets"
        subtitle="Plan routes, link vehicles and shipments, dispatch and record odometer distance, fuel and toll expenses."
        actions={
          <div className="row gap-sm">
            <Button busy={act.busy} onClick={() => void exportCsv()}>
              {tl("Export CSV")}
            </Button>
            {can && (
              <Button variant="primary" onClick={openCreate}>
                {tl("New trip sheet")}
              </Button>
            )}
          </div>
        }
      />

      <Alert>{error ?? summary.error ?? (anyModalOpen ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      {sum && (
        <div className="grid grid-4">
          <div className="stat card">
            <div className="stat-label">{tl("Fleet utilisation")}</div>
            <div className="stat-value">
              {tl("{activeVehicles} active / {maintenanceVehicles} maint.", { activeVehicles: sum.activeVehicles, maintenanceVehicles: sum.maintenanceVehicles })}
            </div>
            <div className="small muted">
              {sum.expiringComplianceCount > 0 ? (
                <Badge tone={sum.expiredComplianceCount > 0 ? "bad" : "warn"}>
                  {tl("{count} compliance alert(s)", { count: sum.expiringComplianceCount })}
                </Badge>
              ) : (
                tl("Compliance up to date")
              )}
            </div>
          </div>
          <div className="stat card">
            <div className="stat-label">{tl("Trip completion")}</div>
            <div className="stat-value">
              {sum.tripCompletionRatePercent === null ? "—" : `${sum.tripCompletionRatePercent}%`}
            </div>
            <div className="small muted">
              {tl("{completedTrips} completed", { completedTrips: sum.completedTrips })}{" "}· {tl("{dispatchedTrips} dispatched", { dispatchedTrips: sum.dispatchedTrips })}{" "}· {tl("{plannedTrips} planned", { plannedTrips: sum.plannedTrips })}
            </div>
          </div>
          <div className="stat card">
            <div className="stat-label">{tl("Total distance")}</div>
            <div className="stat-value">{tl("{totalDistanceKm} km", { totalDistanceKm: qtyFmt(sum.totalDistanceKm) })}</div>
            <div className="small muted">{tl("Across {completedTrips} completed trips", { completedTrips: sum.completedTrips })}</div>
          </div>
          <div className="stat card">
            <div className="stat-label">{tl("Trip cost & cost / km")}</div>
            <div className="stat-value">{money(sum.totalTripCost)}</div>
            <div className="small muted">
              {tl("Average per km: {cost}", { cost: sum.averageCostPerKm === null ? "—" : money(sum.averageCostPerKm) })}{" "}· {tl("Fuel {totalFuelCost}", { totalFuelCost: money(sum.totalFuelCost) })}
            </div>
          </div>
        </div>
      )}

      <div className="row gap-sm">
        <Field label="Status">
          <select aria-label={tl("Status")} value={statusFilter} onChange={(e) => setStatusFilter(e.target.value as TripStatus | "")}>
            <option value="">{tl("All statuses")}</option>
            {(Object.keys(TRIP_STATUS) as TripStatus[]).map((st) => (
              <option key={st} value={st}>
                {tl(TRIP_STATUS[st].label)}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Vehicle">
          <select aria-label={tl("Vehicle")} value={vehicleFilter} onChange={(e) => setVehicleFilter(e.target.value)}>
            <option value="">{tl("All vehicles")}</option>
            {(vehicles.data ?? []).map((v) => (
              <option key={v.id} value={v.id}>
                {v.registrationNo} · {v.vehicleType}
              </option>
            ))}
          </select>
        </Field>
      </div>

      <div className="card">
        {loading && !trips ? (
          <Loading />
        ) : !trips?.length ? (
          <Empty title="No trip sheets yet." />
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{tl("Trip #")}</th>
                  <th>{tl("Planned")}</th>
                  <th>{tl("Route")}</th>
                  <th>{tl("Vehicle / Carrier")}</th>
                  <th>{tl("Shipments")}</th>
                  <th className="num">{tl("Distance (km)")}</th>
                  <th className="num">{tl("Total cost")}</th>
                  <th>{tl("Status")}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {trips.map((t) => (
                  <tr key={t.id}>
                    <td className="mono">{t.number}</td>
                    <td>
                      <div>{date(t.plannedDate)}</div>
                      {t.dispatchedAt && <div className="small muted">{tl("Left {dispatchedAt}", { dispatchedAt: dateTime(t.dispatchedAt) })}</div>}
                    </td>
                    <td>
                      <div>
                        {t.origin} → {t.destination}
                      </div>
                      {t.routeStops && <div className="small muted">{tl("Via {routeStops}", { routeStops: t.routeStops })}</div>}
                      {t.delayNotes && <div className="small muted">{t.delayNotes}</div>}
                    </td>
                    <td>
                      <div className="mono">{t.vehicleRegistrationNo ?? "—"}</div>
                      <div className="small muted">{[t.carrierName, t.driverName].filter(Boolean).join(" · ") || "—"}</div>
                    </td>
                    <td>
                      {t.shipments.length === 0 ? (
                        <span className="muted">—</span>
                      ) : (
                        <div className="small">
                          {t.shipments.map((s, idx) => (
                            <span key={s.shipmentId}>
                              {idx > 0 && ", "}
                              <Link href={`${c.path}/shipments/${s.shipmentId}`} className="mono">
                                {s.number ?? s.shipmentId.slice(0, 8)}
                              </Link>
                            </span>
                          ))}
                        </div>
                      )}
                    </td>
                    <td className="num">
                      {t.distanceKm === null ? "—" : qtyFmt(t.distanceKm)}
                      {t.odometerStart !== null && (
                        <div className="small muted">
                          {qtyFmt(t.odometerStart)} → {t.odometerEnd === null ? "…" : qtyFmt(t.odometerEnd)}
                        </div>
                      )}
                    </td>
                    <td className="num">
                      {money(t.totalCost)}
                      {t.totalCost > 0 && (
                        <div className="small muted">
                          {tl("Fuel {fuelCost}", { fuelCost: money(t.fuelCost) })}{" "}· {tl("Toll {tollAndOtherCost}", { tollAndOtherCost: money(t.tollAndOtherCost) })}
                        </div>
                      )}
                    </td>
                    <td>
                      <Badge tone={TRIP_STATUS[t.status].tone}>{TRIP_STATUS[t.status].label}</Badge>
                    </td>
                    <td>
                      {can && (
                        <div className="row gap-sm">
                          {t.status === "Planned" && (
                            <>
                              <Button
                                variant="primary"
                                onClick={() => {
                                  act.setError(null);
                                  setDispatchForm({
                                    trip: t,
                                    odometerStart: t.odometerStart === null ? "" : String(t.odometerStart),
                                  });
                                }}
                              >
                                {tl("Dispatch")}
                              </Button>
                              <Button
                                variant="danger"
                                onClick={() => {
                                  act.setError(null);
                                  setCancelForm({ trip: t, reason: "" });
                                }}
                              >
                                {tl("Cancel")}
                              </Button>
                            </>
                          )}
                          {t.status === "Dispatched" && (
                            <Button
                              variant="primary"
                              onClick={() => {
                                act.setError(null);
                                setCompleteForm({
                                  trip: t,
                                  odometerEnd: t.odometerStart === null ? "" : String(t.odometerStart),
                                  fuelCost: "0",
                                  tollAndOtherCost: "0",
                                  delayNotes: "",
                                });
                              }}
                            >
                              {tl("Complete")}
                            </Button>
                          )}
                        </div>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Create Trip Modal */}
      <Modal
        size="lg"
        title="New trip sheet"
        open={createForm !== null}
        onClose={() => setCreateForm(null)}
        footer={
          <>
            <Button onClick={() => setCreateForm(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitCreate()}>
              {tl("Create trip sheet")}
            </Button>
          </>
        }
      >
        {createForm && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <div className="form-grid">
              <BranchSelect value={createForm.branchId} onChange={(branchId) => setCreate({ branchId, shipmentIds: [] })} />
              <Field label="Planned date" required>
                <input type="date" value={createForm.plannedDate} onChange={(e) => setCreate({ plannedDate: e.target.value })} />
              </Field>
              <Field label="Origin" required>
                <input value={createForm.origin} maxLength={160} placeholder="Chennai Plant" onChange={(e) => setCreate({ origin: e.target.value })} />
              </Field>
              <Field label="Destination" required>
                <input value={createForm.destination} maxLength={160} placeholder="Bengaluru Hub" onChange={(e) => setCreate({ destination: e.target.value })} />
              </Field>
              <Field label="Route stops" wide>
                <input value={createForm.routeStops} maxLength={1000} placeholder="Vellore, Krishnagiri, Hosur" onChange={(e) => setCreate({ routeStops: e.target.value })} />
              </Field>
              <Field label="Vehicle">
                <select aria-label={tl("Vehicle")} value={createForm.vehicleId} onChange={(e) => onVehiclePicked(e.target.value)}>
                  <option value="">{tl("Unassigned")}</option>
                  {(vehicles.data ?? [])
                    .filter((v) => v.status !== "Inactive")
                    .map((v) => (
                      <option key={v.id} value={v.id}>
                        {v.registrationNo} · {v.vehicleType}
                      </option>
                    ))}
                </select>
              </Field>
              <Field label="Carrier">
                <select aria-label={tl("Carrier")} value={createForm.carrierId} onChange={(e) => setCreate({ carrierId: e.target.value })}>
                  <option value="">{tl("None")}</option>
                  {(carriers.data ?? [])
                    .filter((cr) => cr.isActive)
                    .map((cr) => (
                      <option key={cr.id} value={cr.id}>
                        {cr.code} · {cr.name}
                      </option>
                    ))}
                </select>
              </Field>
              <Field label="Driver name">
                <input value={createForm.driverName} maxLength={120} onChange={(e) => setCreate({ driverName: e.target.value })} />
              </Field>
              <Field label="Driver phone">
                <input value={createForm.driverPhone} maxLength={30} onChange={(e) => setCreate({ driverPhone: e.target.value })} />
              </Field>
              <Field label="Starting odometer (km)" hint="Optional; can also be recorded at dispatch">
                <input inputMode="decimal" value={createForm.odometerStart} onChange={(e) => setCreate({ odometerStart: e.target.value })} />
              </Field>
            </div>

            <h3>{tl("Link shipments (optional)")}</h3>
            {shipments.loading && !shipments.data ? (
              <Loading />
            ) : !availableShipments.length ? (
              <p className="muted">{tl("No active shipments available for this branch.")}</p>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th />
                      <th>{tl("Shipment")}</th>
                      <th>{tl("Carrier")}</th>
                      <th>{tl("Planned")}</th>
                      <th>{tl("Status")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {availableShipments.map((s) => (
                      <tr key={s.id}>
                        <td>
                          <input
                            type="checkbox"
                            aria-label={tl("Link shipment {number}", { number: s.number ?? s.id })}
                            checked={createForm.shipmentIds.includes(s.id)}
                            onChange={(e) =>
                              setCreate({
                                shipmentIds: e.target.checked
                                  ? [...createForm.shipmentIds, s.id]
                                  : createForm.shipmentIds.filter((x) => x !== s.id),
                              })
                            }
                          />
                        </td>
                        <td className="mono">{s.number ?? s.id.slice(0, 8)}</td>
                        <td>{s.carrierName}</td>
                        <td>{date(s.plannedDate)}</td>
                        <td>{tl(words(s.status))}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        )}
      </Modal>

      {/* Dispatch Modal */}
      <Modal
        title={dispatchForm ? tl("Dispatch {number}", { number: dispatchForm.trip.number }) : tl("Dispatch trip")}
        open={dispatchForm !== null}
        onClose={() => setDispatchForm(null)}
        footer={
          <>
            <Button onClick={() => setDispatchForm(null)}>{tl("Back")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitDispatch()}>
              {tl("Confirm dispatch")}
            </Button>
          </>
        }
      >
        {dispatchForm && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <p className="muted">
              {dispatchForm.trip.origin} → {dispatchForm.trip.destination}
              {dispatchForm.trip.vehicleRegistrationNo ? ` · ${dispatchForm.trip.vehicleRegistrationNo}` : ""}
            </p>
            <Field label="Starting odometer (km)" hint="Optional reading at departure">
              <input
                inputMode="decimal"
                value={dispatchForm.odometerStart}
                onChange={(e) => setDispatchForm({ ...dispatchForm, odometerStart: e.target.value })}
              />
            </Field>
          </div>
        )}
      </Modal>

      {/* Complete Modal */}
      <Modal
        title={completeForm ? tl("Complete {number}", { number: completeForm.trip.number }) : tl("Complete trip")}
        open={completeForm !== null}
        onClose={() => setCompleteForm(null)}
        footer={
          <>
            <Button onClick={() => setCompleteForm(null)}>{tl("Back")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitComplete()}>
              {tl("Complete trip")}
            </Button>
          </>
        }
      >
        {completeForm && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <p className="muted">
              {completeForm.trip.origin} → {completeForm.trip.destination}
              {completeForm.trip.odometerStart !== null ? tl(" · Start odometer: {odometerStart} km", { odometerStart: qtyFmt(completeForm.trip.odometerStart) }) : ""}
            </p>
            <div className="form-grid">
              <Field label="Ending odometer (km)" hint="Must be at least the starting odometer">
                <input
                  inputMode="decimal"
                  value={completeForm.odometerEnd}
                  onChange={(e) => setCompleteForm({ ...completeForm, odometerEnd: e.target.value })}
                />
              </Field>
              <Field label="Fuel cost">
                <input
                  inputMode="decimal"
                  value={completeForm.fuelCost}
                  onChange={(e) => setCompleteForm({ ...completeForm, fuelCost: e.target.value })}
                />
              </Field>
              <Field label="Toll & other cost">
                <input
                  inputMode="decimal"
                  value={completeForm.tollAndOtherCost}
                  onChange={(e) => setCompleteForm({ ...completeForm, tollAndOtherCost: e.target.value })}
                />
              </Field>
              <Field label="Delay / trip notes" wide>
                <input
                  value={completeForm.delayNotes}
                  maxLength={1000}
                  onChange={(e) => setCompleteForm({ ...completeForm, delayNotes: e.target.value })}
                />
              </Field>
            </div>
          </div>
        )}
      </Modal>

      {/* Cancel Modal */}
      <Modal
        title={cancelForm ? tl("Cancel {number}", { number: cancelForm.trip.number }) : tl("Cancel trip")}
        open={cancelForm !== null}
        onClose={() => setCancelForm(null)}
        footer={
          <>
            <Button onClick={() => setCancelForm(null)}>{tl("Back")}</Button>
            <Button variant="danger" busy={act.busy} onClick={() => void submitCancel()}>
              {tl("Cancel trip")}
            </Button>
          </>
        }
      >
        {cancelForm && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <Field label="Cancellation reason" hint="Optional note stored on the trip sheet">
              <input
                value={cancelForm.reason}
                maxLength={1000}
                onChange={(e) => setCancelForm({ ...cancelForm, reason: e.target.value })}
              />
            </Field>
          </div>
        )}
      </Modal>
    </>
  );
}
