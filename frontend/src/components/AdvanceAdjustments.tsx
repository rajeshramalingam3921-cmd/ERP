"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { AdvanceAdjustment, Paged, SupplierInvoice, SupplierPayment } from "@/lib/types";
import { Alert, Badge, Button, Field } from "@/components/ui";
import { ReasonModal } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

/** A posted payment's advance (unallocated) balance, adjusted against the supplier's posted bills. The server checks every limit. */
export function AdvanceAdjustments({ payment, onChanged }: { payment: SupplierPayment; onChanged: () => Promise<void> | void }) {
  const tl = useT();
  const c = useCompany();
  const url = `${c.base}/supplier-payments/${payment.id}/adjustments`;
  const { data, reload } = useApi<AdvanceAdjustment[]>(url);
  const balance = Math.round((payment.amount - payment.allocatedAmount - payment.adjustedAmount) * 100) / 100;
  const canAdjust = c.has("payments.create") && payment.status === "Posted" && balance > 0;
  const { data: bills, reload: reloadBills } = useApi<Paged<SupplierInvoice>>(canAdjust
    ? `${c.base}/supplier-invoices${qs({ openOnly: "true", supplierId: payment.supplierId, pageSize: 100 })}` : null);
  const [invoiceId, setInvoiceId] = useState("");
  const [amount, setAmount] = useState("");
  const [on, setOn] = useState(todayIso() < payment.paymentDate ? payment.paymentDate : todayIso());
  const [note, setNote] = useState("");
  const [reversing, setReversing] = useState<AdvanceAdjustment | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const bill = bills?.items.find((b) => b.id === invoiceId);

  const refresh = async () => { await Promise.all([reload(), reloadBills(), onChanged()]); };
  const adjust = () => {
    const amt = parseAmount(amount);
    if (!invoiceId) { act.setError(tl("Choose a bill.")); return; }
    if (amt === null || amt <= 0) { act.setError(tl("Enter an amount greater than zero.")); return; }
    void act.run(async () => {
      await api(url, { method: "POST", headers: { "Idempotency-Key": newIdempotencyKey() },
        body: { supplierInvoiceId: invoiceId, amount: amt, adjustmentDate: on, note: note.trim() || null } });
      setInvoiceId(""); setAmount(""); setNote(""); setNotice(tl("Advance adjusted against the bill."));
      await refresh();
    });
  };
  const reverse = (reason: string) => void act.run(async () => {
    await api(`${url}/${reversing!.id}/reverse`, { method: "POST", body: { reason } });
    setReversing(null); setNotice(tl("Adjustment reversed; the bill and the advance are open again."));
    await refresh();
  });

  if (payment.status !== "Posted" && !data?.length) return null;
  return (
    <div className="card" aria-label={tl("Advance adjustments")}>
      <div className="card-head"><h2>{tl("Advance adjustments")}</h2>{payment.status === "Posted" && <Badge tone={balance > 0 ? "warn" : "good"}>{tl("Advance left")}{" "}{money(balance)}</Badge>}</div>
      <div className="card-body">
        <Alert kind="success">{notice}</Alert>
        <Alert>{act.error}</Alert>
        {data && data.length > 0 && (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Invoice")}</th><th>{tl("Bill no.")}</th><th className="num">{tl("Amount")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{data.map((a) => (
              <tr key={a.id}>
                <td>{date(a.adjustmentDate)}</td>
                <td className="mono"><Link href={`${c.path}/supplier-invoices/${a.supplierInvoiceId}`}>{a.invoiceNumber}</Link></td>
                <td className="mono">{a.supplierInvoiceNumber}</td>
                <td className="num">{money(a.amount)}</td>
                <td>{a.status === "Active" ? <Badge tone="good">{tl("Active")}</Badge> : <span title={a.reversalReason ?? ""}><Badge>{tl("Reversed")}</Badge></span>}
                  {a.note && <div className="muted small">{a.note}</div>}</td>
                <td>{a.status === "Active" && c.has("payments.approve") && <Button variant="ghost" onClick={() => setReversing(a)}>{tl("Reverse")}</Button>}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
        {canAdjust && (
          <div className="form-grid">
            <Field label="Bill">
              <select aria-label={tl("Bill to adjust")} value={invoiceId} onChange={(e) => {
                setInvoiceId(e.target.value);
                const b = bills?.items.find((x) => x.id === e.target.value);
                if (b) setAmount(String(Math.min(b.outstanding, balance)));
              }}>
                <option value="">{tl("Choose an open bill")}</option>
                {bills?.items.map((b) => <option key={b.id} value={b.id}>{b.number} · {b.supplierInvoiceNumber} · {money(b.outstanding)}{" "}{tl("open")}</option>)}
              </select>
            </Field>
            <Field label="Amount" hint={bill ? tl("Up to {value}", { value: money(Math.min(bill.outstanding, balance)) }) : undefined}>
              <input aria-label={tl("Adjust amount")} value={amount} onChange={(e) => setAmount(e.target.value)} inputMode="decimal" />
            </Field>
            <Field label="Date"><input aria-label={tl("Adjustment date")} type="date" value={on} min={payment.paymentDate} onChange={(e) => setOn(e.target.value)} /></Field>
            <Field label="Note"><input aria-label={tl("Adjustment note")} value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} /></Field>
            <div className="field wide"><Button variant="primary" busy={act.busy} onClick={adjust}>{tl("Adjust advance")}</Button></div>
          </div>
        )}
        {canAdjust && bills && bills.items.length === 0 && <p className="muted small">{tl("This supplier has no open posted bills to adjust against.")}</p>}
      </div>
      <ReasonModal title={tl("Reverse adjustment")} action="Reverse" open={reversing !== null} onClose={() => setReversing(null)} busy={act.busy}
        note={tl("The bill and the advance re-open. The adjustment stays on record as reversed.")} onConfirm={reverse} />
    </div>
  );
}
