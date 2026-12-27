"use client";
import { useEffect, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DOWNTIME_LABEL, DOWNTIME_REASONS, type Confirmation, type Routing, type VarianceReport, type WorkCentre } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal } from "@/components/ui";
import { useT } from "@/lib/i18n";

type OpRow = { sequence: string; workCentreId: string; description: string; setupMinutes: string; runMinutesPerUnit: string };

/** Routing editor for one BOM: the operations, their work centres and standard times. */
export function RoutingModal({ bomId, bomCode, onClose }: { bomId: string; bomCode: string; onClose: () => void }) {
  const tl = useT();
  const c = useCompany();
  const { data, error } = useApi<Routing>(`${c.base}/manufacturing/boms/${bomId}/routing`);
  const { data: wcs } = useApi<WorkCentre[]>(`${c.base}/manufacturing/work-centres`);
  const [rows, setRows] = useState<OpRow[] | null>(null);
  const act = useAction();
  const can = c.has("shopfloor.manage");
  useEffect(() => {
    if (data && rows === null) setRows(data.operations.map((o) => ({ sequence: String(o.sequence), workCentreId: o.workCentreId, description: o.description,
      setupMinutes: String(o.setupMinutes), runMinutesPerUnit: String(o.runMinutesPerUnit) })));
  }, [data, rows]);
  const set = (i: number, p: Partial<OpRow>) => setRows((rows ?? []).map((r, j) => (j === i ? { ...r, ...p } : r)));
  const add = () => { const list = rows ?? []; const next = list.length ? Math.max(...list.map((r) => Number(r.sequence) || 0)) + 10 : 10;
    setRows([...list, { sequence: String(next), workCentreId: "", description: "", setupMinutes: "0", runMinutesPerUnit: "0" }]); };
  const save = () => act.run(async () => {
    await api(`${c.base}/manufacturing/boms/${bomId}/routing`, { method: "PUT", body: { operations: (rows ?? []).map((r) => ({
      sequence: Number(r.sequence), workCentreId: r.workCentreId, description: r.description, setupMinutes: Number(r.setupMinutes) || 0, runMinutesPerUnit: Number(r.runMinutesPerUnit) || 0 })) } });
    onClose();
  });
  const active = (wcs ?? []).filter((w) => w.isActive);
  return (
    <Modal title={tl("Routing · {bomCode}", { bomCode })} open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Close")}</Button>{can && <Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save routing")}</Button>}</>}>
      <Alert>{error ?? act.error}</Alert>
      {!rows ? <Loading /> : <>
        {active.length === 0 && <Alert kind="info">{tl("Create a work centre first (Production → Work centres).")}</Alert>}
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Seq")}</th><th>{tl("Work centre")}</th><th>{tl("Operation")}</th><th className="num">{tl("Setup min")}</th><th className="num">{tl("Run min / unit")}</th><th /></tr></thead>
          <tbody>{rows.map((r, i) => (
            <tr key={i}>
              <td><input aria-label={tl("Operation {n} sequence", { n: i + 1 })} className="num" style={{ width: 70 }} value={r.sequence} disabled={!can} onChange={(e) => set(i, { sequence: e.target.value })} /></td>
              <td><select aria-label={tl("Operation {n} work centre", { n: i + 1 })} value={r.workCentreId} disabled={!can} onChange={(e) => set(i, { workCentreId: e.target.value })}>
                <option value="">{tl("Select…")}</option>{(wcs ?? []).filter((w) => w.isActive || w.id === r.workCentreId).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}</select></td>
              <td><input aria-label={tl("Operation {n} description", { n: i + 1 })} value={r.description} disabled={!can} onChange={(e) => set(i, { description: e.target.value })} /></td>
              <td><input aria-label={tl("Operation {n} setup minutes", { n: i + 1 })} className="num" value={r.setupMinutes} disabled={!can} onChange={(e) => set(i, { setupMinutes: e.target.value })} /></td>
              <td><input aria-label={tl("Operation {n} run minutes", { n: i + 1 })} className="num" value={r.runMinutesPerUnit} disabled={!can} onChange={(e) => set(i, { runMinutesPerUnit: e.target.value })} /></td>
              <td>{can && <Button variant="ghost" onClick={() => setRows(rows.filter((_, j) => j !== i))}>{tl("Remove")}</Button>}</td>
            </tr>
          ))}</tbody>
        </table></div>
        {rows.length === 0 && <p className="muted">{tl("No operations yet. Confirmations can still be recorded against a work centre directly.")}</p>}
        {can && <Button onClick={add}>{tl("Add operation")}</Button>}
      </>}
    </Modal>
  );
}

