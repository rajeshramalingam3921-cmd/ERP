"use client";
import Link from "@/components/Link";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ServiceEntry, ServiceEntryStatus, ServiceOrder } from "@/lib/phase2eTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const TONE: Record<ServiceEntryStatus, "info" | "good" | "bad" | "neutral" | "warn"> = { Draft: "neutral", Submitted: "info", Approved: "good", Cancelled: "bad" };
const LABEL: Record<ServiceEntryStatus, string> = { Draft: "Draft", Submitted: "Waiting for approval", Approved: "Approved", Cancelled: "Cancelled" };

export default function ServiceEntrySheetsPage() {
  const tl = useT();
  const c = useCompany();
  const [status, setStatus] = useState<ServiceEntryStatus | "">("");
  const { data, error, loading, reload } = useApi<ServiceEntry[]>(`${c.base}/service-entry-sheets${qs({ status: status || undefined })}`);
  const [creating, setCreating] = useState(false);
  const [viewing, setViewing] = useState<ServiceEntry | null>(null);
  return (
    <div className="stack">
      <PageHeader title="Service Entry Sheets" subtitle="Record service work a supplier has done against a service purchase order. Another person approves it; approval books the service as received, like a goods receipt."
        actions={c.has("purchase.receive") ? <Button variant="primary" onClick={() => setCreating(true)}>{tl("New service entry")}</Button> : undefined} />
      <Alert>{error}</Alert>
      <div className="filters">
        <Field label="Status"><select aria-label={tl("Status")} value={status} onChange={(e) => setStatus(e.target.value as ServiceEntryStatus | "")}>
          <option value="">{tl("All")}</option>{(Object.keys(LABEL) as ServiceEntryStatus[]).map((s) => <option key={s} value={s}>{tl(LABEL[s])}</option>)}
        </select></Field>
      </div>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.length === 0 ? (
          <Empty title="No service entry sheets.">{tl("Service lines are purchase order lines without a stock item, such as AMC visits, labour or repairs.")}</Empty>
        ) : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th>{tl("Purchase order")}</th><th>{tl("Supplier")}</th><th>{tl("Period")}</th><th className="num">{tl("Amount")}</th><th>{tl("Status")}</th><th>{tl("Receipt")}</th></tr></thead>
            <tbody>{data.map((s) => (
              <tr key={s.id} className="clickable" onClick={() => setViewing(s)}>
                <td>{s.number}</td><td>{date(s.entryDate)}</td><td>{s.purchaseOrderNumber}</td><td>{s.supplierName}</td>
                <td>{date(s.periodFrom)} – {date(s.periodTo)}</td><td className="num">{money(s.totalAmount)}</td>
                <td><Badge tone={TONE[s.status]}>{LABEL[s.status]}</Badge>{s.status === "Draft" && s.rejectionReason && <> <Badge tone="warn">{tl("Returned")}</Badge></>}</td>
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
  const tl = useT();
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
    {s.status === "Draft" && canReceive && <Button variant="primary" busy={act.busy} onClick={() => post("submit")}>{tl("Submit for approval")}</Button>}
    {s.status === "Submitted" && canApprove && <Button variant="primary" busy={act.busy} onClick={() => post("approve")}>{tl("Approve")}</Button>}
    {s.status === "Submitted" && canApprove && <Button onClick={() => setStep("reject")}>{tl("Return to maker")}</Button>}
    {(s.status === "Draft" || s.status === "Submitted") && canReceive && <Button variant="danger" onClick={() => setStep("cancel")}>{tl("Cancel sheet")}</Button>}
  </>;
  return (
    <Modal open size="lg" title={tl("Service entry {number}", { number: s.number ?? "" })} onClose={onClose} footer={footer}>
      <div className="stack">
        <Alert>{act.error}</Alert>
        {s.status === "Draft" && s.rejectionReason && <Alert kind="info">{tl("Returned by the approver:")}{" "}{s.rejectionReason}</Alert>}
        <dl className="meta-list">
          <dt>{tl("Status")}</dt><dd><Badge tone={TONE[s.status]}>{LABEL[s.status]}</Badge></dd>
          <dt>{tl("Purchase order")}</dt><dd><Link href={`${c.path}/purchase-orders/${s.purchaseOrderId}`}>{s.purchaseOrderNumber}</Link> · {s.supplierName}</dd>
          <dt>{tl("Service period")}</dt><dd>{tl("{from} – {to} (entered {date})", { from: date(s.periodFrom), to: date(s.periodTo), date: date(s.entryDate) })}</dd>
          <dt>{tl("Work done")}</dt><dd style={{ whiteSpace: "pre-wrap" }}>{s.workDone}</dd>
          {s.supplierReference && <><dt>{tl("Supplier reference")}</dt><dd>{s.supplierReference}</dd></>}
          <dt>{tl("Entered by")}</dt><dd>{s.createdByName ?? "—"} · {dateTime(s.createdAt)}</dd>
          {s.submittedAt && <><dt>{tl("Submitted")}</dt><dd>{dateTime(s.submittedAt)}</dd></>}
          {s.approvedAt && <><dt>{tl("Approved")}</dt><dd>{tl("{date} by {name}", { date: dateTime(s.approvedAt), name: s.approvedByName ?? "—" })}</dd></>}
          {s.goodsReceiptId && <><dt>{tl("Receipt")}</dt><dd><Link href={`${c.path}/goods-receipts/${s.goodsReceiptId}`}>{s.goodsReceiptNumber}</Link></dd></>}
          {s.cancelReason && <><dt>{tl("Cancelled because")}</dt><dd>{s.cancelReason}</dd></>}
        </dl>
        <div className="table-wrap"><table className="table">
          <thead><tr><th>#</th><th>{tl("Service")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("Amount")}</th></tr></thead>
          <tbody>{s.lines.map((l) => <tr key={l.id}><td>{l.lineNo}</td><td>{l.description}{l.remarks && <div className="muted small">{l.remarks}</div>}</td>
            <td className="num">{qtyFmt(l.quantity)} {l.uom}</td><td className="num">{money(l.rate)}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
          <tfoot><tr><td colSpan={4}>{tl("Total (before tax)")}</td><td className="num">{money(s.totalAmount)}</td></tr></tfoot>
        </table></div>
        {s.status === "Submitted" && canApprove && <p className="muted small">{tl("The person who entered or submitted the sheet cannot approve it.")}</p>}
        {step && (
          <div className="card"><div className="card-body stack">
            <Field label={step === "reject" ? tl("Why is it being returned?") : tl("Why is it being cancelled?")}><textarea aria-label={tl("Reason")} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
            <div className="row-actions"><Button onClick={() => setStep(null)}>{tl("Back")}</Button>
              <Button variant="danger" busy={act.busy} onClick={() => reason.trim() ? post(step, { reason: reason.trim() }) : act.setError(tl("Give a reason."))}>
                {step === "reject" ? tl("Return to maker") : tl("Cancel sheet")}</Button></div>
          </div></div>
        )}
      </div>
    </Modal>
  );
}

function EntryForm({ onClose, onSaved }: { onClose: () => void; onSaved: (s: ServiceEntry) => Promise<void> }) {
  const tl = useT();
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
    if (!order) return act.setError(tl("Choose the purchase order."));
    if (!workDone.trim()) return act.setError(tl("Describe the work done."));
    const lines = order.lines.map((l) => ({ purchaseOrderLineId: l.id, quantity: Number(qty[l.id] || 0), remarks: null })).filter((l) => l.quantity > 0);
    if (lines.length === 0) return act.setError(tl("Enter the quantity done on at least one line."));
    if (lines.some((l) => !Number.isFinite(l.quantity))) return act.setError(tl("Quantities must be numbers."));
    void act.run(async () => {
      const s = await api<ServiceEntry>(`${c.base}/service-entry-sheets`, { method: "POST", headers: { "Idempotency-Key": key.current },
        body: { purchaseOrderId: order.id, entryDate, periodFrom: from, periodTo: to, workDone: workDone.trim(), supplierReference: ref.trim() || null, lines } });
      await onSaved(s);
    });
  };
  return (
    <Modal open size="lg" title="New service entry" onClose={onClose} footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save draft")}</Button></>}>
      <Alert>{error ?? act.error}</Alert>
      {orders && orders.length === 0 && <Alert kind="info">{tl("No approved purchase order has open service lines.")}</Alert>}
      <div className="form-grid">
        <Field label="Purchase order"><select aria-label={tl("Purchase order")} value={orderId} onChange={(e) => { setOrderId(e.target.value); setQty({}); }}>
          <option value="">{tl("— Choose —")}</option>{(orders ?? []).map((o) => <option key={o.id} value={o.id}>{o.number} — {o.supplierName}</option>)}</select></Field>
        <Field label="Entry date"><input type="date" aria-label={tl("Entry date")} value={entryDate} max={today} onChange={(e) => setEntryDate(e.target.value)} /></Field>
        <Field label="Period from"><input type="date" aria-label={tl("Period from")} value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="Period to"><input type="date" aria-label={tl("Period to")} value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Supplier reference"><input aria-label={tl("Supplier reference")} value={ref} onChange={(e) => setRef(e.target.value)} maxLength={100} /></Field>
        <Field label="Work done" wide><textarea aria-label={tl("Work done")} value={workDone} onChange={(e) => setWorkDone(e.target.value)} maxLength={2000} /></Field>
      </div>
      {order && (
        <div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Service")}</th><th className="num">{tl("Ordered")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Waiting approval")}</th><th className="num">{tl("Open")}</th><th className="num">{tl("Done now")}</th></tr></thead>
          <tbody>{order.lines.map((l) => (
            <tr key={l.id}><td>{l.description} <span className="muted small">@ {money(l.rate)}/{l.uom}</span></td>
              <td className="num">{qtyFmt(l.ordered)}</td><td className="num">{qtyFmt(l.received)}</td><td className="num">{qtyFmt(l.pending)}</td><td className="num">{qtyFmt(l.open)}</td>
              <td className="num"><input aria-label={tl("Quantity for {description}", { description: l.description })} inputMode="decimal" style={{ width: 90 }} value={qty[l.id] ?? ""} disabled={l.open <= 0}
                onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} /></td></tr>
          ))}</tbody>
        </table></div>
      )}
    </Modal>
  );
}
