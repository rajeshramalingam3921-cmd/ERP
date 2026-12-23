"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GoodsReceipt, Paged, PurchaseOrder } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { defaultWarehouseId, parseSerials, SerialInput, stockEquivalent, useItems, useWarehouses, WarehouseSelect } from "@/components/inventory";
import { useT } from "@/lib/i18n";

function NewGrn() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const [poId, setPoId] = useState(useSearchParams().get("po") ?? "");
  const { data: open } = useApi<Paged<PurchaseOrder>>(`${c.base}/purchase-orders${qs({ status: "Approved", pageSize: 200 })}`);
  const { data: po, loading } = useApi<PurchaseOrder>(poId ? `${c.base}/purchase-orders/${poId}` : null);
  const [date, setDate] = useState(todayIso());
  const [dn, setDn] = useState("");
  const [notes, setNotes] = useState("");
  const [qty, setQty] = useState<Record<string, string>>({});
  const [batch, setBatch] = useState<Record<string, { no: string; exp: string }>>({});
  const [warehouseId, setWarehouseId] = useState("");
  const [serials, setSerials] = useState<Record<string, string>>({});
  const { items } = useItems(true);
  const { warehouses } = useWarehouses();
  const wh = warehouseId || defaultWarehouseId(warehouses, po?.branchId);
  const act = useAction();
  const key = useRef(newIdempotencyKey());

  const lines = (po?.lines ?? []).map((l) => ({ l, item: items.find((i) => i.id === l.itemId), open: Number((l.quantity - l.receivedQuantity).toFixed(3)), entered: qty[l.id] ?? "" }));
  const hasStock = lines.some((x) => x.item?.type === "Stock");
  const parsed = lines.map((x) => (x.entered.trim() === "" ? 0 : parseDecimal(x.entered, 3)));
  const total = lines.reduce((a, x, i) => a + (parsed[i] ? lineAmount(parsed[i]!, x.l.rate) : 0), 0);

  const save = (post: boolean) => {
    if (!po) return act.setError(tl("Choose a purchase order."));
    for (const [i, x] of lines.entries()) {
      if (parsed[i] === null) return act.setError(tl("Line {n}: invalid quantity (max 3 decimals).", { n: x.l.lineNo }));
      if ((parsed[i] ?? 0) > x.open) return act.setError(tl("Line {n}: only {open} {uom} remains to be received.", { n: x.l.lineNo, open: qtyFmt(x.open), uom: x.l.uom }));
      if ((parsed[i] ?? 0) > 0 && x.item?.trackBatch && !batch[x.l.id]?.no.trim()) return act.setError(tl("Line {n}: {code} is batch-tracked; enter the batch number.", { n: x.l.lineNo, code: x.item.code }));
      if ((parsed[i] ?? 0) > 0 && x.item?.trackExpiry && !batch[x.l.id]?.exp) return act.setError(tl("Line {n}: {code} needs an expiry date.", { n: x.l.lineNo, code: x.item.code }));
      const units = (parsed[i] ?? 0) * (x.l.unitFactor ?? 1);
      if ((parsed[i] ?? 0) > 0 && x.item?.trackSerial && parseSerials(serials[x.l.id] ?? "").length !== units)
        return act.setError(tl("Line {n}: {code} is serial-tracked; enter exactly one serial per unit ({units} needed).", { n: x.l.lineNo, code: x.item.code, units: qtyFmt(units) }));
    }
    if (hasStock && !wh) return act.setError(tl("Choose the warehouse the goods are put away in."));
    const body = { purchaseOrderId: po.id, receiptDate: date, supplierDeliveryNote: dn || null, notes: notes || null, warehouseId: hasStock ? wh : null,
      lines: lines.map((x, i) => ({ purchaseOrderLineId: x.l.id, quantity: parsed[i] ?? 0,
        batchNo: x.item?.trackBatch ? batch[x.l.id]?.no.trim() || null : null, expiryDate: x.item?.trackExpiry ? batch[x.l.id]?.exp || null : null,
        serialNos: x.item?.trackSerial ? parseSerials(serials[x.l.id] ?? "") : null })).filter((x) => x.quantity > 0) };
    if (body.lines.length === 0) return act.setError(tl("Enter the quantity received for at least one line."));
    void act.run(async () => {
      let g = await api<GoodsReceipt>(`${c.base}/goods-receipts`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      if (post) g = await api<GoodsReceipt>(`${c.base}/goods-receipts/${g.id}/post`, { method: "POST", body: {} });
      router.replace(`${c.path}/goods-receipts/${g.id}`);
    });
  };

  return (
    <>
      <PageHeader title="Receive goods" subtitle="Record what arrived against an approved purchase order." />
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <Field label="Purchase order">
          <select value={poId} onChange={(e) => { setPoId(e.target.value); setQty({}); setBatch({}); }}>
            <option value="">{tl("Select an approved PO…")}</option>
            {open?.items.map((p) => <option key={p.id} value={p.id}>{p.number} · {p.supplierName}</option>)}
          </select>
        </Field>
        {hasStock && <WarehouseSelect value={wh} onChange={setWarehouseId} warehouses={warehouses} branchId={po?.branchId} label={tl("Put away in warehouse")} />}
        <Field label="Receipt date"><input type="date" value={date} min={po?.orderDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Supplier delivery note / challan"><input value={dn} onChange={(e) => setDn(e.target.value)} maxLength={100} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} placeholder={tl("Condition, short/excess, inspection remarks")} /></Field>
      </div></div></div>
      {poId && loading ? <Loading /> : po && <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Ordered")}</th><th className="num">{tl("Received so far")}</th><th className="num">{tl("Open")}</th><th className="num" style={{ width: 140 }}>{tl("Receiving now")}</th>{lines.some((x) => x.item?.trackBatch) && <><th>{tl("Batch")}</th><th>{tl("Expiry")}</th></>}{lines.some((x) => x.item?.trackSerial) && <th>{tl("Serial numbers")}</th>}<th className="num">{tl("Value at PO rate")}</th></tr></thead>
        <tbody>{lines.map((x, i) => (
          <tr key={x.l.id}>
            <td className="muted">{x.l.lineNo}</td><td>{x.l.description}</td>
            <td className="num">{qtyFmt(x.l.quantity)} {x.l.uom}</td><td className="num">{qtyFmt(x.l.receivedQuantity)}</td><td className="num">{qtyFmt(x.open)}</td>
            <td className="amount"><input aria-label={tl("Receive line {n}", { n: x.l.lineNo })} inputMode="decimal" value={x.entered} disabled={x.open <= 0} placeholder={x.open > 0 ? qtyFmt(x.open) : "—"}
              aria-invalid={parsed[i] === null || (parsed[i] ?? 0) > x.open} onChange={(e) => setQty({ ...qty, [x.l.id]: e.target.value })} />
              {parsed[i] ? <div className="muted small">{stockEquivalent(parsed[i]!, x.l.uom, x.l.unitFactor, x.item?.unitCode)}</div> : null}</td>
            {lines.some((y) => y.item?.trackBatch) && <>
              <td style={{ width: 130 }}>{x.item?.trackBatch && <input aria-label={tl("Batch line {n}", { n: x.l.lineNo })} value={batch[x.l.id]?.no ?? ""} maxLength={40}
                onChange={(e) => setBatch({ ...batch, [x.l.id]: { no: e.target.value, exp: batch[x.l.id]?.exp ?? "" } })} />}</td>
              <td style={{ width: 150 }}>{x.item?.trackExpiry && <input type="date" aria-label={tl("Expiry line {n}", { n: x.l.lineNo })} value={batch[x.l.id]?.exp ?? ""}
                onChange={(e) => setBatch({ ...batch, [x.l.id]: { no: batch[x.l.id]?.no ?? "", exp: e.target.value } })} />}</td>
            </>}
            {lines.some((y) => y.item?.trackSerial) && <td>{x.item?.trackSerial && <SerialInput ariaLabel={tl("Serials line {n}", { n: x.l.lineNo })} value={serials[x.l.id] ?? ""}
              onChange={(v) => setSerials({ ...serials, [x.l.id]: v })} needed={(parsed[i] ?? 0) * (x.l.unitFactor ?? 1)} />}</td>}
            <td className="num">{parsed[i] ? money(lineAmount(parsed[i]!, x.l.rate)) : ""}</td>
          </tr>
        ))}</tbody>
        <tfoot><tr><td colSpan={(lines.some((x) => x.item?.trackBatch) ? 8 : 6) + (lines.some((x) => x.item?.trackSerial) ? 1 : 0)}>{tl("Receipt value (accrued to GRNI)")}</td><td className="num">{money(total)}</td></tr></tfoot>
      </table></div>
        <div className="row gap-sm" style={{ padding: "10px 16px" }}>
          <Button variant="ghost" onClick={() => setQty(Object.fromEntries(lines.filter((x) => x.open > 0).map((x) => [x.l.id, String(x.open)])))}>{tl("Receive all open quantities")}</Button>
        </div>
      </div>}
      <div className="row gap-sm">
        <Button variant="primary" busy={act.busy} onClick={() => save(true)}>{tl("Save & post receipt")}</Button>
        <Button busy={act.busy} onClick={() => save(false)}>{tl("Save draft")}</Button>
      </div>
    </>
  );
}

export default function NewGoodsReceipt() { return <Suspense fallback={<Loading />}><NewGrn /></Suspense>; }
