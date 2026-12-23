"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, MODE_LABEL, parseAmount, parseDecimal, qtyFmt, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PAYMENT_MODES, type Requisition, type SupplierInvoice } from "@/lib/types";
import {
  DEBIT_NOTE_REASON_LABEL, DEBIT_NOTE_REASONS, type ContraVoucher, type CustomerRefund, type Refundable, type SupplierDebitNote, type SupplierQuotation,
} from "@/lib/p9AccountingTypes";
import { Alert, Button, Field } from "./ui";
import { gstPreview } from "./PurchaseOrderForm";
import { AccountSelect, BranchSelect, defaultBranchId, purchaseAccounts, SupplierSelect, useSuppliers } from "./purchasing";
import { parseSerials, SerialInput, useWarehouses, WarehouseSelect } from "./inventory";
import { useT } from "@/lib/i18n";

const netRate = (taxable: number, qty: number) => Number((taxable / qty).toFixed(4));

/** Cash and bank ledgers (the only ledgers contra vouchers and refunds may use). */
export const cashBankAccounts = (c: ReturnType<typeof useCompany>) =>
  c.accounts.filter((a) => (a.subtype === "Bank" || a.subtype === "Cash") && !a.isGroup && a.isActive);

// ------------------------------------------------------------------ supplier debit note

