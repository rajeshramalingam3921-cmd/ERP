"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { ADJUSTMENT_KIND_LABEL, lineAmount, money, parseDecimal, qtyFmt, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { ADJUSTMENT_KINDS, type Paged, type StockAdjustment } from "@/lib/types";
import type { MaintenanceWorkOrder } from "@/lib/enterpriseP4Types";
import { Alert, Button, Field } from "./ui";
import { AccountSelect } from "./purchasing";
import { defaultWarehouseId, ItemSelect, parseSerials, SerialPick, useItems, useWarehouses, WarehouseSelect } from "./inventory";

type Kind = (typeof ADJUSTMENT_KINDS)[number];
type Row = { key: number; itemId: string; quantity: string; unitCost: string; batchNo: string; expiryDate: string; serials: string; fromBlocked: boolean };
let k = 0;
const blank = (): Row => ({ key: ++k, itemId: "", quantity: "", unitCost: "", batchNo: "", expiryDate: "", serials: "", fromBlocked: false });

const HELP: Record<Kind, string> = {
  Opening: "Stock on hand when you start using Vornlo. Enter quantity and unit cost; the value is posted against the opening-balance account.",
  Receipt: "Stock received without a purchase (samples, found stock, production). Enter quantity and unit cost; choose the ledger to credit.",
  Issue: "Stock issued without a sale (scrap, damage, own use). It is valued at the current weighted average / FIFO cost.",
  Count: "Physical count: enter the counted quantity. The difference from book stock (when posted) is adjusted against Inventory Adjustments.",
};
const NOT_OFFSET = new Set(["Inventory", "Receivable", "Payable", "GrniClearing", "TaxInput", "TaxOutput", "InputCgst", "InputSgst", "InputIgst", "OutputCgst", "OutputSgst", "OutputIgst", "RetainedEarnings"]);

