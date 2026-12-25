"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, parseDecimal, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { PoAmendment, PurchaseOrder } from "@/lib/types";
import { Alert, Button, Field, Modal, StatusBadge } from "@/components/ui";
import { ReasonModal } from "@/components/purchasing";
import { ApprovalChainCard, useApprovalChain } from "@/components/ApprovalChain";
import { useT } from "@/lib/i18n";

type NewLine = { description: string; accountId: string; quantity: string; rate: string; gstRate: string };

/** Amend an approved purchase order and see its amendment history (each applied amendment raises the order's amendment number). */
export function PoAmendments({ po, onChanged }: { po: PurchaseOrder; onChanged: () => void }) {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const { data, reload } = useApi<PoAmendment[]>(`${c.base}/purchase-orders/${po.id}/amendments`);
  const [open, setOpen] = useState(false);
  const [rejecting, setRejecting] = useState<string | null>(null);
  const [reason, setReason] = useState("");
  const [expected, setExpected] = useState(po.expectedDate ?? "");
  const [terms, setTerms] = useState(po.terms ?? "");
  const [edits, setEdits] = useState<Record<string, { quantity: string; rate: string }>>({});
  const [added, setAdded] = useState<NewLine[]>([]);
  const act = useAction();
  const waiting = data?.find((a) => a.status === "PendingApproval");
  const chain = useApprovalChain("PurchaseOrderAmendment", waiting);
  const key = useRef(newIdempotencyKey());
  const expenseAccounts = c.accounts.filter((a) => !a.isGroup && a.isActive && (a.type === "Expense" || a.type === "Asset"));
  const start = () => {
    setReason(""); setExpected(po.expectedDate ?? ""); setTerms(po.terms ?? ""); setAdded([]); act.setError(null);
    setEdits(Object.fromEntries(po.lines.map((l) => [l.id, { quantity: String(l.quantity), rate: String(l.rate) }])));
    key.current = newIdempotencyKey(); setOpen(true);
  };
  const done = () => { reload(); onChanged(); };
  const submit = () => act.run(async () => {
    const lines = po.lines.map((l) => ({ lineId: l.id, quantity: parseDecimal(edits[l.id]?.quantity ?? "", 3) ?? l.quantity, rate: parseDecimal(edits[l.id]?.rate ?? "", 4) ?? l.rate }))
      .filter((x, i) => x.quantity !== po.lines[i].quantity || x.rate !== po.lines[i].rate);
    const newLines = added.map((n) => ({ description: n.description, accountId: n.accountId, quantity: parseDecimal(n.quantity, 3), uom: "NOS", rate: parseDecimal(n.rate, 4),
      gstRate: parseDecimal(n.gstRate, 2) ?? 0 }));
    const a = await api<PoAmendment>(`${c.base}/purchase-orders/${po.id}/amendments`, { method: "POST", headers: { "Idempotency-Key": key.current },
      body: { reason, expectedDate: expected || null, terms: terms || null, lines, newLines } });
    setOpen(false); done();
    return a;
  }, (a) => (a.status === "PendingApproval" ? tl("Submitted for approval.") : tl("Amendment applied.")));
  const decide = (id: string, action: string, body?: unknown, msg?: (a: PoAmendment) => string) => act.run(async () => {
    const a = await api<PoAmendment>(`${c.base}/purchase-orders/${po.id}/amendments/${id}/${action}`, { method: "POST", body: body ?? {} });
    setRejecting(null); done();
    return a;
  }, msg);
  const canAmend = po.status === "Approved" && c.has("purchase.create") && !po.amendmentPending;
  return (
    <div className="card" aria-label={tl("Amendments")}>
      <div className="card-head"><h2>{tl("Amendments")}{po.amendmentNo ? tl(" · current amendment {amendmentNo}", { amendmentNo: po.amendmentNo }) : ""}</h2>
        {canAmend && <Button onClick={start}>{tl("Amend order")}</Button>}</div>
      <Alert>{!open && act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {!data || data.length === 0 ? <div className="card-body muted">{tl("Not amended.")}</div> : (
        <div className="table-wrap"><table data-testid="po-amendments">
          <thead><tr><th>{tl("No.")}</th><th>{tl("Requested")}</th><th>{tl("Reason")}</th><th>{tl("Changes")}</th><th className="num">{tl("Old total")}</th><th className="num">{tl("New total")}</th><th>{tl("Status")}</th><th></th></tr></thead>
          <tbody>{data.map((a) => (
            <tr key={a.id}>
              <td>{a.amendmentNo}</td><td className="small">{dateTime(a.createdAt)}</td><td>{a.reason}{a.rejectionReason && <div className="muted small">{tl("Rejected:")}{" "}{a.rejectionReason}</div>}</td>
              <td className="small">
                {a.lines.map((l) => <div key={l.id}>{l.isNew ? tl("+ line {n} {description}: {quantity} × {rate}", { n: l.lineNo, description: l.description, quantity: qtyFmt(l.newQuantity), rate: money(l.newRate) })
                  : tl("Line {n}: {oldQuantity} × {oldRate} → {newQuantity} × {newRate}", { n: l.lineNo, oldQuantity: qtyFmt(l.oldQuantity), oldRate: money(l.oldRate), newQuantity: qtyFmt(l.newQuantity), newRate: money(l.newRate) })}</div>)}
                {a.oldExpectedDate !== a.newExpectedDate && <div>{tl("Expected: {from} → {to}", { from: a.oldExpectedDate ? date(a.oldExpectedDate) : "—", to: a.newExpectedDate ? date(a.newExpectedDate) : "—" })}</div>}
                {a.oldTerms !== a.newTerms && <div>{tl("Terms changed")}</div>}
              </td>
              <td className="num">{money(a.oldTotal)}</td><td className="num">{money(a.newTotal)}</td><td><StatusBadge status={a.status} /></td>
              <td>{a.status === "PendingApproval" && <div className="row gap-sm">
                {chain.decides(c.has("purchase.approve") && a.createdBy !== me?.user.id) && <>
                  <Button variant="primary" busy={act.busy} onClick={() => void decide(a.id, "approve", undefined, (x) => chain.approved(x.status, tl("Amendment applied.")))}>{chain.approveLabel(tl("Approve"))}</Button>
                  <Button variant="danger" onClick={() => setRejecting(a.id)}>{tl("Reject")}</Button></>}
                {c.has("purchase.create") && a.createdBy === me?.user.id && <Button variant="ghost" busy={act.busy} onClick={() => void decide(a.id, "withdraw")}>{tl("Withdraw")}</Button>}
              </div>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
      {waiting && <ApprovalChainCard of={chain} status={waiting.status} />}
      <Modal title={tl("Amend {number}", { number: po.number })} open={open} onClose={() => setOpen(false)} size="lg"
        footer={<><Button onClick={() => setOpen(false)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} disabled={!reason.trim()} onClick={() => void submit()}>
          {c.company.requirePurchaseApproval ? tl("Send for approval") : tl("Apply amendment")}</Button></>}>
        <Alert>{act.error}</Alert>
        <p className="muted small">{tl("Quantities cannot go below what is received or invoiced; rates change only on lines with nothing received or invoiced. Lines from a requisition or contract keep their quantity and rate.")}</p>
        <div className="table-wrap"><table className="lines-table">
          <thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Rate")}</th></tr></thead>
          <tbody>{po.lines.map((l) => {
            const linked = !!l.requisitionLineId || !!l.contractLineId;
            const done = Math.max(l.receivedQuantity, l.invoicedQuantity) > 0;
            return (
              <tr key={l.id}><td>{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.receivedQuantity)}</td>
                <td className="num"><input aria-label={tl("Quantity line {n}", { n: l.lineNo })} inputMode="decimal" style={{ width: 100 }} disabled={linked} value={edits[l.id]?.quantity ?? ""}
                  onChange={(e) => setEdits((x) => ({ ...x, [l.id]: { ...x[l.id], quantity: e.target.value } }))} /></td>
                <td className="num"><input aria-label={tl("Rate line {n}", { n: l.lineNo })} inputMode="decimal" style={{ width: 100 }} disabled={linked || done} value={edits[l.id]?.rate ?? ""}
                  onChange={(e) => setEdits((x) => ({ ...x, [l.id]: { ...x[l.id], rate: e.target.value } }))} /></td></tr>
            );
          })}
          {added.map((n, i) => (
            <tr key={`new-${i}`}><td>{tl("new")}</td>
              <td><input aria-label={tl("New line {n} description", { n: i + 1 })} value={n.description} onChange={(e) => setAdded((a) => a.map((x, j) => j === i ? { ...x, description: e.target.value } : x))} />
                <select aria-label={tl("New line {n} account", { n: i + 1 })} value={n.accountId} onChange={(e) => setAdded((a) => a.map((x, j) => j === i ? { ...x, accountId: e.target.value } : x))}>
                  {expenseAccounts.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
                <input aria-label={tl("New line {n} GST %", { n: i + 1 })} inputMode="decimal" style={{ width: 70 }} value={n.gstRate} onChange={(e) => setAdded((a) => a.map((x, j) => j === i ? { ...x, gstRate: e.target.value } : x))} />{" "}{tl("GST %")}</td>
              <td />
              <td className="num"><input aria-label={tl("New line {n} quantity", { n: i + 1 })} inputMode="decimal" style={{ width: 100 }} value={n.quantity} onChange={(e) => setAdded((a) => a.map((x, j) => j === i ? { ...x, quantity: e.target.value } : x))} /></td>
              <td className="num"><input aria-label={tl("New line {n} rate", { n: i + 1 })} inputMode="decimal" style={{ width: 100 }} value={n.rate} onChange={(e) => setAdded((a) => a.map((x, j) => j === i ? { ...x, rate: e.target.value } : x))} /></td>
            </tr>
          ))}</tbody>
        </table></div>
        <Button variant="ghost" onClick={() => setAdded((a) => [...a, { description: "", accountId: expenseAccounts[0]?.id ?? "", quantity: "1", rate: "0", gstRate: "18" }])}>{tl("Add line")}</Button>
        <div className="form-grid">
          <Field label="Expected date"><input type="date" value={expected} min={po.orderDate} onChange={(e) => setExpected(e.target.value)} /></Field>
          <Field label="Terms" wide><textarea value={terms} maxLength={2000} onChange={(e) => setTerms(e.target.value)} /></Field>
          {!c.company.requirePurchaseApproval && <p className="muted small field wide">{tl("It applies at once, unless an approval chain covers the value of the order: then it waits for approval.")}</p>}
          <Field label="Reason for amendment" wide><textarea value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
        </div>
      </Modal>
      <ReasonModal title={tl("Reject amendment")} open={rejecting !== null} onClose={() => setRejecting(null)} busy={act.busy}
        onConfirm={(r) => rejecting && void decide(rejecting, "reject", { reason: r })} />
    </div>
  );
}