/** Debit note / purchase return against one posted supplier invoice; one row per bill line. */
export function SupplierDebitNoteForm({ invoice, existing, onSaved }: { invoice: SupplierInvoice; existing?: SupplierDebitNote; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const [noteDate, setNoteDate] = useState(existing?.noteDate ?? (todayIso() < invoice.postingDate ? invoice.postingDate : todayIso()));
  const [reason, setReason] = useState<string>(existing?.reason ?? "PurchaseReturn");
  const [reasonText, setReasonText] = useState(existing?.reasonText ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [warehouseId, setWarehouseId] = useState(existing?.warehouseId ?? "");
  const { warehouses } = useWarehouses();
  const [rows, setRows] = useState<Record<string, { qty: string; rate: string; serials: string }>>(() => Object.fromEntries(invoice.lines.map((l) => {
    const e = existing?.lines.find((x) => x.supplierInvoiceLineId === l.id);
    return [l.id, e ? { qty: String(e.quantity), rate: String(e.rate), serials: (e.serialNos ?? []).join("\n") } : { qty: "", rate: String(netRate(l.taxableAmount, l.quantity)), serials: "" }];
  })));
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const parsed = invoice.lines.map((l) => {
    const r = rows[l.id];
    const q = r.qty.trim() ? parseDecimal(r.qty, 3) : 0;
    const rate = parseDecimal(r.rate, 4);
    const taxable = q && rate !== null ? lineAmount(q, rate) : 0;
    return { l, q, rate, taxable, tax: gstPreview(taxable, l.gstRate, invoice.isInterState) };
  });
  const taxable = sumPaise(parsed.map((p) => p.taxable));
  const tax = sumPaise(parsed.map((p) => p.tax));
  const isReturn = reason === "PurchaseReturn";
  const fromGrn = isReturn && parsed.some((p) => (p.q ?? 0) > 0 && p.l.goodsReceiptLineId);

  const save = () => {
    for (const p of parsed) {
      if (p.q === null) return act.setError(tl("Line {n}: invalid quantity.", { n: p.l.lineNo }));
      if ((p.q ?? 0) > 0 && p.rate === null) return act.setError(tl("Line {n}: invalid rate.", { n: p.l.lineNo }));
      if (isReturn && (p.q ?? 0) > p.l.quantity) return act.setError(tl("Line {n}: cannot return more than the {quantity} billed.", { n: p.l.lineNo, quantity: qtyFmt(p.l.quantity) }));
    }
    const lines = parsed.filter((p) => (p.q ?? 0) > 0).map((p) => {
      const serials = isReturn && p.l.goodsReceiptLineId ? parseSerials(rows[p.l.id].serials) : [];
      return { supplierInvoiceLineId: p.l.id, quantity: p.q, rate: p.rate, description: null, serialNos: serials.length ? serials : null };
    });
    if (lines.length === 0) return act.setError(tl("Enter a quantity on at least one line."));
    void act.run(async () => {
      const body = { supplierInvoiceId: invoice.id, noteDate, reason, reasonText: reasonText || null, notes: notes || null, lines, warehouseId: fromGrn && warehouseId ? warehouseId : null };
      const n = existing
        ? await api<SupplierDebitNote>(`${c.base}/supplier-debit-notes/${existing.id}`, { method: "PUT", body })
        : await api<SupplierDebitNote>(`${c.base}/supplier-debit-notes`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(n.id);
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <Field label="Note date"><input type="date" value={noteDate} min={invoice.postingDate} onChange={(e) => setNoteDate(e.target.value)} /></Field>
        <Field label="Reason"><select aria-label={tl("Reason")} value={reason} onChange={(e) => setReason(e.target.value)}>
          {DEBIT_NOTE_REASONS.map((r) => <option key={r} value={r}>{tl(DEBIT_NOTE_REASON_LABEL[r])}</option>)}</select></Field>
        {fromGrn && <WarehouseSelect value={warehouseId} onChange={setWarehouseId} warehouses={warehouses} branchId={invoice.branchId} label={tl("Return from warehouse (blank = receiving warehouse)")} allowAll />}
        <Field label="Reason details"><input value={reasonText} onChange={(e) => setReasonText(e.target.value)} maxLength={500} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">
          {tl("The note reduces what you owe the supplier and reverses the input GST claimed on these lines; any TDS deducted on the bill is reversed in proportion.")}
          {c.company.requirePurchaseApproval ? tl(" It needs approval by another user with purchase approval rights.") : tl(" It posts when submitted.")}
          {isReturn && tl(" Stock items received on a goods receipt leave the warehouse at the cost they came in at. For serial-tracked items, enter the serial numbers going back, one per unit in the stock unit.")}
        </p>
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th>{tl("Bill line")}</th><th className="num">{tl("Billed")}</th><th className="num">{tl("Rate billed")}</th><th className="num">{tl("GST %")}</th><th className="num" style={{ width: 120 }}>{tl("Quantity")}</th><th className="num" style={{ width: 130 }}>{tl("Rate")}</th><th className="num">{tl("Taxable")}</th>{fromGrn && <th>{tl("Serials (serial-tracked items)")}</th>}</tr></thead>
        <tbody>{parsed.map((p) => (
          <tr key={p.l.id}><td className="muted">{p.l.lineNo}</td><td>{p.l.description}{p.l.goodsReceiptLineId && <div className="muted small">{tl("Received on a goods receipt")}</div>}</td>
            <td className="num">{qtyFmt(p.l.quantity)}</td><td className="num">{money(netRate(p.l.taxableAmount, p.l.quantity))}</td><td className="num">{p.l.gstRate}</td>
            <td className="amount"><input aria-label={tl("Note quantity line {n}", { n: p.l.lineNo })} inputMode="decimal" value={rows[p.l.id].qty} aria-invalid={p.q === null}
              onChange={(e) => setRows({ ...rows, [p.l.id]: { ...rows[p.l.id], qty: e.target.value } })} /></td>
            <td className="amount"><input aria-label={tl("Note rate line {n}", { n: p.l.lineNo })} inputMode="decimal" value={rows[p.l.id].rate} aria-invalid={p.rate === null}
              onChange={(e) => setRows({ ...rows, [p.l.id]: { ...rows[p.l.id], rate: e.target.value } })} /></td>
            <td className="num">{p.taxable ? money(p.taxable) : ""}</td>
            {fromGrn && <td>{p.l.goodsReceiptLineId && (p.q ?? 0) > 0 && <SerialInput ariaLabel={tl("Return serials line {n}", { n: p.l.lineNo })} value={rows[p.l.id].serials}
              onChange={(v) => setRows({ ...rows, [p.l.id]: { ...rows[p.l.id], serials: v } })} needed={null} />}</td>}</tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={7}>{tl("Taxable value")}</td><td className="num">{money(taxable)}</td></tr>
          <tr><td colSpan={7}>{tl("GST ({kind}, estimate)", { kind: invoice.isInterState ? "IGST" : "CGST + SGST" })}</td><td className="num">{money(tax)}</td></tr>
          <tr><td colSpan={7}>{tl("Note total")}</td><td className="num"><strong>{money(sumPaise([taxable, tax]))}</strong></td></tr>
        </tfoot>
      </table></div>
        <div className="card-body muted small">{tl("For a price adjustment, enter the quantity affected and the per-unit reduction as the rate.")}</div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button></div>
    </div>
  );
}

// ------------------------------------------------------------------ contra voucher

export function ContraVoucherForm({ existing, onSaved }: { existing?: ContraVoucher; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const ledgers = cashBankAccounts(c);
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [voucherDate, setVoucherDate] = useState(existing?.voucherDate ?? todayIso());
  const [from, setFrom] = useState(existing?.fromAccountId ?? ledgers.find((a) => a.subtype === "Cash")?.id ?? "");
  const [to, setTo] = useState(existing?.toAccountId ?? ledgers.find((a) => a.subtype === "Bank")?.id ?? "");
  const [amount, setAmount] = useState(existing ? String(existing.amount) : "");
  const [reference, setReference] = useState(existing?.reference ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const fromAcc = ledgers.find((a) => a.id === from);
  const toAcc = ledgers.find((a) => a.id === to);
  const kind = fromAcc && toAcc ? (fromAcc.subtype === "Cash" ? (toAcc.subtype === "Cash" ? "Cash transfer" : "Cash deposit") : toAcc.subtype === "Cash" ? "Cash withdrawal" : "Bank transfer") : "";
  const save = () => {
    const amt = parseAmount(amount);
    if (!from || !to) return act.setError(tl("Choose both ledgers."));
    if (from === to) return act.setError(tl("Choose two different ledgers."));
    if (amt === null || amt <= 0) return act.setError(tl("Enter a positive amount."));
    void act.run(async () => {
      const body = { branchId, voucherDate, fromAccountId: from, toAccountId: to, amount: amt, reference: reference || null, notes: notes || null };
      const v = existing
        ? await api<ContraVoucher>(`${c.base}/contra-vouchers/${existing.id}`, { method: "PUT", body })
        : await api<ContraVoucher>(`${c.base}/contra-vouchers`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(v.id);
    });
  };
  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <Field label="Date"><input type="date" value={voucherDate} onChange={(e) => setVoucherDate(e.target.value)} /></Field>
        <AccountSelect label={tl("From (money leaves)")} ariaLabel={tl("From ledger")} value={from} onChange={setFrom} accounts={ledgers} />
        <AccountSelect label={tl("To (money arrives)")} ariaLabel={tl("To ledger")} value={to} onChange={setTo} accounts={ledgers} />
        <Field label="Amount"><input aria-label={tl("Amount")} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} /></Field>
        <Field label="Reference" hint="Deposit slip, cheque or transfer reference"><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={100} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">{kind && <><strong>{tl(kind)}.</strong> </>}{tl("Only cash and bank ledgers can be used.")}
          {c.company.requirePaymentApproval ? tl(" Needs approval by another user with payment approval rights.") : tl(" Posts when submitted.")}</p>
      </div></div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button></div>
    </div>
  );
}

// ------------------------------------------------------------------ customer refund

export function CustomerRefundForm({ customerId, existing, onSaved }: { customerId: string; existing?: CustomerRefund; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const ledgers = cashBankAccounts(c);
  const { data: refundable, error } = useApi<Refundable>(`${c.base}/customer-refunds/refundable/${customerId}`);
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [refundDate, setRefundDate] = useState(existing?.refundDate ?? todayIso());
  const [sourceId, setSourceId] = useState(existing?.customerReceiptId ?? existing?.customerNoteId ?? "");
  const [paidFrom, setPaidFrom] = useState(existing?.paidFromAccountId ?? ledgers.find((a) => a.subtype === "Bank")?.id ?? "");
  const [amount, setAmount] = useState(existing ? String(existing.amount) : "");
  const [mode, setMode] = useState(existing?.mode ?? "BankTransfer");
  const [reference, setReference] = useState(existing?.reference ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const sources = refundable?.sources ?? [];
  const source = sources.find((s) => s.id === sourceId);
  const save = () => {
    const amt = parseAmount(amount);
    if (!sourceId) return act.setError(tl("Choose the receipt or credit note being refunded."));
    if (amt === null || amt <= 0) return act.setError(tl("Enter a positive amount."));
    if (!paidFrom) return act.setError(tl("Choose the bank or cash ledger the refund is paid from."));
    const src = source ?? (existing ? { source: existing.source } : null);
    if (!src) return act.setError(tl("That source has nothing left to refund."));
    void act.run(async () => {
      const body = {
        branchId, customerId, refundDate, source: src.source, customerReceiptId: src.source === "Receipt" ? sourceId : null, customerNoteId: src.source === "CreditNote" ? sourceId : null,
        paidFromAccountId: paidFrom, amount: amt, mode, reference: reference || null, notes: notes || null,
      };
      const r = existing
        ? await api<CustomerRefund>(`${c.base}/customer-refunds/${existing.id}`, { method: "PUT", body })
        : await api<CustomerRefund>(`${c.base}/customer-refunds`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(r.id);
    });
  };
  return (
    <div className="stack">
      <Alert>{act.error ?? error}</Alert>
      {refundable && <div className="card"><div className="card-body">
        <dl className="meta-list">
          <dt>{tl("Credit balance")}</dt><dd>{money(refundable.creditBalance)}</dd>
          <dt>{tl("Refunds awaiting approval")}</dt><dd>{money(refundable.pendingRefunds)}</dd>
          <dt>{tl("Can be refunded")}</dt><dd><strong>{money(refundable.refundable)}</strong></dd>
        </dl>
        {sources.length === 0 && !existing && <Alert kind="info">{tl("This customer has no unapplied receipt or credit note to refund.")}</Alert>}
      </div></div>}
      <div className="card"><div className="card-body"><div className="form-grid">
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <Field label="Refund date"><input type="date" value={refundDate} onChange={(e) => setRefundDate(e.target.value)} /></Field>
        <Field label="Refund of">
          <select aria-label={tl("Refund of")} value={sourceId} onChange={(e) => { setSourceId(e.target.value); const s = sources.find((x) => x.id === e.target.value); if (s && !amount) setAmount(String(Math.min(s.available, refundable?.refundable ?? s.available))); }}>
            <option value="">{tl("Select…")}</option>
            {existing && !source && <option value={sourceId}>{existing.sourceNumber}</option>}
            {sources.map((s) => <option key={s.id} value={s.id}>{s.source === "Receipt" ? tl("Receipt") : tl("Credit note")} {s.number} · {s.date} · {money(s.available)}{" "}{tl("available")}</option>)}
          </select>
        </Field>
        <AccountSelect label={tl("Paid from")} ariaLabel={tl("Paid from")} value={paidFrom} onChange={setPaidFrom} accounts={ledgers} />
        <Field label="Amount"><input aria-label={tl("Amount")} inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} /></Field>
        <Field label="Mode"><select value={mode} onChange={(e) => setMode(e.target.value)}>{PAYMENT_MODES.map((m) => <option key={m} value={m}>{tl(MODE_LABEL[m])}</option>)}</select></Field>
        <Field label="Reference"><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={100} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">{tl("A refund cannot exceed what is left of the receipt or credit note, nor the customer's credit balance.")}
          {c.company.requirePaymentApproval ? tl(" It needs approval by another user with payment approval rights.") : tl(" It posts when submitted.")}</p>
      </div></div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button></div>
    </div>
  );
}

// ------------------------------------------------------------------ supplier quotation

export function SupplierQuotationForm({ requisition, existing, onSaved }: { requisition: Requisition; existing?: SupplierQuotation; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const { suppliers } = useSuppliers();
  const accounts = purchaseAccounts(c.accounts);
  const [supplierId, setSupplierId] = useState(existing?.supplierId ?? "");
  const [quotationDate, setQuotationDate] = useState(existing?.quotationDate ?? todayIso());
  const [validUntil, setValidUntil] = useState(existing?.validUntil ?? "");
  const [reference, setReference] = useState(existing?.supplierReference ?? "");
  const [terms, setTerms] = useState(existing?.terms ?? "");
  const [rows, setRows] = useState<Record<string, { on: boolean; qty: string; rate: string; gst: string; days: string; account: string }>>(() => Object.fromEntries(requisition.lines.map((l) => {
    const e = existing?.lines.find((x) => x.requisitionLineId === l.id);
    return [l.id, e ? { on: true, qty: String(e.quantity), rate: String(e.rate), gst: String(e.gstRate), days: String(e.deliveryDays), account: e.accountId ?? "" }
      : { on: !existing, qty: String(l.quantity), rate: "", gst: "18", days: "7", account: l.accountId ?? "" }];
  })));
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const set = (id: string, patch: Partial<(typeof rows)[string]>) => setRows({ ...rows, [id]: { ...rows[id], ...patch } });
  const parsed = requisition.lines.map((l) => {
    const r = rows[l.id];
    const q = parseDecimal(r.qty, 3), rate = parseDecimal(r.rate, 4), gst = parseDecimal(r.gst, 2), days = /^\d+$/.test(r.days.trim()) ? Number(r.days) : null;
    const taxable = r.on && q && rate !== null ? lineAmount(q, rate) : 0;
    return { l, r, q, rate, gst, days, taxable, tax: gst !== null ? gstPreview(taxable, gst, false) : 0 };
  });
  const save = () => {
    if (!supplierId) return act.setError(tl("Choose the supplier."));
    if (!validUntil) return act.setError(tl("Enter the date the quotation is valid until."));
    const chosen = parsed.filter((p) => p.r.on);
    if (chosen.length === 0) return act.setError(tl("Quote at least one line."));
    for (const p of chosen) {
      if (p.q === null || p.q <= 0) return act.setError(tl("Line {n}: invalid quantity.", { n: p.l.lineNo }));
      if (p.q > p.l.quantity) return act.setError(tl("Line {n}: more than the {quantity} requisitioned.", { n: p.l.lineNo, quantity: qtyFmt(p.l.quantity) }));
      if (p.rate === null) return act.setError(tl("Line {n}: invalid rate.", { n: p.l.lineNo }));
      if (p.gst === null) return act.setError(tl("Line {n}: invalid GST rate.", { n: p.l.lineNo }));
      if (p.days === null) return act.setError(tl("Line {n}: delivery days must be a whole number.", { n: p.l.lineNo }));
    }
    void act.run(async () => {
      const body = {
        requisitionId: requisition.id, supplierId, quotationDate, validUntil, supplierReference: reference || null, terms: terms || null, notes: null,
        lines: chosen.map((p) => ({ requisitionLineId: p.l.id, itemId: null, accountId: p.r.account || null, description: null, quantity: p.q, uom: p.l.uom, rate: p.rate, gstRate: p.gst, deliveryDays: p.days })),
      };
      const q = existing
        ? await api<SupplierQuotation>(`${c.base}/supplier-quotations/${existing.id}`, { method: "PUT", body })
        : await api<SupplierQuotation>(`${c.base}/supplier-quotations`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(q.id);
    });
  };
  const taxable = sumPaise(parsed.map((p) => p.taxable));
  const tax = sumPaise(parsed.map((p) => p.tax));
  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} disabled={!!existing} />
        <Field label="Quotation date"><input type="date" value={quotationDate} onChange={(e) => setQuotationDate(e.target.value)} /></Field>
        <Field label="Valid until"><input aria-label={tl("Valid until")} type="date" value={validUntil} min={quotationDate} onChange={(e) => setValidUntil(e.target.value)} /></Field>
        <Field label="Supplier's reference"><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={100} /></Field>
        <Field label="Terms" wide><textarea value={terms} onChange={(e) => setTerms(e.target.value)} maxLength={2000} /></Field>
      </div>
        <p className="muted small">{tl("GST shown is an intra-state estimate; the supplier's state decides CGST/SGST or IGST when saved.")}</p>
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th></th><th>#</th><th>{tl("Requisition line")}</th><th>{tl("Ledger")}</th><th className="num" style={{ width: 100 }}>{tl("Qty")}</th><th className="num" style={{ width: 120 }}>{tl("Rate")}</th><th className="num" style={{ width: 80 }}>{tl("GST %")}</th><th className="num" style={{ width: 90 }}>{tl("Delivery days")}</th><th className="num">{tl("Taxable")}</th></tr></thead>
        <tbody>{parsed.map((p) => (
          <tr key={p.l.id}>
            <td><input type="checkbox" aria-label={tl("Quote line {n}", { n: p.l.lineNo })} checked={p.r.on} onChange={(e) => set(p.l.id, { on: e.target.checked })} /></td>
            <td className="muted">{p.l.lineNo}</td><td>{p.l.description}<div className="muted small">{qtyFmt(p.l.quantity)} {p.l.uom}{" "}{tl("· est.")}{" "}{money(p.l.estimatedRate)}</div></td>
            <td><AccountSelect ariaLabel={tl("Ledger line {n}", { n: p.l.lineNo })} value={p.r.account} onChange={(v) => set(p.l.id, { account: v })} accounts={accounts} /></td>
            <td className="amount"><input aria-label={tl("Quoted quantity line {n}", { n: p.l.lineNo })} inputMode="decimal" value={p.r.qty} onChange={(e) => set(p.l.id, { qty: e.target.value })} /></td>
            <td className="amount"><input aria-label={tl("Quoted rate line {n}", { n: p.l.lineNo })} inputMode="decimal" value={p.r.rate} onChange={(e) => set(p.l.id, { rate: e.target.value })} /></td>
            <td className="amount"><input aria-label={tl("GST rate line {n}", { n: p.l.lineNo })} inputMode="decimal" value={p.r.gst} onChange={(e) => set(p.l.id, { gst: e.target.value })} /></td>
            <td className="amount"><input aria-label={tl("Delivery days line {n}", { n: p.l.lineNo })} inputMode="numeric" value={p.r.days} onChange={(e) => set(p.l.id, { days: e.target.value })} /></td>
            <td className="num">{p.taxable ? money(p.taxable) : ""}</td>
          </tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={8}>{tl("Taxable value")}</td><td className="num">{money(taxable)}</td></tr>
          <tr><td colSpan={8}>{tl("GST (estimate)")}</td><td className="num">{money(tax)}</td></tr>
          <tr><td colSpan={8}>{tl("Total")}</td><td className="num"><strong>{money(sumPaise([taxable, tax]))}</strong></td></tr>
        </tfoot>
      </table></div></div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save quotation")}</Button></div>
    </div>
  );
}
