"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, MODE_LABEL, money, parseAmount, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PAYMENT_MODES, type CustomerReceipt, type Paged, type SalesInvoice } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { BranchSelect, defaultBranchId } from "@/components/purchasing";
import { CustomerSelect, useCustomers } from "@/components/sales";
import { useT } from "@/lib/i18n";

function NewReceipt() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const { customers } = useCustomers();
  const [customerId, setCustomerId] = useState(sp.get("customer") ?? "");
  const [branchId, setBranchId] = useState(defaultBranchId(c.branches));
  const [receiptDate, setDate] = useState(todayIso());
  const banks = c.accounts.filter((a) => (a.subtype === "Bank" || a.subtype === "Cash") && !a.isGroup && a.isActive);
  const [depositTo, setDepositTo] = useState(banks.find((a) => a.subtype === "Bank")?.id ?? banks[0]?.id ?? "");
  const [mode, setMode] = useState<string>("BankTransfer");
  const [reference, setReference] = useState("");
  const [notes, setNotes] = useState("");
  const [amount, setAmount] = useState("");
  const [tdsAmount, setTdsAmount] = useState("");
  const [tdsSection, setTdsSection] = useState("");
  const preselect = sp.get("invoice");
  const [alloc, setAlloc] = useState<Record<string, string>>({});
  const { data: invoices, loading } = useApi<Paged<SalesInvoice>>(customerId ? `${c.base}/sales-invoices${qs({ customerId, openOnly: true, pageSize: 200 })}` : null);
  const act = useAction();
  const key = useRef(newIdempotencyKey());

  const open = (invoices?.items ?? []).filter((i) => i.status === "Posted" && i.outstanding > 0);
  const allocOf = (inv: SalesInvoice) => alloc[inv.id] ?? (inv.id === preselect ? String(inv.outstanding) : "");
  const allocParsed = open.map((i) => ({ i, v: parseAmount(allocOf(i)) }));
  const allocated = sumPaise(allocParsed.map((x) => x.v ?? 0));
  const tdsAmt = parseAmount(tdsAmount);
  const amt = amount === "" ? sumPaise([allocated, -(tdsAmt ?? 0)]) : parseAmount(amount);

  const save = (post: boolean) => {
    if (!customerId) return act.setError(tl("Choose a customer."));
    if (!depositTo) return act.setError(tl("Choose the bank or cash account."));
    if (!amt || amt <= 0) return act.setError(tl("Enter a positive amount (max 2 decimals)."));
    if (tdsAmt === null) return act.setError(tl("TDS deducted must be an amount with at most 2 decimals."));
    if (tdsAmt > 0 && !tdsSection.trim()) return act.setError(tl("Enter the section the customer deducted TDS under."));
    for (const { i, v } of allocParsed) {
      if (v === null) return act.setError(tl("{number}: invalid allocation.", { number: i.number }));
      if (v > i.outstanding) return act.setError(tl("{number}: allocation exceeds the outstanding {outstanding}.", { number: i.number, outstanding: money(i.outstanding) }));
    }
    if (allocated > sumPaise([amt, tdsAmt])) return act.setError(tl("Allocations exceed the amount received plus TDS deducted."));
    const body = { branchId, customerId, receiptDate, depositAccountId: depositTo, amount: amt, mode, reference: reference || null, notes: notes || null,
      tdsAmount: tdsAmt, tdsSection: tdsAmt > 0 ? tdsSection.trim() : null,
      allocations: allocParsed.filter((x) => (x.v ?? 0) > 0).map((x) => ({ salesInvoiceId: x.i.id, amount: x.v })) };
    void act.run(async () => {
      let r = await api<CustomerReceipt>(`${c.base}/customer-receipts`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      if (post) r = await api<CustomerReceipt>(`${c.base}/customer-receipts/${r.id}/post`, { method: "POST", body: {} });
      router.replace(`${c.path}/customer-receipts/${r.id}`);
    });
  };

  return (
    <>
      <PageHeader title="Record customer receipt" subtitle="Apply money received to posted invoices; any unapplied amount stays on the customer's account as an advance." />
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <CustomerSelect value={customerId} onChange={(v) => { setCustomerId(v); setAlloc({}); }} customers={customers} />
        <BranchSelect value={branchId} onChange={setBranchId} />
        <Field label="Receipt date"><input type="date" value={receiptDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Deposited to">
          <select value={depositTo} onChange={(e) => setDepositTo(e.target.value)}>{banks.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        </Field>
        <Field label="Mode"><select value={mode} onChange={(e) => setMode(e.target.value)}>{PAYMENT_MODES.map((m) => <option key={m} value={m}>{tl(MODE_LABEL[m])}</option>)}</select></Field>
        <Field label="Reference" hint="UTR, cheque number…"><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={100} /></Field>
        <Field label="Amount received" hint="Leave blank to receive the allocated total less TDS."><input inputMode="decimal" value={amount} placeholder={allocated ? money(allocated) : ""} aria-invalid={amount !== "" && parseAmount(amount) === null} onChange={(e) => setAmount(e.target.value)} /></Field>
        <Field label="TDS deducted by customer" hint="Settles the invoice along with the cash; booked to TDS receivable."><input inputMode="decimal" value={tdsAmount} aria-invalid={parseAmount(tdsAmount) === null} onChange={(e) => setTdsAmount(e.target.value)} /></Field>
        {(tdsAmt ?? 0) > 0 && <Field label="TDS section" hint="As shown on the customer's certificate."><input value={tdsSection} onChange={(e) => setTdsSection(e.target.value.toUpperCase())} maxLength={20} /></Field>}
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div></div></div>
      {customerId && <div className="card">
        <div className="card-head"><h2>{tl("Apply to open invoices")}</h2></div>
        {loading ? <Loading /> : open.length === 0 ? <div className="card-body muted">{tl("No unpaid posted invoices for this customer.")}</div> : (
          <div className="table-wrap"><table className="lines-table">
            <thead><tr><th>{tl("Invoice")}</th><th>{tl("Date")}</th><th>{tl("Due")}</th><th className="num">{tl("Total")}</th><th className="num">{tl("Outstanding")}</th><th className="num" style={{ width: 160 }}>{tl("Apply")}</th></tr></thead>
            <tbody>{allocParsed.map(({ i, v }) => (
              <tr key={i.id}>
                <td className="mono">{i.number}</td><td>{date(i.invoiceDate)}</td><td>{date(i.dueDate)}</td>
                <td className="num">{money(i.totalAmount)}</td><td className="num">{money(i.outstanding)}</td>
                <td className="amount"><div className="row gap-sm">
                  <input aria-label={tl("Apply to {number}", { number: i.number })} inputMode="decimal" value={allocOf(i)} aria-invalid={v === null || (v ?? 0) > i.outstanding} onChange={(e) => setAlloc({ ...alloc, [i.id]: e.target.value })} />
                  <button className="icon-btn" title={tl("Apply in full")} aria-label={tl("Apply {number} in full", { number: i.number })} onClick={() => setAlloc({ ...alloc, [i.id]: String(i.outstanding) })}>⤓</button>
                </div></td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={5}>{tl("Applied")}</td><td className="num">{money(allocated)}</td></tr></tfoot>
          </table></div>
        )}
      </div>}
      <div className="row gap-sm">
        <Button variant="primary" busy={act.busy} onClick={() => save(true)}>{tl("Save & post")}</Button>
        <Button busy={act.busy} onClick={() => save(false)}>{tl("Save draft")}</Button>
        {amt !== null && amt > allocated && <span className="muted small">{money(sumPaise([amt, -allocated]))}{" "}{tl("will be held as an advance.")}</span>}
      </div>
    </>
  );
}

export default function NewCustomerReceipt() { return <Suspense fallback={<Loading />}><NewReceipt /></Suspense>; }
