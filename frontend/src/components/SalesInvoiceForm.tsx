"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, qtyFmt, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Delivery, Paged, SalesInvoice, SalesOrder } from "@/lib/types";
import { Alert, Button, Field, Loading } from "./ui";
import { AccountSelect, BranchSelect, defaultBranchId } from "./purchasing";
import { GST_RATES } from "./PurchaseOrderForm";
import { priceLine } from "./SalesDocForm";
import { CustomerSelect, incomeAccounts, SalespersonSelect, useCustomers, useSalespersons } from "./sales";

type Direct = { key: number; description: string; hsnCode: string; accountId: string; quantity: string; uom: string; rate: string; discount: string; gstRate: string; incl: boolean };
let k = 0;
const blank = (accountId = ""): Direct => ({ key: ++k, description: "", hsnCode: "", accountId, quantity: "", uom: "NOS", rate: "", discount: "", gstRate: "18", incl: false });
const r3 = (n: number) => Number(n.toFixed(3));

/** A billable source line: a dispatched challan line, or an order line billed without a delivery. */
type Source = { id: string; kind: "delivery" | "order"; ref: string; date: string; orderId: string; branchId: string; description: string; uom: string;
  remaining: number; rate: number; discount: number; gst: number; incl: boolean };

/**
 * Sales invoice draft. Linked lines take price, discount and GST from the sales order (the server enforces this);
 * delivered goods are billed from their challans, undelivered order quantity can be billed directly (advance or service billing),
 * and other charges are entered as direct lines against an income account.
 */
