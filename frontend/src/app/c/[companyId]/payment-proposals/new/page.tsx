"use client";
import { useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PAYMENT_MODES, type DueBill, type PaymentProposal } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

export default function NewProposal() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [branchId, setBranchId] = useState(defaultBranchId(c.branches));
  const [cutoff, setCutoff] = useState(todayIso());
  const [paymentDate, setPaymentDate] = useState(todayIso());
  const banks = c.accounts.filter((a) => (a.subtype === "Bank" || a.subtype === "Cash") && !a.isGroup && a.isActive);
  const [paidFrom, setPaidFrom] = useState(banks.find((a) => a.subtype === "Bank")?.id ?? banks[0]?.id ?? "");
  const [mode, setMode] = useState<string>("BankTransfer");
  const [notes, setNotes] = useState("");
  const { data: due, error, loading } = useApi<DueBill[]>(branchId && cutoff ? `${c.base}/payment-proposals/due-bills${qs({ dueOnOrBefore: cutoff, branchId })}` : null);
  const [pick, setPick] = useState<Record<string, string>>({});
  // By default every bill not already on another proposal is picked in full.
  useEffect(() => { setPick(Object.fromEntries((due ?? []).filter((d) => !d.inProposal).map((d) => [d.supplierInvoiceId, d.outstanding.toFixed(2)]))); }, [due]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const lines = Object.entries(pick).map(([id, v]) => ({ supplierInvoiceId: id, amount: parseAmount(v) }));
  const bad = lines.some((l) => l.amount === null || l.amount <= 0);
  const total = lines.reduce((s, l) => s + (l.amount ?? 0), 0);
  const submit = () => act.run(async () => {
    const body = { branchId, proposalDate: todayIso(), paymentDate, dueOnOrBefore: cutoff, paidFromAccountId: paidFrom, mode, notes: notes || null, lines };
    const p = await api<PaymentProposal>(`${c.base}/payment-proposals`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
    router.push(`${c.path}/payment-proposals/${p.id}`);
  });
  return (
    <>
      <PageHeader title="New payment proposal" subtitle="Bills due by the cut-off date; untick a bill or lower its amount to pay part of it." />
      <Alert>{act.error ?? error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <BranchSelect value={branchId} onChange={setBranchId} />
        <Field label="Bills due on or before"><input type="date" value={cutoff} onChange={(e) => setCutoff(e.target.value)} /></Field>
        <Field label="Payment date"><input type="date" value={paymentDate} onChange={(e) => setPaymentDate(e.target.value)} /></Field>
        <Field label="Paid from">
          <select value={paidFrom} onChange={(e) => setPaidFrom(e.target.value)}>{banks.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        </Field>
        <Field label="Mode"><select value={mode} onChange={(e) => setMode(e.target.value)}>{PAYMENT_MODES.map((m) => <option key={m} value={m}>{tl(MODE_LABEL[m])}</option>)}</select></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div></div></div>
      <div className="card">
        <div className="card-head"><h2>{tl("Due bills")}</h2></div>
        {loading && !due ? <Loading /> : !due || due.length === 0 ? <Empty title="Nothing open is due by this date." /> : (
          <div className="table-wrap"><table className="lines-table" data-testid="due-bills">
            <thead><tr><th></th><th>{tl("Supplier")}</th><th>{tl("Invoice")}</th><th>{tl("Bill no.")}</th><th>{tl("Due")}</th><th className="num">{tl("Overdue days")}</th><th className="num">{tl("Outstanding")}</th><th className="num">{tl("Pay now")}</th></tr></thead>
            <tbody>{due.map((d) => {
              const on = d.supplierInvoiceId in pick;
              return (
                <tr key={d.supplierInvoiceId}>
                  <td><input type="checkbox" aria-label={tl("Pay {supplierInvoiceNumber}", { supplierInvoiceNumber: d.supplierInvoiceNumber })} checked={on} disabled={!!d.inProposal}
                    onChange={(e) => setPick((p) => { const n = { ...p }; if (e.target.checked) n[d.supplierInvoiceId] = d.outstanding.toFixed(2); else delete n[d.supplierInvoiceId]; return n; })} /></td>
                  <td>{d.supplierName}</td><td className="mono">{d.number}</td><td className="mono">{d.supplierInvoiceNumber}</td><td>{date(d.dueDate)}</td>
                  <td className="num">{d.daysOverdue || ""}</td><td className="num">{money(d.outstanding)}</td>
                  <td className="num">{d.inProposal ? <span className="muted small">{tl("On {number}", { number: d.inProposal })}</span> : on &&
                    <input inputMode="decimal" aria-label={tl("Amount for {supplierInvoiceNumber}", { supplierInvoiceNumber: d.supplierInvoiceNumber })} style={{ width: 120 }} value={pick[d.supplierInvoiceId]}
                      aria-invalid={parseAmount(pick[d.supplierInvoiceId]) === null} onChange={(e) => setPick((p) => ({ ...p, [d.supplierInvoiceId]: e.target.value }))} />}</td>
                </tr>
              );
            })}</tbody>
            <tfoot><tr><td colSpan={7}>{lines.length}{" "}{tl("bill(s) to pay")}</td><td className="num" data-testid="proposal-total">{money(total)}</td></tr></tfoot>
          </table></div>
        )}
      </div>
      <div className="row gap-sm">
        <Button variant="primary" busy={act.busy} disabled={lines.length === 0 || bad || !paidFrom} onClick={() => void submit()}>{tl("Create proposal")}</Button>
        <Button variant="ghost" onClick={() => router.back()}>{tl("Cancel")}</Button>
      </div>
    </>
  );
}
