"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { EnvironmentalCategory, EnvParameter, EnvReading } from "@/lib/ehsTypes";
import { NewActionForm } from "@/components/EhsActions";
import { Alert, Badge, Button, Field, Loading, PageHeader } from "@/components/ui";

const limits = (lo: number | null, hi: number | null) => lo === null && hi === null ? "No limit" : lo === null ? `≤ ${hi}` : hi === null ? `≥ ${lo}` : `${lo} – ${hi}`;
const num = (s: string) => (s.trim() === "" ? null : parseDecimal(s, 4));

/** Environmental monitoring by manual entry: parameters with limits, readings and exceedances. Nothing is read from sensors. */
export default function EnvironmentPage() {
  const c = useCompany();
  const params = useApi<EnvParameter[]>(`${c.base}/ehs/parameters`);
  const [filter, setFilter] = useState({ parameterId: "", exceeded: false });
  const q = new URLSearchParams();
  if (filter.parameterId) q.set("parameterId", filter.parameterId);
  if (filter.exceeded) q.set("exceeded", "true");
  const readings = useApi<EnvReading[]>(`${c.base}/ehs/readings?${q}`);
  const canManage = c.has("ehs.manage");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const [r, setR] = useState({ parameterId: "", readingDate: todayIso(), value: "", location: "", reference: "", notes: "" });
  const [p, setP] = useState<{ id: string | null; branchId: string; code: string; name: string; category: EnvironmentalCategory; unit: string; lower: string; upper: string; isActive: boolean } | null>(null);
  const [actionFor, setActionFor] = useState<string | null>(null);
  const [cancel, setCancel] = useState<{ id: string; reason: string } | null>(null);

  const reload = async () => { await params.reload(); await readings.reload(); };
  const record = () => void act.run(async () => {
    await api(`${c.base}/ehs/readings`, { method: "POST", headers: { "Idempotency-Key": key.current }, body: {
      parameterId: r.parameterId, readingDate: r.readingDate, value: num(r.value), location: r.location || null, reference: r.reference || null, notes: r.notes || null } });
    key.current = newIdempotencyKey();
    setR({ ...r, value: "", reference: "", notes: "" });
    await reload();
  }, "Reading recorded.");
  const saveParam = () => p && void act.run(async () => {
    await api(`${c.base}/ehs/parameters${p.id ? `/${p.id}` : ""}`, { method: p.id ? "PUT" : "POST", body: {
      branchId: p.branchId, code: p.code, name: p.name, category: p.category, unit: p.unit, lowerLimit: num(p.lower), upperLimit: num(p.upper), isActive: p.isActive, notes: null } });
    setP(null);
    await reload();
  }, "Parameter saved.");
  const active = (params.data ?? []).filter((x) => x.isActive);
  const badValue = r.value.trim() !== "" && num(r.value) === null;

  return (
    <>
      <PageHeader title="Environmental monitoring" subtitle="Emissions, effluent, noise, waste and energy readings entered from lab reports and meters" />
      <Alert kind="info">Readings are entered by hand. Nothing here is read from machines or sensors, and no reading is simulated.</Alert>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      {canManage && active.length > 0 && (
        <div className="card"><div className="card-body">
          <h3>Record a reading</h3>
          <div className="form-grid">
            <Field label="Parameter"><select aria-label="Parameter" value={r.parameterId} onChange={(e) => setR({ ...r, parameterId: e.target.value })}>
              <option value="">Choose…</option>{active.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name} ({x.unit})</option>)}</select></Field>
            <Field label="Date"><input aria-label="Reading date" type="date" value={r.readingDate} onChange={(e) => setR({ ...r, readingDate: e.target.value })} /></Field>
            <Field label="Value" error={badValue ? "Up to 4 decimals" : undefined}><input aria-label="Value" inputMode="decimal" value={r.value} onChange={(e) => setR({ ...r, value: e.target.value })} /></Field>
            <Field label="Sampling point"><input aria-label="Sampling point" value={r.location} maxLength={200} onChange={(e) => setR({ ...r, location: e.target.value })} /></Field>
            <Field label="Report / reference"><input aria-label="Reference" value={r.reference} maxLength={100} onChange={(e) => setR({ ...r, reference: e.target.value })} /></Field>
            <Field label="Notes"><input aria-label="Notes" value={r.notes} maxLength={1000} onChange={(e) => setR({ ...r, notes: e.target.value })} /></Field>
          </div>
          <Button variant="primary" busy={act.busy} disabled={!r.parameterId || num(r.value) === null} onClick={record}>Record reading</Button>
        </div></div>
      )}

      <div className="card"><div className="card-body">
        <div className="toolbar">
          <h3>Parameters</h3>
          {canManage && !p && <Button onClick={() => setP({ id: null, branchId: c.branches[0]?.id ?? "", code: "", name: "", category: "Water", unit: "", lower: "", upper: "", isActive: true })}>New parameter</Button>}
        </div>
        {p && (
          <>
            <div className="form-grid">
              <Field label="Branch"><select aria-label="Parameter branch" value={p.branchId} onChange={(e) => setP({ ...p, branchId: e.target.value })}>
                {c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
              <Field label="Code" required><input aria-label="Parameter code" value={p.code} maxLength={20} onChange={(e) => setP({ ...p, code: e.target.value })} /></Field>
              <Field label="Name" required><input aria-label="Parameter name" value={p.name} maxLength={200} onChange={(e) => setP({ ...p, name: e.target.value })} /></Field>
              <Field label="Category"><select aria-label="Category" value={p.category} onChange={(e) => setP({ ...p, category: e.target.value as EnvironmentalCategory })}>
                {["Air", "Water", "Noise", "Waste", "Energy", "Other"].map((x) => <option key={x}>{x}</option>)}</select></Field>
              <Field label="Unit" required><input aria-label="Unit" value={p.unit} maxLength={20} onChange={(e) => setP({ ...p, unit: e.target.value })} /></Field>
              <Field label="Lower limit" hint="From your consent / permit"><input aria-label="Lower limit" inputMode="decimal" value={p.lower} onChange={(e) => setP({ ...p, lower: e.target.value })} /></Field>
              <Field label="Upper limit"><input aria-label="Upper limit" inputMode="decimal" value={p.upper} onChange={(e) => setP({ ...p, upper: e.target.value })} /></Field>
              <Field label="Active"><label className="check"><input type="checkbox" checked={p.isActive} onChange={(e) => setP({ ...p, isActive: e.target.checked })} /> In use</label></Field>
            </div>
            <p className="muted small">Changing a limit applies to new readings only; past readings keep the limits they were checked against.</p>
            <Button variant="primary" busy={act.busy} disabled={!p.code.trim() || !p.name.trim() || !p.unit.trim()} onClick={saveParam}>Save parameter</Button>
            <Button variant="ghost" onClick={() => setP(null)}>Close</Button>
          </>
        )}
        {params.loading && !params.data ? <Loading /> : (
          <div className="table-wrap"><table data-testid="env-parameters">
            <thead><tr><th>Code</th><th>Name</th><th>Category</th><th>Limits</th><th>Last reading</th><th></th></tr></thead>
            <tbody>{(params.data ?? []).length === 0 ? <tr><td colSpan={6} className="muted">No parameters yet.</td></tr> : (params.data ?? []).map((x) => (
              <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}{!x.isActive && " (inactive)"}</td><td>{x.category}</td><td>{limits(x.lowerLimit, x.upperLimit)} {x.unit}</td>
                <td>{x.lastValue === null ? "—" : <>{x.lastValue} {x.unit} on {date(x.lastReadingDate)} {x.lastExceeded && <Badge tone="bad">Exceeded</Badge>}</>}</td>
                <td className="actions">{canManage && <Button variant="ghost" onClick={() => setP({ id: x.id, branchId: x.branchId, code: x.code, name: x.name, category: x.category, unit: x.unit,
                  lower: x.lowerLimit?.toString() ?? "", upper: x.upperLimit?.toString() ?? "", isActive: x.isActive })}>Edit</Button>}</td></tr>))}</tbody>
          </table></div>
        )}
      </div></div>

      <div className="card"><div className="card-body">
        <div className="toolbar">
          <h3>Readings</h3>
          <select aria-label="Filter parameter" value={filter.parameterId} onChange={(e) => setFilter({ ...filter, parameterId: e.target.value })}>
            <option value="">All parameters</option>{(params.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.code}</option>)}</select>
          <label className="check"><input type="checkbox" checked={filter.exceeded} onChange={(e) => setFilter({ ...filter, exceeded: e.target.checked })} /> Exceedances only</label>
        </div>
        <Alert>{readings.error}</Alert>
        {readings.loading && !readings.data ? <Loading /> : (
          <div className="table-wrap"><table data-testid="env-readings">
            <thead><tr><th>Date</th><th>Parameter</th><th className="num">Value</th><th>Limits then</th><th>Reference</th><th>Status</th><th></th></tr></thead>
            <tbody>{(readings.data ?? []).length === 0 ? <tr><td colSpan={7} className="muted">No readings.</td></tr> : (readings.data ?? []).map((x) => (
              <tr key={x.id} className={x.cancelled ? "muted" : undefined}>
                <td>{date(x.readingDate)}</td><td>{x.parameterCode} · {x.parameterName}</td><td className="num">{x.value} {x.unit}</td>
                <td>{limits(x.lowerLimit, x.upperLimit)}</td><td>{x.reference ?? ""}<div className="muted small">{x.source}</div></td>
                <td>{x.cancelled ? <>Cancelled<div className="muted small">{x.cancelReason}</div></> : x.exceeded ? <Badge tone="bad">Exceeded</Badge> : <Badge tone="good">Within limits</Badge>}
                  {x.actionId && <div className="small"><a href={`${c.path}/ehs/actions`}>Action raised</a></div>}</td>
                <td className="actions">{canManage && !x.cancelled && (
                  actionFor === x.id ? <NewActionForm label="Raise action" busy={act.busy} onSubmit={(b) => void act.run(async () => {
                    await api(`${c.base}/ehs/readings/${x.id}/action`, { method: "POST", body: b }); setActionFor(null); await reload(); }, "Action raised.")} />
                  : cancel?.id === x.id ? (
                    <>
                      <input aria-label="Cancel reason" placeholder="Reason" value={cancel.reason} maxLength={500} onChange={(e) => setCancel({ ...cancel, reason: e.target.value })} />
                      <Button variant="danger" busy={act.busy} disabled={!cancel.reason.trim()} onClick={() => void act.run(async () => {
                        await api(`${c.base}/ehs/readings/${x.id}/cancel`, { method: "POST", body: { reason: cancel.reason } }); setCancel(null); await reload(); }, "Reading cancelled.")}>Cancel reading</Button>
                      <Button variant="ghost" onClick={() => setCancel(null)}>Back</Button>
                    </>
                  ) : (
                    <>
                      {x.exceeded && !x.actionId && <Button onClick={() => setActionFor(x.id)}>Raise action…</Button>}
                      <Button variant="ghost" onClick={() => setCancel({ id: x.id, reason: "" })}>Cancel…</Button>
                    </>
                  ))}</td>
              </tr>))}</tbody>
          </table></div>
        )}
      </div></div>
    </>
  );
}
