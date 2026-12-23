"use client";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DOWNTIME_REASONS, type Clock, type ClockActivity, type ClockBoard, type ClockChoices, type ClockStatus } from "@/lib/phase2eTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";
import { DOWNTIME_LABEL } from "@/lib/enterpriseP4Types";

const ACTIVITY_TONE: Record<ClockActivity, "info" | "good" | "bad"> = { Setup: "info", Run: "good", Downtime: "bad" };
const STATUS_TONE: Record<ClockStatus, "good" | "neutral" | "bad"> = { Running: "good", Stopped: "neutral", Cancelled: "bad" };

/** Minutes as h:mm:ss for the live display. */
function elapsed(ms: number) {
  const t = Math.max(0, Math.floor(ms / 1000));
  const h = Math.floor(t / 3600), m = Math.floor((t % 3600) / 60), s = t % 60;
  return `${h}:${String(m).padStart(2, "0")}:${String(s).padStart(2, "0")}`;
}

export default function OperationClockPage() {
  const tl = useT();
  const c = useCompany();
  const [tab, setTab] = useState<"Running" | "history">("Running");
  const { data, error, loading, reload } = useApi<ClockBoard>(`${c.base}/manufacturing/clocks${qs({ status: tab === "Running" ? "Running" : undefined })}`);
  const canRun = c.has("shopfloor.manage");
  const [starting, setStarting] = useState(false);
  const [stopping, setStopping] = useState<Clock | null>(null);
  const [cancelling, setCancelling] = useState<Clock | null>(null);
  // Elapsed time uses the server's clock: the difference between the server and this device is measured when the board loads.
  const [offset, setOffset] = useState(0);
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => { if (data) setOffset(new Date(data.serverNow).getTime() - Date.now()); }, [data]);
  useEffect(() => { const t = setInterval(() => setNow(Date.now()), 1000); return () => clearInterval(t); }, []);
  useEffect(() => { const t = setInterval(() => void reload(), 30000); return () => clearInterval(t); }, [reload]);
  const clocks = data?.clocks.filter((k) => tab === "Running" ? k.status === "Running" : k.status !== "Running") ?? [];

  return (
    <div className="stack">
      <PageHeader title="Operation Clock" subtitle="Start and stop setup, run or downtime on a production order's operation. Stopping records a shop-floor confirmation with the time taken and the quantities you enter."
        actions={canRun ? <Button variant="primary" onClick={() => setStarting(true)}>{tl("Start clock")}</Button> : undefined} />
      <Alert kind="info">{tl("Times are the server's clock when Start and Stop are pressed. No machine is connected; these are manual entries.")}</Alert>
      <Alert>{error}</Alert>
      <Tabs value={tab} onChange={setTab} tabs={[{ id: "Running", label: "Running now" }, { id: "history", label: "Stopped and cancelled" }]} />
      <div className="card">
        {loading && !data ? <Loading /> : clocks.length === 0 ? (
          <Empty title={tab === "Running" ? tl("No clock is running.") : tl("No stopped clocks yet.")}>{tab === "Running" && canRun ? tl("Use Start clock when work begins on an operation.") : null}</Empty>
        ) : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Order")}</th><th>{tl("Operation")}</th><th>{tl("Work centre")}</th><th>{tl("Activity")}</th><th>{tl("Operator")}</th><th>{tl("Started")}</th>
              <th className="num">{tab === "Running" ? tl("Elapsed") : tl("Minutes")}</th><th>{tl("Status")}</th>{tab === "Running" && canRun && <th />}</tr></thead>
            <tbody>{clocks.map((k) => (
              <tr key={k.id}>
                <td>{k.orderNumber} <span className="muted small">{k.itemCode}</span></td>
                <td>{k.operationSequence ? `${k.operationSequence} ${k.operationDescription}` : "—"}</td>
                <td>{k.workCentreCode}</td>
                <td><Badge tone={ACTIVITY_TONE[k.activity]}>{k.activity}</Badge>{k.downtimeReason && <span className="muted small"> {tl(DOWNTIME_LABEL[k.downtimeReason])}</span>}</td>
                <td>{k.operator ?? k.startedByName ?? ""}</td>
                <td>{dateTime(k.startedAt)}</td>
                <td className="num" aria-live="off">{k.status === "Running" ? elapsed(now + offset - new Date(k.startedAt).getTime()) : k.minutes !== null ? qtyFmt(k.minutes) : ""}</td>
                <td><Badge tone={STATUS_TONE[k.status]}>{k.status}</Badge>{k.cancelReason && <div className="muted small">{k.cancelReason}</div>}</td>
                {tab === "Running" && canRun && <td className="row-actions" style={{ marginTop: 0 }}>
                  <Button variant="primary" onClick={() => setStopping(k)}>{tl("Stop")}</Button>
                  <Button variant="ghost" onClick={() => setCancelling(k)}>{tl("Cancel")}</Button></td>}
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      {starting && <StartForm onClose={() => setStarting(false)} onDone={async () => { setStarting(false); setTab("Running"); await reload(); }} />}
      {stopping && <StopForm clock={stopping} onClose={() => setStopping(null)} onDone={async () => { setStopping(null); await reload(); }} />}
      {cancelling && <CancelForm clock={cancelling} onClose={() => setCancelling(null)} onDone={async () => { setCancelling(null); await reload(); }} />}
    </div>
  );
}

function StartForm({ onClose, onDone }: { onClose: () => void; onDone: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const { data: choices, error } = useApi<ClockChoices>(`${c.base}/manufacturing/clocks/choices`);
  const [orderId, setOrderId] = useState("");
  const [opId, setOpId] = useState("");
  const [wcId, setWcId] = useState("");
  const [activity, setActivity] = useState<ClockActivity>("Run");
  const [reason, setReason] = useState("");
  const [operator, setOperator] = useState("");
  const act = useAction();
  const order = choices?.orders.find((o) => o.id === orderId);
  const start = () => {
    if (!order) return act.setError(tl("Choose the production order."));
    if (!opId && !wcId) return act.setError(tl("Choose the operation or the work centre."));
    if (activity === "Downtime" && !reason) return act.setError(tl("Choose why the work centre is down."));
    void act.run(async () => {
      await api(`${c.base}/manufacturing/clocks`, { method: "POST", body: { productionOrderId: order.id, routingOperationId: opId || null, workCentreId: opId ? null : wcId || null,
        activity, downtimeReason: activity === "Downtime" ? reason : null, operator: operator.trim() || null } });
      await onDone();
    });
  };
  return (
    <Modal open title="Start clock" onClose={onClose} footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} onClick={start}>{tl("Start now")}</Button></>}>
      <Alert>{error ?? act.error}</Alert>
      {choices && choices.orders.length === 0 && <Alert kind="info">{tl("No released production order is open (orders on hold are left out).")}</Alert>}
      <div className="form-grid">
        <Field label="Production order"><select aria-label={tl("Production order")} value={orderId} onChange={(e) => { setOrderId(e.target.value); setOpId(""); }}>
          <option value="">{tl("— Choose —")}</option>{(choices?.orders ?? []).map((o) => <option key={o.id} value={o.id}>{o.number} — {o.itemCode} ({qtyFmt(o.completedQuantity)}/{qtyFmt(o.plannedQuantity)})</option>)}</select></Field>
        {order && order.operations.length > 0 ? (
          <Field label="Operation"><select aria-label={tl("Operation")} value={opId} onChange={(e) => setOpId(e.target.value)}>
            <option value="">{tl("— Choose —")}</option>{order.operations.map((o) => <option key={o.id} value={o.id}>{o.sequence} {o.description} ({o.workCentreCode})</option>)}</select></Field>
        ) : (
          <Field label="Work centre"><select aria-label={tl("Work centre")} value={wcId} onChange={(e) => setWcId(e.target.value)}>
            <option value="">{tl("— Choose —")}</option>{(choices?.workCentres ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} — {w.name}</option>)}</select></Field>
        )}
        <Field label="Activity"><select aria-label={tl("Activity")} value={activity} onChange={(e) => setActivity(e.target.value as ClockActivity)}>
          {(["Setup", "Run", "Downtime"] as const).map((a) => <option key={a} value={a}>{tl(a)}</option>)}</select></Field>
        {activity === "Downtime" && <Field label="Downtime reason"><select aria-label={tl("Downtime reason")} value={reason} onChange={(e) => setReason(e.target.value)}>
          <option value="">{tl("— Choose —")}</option>{DOWNTIME_REASONS.map((r) => <option key={r} value={r}>{tl(DOWNTIME_LABEL[r])}</option>)}</select></Field>}
        <Field label="Operator"><input aria-label={tl("Operator")} value={operator} onChange={(e) => setOperator(e.target.value)} maxLength={100} /></Field>
      </div>
    </Modal>
  );
}

function StopForm({ clock, onClose, onDone }: { clock: Clock; onClose: () => void; onDone: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const [good, setGood] = useState("");
  const [scrap, setScrap] = useState("");
  const [rework, setRework] = useState("");
  const [shift, setShift] = useState("");
  const [notes, setNotes] = useState("");
  const act = useAction();
  const num = (s: string) => (s.trim() === "" ? 0 : Number(s));
  const stop = () => {
    const q = [num(good), num(scrap), num(rework)];
    if (q.some((x) => !Number.isFinite(x) || x < 0)) return act.setError(tl("Quantities must be zero or more."));
    void act.run(async () => {
      await api(`${c.base}/manufacturing/clocks/${clock.id}/stop`, { method: "POST", body: { goodQuantity: q[0], scrapQuantity: q[1], reworkQuantity: q[2], shift: shift.trim() || null, notes: notes.trim() || null } });
      await onDone();
    });
  };
  return (
    <Modal open title={tl("Stop {activity} on {orderNumber}", { activity: tl(clock.activity).toLowerCase(), orderNumber: clock.orderNumber })} onClose={onClose} footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} onClick={stop}>{tl("Stop and confirm")}</Button></>}>
      <Alert>{act.error}</Alert>
      <p className="muted small">{tl("The time from start to now is recorded as {activity} minutes on {workCentreCode}. Enter what was produced in this time, if anything.", { activity: tl(clock.activity).toLowerCase(), workCentreCode: clock.workCentreCode })}</p>
      <div className="form-grid">
        <Field label="Good quantity"><input aria-label={tl("Good quantity")} inputMode="decimal" value={good} onChange={(e) => setGood(e.target.value)} /></Field>
        <Field label="Scrap quantity"><input aria-label={tl("Scrap quantity")} inputMode="decimal" value={scrap} onChange={(e) => setScrap(e.target.value)} /></Field>
        <Field label="Rework quantity"><input aria-label={tl("Rework quantity")} inputMode="decimal" value={rework} onChange={(e) => setRework(e.target.value)} /></Field>
        <Field label="Shift"><input aria-label={tl("Shift")} value={shift} onChange={(e) => setShift(e.target.value)} maxLength={20} /></Field>
        <Field label="Notes" wide><input aria-label={tl("Notes")} value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={500} /></Field>
      </div>
    </Modal>
  );
}

function CancelForm({ clock, onClose, onDone }: { clock: Clock; onClose: () => void; onDone: () => Promise<void> }) {
  const tl = useT();
  const c = useCompany();
  const [reason, setReason] = useState("");
  const act = useAction();
  const cancel = () => reason.trim() ? void act.run(async () => {
    await api(`${c.base}/manufacturing/clocks/${clock.id}/cancel`, { method: "POST", body: { reason: reason.trim() } });
    await onDone();
  }) : act.setError(tl("Give a reason for cancelling."));
  return (
    <Modal open title="Cancel clock" onClose={onClose} footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="danger" busy={act.busy} onClick={cancel}>{tl("Cancel clock")}</Button></>}>
      <Alert>{act.error}</Alert>
      <p className="muted small">{tl("Nothing is confirmed for a cancelled clock.")}</p>
      <Field label="Reason"><textarea aria-label={tl("Reason")} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
    </Modal>
  );
}
