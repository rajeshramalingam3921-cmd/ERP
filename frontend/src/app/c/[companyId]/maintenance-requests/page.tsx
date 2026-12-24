"use client";
import Link from "@/components/Link";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { MaintenancePriority, MaintenanceRequest, MaintenanceRequestList, MaintenanceRequestStatus, RequestEquipment } from "@/lib/phase2DocTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

const TONE: Record<MaintenanceRequestStatus, "info" | "good" | "bad" | "neutral"> = { Requested: "info", Approved: "good", Rejected: "bad", Cancelled: "neutral" };
const PRIORITIES: MaintenancePriority[] = ["Low", "Normal", "High", "Urgent"];
type View = "all" | "mine";

/** Local date-time (yyyy-MM-ddTHH:mm) for a datetime-local input. */
const nowLocal = () => { const d = new Date(); d.setMinutes(d.getMinutes() - d.getTimezoneOffset()); return d.toISOString().slice(0, 16); };

export default function MaintenanceRequestsPage() {
  const tl = useT();
  const c = useCompany();
  const seesAll = c.has("maintenance.view");
  const [view, setView] = useState<View>(seesAll ? "all" : "mine");
  const [status, setStatus] = useState<MaintenanceRequestStatus | "">("Requested");
  const { data, error, loading, reload } = useApi<MaintenanceRequestList>(`${c.base}/maintenance/requests${qs({ view, status: status || undefined })}`);
  const [raising, setRaising] = useState(false);
  const [viewing, setViewing] = useState<MaintenanceRequest | null>(null);

  return (
    <div className="stack">
      <PageHeader title="Maintenance Requests" subtitle="Report a problem with a machine. Maintenance approves it into a work order or rejects it with a reason; you can follow your request here."
        actions={<Button variant="primary" onClick={() => setRaising(true)}>{tl("Report a problem")}</Button>} />
      <Alert>{error}</Alert>
      {data && (
        <div className="kpi-row" aria-label={tl("Request summary")}>
          <div className="card stat"><div className="stat-label">{tl("Waiting for decision")}</div><div className="stat-value">{data.summary.waiting}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Waiting, machine stopped")}</div><div className="stat-value">{data.summary.stopped}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Approved (30 days)")}</div><div className="stat-value">{data.summary.approved30}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Rejected (30 days)")}</div><div className="stat-value">{data.summary.rejected30}</div></div>
        </div>
      )}
      {seesAll && <Tabs value={view} onChange={setView} tabs={[{ id: "all", label: "All requests" }, { id: "mine", label: "Raised by me" }]} />}
      <div className="filters">
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value as MaintenanceRequestStatus | "")}>
          <option value="">{tl("All")}</option>{(["Requested", "Approved", "Rejected", "Cancelled"] as const).map((s) => <option key={s} value={s}>{s === "Requested" ? tl("Waiting") : tl(s)}</option>)}
        </select></Field>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? (
          <Empty title="No requests.">{tl("Use Report a problem when a machine needs attention.")}</Empty>
        ) : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th>{tl("Equipment")}</th><th>{tl("Problem")}</th><th>{tl("Priority")}</th><th>{tl("Raised by")}</th><th>{tl("Status")}</th><th>{tl("Work order")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.id} className="clickable" onClick={() => setViewing(r)}>
                <td>{r.number}</td><td>{date(r.requestedDate)}</td><td>{r.equipmentCode} <span className="muted small">{r.equipmentName}</span></td>
                <td>{r.problem}{r.stoppedAt && <> <Badge tone="bad">{tl("Stopped")}</Badge></>}</td><td>{tl(r.priority)}</td><td>{r.requestedByName}</td>
                <td><Badge tone={TONE[r.status]}>{r.status === "Requested" ? tl("Waiting") : r.status}</Badge></td><td>{r.workOrderNumber ?? ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      {raising && <RaiseForm onClose={() => setRaising(false)} onSaved={async () => { setRaising(false); await reload(); }} />}
      {viewing && <RequestDetail r={viewing} onClose={() => setViewing(null)} onChanged={async (u) => { await reload(); setViewing(u); }} />}
    </div>
  );
}

