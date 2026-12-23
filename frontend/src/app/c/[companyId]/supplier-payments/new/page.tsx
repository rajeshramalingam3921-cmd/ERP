"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money, parseAmount, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PAYMENT_MODES, type Paged, type SupplierInvoice, type SupplierPayment } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId, SupplierSelect, useSuppliers } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

function NewPayment() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const { suppliers } = useSuppliers();
  const [supplierId, setSupplierId] = useState(sp.get("supplier") ?? "");
  const [branchId, setBranchId] = useState(defaultBranchId(c.branches));
  const [paymentDate, setDate] = useState(todayIso());
  const banks = c.accounts.filter((a) => (a.subtype === "Bank" || a.subtype === "Cash") && !a.isGroup && a.isActive);
  const [paidFrom, setPaidFrom] = useState(banks.find((a) => a.subtype === "Bank")?.id ?? banks[0]?.id ?? "");
  const [mode, setMode] = useState<string>("BankTransfer");
  const [reference, setReference] = useState("");
  const [notes, setNotes] = useState("");
  const [amount, setAmount] = useState("");
  const preselect = sp.get("invoice");
  const [alloc, setAlloc] = useState<Record<string, string>>({});
  const { data: invoices, loading } = useApi<Paged<SupplierInvoice>>(supplierId ? `${c.base}/supplier-invoices${qs({ supplierId, openOnly: true, pageSize: 200 })}` : null);
  const act = useAction();
  const key = useRef(newIdempotencyKey());

  const open = invoices?.items ?? [];
  const allocOf = (inv: SupplierInvoice) => alloc[inv.id] ?? (inv.id === preselect ? String(inv.outstanding) : "");
  const allocParsed = open.map((i) => ({ i, v: parseAmount(allocOf(i)) }));
  const allocated = sumPaise(allocParsed.map((x) => x.v ?? 0));
  const amt = amount === "" ? allocated : parseAmount(amount);

  const save = (submit: boolean) => {
    if (!supplierId) return act.setError(tl("Choose a supplier."));
    if (!paidFrom) return act.setError(tl("Choose the bank or cash account."));
    if (!amt || amt <= 0) return act.setError(tl("Enter a positive amount (max 2 decimals)."));
    for (const { i, v } of allocParsed) {
      if (v === null) return act.setError(tl("{number}: invalid allocation.", { number: i.number }));
      if (v > i.outstanding) return act.setError(tl("{number}: allocation exceeds the outstanding {outstanding}.", { number: i.number, outstanding: money(i.outstanding) }));
    }
    if (allocated > amt) return act.setError(tl("Allocations exceed the payment amount."));
    const body = { branchId, supplierId, paymentDate, paidFromAccountId: paidFrom, amount: amt, mode, reference: reference || null, notes: notes || null,
      allocations: allocParsed.filter((x) => (x.v ?? 0) > 0).map((x) => ({ supplierInvoiceId: x.i.id, amount: x.v })) };
    void act.run(async () => {
      let p = await api<SupplierPayment>(`${c.base}/supplier-payments`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      if (submit) p = await api<SupplierPayment>(`${c.base}/supplier-payments/${p.id}/submit`, { method: "POST", body: {} });
      router.replace(`${c.path}/supplier-payments/${p.id}`);
    });
  };

  return (
    <>
      <PageHeader title="Pay supplier" subtitle="Settle posted invoices; any unallocated amount stays on the supplier's account as an advance." />
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <SupplierSelect value={supplierId} onChange={(v) => { setSupplierId(v); setAlloc({}); }} suppliers={suppliers} />
        <BranchSelect value={branchId} onChange={setBranchId} />
        <Field label="Payment date"><input type="date" value={paymentDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Paid from">
          <select value={paidFrom} onChange={(e) => setPaidFrom(e.target.value)}>{banks.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        </Field>
        <Field label="Mode"><select value={mode} onChange={(e) => setMode(e.target.value)}>{PAYMENT_MODES.map((m) => <option key={m} value={m}>{tl(MODE_LABEL[m])}</option>)}</select></Field>
        <Field label="Reference" hint="UTR, cheque number…"><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={100} /></Field>
        <Field label="Amount" hint="Leave blank to pay exactly the allocated total."><input inputMode="decimal" value={amount} placeholder={allocated ? money(allocated) : ""} aria-invalid={amount !== "" && parseAmount(amount) === null} onChange={(e) => setAmount(e.target.value)} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div></div></div>
      {supplierId && <div className="card">
        <div className="card-head"><h2>{tl("Allocate to open invoices")}</h2></div>
        {loading ? <Loading /> : open.length === 0 ? <div className="card-body muted">{tl("No unpaid posted invoices for this supplier.")}</div> : (
          <div className="table-wrap"><table className="lines-table">
            <thead><tr><th>{tl("Invoice")}</th><th>{tl("Bill no.")}</th><th>{tl("Due")}</th><th className="num">{tl("Total")}</th><th className="num">{tl("Outstanding")}</th><th className="num" style={{ width: 160 }}>{tl("Pay now")}</th></tr></thead>
            <tbody>{allocParsed.map(({ i, v }) => (
              <tr key={i.id}>
                <td className="mono">{i.number}</td><td className="mono">{i.supplierInvoiceNumber}</td><td>{date(i.dueDate)}</td>
                <td className="num">{money(i.totalAmount)}</td><td className="num">{money(i.outstanding)}</td>
                <td className="amount"><div className="row gap-sm">
                  <input aria-label={tl("Allocate to {number}", { number: i.number })} inputMode="decimal" value={allocOf(i)} aria-invalid={v === null || (v ?? 0) > i.outstanding} onChange={(e) => setAlloc({ ...alloc, [i.id]: e.target.value })} />
                  <button className="icon-btn" title={tl("Pay in full")} aria-label={tl("Pay {number} in full", { number: i.number })} onClick={() => setAlloc({ ...alloc, [i.id]: String(i.outstanding) })}>⤓</button>
                </div></td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={5}>{tl("Allocated")}</td><td className="num">{money(allocated)}</td></tr></tfoot>
          </table></div>
        )}
      </div>}
      <div className="row gap-sm">
        <Button variant="primary" busy={act.busy} onClick={() => save(true)}>{c.company.requirePaymentApproval ? tl("Save & submit for approval") : tl("Save & post")}</Button>
        <Button busy={act.busy} onClick={() => save(false)}>{tl("Save draft")}</Button>
        {amt !== null && amt > allocated && <span className="muted small">{money(sumPaise([amt, -allocated]))}{" "}{tl("will be recorded as an advance.")}</span>}
      </div>
    </>
  );
}

export default function NewSupplierPayment() { return <Suspense fallback={<Loading />}><NewPayment /></Suspense>; }
