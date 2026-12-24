"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PERMIT_KIND_LABEL, isoToLocal, localToIso, type EhsLookups, type Permit, type PermitKind } from "@/lib/ehsTypes";
import { PermitPhase } from "@/components/EhsActions";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";


/** Permits to work for hazardous jobs: drafted, requested, approved by a second person, closed when the area is safe. */
export default function PermitsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error, loading } = useApi<Permit[]>(`${c.base}/ehs/permits`);
  const canCreate = c.has("ehs.manage");
  const lookups = useApi<EhsLookups>(canCreate ? `${c.base}/ehs/lookups` : null);
  const now = new Date();
  const [f, setF] = useState({
    branchId: c.branches[0]?.id ?? "", kind: "HotWork" as PermitKind, location: "", equipmentId: "", workOrderId: "", description: "", hazards: "",
    precautions: "", workers: "", validFrom: isoToLocal(now.toISOString()), validTo: isoToLocal(new Date(now.getTime() + 8 * 3600_000).toISOString()),
  });
  const set = (p: Partial<typeof f>) => setF((x) => ({ ...x, ...p }));
  const [open, setOpen] = useState(false);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const general = f.kind === "General";
  const create = () => void act.run(async () => {
    const p = await api<Permit>(`${c.base}/ehs/permits`, { method: "POST", headers: { "Idempotency-Key": key.current }, body: {
      branchId: f.branchId, kind: f.kind, location: f.location, equipmentId: f.equipmentId || null, workOrderId: f.workOrderId || null,
      description: f.description, hazards: f.hazards || null, precautions: f.precautions || null, workers: f.workers || null,
      validFrom: localToIso(f.validFrom), validTo: localToIso(f.validTo) } });
    router.push(`${c.path}/ehs/permits/${p.id}`);
  });
  const wos = (lookups.data?.workOrders ?? []).filter((w) => w.branchId === f.branchId);

  return (
    <>
      <PageHeader title="Permits to work" subtitle="Hot work, confined space, work at height, electrical and other hazardous jobs"
        actions={canCreate && !open ? <Button variant="primary" onClick={() => setOpen(true)}>{tl("New permit")}</Button> : undefined} />
      <p className="muted small">{tl("A permit is approved by someone other than the person who requested it, is valid only inside its time window, and is closed once the work is finished and the area is safe. Two approved permits of the same kind cannot overlap on the same equipment. The system records the permit; isolation and gas testing are done on site.")}</p>
      {open && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <Field label="Branch"><select aria-label={tl("Branch")} value={f.branchId} onChange={(e) => set({ branchId: e.target.value, workOrderId: "" })}>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
            <Field label="Kind of work"><select aria-label={tl("Kind of work")} value={f.kind} onChange={(e) => set({ kind: e.target.value as PermitKind })}>
              {Object.entries(PERMIT_KIND_LABEL).map(([k, v]) => <option key={k} value={k}>{tl(v)}</option>)}</select></Field>
            <Field label="Location" required><input aria-label={tl("Location")} value={f.location} maxLength={200} onChange={(e) => set({ location: e.target.value })} /></Field>
            <Field label="Maintenance work order"><select aria-label={tl("Work order")} value={f.workOrderId} onChange={(e) => {
              const w = wos.find((x) => x.id === e.target.value); set({ workOrderId: e.target.value, equipmentId: w?.equipmentId ?? f.equipmentId }); }}>
              <option value="">{tl("None")}</option>{wos.map((w) => <option key={w.id} value={w.id}>{w.number ?? tl("draft")} · {tl(words(w.status))}</option>)}</select></Field>
            <Field label="Equipment"><select aria-label={tl("Equipment")} value={f.equipmentId} disabled={!!f.workOrderId} onChange={(e) => set({ equipmentId: e.target.value })}>
              <option value="">{tl("None")}</option>{(lookups.data?.equipment ?? []).filter((x) => x.branchId === f.branchId).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
            <Field label="Valid from"><input aria-label={tl("Valid from")} type="datetime-local" value={f.validFrom} onChange={(e) => set({ validFrom: e.target.value })} /></Field>
            <Field label="Valid to"><input aria-label={tl("Valid to")} type="datetime-local" value={f.validTo} onChange={(e) => set({ validTo: e.target.value })} /></Field>
            <Field label="Work to be done" required wide><textarea aria-label={tl("Work to be done")} rows={2} value={f.description} maxLength={2000} onChange={(e) => set({ description: e.target.value })} /></Field>
            <Field label="Hazards" required={!general} wide><textarea aria-label={tl("Hazards")} rows={2} value={f.hazards} maxLength={2000} onChange={(e) => set({ hazards: e.target.value })} /></Field>
            <Field label="Precautions" required={!general} hint="Isolation, lock-out, gas test, fire watch, harness…" wide>
              <textarea aria-label={tl("Precautions")} rows={2} value={f.precautions} maxLength={2000} onChange={(e) => set({ precautions: e.target.value })} /></Field>
            <Field label="Workers" wide><input aria-label={tl("Workers")} value={f.workers} maxLength={500} onChange={(e) => set({ workers: e.target.value })} /></Field>
          </div>
          <Alert>{act.error}</Alert>
          <Button variant="primary" busy={act.busy} disabled={!f.location.trim() || !f.description.trim() || (!general && (!f.hazards.trim() || !f.precautions.trim()))} onClick={create}>{tl("Save draft")}</Button>
          <Button variant="ghost" onClick={() => setOpen(false)}>{tl("Close")}</Button>
        </div></div>
      )}
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="permits">
          <thead><tr><th>{tl("Number")}</th><th>{tl("Kind")}</th><th>{tl("Location")}</th><th>{tl("Equipment")}</th><th>{tl("From")}</th><th>{tl("To")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={7} className="muted">{tl("No permits yet.")}</td></tr> : (data ?? []).map((p) => (
            <tr key={p.id}>
              <td><Link className="mono" href={`${c.path}/ehs/permits/${p.id}`}>{p.number ?? tl("Draft")}</Link></td><td>{tl(PERMIT_KIND_LABEL[p.kind])}</td>
              <td>{p.location}</td><td>{p.equipmentName ?? ""}</td><td>{dateTime(p.validFrom)}</td><td>{dateTime(p.validTo)}</td><td><PermitPhase p={p} /></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
