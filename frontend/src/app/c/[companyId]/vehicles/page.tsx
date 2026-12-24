"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Carrier } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type VehicleStatus = "Active" | "Maintenance" | "Inactive";
type ComplianceStatus = "Valid" | "ExpiringSoon" | "Expired";

type Vehicle = {
  id: string;
  registrationNo: string;
  vehicleType: string;
  capacityKg: number | null;
  ownFleet: boolean;
  carrierId: string | null;
  carrierName: string | null;
  driverName: string | null;
  driverPhone: string | null;
  permitExpiry: string | null;
  insuranceExpiry: string | null;
  fitnessExpiry: string | null;
  permitStatus: ComplianceStatus;
  insuranceStatus: ComplianceStatus;
  fitnessStatus: ComplianceStatus;
  hasComplianceAlert: boolean;
  status: VehicleStatus;
  notes: string | null;
};

type Form = {
  id: string | null;
  registrationNo: string;
  vehicleType: string;
  capacityKg: string;
  ownFleet: boolean;
  carrierId: string;
  driverName: string;
  driverPhone: string;
  permitExpiry: string;
  insuranceExpiry: string;
  fitnessExpiry: string;
  status: VehicleStatus;
  notes: string;
};

const VEHICLE_STATUS: Record<VehicleStatus, { label: string; tone: "good" | "warn" | "neutral" }> = {
  Active: { label: "Active", tone: "good" },
  Maintenance: { label: "Maintenance", tone: "warn" },
  Inactive: { label: "Inactive", tone: "neutral" },
};

const COMPLIANCE_META: Record<ComplianceStatus, { label: string; tone: "good" | "warn" | "bad" }> = {
  Valid: { label: "Valid", tone: "good" },
  ExpiringSoon: { label: "Expiring soon", tone: "warn" },
  Expired: { label: "Expired", tone: "bad" },
};

function ComplianceCell({ expiry, status }: { expiry: string | null; status: ComplianceStatus }) {
  if (!expiry) return <span className="muted">—</span>;
  const meta = COMPLIANCE_META[status];
  return (
    <div className="stack">
      <span className="small">{date(expiry)}</span>
      <Badge tone={meta.tone}>{meta.label}</Badge>
    </div>
  );
}

const emptyForm = (): Form => ({
  id: null,
  registrationNo: "",
  vehicleType: "Truck",
  capacityKg: "",
  ownFleet: true,
  carrierId: "",
  driverName: "",
  driverPhone: "",
  permitExpiry: "",
  insuranceExpiry: "",
  fitnessExpiry: "",
  status: "Active",
  notes: "",
});