function RequestDetail({ r, onClose, onChanged }: { r: MaintenanceRequest; onClose: () => void; onChanged: (u: MaintenanceRequest) => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const act = useAction();
  const [step, setStep] = useState<"approve" | "reject" | null>(null);
  const [priority, setPriority] = useState<MaintenancePriority>(r.priority);
  const [planned, setPlanned] = useState(todayIso());
  const [assignedTo, setAssignedTo] = useState("");
  const [note, setNote] = useState("");
  const post = (path: string, body: object = {}) => void act.run(async () => {
    const u = await api<MaintenanceRequest>(`${c.base}/maintenance/requests/${r.id}/${path}`, { method: "POST", body });
    setStep(null); await onChanged(u);
  });
  const decide = () => {
    if (step === "reject") { if (!note.trim()) return act.setError(tl("Give the reason for rejecting.")); post("reject", { reason: note.trim() }); }
    else post("approve", { priority, plannedDate: planned, assignedTo: assignedTo.trim() || null, note: note.trim() || null });
  };
  return (
    <Modal open title={tl("Request {number}", { number: r.number })} onClose={onClose} footer={!step && (r.canDecide || r.canCancel) ? <>
      {r.canDecide && <Button variant="primary" onClick={() => { setStep("approve"); setNote(""); }}>{tl("Approve into work order")}</Button>}
      {r.canDecide && <Button onClick={() => { setStep("reject"); setNote(""); }}>{tl("Reject")}</Button>}
      {r.canCancel && <Button variant="danger" busy={act.busy} onClick={() => post("cancel")}>{tl("Withdraw request")}</Button>}
    </> : undefined}>
      <div className="stack">
        <Alert>{act.error}</Alert>
        <dl className="meta-list">
          <dt>{tl("Status")}</dt><dd><Badge tone={TONE[r.status]}>{r.status === "Requested" ? tl("Waiting") : r.status}</Badge></dd>
          <dt>{tl("Equipment")}</dt><dd>{r.equipmentCode} — {r.equipmentName}</dd>
          <dt>{tl("Problem")}</dt><dd>{r.problem}</dd>
          <dt>{tl("Priority")}</dt><dd>{tl(r.priority)}</dd>
          {r.stoppedAt && <><dt>{tl("Stopped at")}</dt><dd>{dateTime(r.stoppedAt)}</dd></>}
          <dt>{tl("Raised")}</dt><dd>{tl("{createdAt} by {requestedByName}", { createdAt: dateTime(r.createdAt), requestedByName: r.requestedByName ?? "—" })}</dd>
          {r.decidedAt && <><dt>{tl("Decided")}</dt><dd>{tl("{decidedAt} by {decidedByName}", { decidedAt: dateTime(r.decidedAt), decidedByName: r.decidedByName ?? "—" })}</dd></>}
          {r.decisionNote && <><dt>{r.status === "Rejected" ? tl("Reason") : tl("Note")}</dt><dd>{r.decisionNote}</dd></>}
          {r.workOrderId && <><dt>{tl("Work order")}</dt><dd>{c.has("maintenance.view") ? <Link href={`${c.path}/maintenance-orders/${r.workOrderId}`}>{r.workOrderNumber}</Link> : r.workOrderNumber} · {r.workOrderStatus ? tl(words(r.workOrderStatus)) : ""}</dd></>}
        </dl>
        {step && (
          <div className="card"><div className="card-body stack">
            {step === "approve" ? <>
              <p className="muted small">{r.stoppedAt ? tl("Opens a breakdown work order for {equipmentCode}.", { equipmentCode: r.equipmentCode }) : tl("Opens a corrective work order for {equipmentCode}.", { equipmentCode: r.equipmentCode })}</p>
              <div className="form-grid">
                <Field label="Priority"><select aria-label={tl("Priority")} value={priority} onChange={(e) => setPriority(e.target.value as MaintenancePriority)}>{PRIORITIES.map((p) => <option key={p} value={p}>{tl(p)}</option>)}</select></Field>
                <Field label="Planned date"><input type="date" value={planned} min={r.requestedDate} onChange={(e) => setPlanned(e.target.value)} /></Field>
                <Field label="Assigned to"><input aria-label={tl("Assigned to")} value={assignedTo} onChange={(e) => setAssignedTo(e.target.value)} maxLength={100} /></Field>
                <Field label="Note" wide><input value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} /></Field>
              </div>
            </> : <Field label="Reason for rejecting"><textarea aria-label={tl("Reason")} value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} /></Field>}
            <div className="row-actions"><Button onClick={() => setStep(null)}>{tl("Back")}</Button>
              <Button variant={step === "approve" ? "primary" : "danger"} busy={act.busy} onClick={decide}>{step === "approve" ? tl("Open work order") : tl("Reject request")}</Button></div>
          </div></div>
        )}
      </div>
    </Modal>
  );
}

function RaiseForm({ onClose, onSaved }: { onClose: () => void; onSaved: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const { data: equipment } = useApi<RequestEquipment[]>(`${c.base}/maintenance/requests/equipment`);
  const [equipmentId, setEquipmentId] = useState("");
  const [problem, setProblem] = useState("");
  const [priority, setPriority] = useState<MaintenancePriority>("Normal");
  const [stopped, setStopped] = useState(false);
  const [stoppedAt, setStoppedAt] = useState(nowLocal());
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const save = () => {
    if (!equipmentId) return act.setError(tl("Choose the equipment."));
    if (!problem.trim()) return act.setError(tl("Describe the problem."));
    void act.run(async () => {
      await api(`${c.base}/maintenance/requests`, { method: "POST", headers: { "Idempotency-Key": key.current },
        body: { equipmentId, problem: problem.trim(), priority, stoppedAt: stopped ? new Date(stoppedAt).toISOString() : null } });
      await onSaved();
    });
  };
  return (
    <Modal open title="Report a problem" onClose={onClose} footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Send request")}</Button></>}>
      <Alert>{act.error}</Alert>
      {equipment && equipment.length === 0 && <Alert kind="info">{tl("No equipment is set up in your branches yet.")}</Alert>}
      <div className="form-grid">
        <Field label="Equipment"><select aria-label={tl("Equipment")} value={equipmentId} onChange={(e) => setEquipmentId(e.target.value)}>
          <option value="">{tl("— Choose —")}</option>{(equipment ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} — {x.name}{x.location ? ` (${x.location})` : ""}</option>)}</select></Field>
        <Field label="Priority"><select aria-label={tl("Priority")} value={priority} onChange={(e) => setPriority(e.target.value as MaintenancePriority)}>{PRIORITIES.map((p) => <option key={p} value={p}>{tl(p)}</option>)}</select></Field>
        <Field label="Problem" wide><textarea aria-label={tl("Problem")} value={problem} onChange={(e) => setProblem(e.target.value)} maxLength={2000} placeholder={tl("What is wrong, and what were you doing when it happened?")} /></Field>
        <Field label="The machine has stopped"><input type="checkbox" aria-label={tl("Machine stopped")} checked={stopped} onChange={(e) => setStopped(e.target.checked)} /></Field>
        {stopped && <Field label="Stopped at"><input type="datetime-local" aria-label={tl("Stopped at")} value={stoppedAt} max={nowLocal()} onChange={(e) => setStoppedAt(e.target.value)} /></Field>}
      </div>
    </Modal>
  );
}