export function StockAdjustmentForm({ existing, onSaved, workOrderId }: { existing?: StockAdjustment; onSaved: (a: StockAdjustment) => void; workOrderId?: string }) {
  const c = useCompany();
  const { items } = useItems();
  const { warehouses } = useWarehouses();
  const [kind, setKind] = useState<Kind>(existing?.kind ?? (workOrderId ? "Issue" : "Opening"));
  const [woId, setWoId] = useState(existing?.maintenanceWorkOrderId ?? workOrderId ?? "");
  const { data: wos } = useApi<Paged<MaintenanceWorkOrder>>(c.has("maintenance.view") ? `${c.base}/maintenance/work-orders?pageSize=200` : null);
  const openWos = (wos?.items ?? []).filter((w) => w.status !== "Cancelled" || w.id === woId);
  const [warehouseId, setWarehouseId] = useState(existing?.warehouseId ?? "");
  const [adjDate, setDate] = useState(existing?.adjustmentDate ?? todayIso());
  const [offset, setOffset] = useState(existing?.offsetAccountId ?? "");
  const [reason, setReason] = useState(existing?.reason ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [rows, setRows] = useState<Row[]>(() => existing ? existing.lines.map((l) => ({ key: ++k, itemId: l.itemId, quantity: String(l.quantity),
    unitCost: l.unitCost === null ? "" : String(l.unitCost), batchNo: l.batchNo ?? "", expiryDate: l.expiryDate ?? "", serials: (l.serialNos ?? []).join("\n"), fromBlocked: l.fromBlocked ?? false })) : [blank()]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const wh = warehouseId || defaultWarehouseId(warehouses);
  const upd = (key: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const inward = kind === "Opening" || kind === "Receipt";
  const costed = inward || kind === "Count";
  const stockItems = items.filter((i) => i.type === "Stock");
  const parsed = rows.map((r) => ({ item: items.find((i) => i.id === r.itemId), q: parseDecimal(r.quantity, 3), cost: r.unitCost.trim() === "" ? null : parseDecimal(r.unitCost, 4) }));
  const value = inward ? sumPaise(parsed.map((p) => (p.q && p.cost ? lineAmount(p.q, p.cost) : 0))) : null;
  const serialised = parsed.some((p) => p.item?.trackSerial);
  const offsets = c.accounts.filter((a) => !a.isGroup && a.isActive && !NOT_OFFSET.has(a.subtype));

  const save = () => {
    if (!wh) return act.setError("Choose a warehouse.");
    if (!reason.trim()) return act.setError("A reason is required.");
    for (const [i, r] of rows.entries()) {
      const p = parsed[i];
      if (!p.item) return act.setError(`Line ${i + 1}: choose an item.`);
      if (p.q === null || (kind !== "Count" && !p.q)) return act.setError(`Line ${i + 1}: ${kind === "Count" ? "counted quantity must be zero or more" : "quantity must be positive"} (max 3 decimals).`);
      if (!p.item.allowsFraction && p.q !== Math.trunc(p.q)) return act.setError(`Line ${i + 1}: ${p.item.unitCode} takes whole numbers only.`);
      if (inward && (p.cost === null || p.cost < 0)) return act.setError(`Line ${i + 1}: unit cost is required (max 4 decimals).`);
      if (r.unitCost.trim() && p.cost === null) return act.setError(`Line ${i + 1}: unit cost must be a number (max 4 decimals).`);
      if (inward && p.item.trackBatch && !r.batchNo.trim()) return act.setError(`Line ${i + 1}: ${p.item.code} is batch-tracked; enter the batch number.`);
      if (inward && p.item.trackExpiry && !r.expiryDate) return act.setError(`Line ${i + 1}: ${p.item.code} needs an expiry date.`);
      if (p.item.trackSerial && kind === "Count") return act.setError(`Line ${i + 1}: ${p.item.code} is serial-tracked; count it with receipts and issues that name the serials.`);
      if (p.item.trackSerial && parseSerials(r.serials).length !== p.q) return act.setError(`Line ${i + 1}: ${p.item.code} is serial-tracked; enter exactly one serial per unit.`);
    }
    void act.run(async () => {
      const body = { warehouseId: wh, kind, adjustmentDate: adjDate, offsetAccountId: (kind === "Receipt" || kind === "Issue") && offset ? offset : null,
        maintenanceWorkOrderId: (kind === "Receipt" || kind === "Issue") && woId ? woId : null,
        reason: reason.trim(), notes: notes.trim() || null,
        lines: rows.map((r, i) => ({ itemId: r.itemId, quantity: parsed[i].q, unitCost: costed ? parsed[i].cost : null,
          batchNo: r.batchNo.trim() || null, expiryDate: inward || kind === "Count" ? r.expiryDate || null : null,
          serialNos: parsed[i].item?.trackSerial ? parseSerials(r.serials) : null, fromBlocked: kind === "Issue" && r.fromBlocked })) };
      onSaved(existing
        ? await api<StockAdjustment>(`${c.base}/stock-adjustments/${existing.id}`, { method: "PUT", body })
        : await api<StockAdjustment>(`${c.base}/stock-adjustments`, { method: "POST", body, headers: { "Idempotency-Key": key.current } }));
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <Field label="Adjustment type"><select aria-label="Adjustment type" value={kind} onChange={(e) => setKind(e.target.value as Kind)}>
          {ADJUSTMENT_KINDS.map((x) => <option key={x} value={x}>{ADJUSTMENT_KIND_LABEL[x]}</option>)}</select></Field>
        <WarehouseSelect value={wh} onChange={setWarehouseId} warehouses={warehouses} />
        <Field label="Date"><input type="date" value={adjDate} onChange={(e) => setDate(e.target.value)} /></Field>
        {(kind === "Receipt" || kind === "Issue") && <AccountSelect label={kind === "Receipt" ? "Credit ledger" : "Debit ledger"} ariaLabel="Offset ledger" value={offset} onChange={setOffset} accounts={offsets} />}
        {(kind === "Receipt" || kind === "Issue") && (wos || woId) && <Field label="Maintenance work order" hint={kind === "Issue" ? "Spares issued to this order are costed on it." : "Spares returned from this order reduce its cost."}>
          <select aria-label="Maintenance work order" value={woId} onChange={(e) => setWoId(e.target.value)}>
            <option value="">None</option>
            {woId && !openWos.some((w) => w.id === woId) && <option value={woId}>{existing?.maintenanceWorkOrderNumber ?? "Selected work order"}</option>}
            {openWos.map((w) => <option key={w.id} value={w.id}>{w.number} · {w.equipmentCode} · {w.description.slice(0, 40)}</option>)}
          </select></Field>}
        <Field label="Reason" wide><input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} placeholder="Why this adjustment is needed" /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">{HELP[kind]}{(kind === "Receipt" || kind === "Issue") && " Leave the ledger blank to use Inventory Adjustments."}</p>
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 220 }}>Item</th><th className="num">{kind === "Count" ? "Counted qty" : "Quantity"}</th>
          {costed && <th className="num">{kind === "Count" ? "Unit cost (gains)" : "Unit cost"}</th>}<th>Batch</th>{(inward || kind === "Count") && <th>Expiry</th>}
          {serialised && <th>Serial numbers</th>}{inward && <th className="num">Value</th>}{!inward && <th className="num">Book stock</th>}{kind === "Issue" && <th>From blocked</th>}<th /></tr></thead>
        <tbody>{rows.map((r, i) => {
          const p = parsed[i];
          return (
            <tr key={r.key}>
              <td className="muted">{i + 1}</td>
              <td><ItemSelect ariaLabel={`Line ${i + 1} item`} value={r.itemId} items={stockItems} onChange={(it) => upd(r.key, { itemId: it?.id ?? "", unitCost: r.unitCost || (inward && it?.purchaseRate ? String(it.purchaseRate) : "") })} /></td>
              <td className="amount"><input aria-label={`Line ${i + 1} quantity`} inputMode="decimal" value={r.quantity} aria-invalid={r.quantity !== "" && p.q === null} onChange={(e) => upd(r.key, { quantity: e.target.value })} />
                {p.item && <span className="muted small"> {p.item.unitCode}</span>}</td>
              {costed && <td className="amount"><input aria-label={`Line ${i + 1} unit cost`} inputMode="decimal" value={r.unitCost} placeholder={kind === "Count" ? "average" : ""} onChange={(e) => upd(r.key, { unitCost: e.target.value })} /></td>}
              <td style={{ width: 120 }}><input aria-label={`Line ${i + 1} batch`} value={r.batchNo} disabled={!p.item?.trackBatch} placeholder={p.item?.trackBatch && !inward ? "FEFO" : ""} onChange={(e) => upd(r.key, { batchNo: e.target.value })} maxLength={40} /></td>
              {(inward || kind === "Count") && <td style={{ width: 150 }}><input type="date" aria-label={`Line ${i + 1} expiry`} value={r.expiryDate} disabled={!p.item?.trackExpiry} onChange={(e) => upd(r.key, { expiryDate: e.target.value })} /></td>}
              {serialised && <td>{p.item?.trackSerial && <SerialPick itemId={r.itemId} warehouseId={inward ? null : wh} ariaLabel={`Line ${i + 1} serials`} value={r.serials}
                onChange={(v) => upd(r.key, { serials: v })} needed={p.q} />}</td>}
              {inward && <td className="num">{p.q && p.cost ? money(lineAmount(p.q, p.cost)) : ""}</td>}
              {!inward && <td className="num muted">{p.item ? `${qtyFmt(p.item.onHand)} (all warehouses)${p.item.blockedQuantity ? `, ${qtyFmt(p.item.blockedQuantity)} blocked` : ""}` : ""}</td>}
              {kind === "Issue" && <td><input type="checkbox" aria-label={`Line ${i + 1} from blocked stock`} title="Write off quality-rejected (blocked) stock" checked={r.fromBlocked}
                onChange={(e) => upd(r.key, { fromBlocked: e.target.checked })} /></td>}
              <td><button className="icon-btn" aria-label={`Remove line ${i + 1}`} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
            </tr>
          );
        })}</tbody>
        {inward && <tfoot><tr><td colSpan={serialised ? 7 : 6}>Total value</td><td className="num"><strong>{money(value)}</strong></td><td /></tr></tfoot>}
      </table></div>
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank()])}>+ Add line</Button></div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? "Save changes" : "Save draft"}</Button>
        <span className="muted small">Stock and the ledger change only when the adjustment is posted{c.company.requireStockAdjustmentApproval ? " (after approval)" : ""}.</span></div>
    </div>
  );
}
