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
import { useT } from "@/lib/i18n";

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
  const tl = useT();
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
    if (!wh) return act.setError(tl("Choose a warehouse."));
    if (!reason.trim()) return act.setError(tl("A reason is required."));
    for (const [i, r] of rows.entries()) {
      const p = parsed[i];
      if (!p.item) return act.setError(tl("Line {n}: choose an item.", { n: i + 1 }));
      if (p.q === null || (kind !== "Count" && !p.q)) return act.setError(kind === "Count" ? tl("Line {n}: counted quantity must be zero or more (max 3 decimals).", { n: i + 1 }) : tl("Line {n}: quantity must be positive (max 3 decimals).", { n: i + 1 }));
      if (!p.item.allowsFraction && p.q !== Math.trunc(p.q)) return act.setError(tl("Line {n}: {unitCode} takes whole numbers only.", { n: i + 1, unitCode: p.item.unitCode }));
      if (inward && (p.cost === null || p.cost < 0)) return act.setError(tl("Line {n}: unit cost is required (max 4 decimals).", { n: i + 1 }));
      if (r.unitCost.trim() && p.cost === null) return act.setError(tl("Line {n}: unit cost must be a number (max 4 decimals).", { n: i + 1 }));
      if (inward && p.item.trackBatch && !r.batchNo.trim()) return act.setError(tl("Line {n}: {code} is batch-tracked; enter the batch number.", { n: i + 1, code: p.item.code }));
      if (inward && p.item.trackExpiry && !r.expiryDate) return act.setError(tl("Line {n}: {code} needs an expiry date.", { n: i + 1, code: p.item.code }));
      if (p.item.trackSerial && kind === "Count") return act.setError(tl("Line {n}: {code} is serial-tracked; count it with receipts and issues that name the serials.", { n: i + 1, code: p.item.code }));
      if (p.item.trackSerial && parseSerials(r.serials).length !== p.q) return act.setError(tl("Line {n}: {code} is serial-tracked; enter exactly one serial per unit.", { n: i + 1, code: p.item.code }));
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
        <Field label="Adjustment type"><select aria-label={tl("Adjustment type")} value={kind} onChange={(e) => setKind(e.target.value as Kind)}>
          {ADJUSTMENT_KINDS.map((x) => <option key={x} value={x}>{tl(ADJUSTMENT_KIND_LABEL[x])}</option>)}</select></Field>
        <WarehouseSelect value={wh} onChange={setWarehouseId} warehouses={warehouses} />
        <Field label="Date"><input type="date" value={adjDate} onChange={(e) => setDate(e.target.value)} /></Field>
        {(kind === "Receipt" || kind === "Issue") && <AccountSelect label={kind === "Receipt" ? tl("Credit ledger") : tl("Debit ledger")} ariaLabel={tl("Offset ledger")} value={offset} onChange={setOffset} accounts={offsets} />}
        {(kind === "Receipt" || kind === "Issue") && (wos || woId) && <Field label="Maintenance work order" hint={kind === "Issue" ? tl("Spares issued to this order are costed on it.") : tl("Spares returned from this order reduce its cost.")}>
          <select aria-label={tl("Maintenance work order")} value={woId} onChange={(e) => setWoId(e.target.value)}>
            <option value="">{tl("None")}</option>
            {woId && !openWos.some((w) => w.id === woId) && <option value={woId}>{existing?.maintenanceWorkOrderNumber ?? tl("Selected work order")}</option>}
            {openWos.map((w) => <option key={w.id} value={w.id}>{w.number} · {w.equipmentCode} · {w.description.slice(0, 40)}</option>)}
          </select></Field>}
        <Field label="Reason" wide><input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} placeholder={tl("Why this adjustment is needed")} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">{tl(HELP[kind])}{(kind === "Receipt" || kind === "Issue") && tl(" Leave the ledger blank to use Inventory Adjustments.")}</p>
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 220 }}>{tl("Item")}</th><th className="num">{kind === "Count" ? tl("Counted qty") : tl("Quantity")}</th>
          {costed && <th className="num">{kind === "Count" ? tl("Unit cost (gains)") : tl("Unit cost")}</th>}<th>{tl("Batch")}</th>{(inward || kind === "Count") && <th>{tl("Expiry")}</th>}
          {serialised && <th>{tl("Serial numbers")}</th>}{inward && <th className="num">{tl("Value")}</th>}{!inward && <th className="num">{tl("Book stock")}</th>}{kind === "Issue" && <th>{tl("From blocked")}</th>}<th /></tr></thead>
        <tbody>{rows.map((r, i) => {
          const p = parsed[i];
          return (
            <tr key={r.key}>
              <td className="muted">{i + 1}</td>
              <td><ItemSelect ariaLabel={tl("Line {n} item", { n: i + 1 })} value={r.itemId} items={stockItems} onChange={(it) => upd(r.key, { itemId: it?.id ?? "", unitCost: r.unitCost || (inward && it?.purchaseRate ? String(it.purchaseRate) : "") })} /></td>
              <td className="amount"><input aria-label={tl("Line {n} quantity", { n: i + 1 })} inputMode="decimal" value={r.quantity} aria-invalid={r.quantity !== "" && p.q === null} onChange={(e) => upd(r.key, { quantity: e.target.value })} />
                {p.item && <span className="muted small"> {p.item.unitCode}</span>}</td>
              {costed && <td className="amount"><input aria-label={tl("Line {n} unit cost", { n: i + 1 })} inputMode="decimal" value={r.unitCost} placeholder={kind === "Count" ? tl("average") : ""} onChange={(e) => upd(r.key, { unitCost: e.target.value })} /></td>}
              <td style={{ width: 120 }}><input aria-label={tl("Line {n} batch", { n: i + 1 })} value={r.batchNo} disabled={!p.item?.trackBatch} placeholder={p.item?.trackBatch && !inward ? tl("FEFO") : ""} onChange={(e) => upd(r.key, { batchNo: e.target.value })} maxLength={40} /></td>
              {(inward || kind === "Count") && <td style={{ width: 150 }}><input type="date" aria-label={tl("Line {n} expiry", { n: i + 1 })} value={r.expiryDate} disabled={!p.item?.trackExpiry} onChange={(e) => upd(r.key, { expiryDate: e.target.value })} /></td>}
              {serialised && <td>{p.item?.trackSerial && <SerialPick itemId={r.itemId} warehouseId={inward ? null : wh} ariaLabel={tl("Line {n} serials", { n: i + 1 })} value={r.serials}
                onChange={(v) => upd(r.key, { serials: v })} needed={p.q} />}</td>}
              {inward && <td className="num">{p.q && p.cost ? money(lineAmount(p.q, p.cost)) : ""}</td>}
              {!inward && <td className="num muted">{!p.item ? "" : p.item.blockedQuantity ? tl("{quantity} (all warehouses), {blocked} blocked", { quantity: qtyFmt(p.item.onHand), blocked: qtyFmt(p.item.blockedQuantity) }) : tl("{quantity} (all warehouses)", { quantity: qtyFmt(p.item.onHand) })}</td>}
              {kind === "Issue" && <td><input type="checkbox" aria-label={tl("Line {n} from blocked stock", { n: i + 1 })} title={tl("Write off quality-rejected (blocked) stock")} checked={r.fromBlocked}
                onChange={(e) => upd(r.key, { fromBlocked: e.target.checked })} /></td>}
              <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
            </tr>
          );
        })}</tbody>
        {inward && <tfoot><tr><td colSpan={serialised ? 7 : 6}>{tl("Total value")}</td><td className="num"><strong>{money(value)}</strong></td><td /></tr></tfoot>}
      </table></div>
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank()])}>{tl("+ Add line")}</Button></div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button>
        <span className="muted small">{tl("Stock and the ledger change only when the adjustment is posted")}{c.company.requireStockAdjustmentApproval ? tl(" (after approval)") : ""}.</span></div>
    </div>
  );
}
