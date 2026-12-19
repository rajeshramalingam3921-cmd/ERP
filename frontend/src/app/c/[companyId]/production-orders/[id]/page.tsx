"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ProductionOrder } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { CancelModal, JournalLink } from "@/components/purchasing";
import { Attachments } from "@/components/Attachments";
import { OrderShopFloor } from "@/components/ShopFloor";

export default function ProductionOrderDetailPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: o, loading, error, reload } = useApi<ProductionOrder>(`${c.base}/manufacturing/orders/${id}`);
  const act = useAction();

  const [completeOpen, setCompleteOpen] = useState(false);
  const [compDate, setCompDate] = useState(todayIso);
  const [compQty, setCompQty] = useState("");
  const [scrapQty, setScrapQty] = useState("0");
  const [batchNo, setBatchNo] = useState("");
  const [cancelOpen, setCancelOpen] = useState(false);

  if (loading) return <Loading />;
  if (error || !o) return <Alert>{error ?? "Production order not found."}</Alert>;

  const runAction = async (path: string, body?: unknown, msg?: string) => {
    const res = await act.run(() => api<ProductionOrder>(`${c.base}/manufacturing/orders/${id}/${path}`, {
      method: "POST", body: body ? body : undefined,
    }), msg);
    if (res) { setCompleteOpen(false); setCancelOpen(false); reload(); }
  };

  return (
    <div className="stack">
      <PageHeader title={`Production Order ${o.number ?? "(Draft)"}`} subtitle={`${o.finishedCode} · ${o.finishedName} (BOM ${o.bomCode})`}
        actions={
          <div className="row wrap gap-sm">
            <Badge tone={o.status === "Completed" ? "good" : o.status === "Cancelled" ? "bad" : "info"}>{o.status}</Badge>
            {o.status === "Draft" && c.has("inventory.adjust") && <Button variant="primary" busy={act.busy} onClick={() => void runAction("release", undefined, "Production order released.")}>Release order</Button>}
            {o.status === "Released" && c.has("inventory.adjust") && <Button variant="primary" busy={act.busy} onClick={() => void runAction("issue", { issueDate: o.orderDate }, "Raw materials issued to WIP.")}>Issue raw materials</Button>}
            {o.status === "InProgress" && c.has("inventory.adjust") && <Button variant="primary" onClick={() => { setCompQty(String(o.plannedQuantity)); setCompDate(o.orderDate); setCompleteOpen(true); }}>Complete &amp; receive FG</Button>}
            {o.status !== "Cancelled" && (o.status === "Draft" || o.status === "Released" ? c.has("inventory.adjust") : c.has("inventory.approve")) && (
              <Button variant="danger" onClick={() => setCancelOpen(true)}>Cancel order</Button>
            )}
          </div>
        } />
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      <div className="grid grid-4">
        <div className="stat card"><div className="stat-label">Planned / Completed</div><div className="stat-value">{qtyFmt(o.plannedQuantity)} / {qtyFmt(o.completedQuantity)}</div></div>
        <div className="stat card"><div className="stat-label">Material cost (WIP)</div><div className="stat-value">{money(o.actualMaterialCost)}</div></div>
        <div className="stat card"><div className="stat-label">Overhead absorbed</div><div className="stat-value">{money(o.overheadCost)}</div></div>
        <div className="stat card"><div className="stat-label">Total / Unit cost</div><div className="stat-value">{money(o.totalProductionCost)}</div><div className="stat-sub">{o.unitCost > 0 ? `${money(o.unitCost)} per unit` : "Pending completion"}</div></div>
      </div>

      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>Raw-material components</h2></div>
          <div className="table-wrap"><table className="table">
            <thead><tr><th>#</th><th>Component</th><th className="num">Planned</th><th className="num">Issued</th><th>Batch</th><th className="num">Actual cost</th></tr></thead>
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
          <h2>Details</h2>
          <dl className="meta-list">
            <dt>Order date</dt><dd>{date(o.orderDate)}</dd>
            {o.plannedDate && <><dt>Planned date</dt><dd>{date(o.plannedDate)}</dd></>}
            {o.completedDate && <><dt>Completed date</dt><dd>{date(o.completedDate)}</dd></>}
            <dt>Source warehouse</dt><dd className="mono">{o.sourceWarehouseCode}</dd>
            <dt>Target warehouse</dt><dd className="mono">{o.targetWarehouseCode}</dd>
            {o.finishedBatchNo && <><dt>FG batch</dt><dd className="mono">{o.finishedBatchNo}</dd></>}
            {o.notes && <><dt>Notes</dt><dd>{o.notes}</dd></>}
          </dl>
          <div className="row gap-sm wrap">
            {o.issueJournalId && <JournalLink id={o.issueJournalId} />}
            {o.completionJournalId && <JournalLink id={o.completionJournalId} />}
          </div>
        </div></div>
      </div>

      {o.status !== "Draft" && <OrderShopFloor orderId={o.id} bomId={o.bomId} status={o.status} />}
      <div className="no-print"><Attachments entityType="ProductionOrder" entityId={id} /></div>

      <Modal title="Complete production & receive finished goods" open={completeOpen} onClose={() => setCompleteOpen(false)}
        footer={<><Button onClick={() => setCompleteOpen(false)}>Back</Button><Button variant="primary" busy={act.busy}
          onClick={() => void runAction("complete", { completionDate: compDate, completedQuantity: Number(compQty) || 0, scrapQuantity: Number(scrapQty) || 0, finishedBatchNo: batchNo || null }, "Production completed and finished goods received into stock.")}>Complete order</Button></>}>
        <div className="stack">
          <Field label="Completion date" required><input type="date" value={compDate} onChange={(e) => setCompDate(e.target.value)} /></Field>
          <Field label="Completed good quantity" required><input type="number" step="0.001" value={compQty} onChange={(e) => setCompQty(e.target.value)} /></Field>
          <Field label="Scrap quantity"><input type="number" step="0.001" value={scrapQty} onChange={(e) => setScrapQty(e.target.value)} /></Field>
          <Field label="Finished goods batch (if batch-tracked)"><input value={batchNo} onChange={(e) => setBatchNo(e.target.value)} /></Field>
        </div>
      </Modal>

      <CancelModal open={cancelOpen} onClose={() => setCancelOpen(false)} busy={act.busy}
        posted={o.status === "InProgress" || o.status === "Completed"} minDate={o.orderDate} what="production order"
        onConfirm={(body) => void runAction("cancel", body, "Production order cancelled.")} />
    </div>
  );
}