export default function VehiclesPage() {
  const tl = useT();
  const c = useCompany();
  const [fleetFilter, setFleetFilter] = useState<"" | "own" | "carrier">("");
  const [statusFilter, setStatusFilter] = useState<VehicleStatus | "">("");

  const ownFleetParam = fleetFilter === "own" ? true : fleetFilter === "carrier" ? false : undefined;
  const { data, error, loading, reload } = useApi<Vehicle[]>(
    `${c.base}/transport/vehicles${qs({ ownFleet: ownFleetParam, status: statusFilter || undefined })}`,
  );
  const carriers = useApi<Carrier[]>(`${c.base}/transport/carriers`);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("sales.deliver");

  const set = (patch: Partial<Form>) => form && setForm({ ...form, ...patch });

  const openEdit = (v: Vehicle) => {
    act.setError(null);
    setForm({
      id: v.id,
      registrationNo: v.registrationNo,
      vehicleType: v.vehicleType,
      capacityKg: v.capacityKg === null ? "" : String(v.capacityKg),
      ownFleet: v.ownFleet,
      carrierId: v.carrierId ?? "",
      driverName: v.driverName ?? "",
      driverPhone: v.driverPhone ?? "",
      permitExpiry: v.permitExpiry ?? "",
      insuranceExpiry: v.insuranceExpiry ?? "",
      fitnessExpiry: v.fitnessExpiry ?? "",
      status: v.status,
      notes: v.notes ?? "",
    });
  };

  const save = () =>
    act.run(async () => {
      if (!form) return;
      if (!form.registrationNo.trim()) {
        act.setError(tl("Registration number is required."));
        return;
      }
      if (!form.vehicleType.trim()) {
        act.setError(tl("Vehicle type is required."));
        return;
      }
      let capacityKg: number | null = null;
      if (form.capacityKg.trim() !== "") {
        const parsed = parseDecimal(form.capacityKg, 2);
        if (parsed === null || parsed < 0) {
          act.setError(tl("Capacity (kg) must be a non-negative number with at most 2 decimals."));
          return;
        }
        capacityKg = parsed;
      }

      await api<Vehicle>(`${c.base}/transport/vehicles${form.id ? `/${form.id}` : ""}`, {
        method: form.id ? "PUT" : "POST",
        body: {
          registrationNo: form.registrationNo.trim(),
          vehicleType: form.vehicleType.trim(),
          capacityKg,
          ownFleet: form.ownFleet,
          carrierId: form.carrierId || null,
          driverName: form.driverName.trim() || null,
          driverPhone: form.driverPhone.trim() || null,
          permitExpiry: form.permitExpiry || null,
          insuranceExpiry: form.insuranceExpiry || null,
          fitnessExpiry: form.fitnessExpiry || null,
          status: form.status,
          notes: form.notes.trim() || null,
        },
      });
      setForm(null);
      await reload();
    }, tl("Vehicle saved."));

  const list = data ?? [];
  const activeCount = list.filter((v) => v.status === "Active").length;
  const maintenanceCount = list.filter((v) => v.status === "Maintenance").length;
  const expiredCount = list.filter(
    (v) => v.status !== "Inactive" && (v.permitStatus === "Expired" || v.insuranceStatus === "Expired" || v.fitnessStatus === "Expired"),
  ).length;
  const expiringSoonCount = list.filter(
    (v) =>
      v.status !== "Inactive" &&
      v.hasComplianceAlert &&
      v.permitStatus !== "Expired" &&
      v.insuranceStatus !== "Expired" &&
      v.fitnessStatus !== "Expired",
  ).length;

  return (
    <>
      <PageHeader
        title="Vehicles"
        subtitle="Own-fleet and carrier-operated vehicle register with permit, insurance and fitness compliance expiry tracking."
        actions={
          can && (
            <Button
              variant="primary"
              onClick={() => {
                act.setError(null);
                setForm(emptyForm());
              }}
            >
              {tl("New vehicle")}
            </Button>
          )
        }
      />

      <Alert>{error ?? (form ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {expiredCount > 0 && (
        <Alert kind="warning">
          {tl("{expiredCount} active vehicle(s) with an expired permit, insurance or fitness certificate.", { expiredCount })}
        </Alert>
      )}

      {data && (
        <div className="grid grid-4">
          <div className="stat card">
            <div className="stat-label">{tl("Vehicles shown")}</div>
            <div className="stat-value">{list.length}</div>
          </div>
          <div className="stat card">
            <div className="stat-label">{tl("Active")}</div>
            <div className="stat-value">{activeCount}</div>
          </div>
          <div className="stat card">
            <div className="stat-label">{tl("In maintenance")}</div>
            <div className="stat-value">{maintenanceCount > 0 ? <Badge tone="warn">{maintenanceCount}</Badge> : 0}</div>
          </div>
          <div className="stat card">
            <div className="stat-label">{tl("Compliance alerts")}</div>
            <div className="stat-value">
              {expiredCount + expiringSoonCount > 0 ? (
                <Badge tone={expiredCount > 0 ? "bad" : "warn"}>
                  {tl("{expiredCount} expired", { expiredCount })}{" "}· {tl("{expiringSoonCount} soon", { expiringSoonCount })}
                </Badge>
              ) : (
                <Badge tone="good">{tl("All valid")}</Badge>
              )}
            </div>
          </div>
        </div>
      )}

      <div className="row gap-sm">
        <Field label="Fleet ownership">
          <select aria-label={tl("Fleet ownership")} value={fleetFilter} onChange={(e) => setFleetFilter(e.target.value as "" | "own" | "carrier")}>
            <option value="">{tl("All vehicles")}</option>
            <option value="own">{tl("Own fleet")}</option>
            <option value="carrier">{tl("Carrier")}</option>
          </select>
        </Field>
        <Field label="Status">
          <select aria-label={tl("Status")} value={statusFilter} onChange={(e) => setStatusFilter(e.target.value as VehicleStatus | "")}>
            <option value="">{tl("All statuses")}</option>
            {(Object.keys(VEHICLE_STATUS) as VehicleStatus[]).map((st) => (
              <option key={st} value={st}>
                {tl(VEHICLE_STATUS[st].label)}
              </option>
            ))}
          </select>
        </Field>
      </div>

      <div className="card">
        {loading && !data ? (
          <Loading />
        ) : !list.length ? (
          <Empty title="No vehicles registered yet." />
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{tl("Registration")}</th>
                  <th>{tl("Type / Capacity")}</th>
                  <th>{tl("Ownership / Carrier")}</th>
                  <th>{tl("Driver")}</th>
                  <th>{tl("Permit")}</th>
                  <th>{tl("Insurance")}</th>
                  <th>{tl("Fitness")}</th>
                  <th>{tl("Status")}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {list.map((v) => (
                  <tr key={v.id}>
                    <td className="mono">{v.registrationNo}</td>
                    <td>
                      <div>{v.vehicleType}</div>
                      {v.capacityKg !== null && <div className="small muted">{tl("{capacityKg} kg", { capacityKg: qtyFmt(v.capacityKg) })}</div>}
                    </td>
                    <td>
                      <div>{v.ownFleet ? <Badge tone="info">{tl("Own fleet")}</Badge> : <Badge>{tl("Carrier")}</Badge>}</div>
                      {v.carrierName && <div className="small muted">{v.carrierName}</div>}
                    </td>
                    <td>
                      <div>{v.driverName ?? "—"}</div>
                      {v.driverPhone && <div className="small muted">{v.driverPhone}</div>}
                    </td>
                    <td>
                      <ComplianceCell expiry={v.permitExpiry} status={v.permitStatus} />
                    </td>
                    <td>
                      <ComplianceCell expiry={v.insuranceExpiry} status={v.insuranceStatus} />
                    </td>
                    <td>
                      <ComplianceCell expiry={v.fitnessExpiry} status={v.fitnessStatus} />
                    </td>
                    <td>
                      <Badge tone={VEHICLE_STATUS[v.status].tone}>{VEHICLE_STATUS[v.status].label}</Badge>
                    </td>
                    <td>
                      {can && (
                        <Button variant="ghost" onClick={() => openEdit(v)}>
                          {tl("Edit")}
                        </Button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      <Modal
        size="lg"
        title={form?.id ? tl("Edit vehicle") : tl("New vehicle")}
        open={form !== null}
        onClose={() => setForm(null)}
        footer={
          <>
            <Button onClick={() => setForm(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void save()}>
              {tl("Save vehicle")}
            </Button>
          </>
        }
      >
        {form && (
          <div className="stack">
            <Alert>{act.error}</Alert>
            <div className="form-grid">
              <Field label="Registration no." required>
                <input
                  value={form.registrationNo}
                  maxLength={40}
                  placeholder="TN-01-AB-1234"
                  onChange={(e) => set({ registrationNo: e.target.value.toUpperCase() })}
                />
              </Field>
              <Field label="Vehicle type" required>
                <input
                  value={form.vehicleType}
                  maxLength={60}
                  placeholder={tl("Truck, Mini Van, 20ft Container")}
                  onChange={(e) => set({ vehicleType: e.target.value })}
                />
              </Field>
              <Field label="Capacity (kg)">
                <input
                  inputMode="decimal"
                  value={form.capacityKg}
                  placeholder="10000"
                  onChange={(e) => set({ capacityKg: e.target.value })}
                />
              </Field>
              <Field label="Status">
                <select aria-label={tl("Vehicle status")} value={form.status} onChange={(e) => set({ status: e.target.value as VehicleStatus })}>
                  {(Object.keys(VEHICLE_STATUS) as VehicleStatus[]).map((st) => (
                    <option key={st} value={st}>
                      {tl(VEHICLE_STATUS[st].label)}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Ownership">
                <select
                  aria-label={tl("Ownership")}
                  value={form.ownFleet ? "own" : "carrier"}
                  onChange={(e) => set({ ownFleet: e.target.value === "own" })}
                >
                  <option value="own">{tl("Own fleet")}</option>
                  <option value="carrier">{tl("Carrier-operated")}</option>
                </select>
              </Field>
              <Field label="Carrier" hint="Optional link to transporter master">
                <select aria-label={tl("Carrier")} value={form.carrierId} onChange={(e) => set({ carrierId: e.target.value })}>
                  <option value="">{tl("None")}</option>
                  {(carriers.data ?? []).map((cr) => (
                    <option key={cr.id} value={cr.id}>
                      {cr.code} · {cr.name}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Driver name">
                <input value={form.driverName} maxLength={120} onChange={(e) => set({ driverName: e.target.value })} />
              </Field>
              <Field label="Driver phone">
                <input value={form.driverPhone} maxLength={30} onChange={(e) => set({ driverPhone: e.target.value })} />
              </Field>
              <Field label="Permit expiry" hint="Alerts within 30 days">
                <input type="date" value={form.permitExpiry} onChange={(e) => set({ permitExpiry: e.target.value })} />
              </Field>
              <Field label="Insurance expiry" hint="Alerts within 30 days">
                <input type="date" value={form.insuranceExpiry} onChange={(e) => set({ insuranceExpiry: e.target.value })} />
              </Field>
              <Field label="Fitness expiry" hint="Alerts within 30 days">
                <input type="date" value={form.fitnessExpiry} onChange={(e) => set({ fitnessExpiry: e.target.value })} />
              </Field>
              <Field label="Notes" wide>
                <input value={form.notes} maxLength={1000} onChange={(e) => set({ notes: e.target.value })} />
              </Field>
            </div>
          </div>
        )}
      </Modal>
    </>
  );
}