export function SalesInvoiceForm({ existing, initial, onSaved }: {
  existing?: SalesInvoice; initial?: { customerId?: string; orderId?: string; deliveryId?: string }; onSaved: (id: string) => void;
}) {
  const c = useCompany();
  const { customers } = useCustomers();
  const { salespersons } = useSalespersons();
  const accounts = incomeAccounts(c.accounts);
  const [customerId, setCustomerId] = useState(existing?.customerId ?? initial?.customerId ?? "");
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [salespersonId, setSalespersonId] = useState(existing?.salespersonId ?? "");
  const [pos, setPos] = useState(existing?.placeOfSupply ?? "");
  const [invoiceDate, setInvoiceDate] = useState(existing?.invoiceDate ?? todayIso());
  const [dueDate, setDueDate] = useState(existing?.dueDate ?? "");
  const [poNumber, setPoNumber] = useState(existing?.customerPoNumber ?? "");
  const [billing, setBilling] = useState(existing?.billingAddress ?? "");
  const [shipping, setShipping] = useState(existing?.shippingAddress ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [qty, setQty] = useState<Record<string, string> | null>(null);
  const [direct, setDirect] = useState<Direct[]>(() => (existing?.lines ?? []).filter((l) => !l.sourceLineId && !l.deliveryLineId).map((l) => ({
    key: ++k, description: l.description, hsnCode: l.hsnCode ?? "", accountId: l.accountId, quantity: String(l.quantity), uom: l.uom, rate: String(l.rate),
    discount: l.discountPercent ? String(l.discountPercent) : "", gstRate: String(l.gstRate), incl: l.priceIncludesTax })));
  const act = useAction();
  const key = useRef(newIdempotencyKey());

  const { data: dels, loading: dl } = useApi<Paged<Delivery>>(customerId ? `${c.base}/deliveries${qs({ customerId, uninvoiced: true, pageSize: 200 })}` : null);
  const { data: ords, loading: ol } = useApi<Paged<SalesOrder>>(customerId ? `${c.base}/sales-orders${qs({ customerId, openOnly: true, pageSize: 200 })}` : null);
  const loadingSources = !!customerId && (dl || ol || !dels || !ords);

  // Linked lines are priced as the order line was (tax-inclusive or not); delivery lines inherit it from their order line.
  const inclusiveOrderLines = new Set((ords?.items ?? []).flatMap((o) => o.lines.filter((l) => l.priceIncludesTax).map((l) => l.id)));
  const sources: Source[] = [];
  for (const d of dels?.items ?? []) for (const l of d.lines) {
    const rem = r3(l.quantity - l.invoicedQuantity);
    if (rem > 0) sources.push({ id: l.id, kind: "delivery", ref: d.number ?? "", date: d.deliveryDate, orderId: d.salesOrderId, branchId: d.branchId, description: l.description,
      uom: l.uom, remaining: rem, rate: l.rate, discount: l.discountPercent, gst: l.gstRate, incl: inclusiveOrderLines.has(l.salesOrderLineId) });
  }
  for (const o of ords?.items ?? []) if (o.status === "Approved") for (const l of o.lines) {
    // Delivered goods are billed from their challans; only quantity neither delivered nor invoiced can be billed straight from the order.
    const rem = r3(l.quantity - Math.max(l.invoicedQuantity ?? 0, l.deliveredQuantity ?? 0));
    if (rem > 0) sources.push({ id: l.id, kind: "order", ref: o.number ?? "", date: o.orderDate, orderId: o.id, branchId: o.branchId, description: l.description,
      uom: l.uom, remaining: rem, rate: l.rate, discount: l.discountPercent, gst: l.gstRate, incl: l.priceIncludesTax });
  }

  // Seed quantities once the sources are known: an existing draft's lines, or the delivery/order the user came from.
  if (qty === null && !loadingSources && customerId) {
    const seed: Record<string, string> = {};
    if (existing) {
      for (const l of existing.lines) {
        if (l.deliveryLineId) seed[l.deliveryLineId] = String(l.quantity);
        else if (l.sourceLineId) seed[l.sourceLineId] = String(l.quantity);
      }
    } else if (initial?.deliveryId) {
      const d = dels?.items.find((x) => x.id === initial.deliveryId);
      for (const s of sources) if (s.kind === "delivery" && d?.lines.some((l) => l.id === s.id)) seed[s.id] = String(s.remaining);
    } else if (initial?.orderId) {
      const viaDelivery = sources.filter((s) => s.kind === "delivery" && s.orderId === initial.orderId);
      for (const s of viaDelivery.length ? viaDelivery : sources.filter((s) => s.kind === "order" && s.orderId === initial.orderId)) seed[s.id] = String(s.remaining);
    }
    const first = sources.find((s) => seed[s.id]);
    if (first && !existing) setBranchId(first.branchId);
    setQty(seed);
  }
  const q = qty ?? {};
  const visible = sources.filter((s) => s.branchId === branchId);

  const customer = customers.find((x) => x.id === customerId);
  const ourState = c.branches.find((b) => b.id === branchId)?.stateCode || c.company.stateCode;
  const supply = pos || customer?.stateCode || "";
  const inter = !!supply && !!ourState && supply !== ourState;

  const linked = visible.map((s) => ({ s, v: q[s.id]?.trim() ? parseDecimal(q[s.id], 3) : 0 }));
  const directParsed = direct.map((r) => ({ q: parseDecimal(r.quantity, 3), rate: parseDecimal(r.rate, 4), disc: r.discount === "" ? 0 : parseDecimal(r.discount, 2), gst: Number(r.gstRate) }));
  const priced = [
    ...linked.filter((x) => (x.v ?? 0) > 0).map((x) => priceLine(x.v!, x.s.rate, x.s.discount, x.s.gst, inter, x.s.incl)),
    ...directParsed.map((p, i) => (p.q && p.rate !== null && p.disc !== null && p.disc <= 100 ? priceLine(p.q, p.rate, p.disc, p.gst, inter, direct[i].incl) : null)).filter((x) => x !== null),
  ];
  const taxable = sumPaise(priced.map((x) => x!.taxable));
  const tax = sumPaise(priced.map((x) => x!.tax));
  const upd = (key: number, p: Partial<Direct>) => setDirect((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));

  const chooseCustomer = (id: string) => { setCustomerId(id); setQty(null); setSalespersonId(""); };

  const save = () => {
    if (!customerId) return act.setError("Choose a customer.");
    if (pos && !/^\d{2}$/.test(pos)) return act.setError("Place of supply must be a two-digit state code.");
    for (const { s, v } of linked) {
      if (v === null) return act.setError(`${s.ref} · ${s.description}: invalid quantity.`);
      if (v > s.remaining) return act.setError(`${s.ref} · ${s.description}: only ${qtyFmt(s.remaining)} ${s.uom} can be billed.`);
    }
    for (const [i, r] of direct.entries()) {
      if (!r.description.trim()) return act.setError(`Other charge ${i + 1}: description is required.`);
      if (!r.accountId) return act.setError(`Other charge ${i + 1}: choose the income account.`);
      if (!directParsed[i].q) return act.setError(`Other charge ${i + 1}: quantity must be positive.`);
      if (directParsed[i].rate === null) return act.setError(`Other charge ${i + 1}: rate is required.`);
      if (directParsed[i].disc === null || (directParsed[i].disc ?? 0) > 100) return act.setError(`Other charge ${i + 1}: discount must be 0–100%.`);
    }
    const lines = [
      ...linked.filter((x) => (x.v ?? 0) > 0).map(({ s, v }) => ({
        deliveryLineId: s.kind === "delivery" ? s.id : null, salesOrderLineId: s.kind === "order" ? s.id : null, accountId: null, description: null, hsnCode: null,
        quantity: v, uom: null, rate: s.rate, discountPercent: s.discount, gstRate: s.gst })),
      ...direct.map((r, i) => ({ deliveryLineId: null, salesOrderLineId: null, accountId: r.accountId, description: r.description.trim(), hsnCode: r.hsnCode.trim() || null,
        quantity: directParsed[i].q, uom: r.uom || "NOS", rate: directParsed[i].rate, discountPercent: directParsed[i].disc ?? 0, gstRate: directParsed[i].gst, priceIncludesTax: r.incl })),
    ];
    if (lines.length === 0) return act.setError("Bill at least one delivered or ordered line, or add another charge.");
    void act.run(async () => {
      const body = { branchId, customerId, salespersonId: salespersonId || null, placeOfSupply: pos || null, invoiceDate, dueDate: dueDate || null,
        customerPoNumber: poNumber || null, billingAddress: billing || null, shippingAddress: shipping || null, notes: notes || null, lines };
      const inv = existing
        ? await api<SalesInvoice>(`${c.base}/sales-invoices/${existing.id}`, { method: "PUT", body })
        : await api<SalesInvoice>(`${c.base}/sales-invoices`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(inv.id);
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <CustomerSelect value={customerId} onChange={chooseCustomer} customers={customers} disabled={!!existing} />
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <SalespersonSelect value={salespersonId} onChange={setSalespersonId} salespersons={salespersons} />
        <Field label="Place of supply" hint="Blank = the order's, else the customer's state.">
          <input value={pos} onChange={(e) => setPos(e.target.value.replace(/\D/g, ""))} maxLength={2} inputMode="numeric" placeholder={customer?.stateCode ?? ""} />
        </Field>
        <Field label="Invoice date"><input type="date" value={invoiceDate} onChange={(e) => setInvoiceDate(e.target.value)} /></Field>
        <Field label="Due date" hint={customer ? `Blank = ${customer.paymentTermsDays} days' terms.` : undefined}><input type="date" value={dueDate} min={invoiceDate} onChange={(e) => setDueDate(e.target.value)} /></Field>
        <Field label="Customer PO number"><input value={poNumber} onChange={(e) => setPoNumber(e.target.value)} maxLength={50} /></Field>
        <Field label="Billing address" wide><textarea value={billing} onChange={(e) => setBilling(e.target.value)} maxLength={1000} placeholder={customer?.billingAddress ?? "Blank = customer's billing address"} /></Field>
        <Field label="Shipping address" wide><textarea value={shipping} onChange={(e) => setShipping(e.target.value)} maxLength={1000} placeholder={customer?.shippingAddress ?? "Blank = customer's shipping address"} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        {customer && <p className="muted small">GST: {inter ? `inter-state supply to state ${supply} (IGST)` : "intra-state supply (CGST + SGST)"}.</p>}
      </div></div>
      {customerId && <div className="card">
        <div className="card-head"><h2>Delivered and ordered items</h2></div>
        {loadingSources ? <Loading /> : visible.length === 0 ? <div className="card-body muted">Nothing awaiting billing for this customer at this branch.</div> : (
          <div className="table-wrap"><table className="lines-table">
            <thead><tr><th>Source</th><th>Date</th><th>Description</th><th className="num">Rate</th><th className="num">Disc %</th><th className="num">GST %</th><th className="num">Billable</th><th className="num" style={{ width: 140 }}>Bill now</th></tr></thead>
            <tbody>{linked.map(({ s, v }) => (
              <tr key={s.id}>
                <td className="mono">{s.kind === "delivery" ? `Challan ${s.ref}` : `Order ${s.ref}`}</td><td>{date(s.date)}</td><td>{s.description}</td>
                <td className="num">{money(s.rate)}{s.incl && <div className="muted small">incl. GST</div>}</td><td className="num">{s.discount || ""}</td><td className="num">{s.gst}</td>
                <td className="num">{qtyFmt(s.remaining)} {s.uom}</td>
                <td className="amount"><div className="row gap-sm">
                  <input aria-label={`Bill ${s.ref} ${s.description}`} inputMode="decimal" value={q[s.id] ?? ""} aria-invalid={v === null || (v ?? 0) > s.remaining}
                    onChange={(e) => setQty({ ...q, [s.id]: e.target.value })} />
                  <button className="icon-btn" title="Bill all" aria-label={`Bill all of ${s.ref} ${s.description}`} onClick={() => setQty({ ...q, [s.id]: String(s.remaining) })}>⤓</button>
                </div></td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
        <div className="card-body muted small">Price, discount and GST rate come from the sales order. Delivered goods are billed from their challans.</div>
      </div>}
      <div className="card">
        <div className="card-head"><h2>Other charges</h2></div>
        {direct.length > 0 && <div className="table-wrap"><table className="lines-table">
          <thead><tr><th>#</th><th style={{ minWidth: 170 }}>Description</th><th style={{ width: 90 }}>HSN/SAC</th><th style={{ minWidth: 170 }}>Income account</th><th className="num">Qty</th><th>UoM</th><th className="num">Rate</th><th title="Rate includes GST">Incl.</th><th className="num" style={{ width: 80 }}>Disc %</th><th>GST %</th><th /></tr></thead>
          <tbody>{direct.map((r, i) => (
            <tr key={r.key}><td className="muted">{i + 1}</td>
              <td><input aria-label={`Charge ${i + 1} description`} value={r.description} onChange={(e) => upd(r.key, { description: e.target.value })} maxLength={500} /></td>
              <td><input aria-label={`Charge ${i + 1} HSN`} value={r.hsnCode} onChange={(e) => upd(r.key, { hsnCode: e.target.value })} maxLength={10} /></td>
              <td><AccountSelect ariaLabel={`Charge ${i + 1} account`} value={r.accountId} onChange={(v) => upd(r.key, { accountId: v })} accounts={accounts} /></td>
              <td className="amount"><input aria-label={`Charge ${i + 1} quantity`} inputMode="decimal" value={r.quantity} onChange={(e) => upd(r.key, { quantity: e.target.value })} /></td>
              <td style={{ width: 80 }}><input aria-label={`Charge ${i + 1} unit`} value={r.uom} onChange={(e) => upd(r.key, { uom: e.target.value.toUpperCase() })} maxLength={20} /></td>
              <td className="amount"><input aria-label={`Charge ${i + 1} rate`} inputMode="decimal" value={r.rate} onChange={(e) => upd(r.key, { rate: e.target.value })} /></td>
              <td><input type="checkbox" aria-label={`Charge ${i + 1} price includes GST`} checked={r.incl} onChange={(e) => upd(r.key, { incl: e.target.checked })} /></td>
              <td className="amount"><input aria-label={`Charge ${i + 1} discount`} inputMode="decimal" value={r.discount} onChange={(e) => upd(r.key, { discount: e.target.value })} /></td>
              <td style={{ width: 90 }}><select aria-label={`Charge ${i + 1} GST rate`} value={r.gstRate} onChange={(e) => upd(r.key, { gstRate: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></td>
              <td><button className="icon-btn" aria-label={`Remove charge ${i + 1}`} onClick={() => setDirect(direct.filter((x) => x.key !== r.key))}>✕</button></td></tr>
          ))}</tbody>
        </table></div>}
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setDirect([...direct, blank(accounts[0]?.id ?? "")])}>+ Add charge</Button></div>
      </div>
      <div className="card"><div className="card-body">
        <dl className="meta-list">
          <dt>Taxable value</dt><dd>{money(taxable)}</dd>
          <dt>GST (estimate)</dt><dd>{money(tax)}</dd>
          <dt>Invoice total</dt><dd><strong>{money(sumPaise([taxable, tax]))}</strong></dd>
        </dl>
      </div></div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? "Save changes" : "Save draft"}</Button>
        <span className="muted small">The invoice number is assigned when it is posted.</span></div>
    </div>
  );
}
