"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { MWO_STATUS, PRIORITY_TONE, type MaintenanceWorkOrder } from "@/lib/enterpriseP4Types";
import type { Paged, StockAdjustment } from "@/lib/types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { MaterialReservations } from "@/components/MaterialReservations";
import { CostJournalLink, MaintenanceCostModal } from "@/components/MaintenanceCost";
import { useT, rich } from "@/lib/i18n";

export default function MaintenanceOrderPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const url = `${c.base}/maintenance/work-orders/${id}`;
  const { data: w, error, loading, reload } = useApi<MaintenanceWorkOrder>(url);
  const { data: spares } = useApi<Paged<StockAdjustment>>(c.has("inventory.view") ? `${c.base}/stock-adjustments?workOrderId=${id}&pageSize=100` : null);
  const [done, setDone] = useState<{ date: string; downtime: string; hours: string; cost: string; work: string } | null>(null);
  const [cancel, setCancel] = useState<string | null>(null);
  const [book, setBook] = useState(false);
  const act = useAction();
  const can = c.has("maintenance.manage");
  const start = () => act.run(async () => { await api(`${url}/start`, { method: "POST" }); await reload(); }, tl("Work started."));
  const complete = () => act.run(async () => {
    if (!done) return;
    const downtime = parseDecimal(done.downtime || "0", 2), hours = parseDecimal(done.hours || "0", 2), cost = parseDecimal(done.cost || "0", 2);
    if (downtime === null || hours === null || cost === null) { act.setError(tl("Enter numbers with at most 2 decimals.")); return; }
    await api(`${url}/complete`, { method: "POST", body: { completedDate: done.date, downtimeMinutes: downtime, labourHours: hours, partsCost: cost, workDone: done.work } });
    setDone(null); await reload();
  }, tl("Work order completed."));
  const doCancel = () => act.run(async () => {
    await api(`${url}/cancel`, { method: "POST", body: { reason: cancel ?? "" } });
    setCancel(null); await reload();
  }, tl("Work order cancelled."));
  if (loading && !w) return <Loading />;
  if (!w) return <Alert>{error}</Alert>;
  const active = w.status === "Open" || w.status === "InProgress";
  return (
    <>
      <PageHeader title={tl("Work order {number}", { number: w.number ?? "" })} subtitle={`${w.equipmentCode} · ${w.equipmentName}`}
        actions={can && active && <div className="row gap-sm">
          {w.status === "Open" && <Button busy={act.busy} onClick={() => void start()}>{tl("Start work")}</Button>}
          <Button variant="primary" onClick={() => setDone({ date: todayIso(), downtime: "0", hours: "0", cost: "0", work: "" })}>{tl("Complete")}</Button>
          <Button variant="danger" onClick={() => setCancel("")}>{tl("Cancel")}</Button></div>} />
      <Alert>{error ?? (done || cancel !== null ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        <dl className="form-grid">
          <div><dt>{tl("Status")}</dt><dd><Badge tone={MWO_STATUS[w.status].tone}>{MWO_STATUS[w.status].label}</Badge>{w.overdue && <> <Badge tone="bad">{tl("Overdue")}</Badge></>}</dd></div>
          <div><dt>{tl("Type")}</dt><dd>{tl(w.type)}{w.planName && <>{" "}· {rich(tl("plan {planName}"), { planName: <Link href={`${c.path}/maintenance-plans`}>{w.planName}</Link> })}</>}</dd></div>
          <div><dt>{tl("Priority")}</dt><dd><Badge tone={PRIORITY_TONE[w.priority]}>{w.priority}</Badge></dd></div>
          <div><dt>{tl("Planned")}</dt><dd>{date(w.plannedDate)}</dd></div>
          {w.breakdownAt && <div><dt>{tl("Stopped at")}</dt><dd>{dateTime(w.breakdownAt)}</dd></div>}
          <div><dt>{tl("Assigned to")}</dt><dd>{w.assignedTo ?? "—"}</dd></div>
          {w.startedAt && <div><dt>{tl("Started")}</dt><dd>{dateTime(w.startedAt)}</dd></div>}
          {w.completedDate && <div><dt>{tl("Completed")}</dt><dd>{date(w.completedDate)}</dd></div>}
        </dl>
        <p><strong>{tl("Problem / work:")}</strong> {w.description}</p>
        {w.status === "Completed" && <>
          <p><strong>{tl("Work done:")}</strong> {w.workDone}</p>
          <p>{tl("Downtime {downtimeMinutes} min", { downtimeMinutes: w.downtimeMinutes })}{" "}· {tl("Labour {labourHours} h", { labourHours: w.labourHours })}{" "}· {tl("Parts {partsCost}", { partsCost: money(w.partsCost) })}</p>
          <p className="small muted">{tl("Parts cost is entered by hand for outside parts and services. Spares taken from stock are costed below from their stock issues.")}</p>
          <p aria-label={tl("Ledger booking")}>{w.costJournalId
            ? <>{tl("Outside cost and labour booked by journal")}{" "}<CostJournalLink id={w.costJournalId} /></>
            : <span className="muted">{tl("Outside cost and labour not yet booked to the ledger.")}</span>}
            {c.has("journal.create") && !w.costJournalId && (w.partsCost > 0 || w.labourHours > 0) && <> <Button onClick={() => setBook(true)}>{tl("Book cost")}</Button></>}</p>
        </>}
        {w.cancelReason && <p><strong>{tl("Cancelled:")}</strong> {w.cancelReason}</p>}
      </div>
      <div className="card" aria-label={tl("Spares from stock")}>
        <div className="card-head"><h2>{tl("Spares from stock")}</h2>
          {c.has("inventory.adjust") && active && <Link className="btn" href={`${c.path}/stock-adjustments/new?workOrder=${w.id}`}>{tl("Issue spares")}</Link>}</div>
        <div className="card-body">
          <p>{rich(tl("Cost of spares (posted issues less returns): {sparesCost}"), { sparesCost: <strong>{money(w.sparesCost)}</strong> })}{w.status === "Completed" && <>{" "}· {tl("total with parts {total}", { total: money(w.sparesCost + w.partsCost) })}</>}</p>
          {spares && spares.items.length > 0 && <div className="table-wrap"><table>
            <thead><tr><th>{tl("Document")}</th><th>{tl("Type")}</th><th>{tl("Date")}</th><th>{tl("Status")}</th><th className="num">{tl("Value")}</th></tr></thead>
            <tbody>{spares.items.map((a) => (
              <tr key={a.id}><td className="mono"><Link href={`${c.path}/stock-adjustments/${a.id}`}>{a.number ?? tl("Draft")}</Link></td>
                <td>{a.kind === "Issue" ? tl("Issue") : tl("Return")}</td><td>{date(a.adjustmentDate)}</td><td><StatusBadge status={a.status} /></td>
                <td className="num">{a.status === "Posted" ? money(-a.totalValue) : "—"}</td></tr>
            ))}</tbody></table></div>}
        </div>
      </div>
      <MaterialReservations kind="maintenance" sourceId={w.id} active={active} />
      {book && w.completedDate && <MaintenanceCostModal open onClose={() => setBook(false)} workOrderId={w.id} number={w.number} completedDate={w.completedDate}
        outsideCost={w.partsCost} labourHours={w.labourHours} onDone={() => { setBook(false); void reload(); }} />}
      <Modal title="Complete work order" open={done !== null} onClose={() => setDone(null)}
        footer={<><Button onClick={() => setDone(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void complete()}>{tl("Complete")}</Button></>}>
        {done && <div className="stack"><Alert>{act.error}</Alert>
          <div className="form-grid">
            <Field label="Completed on"><input type="date" value={done.date} onChange={(e) => setDone({ ...done, date: e.target.value })} /></Field>
            <Field label="Downtime (minutes)" hint={w.type === "Breakdown" ? tl("Required for breakdowns") : undefined}><input inputMode="decimal" value={done.downtime} onChange={(e) => setDone({ ...done, downtime: e.target.value })} /></Field>
            <Field label="Labour (hours)"><input inputMode="decimal" value={done.hours} onChange={(e) => setDone({ ...done, hours: e.target.value })} /></Field>
            <Field label="Parts cost"><input inputMode="decimal" value={done.cost} onChange={(e) => setDone({ ...done, cost: e.target.value })} /></Field>
          </div>
          <Field label="Work done" required><textarea rows={3} value={done.work} maxLength={2000} onChange={(e) => setDone({ ...done, work: e.target.value })} /></Field>
        </div>}
      </Modal>
      <Modal title="Cancel work order" open={cancel !== null} onClose={() => setCancel(null)}
        footer={<><Button onClick={() => setCancel(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void doCancel()}>{tl("Cancel work order")}</Button></>}>
        <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Reason" required><input value={cancel ?? ""} maxLength={500} onChange={(e) => setCancel(e.target.value)} /></Field></div>
      </Modal>
    </>
  );
}
