"use client";
import Link from "@/components/Link";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ServiceEntry, ServiceEntryStatus, ServiceOrder } from "@/lib/phase2eTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

const TONE: Record<ServiceEntryStatus, "info" | "good" | "bad" | "neutral" | "warn"> = { Draft: "neutral", Submitted: "info", Approved: "good", Cancelled: "bad" };
const LABEL: Record<ServiceEntryStatus, string> = { Draft: "Draft", Submitted: "Waiting for approval", Approved: "Approved", Cancelled: "Cancelled" };

export default function ServiceEntrySheetsPage() {
  const c = useCompany();
  const [status, setStatus] = useState<ServiceEntryStatus | "">("");
  const { data, error, loading, reload } = useApi<ServiceEntry[]>(`${c.base}/service-entry-sheets${qs({ status: status || undefined })}`);
  const [creating, setCreating] = useState(false);
  const [viewing, setViewing] = useState<ServiceEntry | null>(null);
  return (
    <div className="stack">
      <PageHeader title="Service Entry Sheets" subtitle="Record service work a supplier has done against a service purchase order. Another person approves it; approval books the service as received, like a goods receipt."
        actions={c.has("purchase.receive") ? <Button variant="primary" onClick={() => setCreating(true)}>New service entry</Button> : undefined} />
      <Alert>{error}</Alert>
      <div className="filters">
        <Field label="Status"><select aria-label="Status" value={status} onChange={(e) => setStatus(e.target.value as ServiceEntryStatus | "")}>
          <option value="">All</option>{(Object.keys(LABEL) as ServiceEntryStatus[]).map((s) => <option key={s} value={s}>{LABEL[s]}</option>)}
        </select></Field>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.length === 0 ? (
          <Empty title="No service entry sheets.">Service lines are purchase order lines without a stock item, such as AMC visits, labour or repairs.</Empty>
        ) : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>Number</th><th>Date</th><th>Purchase order</th><th>Supplier</th><th>Period</th><th className="num">Amount</th><th>Status</th><th>Receipt</th></tr></thead>
            <tbody>{data.map((s) => (
              <tr key={s.id} className="clickable" onClick={() => setViewing(s)}>
                <td>{s.number}</td><td>{date(s.entryDate)}</td><td>{s.purchaseOrderNumber}</td><td>{s.supplierName}</td>
                <td>{date(s.periodFrom)} – {date(s.periodTo)}</td><td className="num">{money(s.totalAmount)}</td>
                <td><Badge tone={TONE[s.status]}>{LABEL[s.status]}</Badge>{s.status === "Draft" && s.rejectionReason && <> <Badge tone="warn">Returned</Badge></>}</td>
                <td>{s.goodsReceiptNumber ?? ""}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      {creating && <EntryForm onClose={() => setCreating(false)} onSaved={async (s) => { setCreating(false); await reload(); setViewing(s); }} />}
      {viewing && <EntryDetail s={viewing} onClose={() => setViewing(null)} onChanged={async (u) => { await reload(); setViewing(u); }} />}
    </div>
  );
}

function EntryDetail({ s, onClose, onChanged }: { s: ServiceEntry; onClose: () => void; onChanged: (u: ServiceEntry) => Promise<void> }) {
  const c = useCompany();
  const act = useAction();
  const [step, setStep] = useState<"reject" | "cancel" | null>(null);
  const [reason, setReason] = useState("");
  const post = (path: string, body: object = {}) => void act.run(async () => {
    const u = await api<ServiceEntry>(`${c.base}/service-entry-sheets/${s.id}/${path}`, { method: "POST", body });
    setStep(null); setReason(""); await onChanged(u);
  });
  const canReceive = c.has("purchase.receive");
  const canApprove = c.has("purchase.approve");
  const footer = step ? undefined : <>
    {s.status === "Draft" && canReceive && <Button variant="primary" busy={act.busy} onClick={() => post("submit")}>Submit for approval</Button>}
    {s.status === "Submitted" && canApprove && <Button variant="primary" busy={act.busy} onClick={() => post("approve")}>Approve</Button>}
    {s.status === "Submitted" && canApprove && <Button onClick={() => setStep("reject")}>Return to maker</Button>}
    {(s.status === "Draft" || s.status === "Submitted") && canReceive && <Button variant="danger" onClick={() => setStep("cancel")}>Cancel sheet</Button>}
  </>;
  return (
    <Modal open size="lg" title={`Service entry ${s.number ?? ""}`} onClose={onClose} footer={footer}>
      <div className="stack">
        <Alert>{act.error}</Alert>
        {s.status === "Draft" && s.rejectionReason && <Alert kind="info">Returned by the approver: {s.rejectionReason}</Alert>}
        <dl className="meta-list">
          <dt>Status</dt><dd><Badge tone={TONE[s.status]}>{LABEL[s.status]}</Badge></dd>
          <dt>Purchase order</dt><dd><Link href={`${c.path}/purchase-orders/${s.purchaseOrderId}`}>{s.purchaseOrderNumber}</Link> · {s.supplierName}</dd>
          <dt>Service period</dt><dd>{date(s.periodFrom)} – {date(s.periodTo)} (entered {date(s.entryDate)})</dd>
          <dt>Work done</dt><dd style={{ whiteSpace: "pre-wrap" }}>{s.workDone}</dd>
          {s.supplierReference && <><dt>Supplier reference</dt><dd>{s.supplierReference}</dd></>}
          <dt>Entered by</dt><dd>{s.createdByName ?? "—"} · {dateTime(s.createdAt)}</dd>
          {s.submittedAt && <><dt>Submitted</dt><dd>{dateTime(s.submittedAt)}</dd></>}
          {s.approvedAt && <><dt>Approved</dt><dd>{dateTime(s.approvedAt)} by {s.approvedByName ?? "—"}</dd></>}
          {s.goodsReceiptId && <><dt>Receipt</dt><dd><Link href={`${c.path}/goods-receipts/${s.goodsReceiptId}`}>{s.goodsReceiptNumber}</Link></dd></>}
          {s.cancelReason && <><dt>Cancelled because</dt><dd>{s.cancelReason}</dd></>}
        </dl>
        <div className="table-wrap"><table className="table">
          <thead><tr><th>#</th><th>Service</th><th className="num">Quantity</th><th className="num">Rate</th><th className="num">Amount</th></tr></thead>
          <tbody>{s.lines.map((l) => <tr key={l.id}><td>{l.lineNo}</td><td>{l.description}{l.remarks && <div className="muted small">{l.remarks}</div>}</td>
            <td className="num">{qtyFmt(l.quantity)} {l.uom}</td><td className="num">{money(l.rate)}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
          <tfoot><tr><td colSpan={4}>Total (before tax)</td><td className="num">{money(s.totalAmount)}</td></tr></tfoot>
        </table></div>
        {s.status === "Submitted" && canApprove && <p className="muted small">The person who entered or submitted the sheet cannot approve it.</p>}
        {step && (
          <div className="card"><div className="card-body stack">
            <Field label={step === "reject" ? "Why is it being returned?" : "Why is it being cancelled?"}><textarea aria-label="Reason" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
            <div className="row-actions"><Button onClick={() => setStep(null)}>Back</Button>
              <Button variant="danger" busy={act.busy} onClick={() => reason.trim() ? post(step, { reason: reason.trim() }) : act.setError("Give a reason.")}>
                {step === "reject" ? "Return to maker" : "Cancel sheet"}</Button></div>
          </div></div>
        )}
      </div>
    </Modal>
  );
}

function EntryForm({ onClose, onSaved }: { onClose: () => void; onSaved: (s: ServiceEntry) => Promise<void> }) {
  const c = useCompany();
  const { data: orders, error } = useApi<ServiceOrder[]>(`${c.base}/service-entry-sheets/orders`);
  const [orderId, setOrderId] = useState("");
  const today = todayIso();
  const [entryDate, setEntryDate] = useState(today);
  const [from, setFrom] = useState(today.slice(0, 8) + "01");
  const [to, setTo] = useState(today);
  const [workDone, setWorkDone] = useState("");
  const [ref, setRef] = useState("");
  const [qty, setQty] = useState<Record<string, string>>({});
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const order = orders?.find((o) => o.id === orderId);
  const save = () => {
    if (!order) return act.setError("Choose the purchase order.");
    if (!workDone.trim()) return act.setError("Describe the work done.");
    const lines = order.lines.map((l) => ({ purchaseOrderLineId: l.id, quantity: Number(qty[l.id] || 0), remarks: null })).filter((l) => l.quantity > 0);
    if (lines.length === 0) return act.setError("Enter the quantity done on at least one line.");
    if (lines.some((l) => !Number.isFinite(l.quantity))) return act.setError("Quantities must be numbers.");
    void act.run(async () => {
      const s = await api<ServiceEntry>(`${c.base}/service-entry-sheets`, { method: "POST", headers: { "Idempotency-Key": key.current },
        body: { purchaseOrderId: order.id, entryDate, periodFrom: from, periodTo: to, workDone: workDone.trim(), supplierReference: ref.trim() || null, lines } });
      await onSaved(s);
    });
  };
  return (
    <Modal open size="lg" title="New service entry" onClose={onClose} footer={<><Button onClick={onClose}>Close</Button><Button variant="primary" busy={act.busy} onClick={save}>Save draft</Button></>}>
      <Alert>{error ?? act.error}</Alert>
      {orders && orders.length === 0 && <Alert kind="info">No approved purchase order has open service lines.</Alert>}
      <div className="form-grid">
        <Field label="Purchase order"><select aria-label="Purchase order" value={orderId} onChange={(e) => { setOrderId(e.target.value); setQty({}); }}>
          <option value="">— Choose —</option>{(orders ?? []).map((o) => <option key={o.id} value={o.id}>{o.number} — {o.supplierName}</option>)}</select></Field>
        <Field label="Entry date"><input type="date" aria-label="Entry date" value={entryDate} max={today} onChange={(e) => setEntryDate(e.target.value)} /></Field>
        <Field label="Period from"><input type="date" aria-label="Period from" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="Period to"><input type="date" aria-label="Period to" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Supplier reference"><input aria-label="Supplier reference" value={ref} onChange={(e) => setRef(e.target.value)} maxLength={100} /></Field>
        <Field label="Work done" wide><textarea aria-label="Work done" value={workDone} onChange={(e) => setWorkDone(e.target.value)} maxLength={2000} /></Field>
      </div>
      {order && (
        <div className="table-wrap"><table className="table">
          <thead><tr><th>Service</th><th className="num">Ordered</th><th className="num">Received</th><th className="num">Waiting approval</th><th className="num">Open</th><th className="num">Done now</th></tr></thead>
          <tbody>{order.lines.map((l) => (
            <tr key={l.id}><td>{l.description} <span className="muted small">@ {money(l.rate)}/{l.uom}</span></td>
              <td className="num">{qtyFmt(l.ordered)}</td><td className="num">{qtyFmt(l.received)}</td><td className="num">{qtyFmt(l.pending)}</td><td className="num">{qtyFmt(l.open)}</td>
              <td className="num"><input aria-label={`Quantity for ${l.description}`} inputMode="decimal" style={{ width: 90 }} value={qty[l.id] ?? ""} disabled={l.open <= 0}
                onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} /></td></tr>
          ))}</tbody>
        </table></div>
      )}
    </Modal>
  );
}