const blank = () => ({ op: "", workCentreId: "", date: todayIso(), shift: "", operator: "", good: "", scrap: "", rework: "", setup: "", run: "", down: "", reason: "", notes: "" });

/** Confirmations and variance for one production order. */
export function OrderShopFloor({ orderId, bomId, status, onHold }: { orderId: string; bomId: string; status: string; onHold: boolean }) {
  const tl = useT();
  const c = useCompany();
  const base = `${c.base}/manufacturing`;
  const conf = useApi<Confirmation[]>(`${base}/orders/${orderId}/confirmations`);
  const variance = useApi<VarianceReport>(`${base}/orders/${orderId}/variance`, { written: true });
  const routing = useApi<Routing>(`${base}/boms/${bomId}/routing`);
  const wcs = useApi<WorkCentre[]>(`${base}/work-centres`);
  const [form, setForm] = useState<ReturnType<typeof blank> | null>(null);
  const [cancelId, setCancelId] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const act = useAction();
  const open = (status === "Released" || status === "InProgress") && !onHold;
  const can = c.has("shopfloor.manage");
  const reload = async () => { await Promise.all([conf.reload(), variance.reload()]); };
  const num = (s: string) => (s.trim() === "" ? 0 : Number(s));
  const save = () => act.run(async () => {
    if (!form) return;
    await api(`${base}/orders/${orderId}/confirmations`, { method: "POST", headers: { "Idempotency-Key": newIdempotencyKey() }, body: {
      routingOperationId: form.op || null, workCentreId: form.op ? null : form.workCentreId || null, confirmationDate: form.date, shift: form.shift || null,
      operator: form.operator || null, goodQuantity: num(form.good), scrapQuantity: num(form.scrap), reworkQuantity: num(form.rework), setupMinutes: num(form.setup),
      runMinutes: num(form.run), downtimeMinutes: num(form.down), downtimeReason: form.reason || null, notes: form.notes || null } });
    setForm(null); await reload();
  }, tl("Confirmation recorded."));
  const cancel = () => act.run(async () => {
    await api(`${base}/confirmations/${cancelId}/cancel`, { method: "POST", body: { reason } });
    setCancelId(null); setReason(""); await reload();
  }, tl("Confirmation cancelled."));
  const v = variance.data;
  const f = form;
  return (
    <>
      <div className="card">
        <div className="card-head"><h2>{tl("Shop-floor confirmations")}</h2>
          {can && open && !form && <Button variant="primary" onClick={() => setForm(blank())}>{tl("Record confirmation")}</Button>}</div>
        <p className="small muted">{tl("Entered by people on the shop floor; no machine is connected. Confirmations do not move stock — completing the order receives the finished goods.")}</p>
        <Alert>{act.error ?? conf.error}</Alert>
        <Alert kind="success">{act.notice}</Alert>
        {f && <div className="form-grid">
          <Field label="Operation"><select aria-label={tl("Operation")} value={f.op} onChange={(e) => setForm({ ...f, op: e.target.value })}>
            <option value="">{tl("— Not on the routing —")}</option>{(routing.data?.operations ?? []).map((o) => <option key={o.id} value={o.id}>{o.sequence} · {o.description} ({o.workCentreCode})</option>)}</select></Field>
          {!f.op && <Field label="Work centre"><select aria-label={tl("Work centre")} value={f.workCentreId} onChange={(e) => setForm({ ...f, workCentreId: e.target.value })}>
            <option value="">{tl("Select…")}</option>{(wcs.data ?? []).filter((w) => w.isActive).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}</select></Field>}
          <Field label="Date"><input type="date" value={f.date} onChange={(e) => setForm({ ...f, date: e.target.value })} /></Field>
          <Field label="Shift"><input value={f.shift} maxLength={20} onChange={(e) => setForm({ ...f, shift: e.target.value })} /></Field>
          <Field label="Operator"><input value={f.operator} maxLength={100} onChange={(e) => setForm({ ...f, operator: e.target.value })} /></Field>
          <Field label="Good quantity"><input inputMode="decimal" value={f.good} onChange={(e) => setForm({ ...f, good: e.target.value })} /></Field>
          <Field label="Scrap quantity"><input inputMode="decimal" value={f.scrap} onChange={(e) => setForm({ ...f, scrap: e.target.value })} /></Field>
          <Field label="Rework quantity"><input inputMode="decimal" value={f.rework} onChange={(e) => setForm({ ...f, rework: e.target.value })} /></Field>
          <Field label="Setup minutes"><input inputMode="decimal" value={f.setup} onChange={(e) => setForm({ ...f, setup: e.target.value })} /></Field>
          <Field label="Run minutes"><input inputMode="decimal" value={f.run} onChange={(e) => setForm({ ...f, run: e.target.value })} /></Field>
          <Field label="Downtime minutes"><input inputMode="decimal" value={f.down} onChange={(e) => setForm({ ...f, down: e.target.value })} /></Field>
          <Field label="Downtime reason"><select aria-label={tl("Downtime reason")} value={f.reason} onChange={(e) => setForm({ ...f, reason: e.target.value })}>
            <option value="">—</option>{DOWNTIME_REASONS.map((r) => <option key={r} value={r}>{tl(DOWNTIME_LABEL[r])}</option>)}</select></Field>
          <Field label="Notes" wide><input value={f.notes} maxLength={500} onChange={(e) => setForm({ ...f, notes: e.target.value })} /></Field>
          <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save confirmation")}</Button><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button></div>
        </div>}
        {conf.loading && !conf.data ? <Loading /> : !conf.data?.length ? <Empty title="No confirmations yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Op")}</th><th>{tl("Work centre")}</th><th>{tl("Shift / operator")}</th><th className="num">{tl("Good")}</th><th className="num">{tl("Scrap")}</th><th className="num">{tl("Rework")}</th>
            <th className="num">{tl("Setup + run min")}</th><th className="num">{tl("Down min")}</th><th /></tr></thead>
          <tbody>{conf.data.map((x) => (
            <tr key={x.id} className={x.isCancelled ? "muted" : ""}>
              <td>{date(x.confirmationDate)}</td><td>{x.operationSequence ?? "—"}</td><td>{x.workCentreCode}</td><td>{[x.shift, x.operator].filter(Boolean).join(" · ")}</td>
              <td className="num">{qtyFmt(x.goodQuantity)}</td><td className="num">{qtyFmt(x.scrapQuantity)}</td><td className="num">{qtyFmt(x.reworkQuantity)}</td>
              <td className="num">{qtyFmt(x.setupMinutes + x.runMinutes)}</td>
              <td className="num">{x.downtimeMinutes ? <>{qtyFmt(x.downtimeMinutes)} <span className="small">({x.downtimeReason && tl(DOWNTIME_LABEL[x.downtimeReason])})</span></> : ""}</td>
              <td>{x.isCancelled ? <Badge>{tl("Cancelled")}</Badge> : can && <Button variant="ghost" onClick={() => setCancelId(x.id)}>{tl("Cancel")}</Button>}</td>
            </tr>
          ))}</tbody>
        </table></div>}
      </div>
      {v && (v.operations.length > 0 || v.materials.length > 0) && <div className="card">
        <div className="card-head"><h2>{tl("Production variance")}</h2></div>
        <div className="grid grid-4">
          <div className="stat"><div className="stat-label">{tl("Confirmed good / scrap")}</div><div className="stat-value">{qtyFmt(v.confirmedGood)} / {qtyFmt(v.confirmedScrap)}</div>
            <div className="stat-sub">{v.scrapPercent === null ? "" : tl("{scrapPercent}% scrap", { scrapPercent: v.scrapPercent })}{v.confirmedRework ? tl(" · {confirmedRework} rework", { confirmedRework: qtyFmt(v.confirmedRework) }) : ""}</div></div>
          <div className="stat"><div className="stat-label">{tl("Conversion cost std / actual")}</div><div className="stat-value">{money(v.standardConversionCost)} / {money(v.actualConversionCost)}</div></div>
          <div className="stat"><div className="stat-label">{tl("Material issued")}</div><div className="stat-value">{money(v.actualMaterialCost)}</div></div>
          <div className="stat"><div className="stat-label">{tl("Completed in stock")}</div><div className="stat-value">{tl("{completedQuantity} of {plannedQuantity}", { completedQuantity: qtyFmt(v.completedQuantity), plannedQuantity: qtyFmt(v.plannedQuantity) })}</div></div>
        </div>
        {v.operations.length > 0 && <div className="table-wrap"><table>
          <thead><tr><th>{tl("Op")}</th><th>{tl("Operation")}</th><th>{tl("Work centre")}</th><th className="num">{tl("Good")}</th><th className="num">{tl("Scrap")}</th><th className="num">{tl("Std min")}</th><th className="num">{tl("Actual min")}</th>
            <th className="num">{tl("Variance")}</th><th className="num">{tl("Std cost")}</th><th className="num">{tl("Actual cost")}</th></tr></thead>
          <tbody>{v.operations.map((o, i) => (
            <tr key={i}><td>{o.sequence ?? "—"}</td><td>{o.description}</td><td>{o.workCentreCode}</td><td className="num">{qtyFmt(o.goodQuantity)}</td><td className="num">{qtyFmt(o.scrapQuantity)}</td>
              <td className="num">{qtyFmt(o.standardMinutes)}</td><td className="num">{qtyFmt(o.actualMinutes)}</td>
              <td className="num">{o.varianceMinutes > 0 ? <Badge tone="warn">+{qtyFmt(o.varianceMinutes)}</Badge> : qtyFmt(o.varianceMinutes)}</td>
              <td className="num">{money(o.standardCost)}</td><td className="num">{money(o.actualCost)}</td></tr>
          ))}</tbody>
        </table></div>}
        {v.materials.length > 0 && <div className="table-wrap"><table>
          <thead><tr><th>{tl("Component")}</th><th className="num">{tl("Planned")}</th><th className="num">{tl("Issued")}</th><th className="num">{tl("Difference")}</th><th className="num">{tl("Issued cost")}</th></tr></thead>
          <tbody>{v.materials.map((m) => (
            <tr key={m.itemCode}><td><span className="mono">{m.itemCode}</span> · {m.itemName}</td><td className="num">{qtyFmt(m.plannedQuantity)}</td><td className="num">{qtyFmt(m.issuedQuantity)}</td>
              <td className="num">{qtyFmt(m.varianceQuantity)}</td><td className="num">{money(m.issuedCost)}</td></tr>
          ))}</tbody>
        </table></div>}
        <p className="small muted">{tl(v.method)}</p>
      </div>}
      <Modal title="Cancel confirmation" open={cancelId !== null} onClose={() => setCancelId(null)}
        footer={<><Button onClick={() => setCancelId(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => void cancel()}>{tl("Cancel confirmation")}</Button></>}>
        <Field label="Reason" required><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
      </Modal>
    </>
  );
}
