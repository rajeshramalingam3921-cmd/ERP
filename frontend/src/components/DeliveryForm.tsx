"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { Delivery, SalesOrder } from "@/lib/types";
import { Alert, Button, Field } from "./ui";
import { defaultWarehouseId, parseSerials, SerialPick, useItems, useWarehouses, WarehouseSelect } from "./inventory";
import { useT } from "@/lib/i18n";

const round3 = (n: number) => Number(n.toFixed(3));

/** Delivery challan draft for an approved sales order; quantities default to what is still undelivered. */
export function DeliveryForm({ order, existing, shippingDefault, onSaved }: { order: SalesOrder; existing?: Delivery; shippingDefault?: string | null; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const [deliveryDate, setDate] = useState(existing?.deliveryDate ?? todayIso());
  const [shipping, setShipping] = useState(existing?.shippingAddress ?? shippingDefault ?? "");
  const [transporter, setTransporter] = useState(existing?.transporter ?? "");
  const [vehicle, setVehicle] = useState(existing?.vehicleNumber ?? "");
  const [tracking, setTracking] = useState(existing?.trackingNumber ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const remaining = (lineId: string) => {
    const l = order.lines.find((x) => x.id === lineId)!;
    return round3(l.quantity - (l.deliveredQuantity ?? 0));
  };
  const [qty, setQty] = useState<Record<string, string>>(() => Object.fromEntries(order.lines.map((l) => {
    const e = existing?.lines.find((x) => x.salesOrderLineId === l.id);
    const r = remaining(l.id);
    return [l.id, e ? String(e.quantity) : r > 0 ? String(r) : ""];
  })));
  const [batches, setBatches] = useState<Record<string, string>>(() => Object.fromEntries((existing?.lines ?? []).map((l) => [l.salesOrderLineId, l.batchNo ?? ""])));
  const [serials, setSerials] = useState<Record<string, string>>(() => Object.fromEntries((existing?.lines ?? []).map((l) => [l.salesOrderLineId, (l.serialNos ?? []).join("\n")])));
  const [warehouseId, setWarehouseId] = useState(existing?.warehouseId ?? "");
  const { items } = useItems(true);
  const { warehouses } = useWarehouses();
  const wh = warehouseId || defaultWarehouseId(warehouses, order.branchId);
  const itemOf = (itemId: string | null) => items.find((i) => i.id === itemId);
  const hasStock = order.lines.some((l) => itemOf(l.itemId)?.type === "Stock");
  const batched = order.lines.some((l) => itemOf(l.itemId)?.trackBatch);
  const serialised = order.lines.some((l) => itemOf(l.itemId)?.trackSerial);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const parsed = order.lines.map((l) => ({ l, q: qty[l.id]?.trim() ? parseDecimal(qty[l.id], 3) : 0 }));

  const save = () => {
    for (const { l, q } of parsed) {
      if (q === null) return act.setError(tl("Line {n}: quantity must be a number with at most 3 decimals.", { n: l.lineNo }));
      if (q > remaining(l.id)) return act.setError(tl("Line {n}: only {quantity} {uom} remain to be delivered.", { n: l.lineNo, quantity: qtyFmt(remaining(l.id)), uom: l.uom }));
    }
    for (const { l, q } of parsed) {
      const it = itemOf(l.itemId);
      if (it && !it.allowsFraction && (l.unitFactor ?? 1) === 1 && q && q !== Math.trunc(q)) return act.setError(tl("Line {n}: {unitCode} takes whole numbers only.", { n: l.lineNo, unitCode: it.unitCode }));
      const units = (q ?? 0) * (l.unitFactor ?? 1);
      if (it?.trackSerial && q && parseSerials(serials[l.id] ?? "").length !== units)
        return act.setError(tl("Line {n}: {code} is serial-tracked; pick exactly one in-stock serial per unit ({units} needed).", { n: l.lineNo, code: it.code, units: qtyFmt(units) }));
    }
    if (hasStock && !wh) return act.setError(tl("Choose the warehouse the goods are issued from."));
    const lines = parsed.filter((x) => (x.q ?? 0) > 0).map((x) => ({ salesOrderLineId: x.l.id, quantity: x.q, batchNo: itemOf(x.l.itemId)?.trackBatch ? batches[x.l.id]?.trim() || null : null,
      serialNos: itemOf(x.l.itemId)?.trackSerial ? parseSerials(serials[x.l.id] ?? "") : null }));
    if (lines.length === 0) return act.setError(tl("Enter a quantity on at least one line."));
    void act.run(async () => {
      const body = { salesOrderId: order.id, deliveryDate, shippingAddress: shipping || null, transporter: transporter || null, vehicleNumber: vehicle || null,
        trackingNumber: tracking || null, notes: notes || null, lines, warehouseId: hasStock ? wh : null };
      const d = existing
        ? await api<Delivery>(`${c.base}/deliveries/${existing.id}`, { method: "PUT", body })
        : await api<Delivery>(`${c.base}/deliveries`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(d.id);
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        {hasStock && <WarehouseSelect value={wh} onChange={setWarehouseId} warehouses={warehouses} branchId={order.branchId} label={tl("Issue from warehouse")} />}
        <Field label="Delivery date"><input type="date" value={deliveryDate} min={order.orderDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Transporter"><input value={transporter} onChange={(e) => setTransporter(e.target.value)} maxLength={100} /></Field>
        <Field label="Vehicle number"><input value={vehicle} onChange={(e) => setVehicle(e.target.value.toUpperCase())} maxLength={20} /></Field>
        <Field label="Tracking / LR number"><input value={tracking} onChange={(e) => setTracking(e.target.value)} maxLength={50} /></Field>
        <Field label="Ship to" wide><textarea value={shipping} onChange={(e) => setShipping(e.target.value)} maxLength={1000} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div></div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Ordered")}</th><th className="num">{tl("Delivered")}</th><th className="num">{tl("Remaining")}</th><th className="num" style={{ width: 140 }}>{tl("Deliver now")}</th>{batched && <th>{tl("Batch")}</th>}{serialised && <th>{tl("Serial numbers")}</th>}</tr></thead>
        <tbody>{parsed.map(({ l, q }) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)} {l.uom}</td>
            <td className="num">{qtyFmt(l.deliveredQuantity ?? 0)}</td><td className="num">{qtyFmt(remaining(l.id))}</td>
            <td className="amount"><input aria-label={tl("Deliver line {n}", { n: l.lineNo })} inputMode="decimal" value={qty[l.id] ?? ""} aria-invalid={q === null || (q ?? 0) > remaining(l.id)}
              onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} disabled={remaining(l.id) <= 0} /></td>
            {batched && <td style={{ width: 140 }}>{itemOf(l.itemId)?.trackBatch && <input aria-label={tl("Batch line {n}", { n: l.lineNo })} value={batches[l.id] ?? ""} placeholder={tl("FEFO (auto)")} maxLength={40}
              onChange={(e) => setBatches({ ...batches, [l.id]: e.target.value })} />}</td>}
            {serialised && <td>{itemOf(l.itemId)?.trackSerial && <SerialPick itemId={l.itemId} warehouseId={wh} ariaLabel={tl("Serials line {n}", { n: l.lineNo })} value={serials[l.id] ?? ""}
              onChange={(v) => setSerials({ ...serials, [l.id]: v })} needed={(q ?? 0) * (l.unitFactor ?? 1)} />}</td>}</tr>
        ))}</tbody>
      </table></div></div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft challan")}</Button>
        <span className="muted small">{hasStock ? tl("Quantities are reserved against the order, and stock is issued at cost, when the challan is dispatched.") : tl("Quantities are reserved against the order when the challan is dispatched.")}{batched && tl(" Leave the batch blank to pick the earliest-expiring stock first.")}</span></div>
    </div>
  );
}
