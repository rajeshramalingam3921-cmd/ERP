"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, NOTE_REASON_LABEL, parseDecimal, qtyFmt, sumPaise, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import { NOTE_REASONS, type CustomerNote, type SalesInvoice } from "@/lib/types";
import { Alert, Button, Field } from "./ui";
import { gstPreview } from "./PurchaseOrderForm";
import { defaultWarehouseId, parseSerials, SerialInput, useItems, useWarehouses, WarehouseSelect } from "./inventory";
import { useT } from "@/lib/i18n";

/** Net (after-discount) unit rate of an invoice line, to 4 decimals. */
const netRate = (taxable: number, qty: number) => Number((taxable / qty).toFixed(4));

/** Credit or debit note against one posted invoice; amounts are per invoice line, GST at the line's rate. */
export function CustomerNoteForm({ invoice, existing, onSaved }: { invoice: SalesInvoice; existing?: CustomerNote; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const [kind, setKind] = useState<"CreditNote" | "DebitNote">(existing?.kind ?? "CreditNote");
  const [noteDate, setNoteDate] = useState(existing?.noteDate ?? todayIso());
  const [reason, setReason] = useState<string>(existing?.reason ?? "SalesReturn");
  const [reasonText, setReasonText] = useState(existing?.reasonText ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [rows, setRows] = useState<Record<string, { qty: string; rate: string }>>(() => Object.fromEntries(invoice.lines.map((l) => {
    const e = existing?.lines.find((x) => x.salesInvoiceLineId === l.id);
    return [l.id, e ? { qty: String(e.quantity), rate: String(e.rate) } : { qty: "", rate: String(netRate(l.taxableAmount, l.quantity)) }];
  })));
  const [warehouseId, setWarehouseId] = useState(existing?.warehouseId ?? "");
  const [serials, setSerials] = useState<Record<string, string>>(() => Object.fromEntries((existing?.lines ?? []).map((l) => [l.salesInvoiceLineId, (l.serialNos ?? []).join("\n")])));
  const { items } = useItems(true);
  const { warehouses } = useWarehouses();
  const wh = warehouseId || defaultWarehouseId(warehouses, invoice.branchId);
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
  const isReturn = kind === "CreditNote" && reason === "SalesReturn";
  const returnsStock = isReturn && parsed.some((p) => (p.q ?? 0) > 0 && items.find((i) => i.id === p.l.itemId)?.type === "Stock");
  const serialReturn = isReturn && invoice.lines.some((l) => items.find((i) => i.id === l.itemId)?.trackSerial);
  const reasons = NOTE_REASONS.filter((r) => kind === "CreditNote" || r !== "SalesReturn");

  const save = () => {
    if (kind === "DebitNote" && reason === "SalesReturn") return act.setError(tl("A debit note cannot be a sales return."));
    for (const p of parsed) {
      if (p.q === null) return act.setError(tl("Line {n}: invalid quantity.", { n: p.l.lineNo }));
      if ((p.q ?? 0) > 0 && p.rate === null) return act.setError(tl("Line {n}: invalid rate.", { n: p.l.lineNo }));
      if (kind === "CreditNote" && reason === "SalesReturn" && (p.q ?? 0) > p.l.quantity) return act.setError(tl("Line {n}: cannot return more than the {quantity} billed.", { n: p.l.lineNo, quantity: qtyFmt(p.l.quantity) }));
    }
    const serialOf = (p: (typeof parsed)[number]) => isReturn && items.find((i) => i.id === p.l.itemId)?.trackSerial;
    for (const p of parsed) {
      const units = (p.q ?? 0) * (p.l.unitFactor ?? 1);
      if ((p.q ?? 0) > 0 && serialOf(p) && parseSerials(serials[p.l.id] ?? "").length !== units)
        return act.setError(tl("Line {n}: enter the serial of each unit returned ({units} needed).", { n: p.l.lineNo, units: qtyFmt(units) }));
    }
    const lines = parsed.filter((p) => (p.q ?? 0) > 0).map((p) => ({ salesInvoiceLineId: p.l.id, quantity: p.q, rate: p.rate, description: null,
      serialNos: serialOf(p) ? parseSerials(serials[p.l.id] ?? "") : null }));
    if (lines.length === 0) return act.setError(tl("Enter a quantity on at least one line."));
    if (returnsStock && !wh) return act.setError(tl("Choose the warehouse the returned goods go back into."));
    void act.run(async () => {
      const body = { kind, salesInvoiceId: invoice.id, noteDate, reason, reasonText: reasonText || null, notes: notes || null, lines, warehouseId: returnsStock ? wh : null };
      const n = existing
        ? await api<CustomerNote>(`${c.base}/customer-notes/${existing.id}`, { method: "PUT", body })
        : await api<CustomerNote>(`${c.base}/customer-notes`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(n.id);
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <Field label="Type">
          <select aria-label={tl("Note type")} value={kind} disabled={!!existing} onChange={(e) => { const k = e.target.value as typeof kind; setKind(k); if (k === "DebitNote" && reason === "SalesReturn") setReason("PriceAdjustment"); }}>
            <option value="CreditNote">{tl("Credit note (reduces what the customer owes)")}</option>
            <option value="DebitNote">{tl("Debit note (increases what the customer owes)")}</option>
          </select>
        </Field>
        <Field label="Note date"><input type="date" value={noteDate} min={invoice.invoiceDate} onChange={(e) => setNoteDate(e.target.value)} /></Field>
        <Field label="Reason"><select aria-label={tl("Reason")} value={reason} onChange={(e) => setReason(e.target.value)}>{reasons.map((r) => <option key={r} value={r}>{tl(NOTE_REASON_LABEL[r])}</option>)}</select></Field>
        {returnsStock && <WarehouseSelect value={wh} onChange={setWarehouseId} warehouses={warehouses} branchId={invoice.branchId} label={tl("Return to warehouse")} />}
        <Field label="Reason details"><input value={reasonText} onChange={(e) => setReasonText(e.target.value)} maxLength={500} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">
          {kind === "CreditNote" ? tl("Credit notes need approval by another user with sales approval rights. The total cannot exceed the invoice's outstanding balance.") : tl("Debit notes post immediately.")}
          {isReturn && tl(" Returned stock items go back into the warehouse at their original dispatch cost when the note is posted, reversing the cost of goods sold.")}
        </p>
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th>{tl("Invoice line")}</th><th className="num">{tl("Billed")}</th><th className="num">{tl("Net rate billed")}</th><th className="num">{tl("GST %")}</th><th className="num" style={{ width: 120 }}>{tl("Quantity")}</th><th className="num" style={{ width: 130 }}>{tl("Rate")}</th><th className="num">{tl("Taxable")}</th>{serialReturn && <th>{tl("Serials returned")}</th>}</tr></thead>
        <tbody>{parsed.map((p) => (
          <tr key={p.l.id}><td className="muted">{p.l.lineNo}</td><td>{p.l.description}</td><td className="num">{qtyFmt(p.l.quantity)} {p.l.uom}</td>
            <td className="num">{money(netRate(p.l.taxableAmount, p.l.quantity))}</td><td className="num">{p.l.gstRate}</td>
            <td className="amount"><input aria-label={tl("Note quantity line {n}", { n: p.l.lineNo })} inputMode="decimal" value={rows[p.l.id].qty} aria-invalid={p.q === null}
              onChange={(e) => setRows({ ...rows, [p.l.id]: { ...rows[p.l.id], qty: e.target.value } })} /></td>
            <td className="amount"><input aria-label={tl("Note rate line {n}", { n: p.l.lineNo })} inputMode="decimal" value={rows[p.l.id].rate} aria-invalid={p.rate === null}
              onChange={(e) => setRows({ ...rows, [p.l.id]: { ...rows[p.l.id], rate: e.target.value } })} /></td>
            <td className="num">{p.taxable ? money(p.taxable) : ""}</td>
            {serialReturn && <td>{items.find((i) => i.id === p.l.itemId)?.trackSerial && <SerialInput ariaLabel={tl("Returned serials line {n}", { n: p.l.lineNo })} value={serials[p.l.id] ?? ""}
              onChange={(v) => setSerials({ ...serials, [p.l.id]: v })} needed={(p.q ?? 0) * (p.l.unitFactor ?? 1)} />}</td>}</tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={7}>{tl("Taxable value")}</td><td className="num">{money(taxable)}</td></tr>
          <tr><td colSpan={7}>{invoice.isInterState ? tl("GST (IGST, estimate)") : tl("GST (CGST + SGST, estimate)")}</td><td className="num">{money(tax)}</td></tr>
          <tr><td colSpan={7}>{tl("Note total")}</td><td className="num"><strong>{money(sumPaise([taxable, tax]))}</strong></td></tr>
        </tfoot>
      </table></div>
        <div className="card-body muted small">{tl("For a price adjustment, enter the quantity affected and the per-unit difference as the rate.")}</div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button></div>
    </div>
  );
}
