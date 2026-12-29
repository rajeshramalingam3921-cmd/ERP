"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ProductionOrder } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { CancelModal, JournalLink, ReasonModal } from "@/components/purchasing";
import { Attachments } from "@/components/Attachments";
import { ApprovalChainCard, useApprovalChain } from "@/components/ApprovalChain";
import { OrderShopFloor } from "@/components/ShopFloor";
import { MaterialReservations } from "@/components/MaterialReservations";
import { useT } from "@/lib/i18n";

export default function ProductionOrderDetailPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: o, loading, error, reload } = useApi<ProductionOrder>(`${c.base}/manufacturing/orders/${id}`);
  const act = useAction();
  const chain = useApprovalChain("ProductionOrder", o);

  const [completeOpen, setCompleteOpen] = useState(false);
  const [compDate, setCompDate] = useState(todayIso);
  const [compQty, setCompQty] = useState("");
  const [scrapQty, setScrapQty] = useState("0");
  const [batchNo, setBatchNo] = useState("");
  const [backflush, setBackflush] = useState(false);
  const [cancelOpen, setCancelOpen] = useState(false);
  const [holdOpen, setHoldOpen] = useState(false);
  const [rejectOpen, setRejectOpen] = useState(false);
  const [resched, setResched] = useState<{ date: string; reason: string } | null>(null);

  if (loading) return <Loading />;
  if (error || !o) return <Alert>{error ?? tl("Production order not found.")}</Alert>;

  const runAction = async (path: string, body?: unknown, msg?: string | ((x: ProductionOrder) => string)) => {
    const res = await act.run(() => api<ProductionOrder>(`${c.base}/manufacturing/orders/${id}/${path}`, {
      method: "POST", body: body ? body : undefined,
    }), msg);
    if (res) { setCompleteOpen(false); setCancelOpen(false); setHoldOpen(false); setRejectOpen(false); setResched(null); reload(); }
  };
  const isMaker = o.createdBy === me?.user.id || o.submittedBy === me?.user.id;
  const started = o.status !== "Draft" && o.status !== "PendingApproval";

  return (
    <div className="stack">
      <PageHeader title={tl("Production order {number}", { number: o.number ?? tl("(Draft)") })} subtitle={tl("{finishedCode} · {finishedName} (BOM {bomCode})", { finishedCode: o.finishedCode, finishedName: o.finishedName, bomCode: o.bomCode })}
        actions={
          <div className="row wrap gap-sm">
            <Badge tone={o.status === "Completed" ? "good" : o.status === "Cancelled" ? "bad" : o.status === "PendingApproval" ? "warn" : "info"}>{tl(words(o.status))}</Badge>
            {o.onHold && <Badge tone="warn">{tl("On hold")}</Badge>}
            {o.onHold && c.has("inventory.adjust") && <Button variant="primary" busy={act.busy} onClick={() => void runAction("resume", undefined, tl("Production order resumed."))}>{tl("Resume")}</Button>}
            {!o.onHold && (o.status === "Released" || o.status === "InProgress") && c.has("inventory.adjust") && <Button onClick={() => setHoldOpen(true)}>{tl("Put on hold")}</Button>}
            {(o.status === "Draft" || o.status === "Released" || o.status === "InProgress") && c.has("inventory.adjust") &&
              <Button variant="ghost" onClick={() => setResched({ date: o.plannedDate ?? o.orderDate, reason: "" })}>{tl("Reschedule")}</Button>}
            {o.status === "Draft" && c.has("inventory.adjust") && <Button variant="primary" busy={act.busy}
              onClick={() => void runAction("release", undefined, (x) => (x.status === "Released" ? tl("Production order released.") : tl("Submitted for approval.")))}>{chain.applies ? tl("Submit for approval") : tl("Release order")}</Button>}
            {chain.decides(c.has("inventory.approve") && !isMaker) && <>
              <Button variant="primary" busy={act.busy}
                onClick={() => void runAction("approve", undefined, (x) => chain.approved(x.status, tl("Production order approved and released.")))}>{chain.approveLabel(tl("Approve & release order"))}</Button>
              <Button variant="danger" onClick={() => setRejectOpen(true)}>{tl("Reject")}</Button>
            </>}
            {o.status === "Released" && !o.onHold && c.has("inventory.adjust") && <Button variant="primary" busy={act.busy} onClick={() => void runAction("issue", { issueDate: o.orderDate }, tl("Raw materials issued to WIP."))}>{tl("Issue raw materials")}</Button>}
            {o.status === "Released" && !o.onHold && c.has("inventory.adjust") && <Button onClick={() => { setBackflush(true); setCompQty(String(o.plannedQuantity)); setCompDate(o.orderDate); setCompleteOpen(true); }}>{tl("Complete with backflush")}</Button>}
            {o.status === "InProgress" && !o.onHold && c.has("inventory.adjust") && <Button variant="primary" onClick={() => { setBackflush(false); setCompQty(String(o.plannedQuantity)); setCompDate(o.orderDate); setCompleteOpen(true); }}>{tl("Complete & receive FG")}</Button>}
            {o.status !== "Cancelled" && (!started || o.status === "Released" ? c.has("inventory.adjust") : c.has("inventory.approve")) && (
              <Button variant="danger" onClick={() => setCancelOpen(true)}>{tl("Cancel order")}</Button>
            )}
          </div>
        } />
      {o.onHold && <Alert kind="warning">{tl("On hold since {heldAt}: {holdReason}. Materials cannot be issued, work confirmed or the order completed until it is resumed.", { heldAt: o.heldAt ? dateTime(o.heldAt) : "", holdReason: o.holdReason })}</Alert>}
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}
      {o.rejectionReason && o.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{o.rejectionReason}</Alert>}
      {o.status === "PendingApproval" && isMaker && !chain.step && <Alert kind="info">{tl("Awaiting approval by another user.")}</Alert>}
      <ApprovalChainCard of={chain} status={o.status} />

      <div className="grid grid-4">
        <div className="stat card"><div className="stat-label">{tl("Planned / Completed")}</div><div className="stat-value">{qtyFmt(o.plannedQuantity)} / {qtyFmt(o.completedQuantity)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Material cost (WIP)")}</div><div className="stat-value">{money(o.actualMaterialCost)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Overhead absorbed")}</div><div className="stat-value">{money(o.overheadCost)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Total / Unit cost")}</div><div className="stat-value">{money(o.totalProductionCost)}</div><div className="stat-sub">{o.unitCost > 0 ? tl("{unitCost} per unit", { unitCost: money(o.unitCost) }) : tl("Pending completion")}</div></div>
      </div>

      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{tl("Raw-material components")}</h2>{o.backflushed && <Badge tone="info">{tl("Backflushed")}</Badge>}</div>
          <div className="table-wrap"><table className="table">
            <thead><tr><th>#</th><th>{tl("Component")}</th><th className="num">{tl("Planned")}</th><th className="num">{tl("Issued")}</th><th>{tl("Batch")}</th><th className="num">{tl("Actual cost")}</th></tr></thead>
            <tbody>
              {o.components.map((l) => (
                <tr key={l.id}>
                  <td>{l.lineNo}</td>
                  <td><strong>{l.componentCode}</strong> · {l.componentName}</td>
                  <td className="num">{qtyFmt(l.plannedQuantity)} {l.uom}</td>
                  <td className="num">{qtyFmt(l.issuedQuantity)} {l.uom}</td>
                  <td className="mono">{l.batchNo ?? "—"}</td>
                  <td className="num">{money(l.actualCost)}</td>
                </tr>
              ))}
            </tbody>
          </table></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Details")}</h2>
          <dl className="meta-list">
            <dt>{tl("Order date")}</dt><dd>{date(o.orderDate)}</dd>
            {o.plannedDate && <><dt>{tl("Planned date")}</dt><dd>{date(o.plannedDate)}{o.rescheduleCount > 0 && <span className="muted small">{" "}{tl("(rescheduled {rescheduleCount}×)", { rescheduleCount: o.rescheduleCount })}</span>}</dd></>}
            {o.completedDate && <><dt>{tl("Completed date")}</dt><dd>{date(o.completedDate)}</dd></>}
            {o.plannedCost !== null && <><dt>{tl("Planned cost")}</dt><dd>{money(o.plannedCost)}</dd></>}
            {o.approvedAt && <><dt>{tl("Approved")}</dt><dd>{dateTime(o.approvedAt)}</dd></>}
            <dt>{tl("Source warehouse")}</dt><dd className="mono">{o.sourceWarehouseCode}</dd>
            <dt>{tl("Target warehouse")}</dt><dd className="mono">{o.targetWarehouseCode}</dd>
            {o.finishedBatchNo && <><dt>{tl("FG batch")}</dt><dd className="mono">{o.finishedBatchNo}</dd></>}
            {o.notes && <><dt>{tl("Notes")}</dt><dd>{o.notes}</dd></>}
          </dl>
          <div className="row gap-sm wrap">
            {o.issueJournalId && <JournalLink id={o.issueJournalId} />}
            {o.completionJournalId && <JournalLink id={o.completionJournalId} />}
          </div>
        </div></div>
      </div>

      {started && <MaterialReservations kind="production" sourceId={o.id} active={o.status === "Released" && !o.onHold} />}
      {started && <OrderShopFloor orderId={o.id} bomId={o.bomId} status={o.status} onHold={o.onHold} />}
      <div className="no-print"><Attachments entityType="ProductionOrder" entityId={id} /></div>

      <Modal title="Complete production & receive finished goods" open={completeOpen} onClose={() => setCompleteOpen(false)}
        footer={<><Button onClick={() => setCompleteOpen(false)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy}
          onClick={() => void runAction("complete", { completionDate: compDate, completedQuantity: Number(compQty) || 0, scrapQuantity: Number(scrapQty) || 0, finishedBatchNo: batchNo || null, backflush }, backflush ? tl("Components backflushed and finished goods received into stock.") : tl("Production completed and finished goods received into stock."))}>{tl("Complete order")}</Button></>}>
        <div className="stack">
          {backflush && <Alert kind="info">{tl("Backflush: the components are issued now, in proportion to the good plus scrap quantity against the planned {plannedQuantity}, and the finished goods are received in the same step.", { plannedQuantity: qtyFmt(o.plannedQuantity) })}</Alert>}
          <Field label="Completion date" required><input type="date" value={compDate} onChange={(e) => setCompDate(e.target.value)} /></Field>
          <Field label="Completed good quantity" required><input type="number" step="0.001" value={compQty} onChange={(e) => setCompQty(e.target.value)} /></Field>
          <Field label="Scrap quantity"><input type="number" step="0.001" value={scrapQty} onChange={(e) => setScrapQty(e.target.value)} /></Field>
          <Field label="Finished goods batch (if batch-tracked)"><input value={batchNo} onChange={(e) => setBatchNo(e.target.value)} /></Field>
        </div>
      </Modal>

      <ReasonModal title={tl("Put production order on hold")} action="Put on hold" open={holdOpen} onClose={() => setHoldOpen(false)} busy={act.busy}
        note={tl("Stock and postings already made stay as they are. Resume the order to continue.")} onConfirm={(reason) => void runAction("hold", { reason }, tl("Production order put on hold."))} />
      <ReasonModal title={tl("Reject production order")} open={rejectOpen} onClose={() => setRejectOpen(false)} busy={act.busy}
        onConfirm={(reason) => void runAction("reject", { reason }, tl("Returned to the maker as a draft."))} />
      <Modal title="Reschedule production order" open={resched !== null} onClose={() => setResched(null)}
        footer={<><Button onClick={() => setResched(null)}>{tl("Back")}</Button>
          <Button variant="primary" busy={act.busy} disabled={!resched?.reason.trim() || !resched?.date}
            onClick={() => resched && void runAction("reschedule", { plannedDate: resched.date, reason: resched.reason.trim() }, tl("Planned date changed."))}>{tl("Save new date")}</Button></>}>
        {resched && <div className="form-grid">
          <Field label="New planned date"><input type="date" aria-label={tl("New planned date")} min={o.orderDate} value={resched.date} onChange={(e) => setResched({ ...resched, date: e.target.value })} /></Field>
          <Field label="Reason" wide><input aria-label={tl("Reschedule reason")} value={resched.reason} maxLength={500} onChange={(e) => setResched({ ...resched, reason: e.target.value })} /></Field>
        </div>}
      </Modal>
      <CancelModal open={cancelOpen} onClose={() => setCancelOpen(false)} busy={act.busy}
        posted={o.status === "InProgress" || o.status === "Completed"} minDate={o.orderDate} what="production order"
        onConfirm={(body) => void runAction("cancel", body, tl("Production order cancelled."))} />
    </div>
  );
}
