"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { StockTransfer } from "@/lib/types";
import { Alert, Button, Field } from "./ui";
import { ItemSelect, parseSerials, SerialPick, useItems, useWarehouses, WarehouseSelect } from "./inventory";
import { useT } from "@/lib/i18n";

type Row = { key: number; itemId: string; quantity: string; batchNo: string; serials: string };
let k = 0;
const blank = (): Row => ({ key: ++k, itemId: "", quantity: "", batchNo: "", serials: "" });

export function StockTransferForm({ existing, onSaved }: { existing?: StockTransfer; onSaved: (t: StockTransfer) => void }) {
  const tl = useT();
  const c = useCompany();
  const { items } = useItems();
  const { warehouses } = useWarehouses();
  const [from, setFrom] = useState(existing?.fromWarehouseId ?? "");
  const [to, setTo] = useState(existing?.toWarehouseId ?? "");
  const [transferDate, setDate] = useState(existing?.transferDate ?? todayIso());
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [rows, setRows] = useState<Row[]>(() => existing ? existing.lines.map((l) => ({ key: ++k, itemId: l.itemId, quantity: String(l.quantity), batchNo: l.batchNo ?? "", serials: (l.serialNos ?? []).join("\n") })) : [blank()]);
  const [mode, setMode] = useState<StockTransfer["mode"]>(existing?.mode ?? "OneStep");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const upd = (key: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const parsed = rows.map((r) => ({ item: items.find((i) => i.id === r.itemId), q: parseDecimal(r.quantity, 3) }));
  const serialised = parsed.some((p) => p.item?.trackSerial);

  const save = () => {
    if (!from || !to) return act.setError(tl("Choose both warehouses."));
    if (from === to) return act.setError(tl("Source and destination must be different warehouses."));
    for (const [i, p] of parsed.entries()) {
      if (!p.item) return act.setError(tl("Line {n}: choose an item.", { n: i + 1 }));
      if (!p.q) return act.setError(tl("Line {n}: quantity must be positive (max 3 decimals).", { n: i + 1 }));
      if (!p.item.allowsFraction && p.q !== Math.trunc(p.q)) return act.setError(tl("Line {n}: {unitCode} takes whole numbers only.", { n: i + 1, unitCode: p.item.unitCode }));
      if (p.item.trackSerial && parseSerials(rows[i].serials).length !== p.q) return act.setError(tl("Line {n}: {code} is serial-tracked; pick exactly one serial per unit.", { n: i + 1, code: p.item.code }));
    }
    void act.run(async () => {
      const body = { fromWarehouseId: from, toWarehouseId: to, transferDate, notes: notes.trim() || null, mode,
        lines: rows.map((r, i) => ({ itemId: r.itemId, quantity: parsed[i].q, batchNo: r.batchNo.trim() || null, serialNos: parsed[i].item?.trackSerial ? parseSerials(r.serials) : null })) };
      onSaved(existing
        ? await api<StockTransfer>(`${c.base}/stock-transfers/${existing.id}`, { method: "PUT", body })
        : await api<StockTransfer>(`${c.base}/stock-transfers`, { method: "POST", body, headers: { "Idempotency-Key": key.current } }));
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <WarehouseSelect label={tl("From warehouse")} value={from} onChange={setFrom} warehouses={warehouses} />
        <WarehouseSelect label={tl("To warehouse")} value={to} onChange={setTo} warehouses={warehouses} />
        <Field label="Transfer date"><input type="date" value={transferDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Mode"><select aria-label={tl("Transfer mode")} value={mode} onChange={(e) => setMode(e.target.value as StockTransfer["mode"])}>
          <option value="OneStep">{tl("One step (arrives at once)")}</option><option value="TwoStep">{tl("Two step (dispatch, then receive)")}</option></select></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">{mode === "OneStep"
          ? tl("Stock moves at its current cost; no journal is posted because the value stays in inventory.")
          : tl("Dispatch takes the stock out at its current cost into Goods in Transit; the destination receives it (in full or in parts) at that cost. What never arrives is written off by an approver.")}</p>
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 240 }}>{tl("Item")}</th><th className="num">{tl("Quantity")}</th><th>{tl("Batch")}</th>{serialised && <th>{tl("Serial numbers")}</th>}<th className="num">{tl("On hand (all)")}</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={r.key}>
            <td className="muted">{i + 1}</td>
            <td><ItemSelect ariaLabel={tl("Line {n} item", { n: i + 1 })} value={r.itemId} items={items.filter((x) => x.type === "Stock")} onChange={(it) => upd(r.key, { itemId: it?.id ?? "" })} /></td>
            <td className="amount"><input aria-label={tl("Line {n} quantity", { n: i + 1 })} inputMode="decimal" value={r.quantity} onChange={(e) => upd(r.key, { quantity: e.target.value })} />
              {parsed[i].item && <span className="muted small"> {parsed[i].item!.unitCode}</span>}</td>
            <td style={{ width: 140 }}><input aria-label={tl("Line {n} batch", { n: i + 1 })} value={r.batchNo} disabled={!parsed[i].item?.trackBatch} placeholder={parsed[i].item?.trackBatch ? tl("FEFO") : ""}
              onChange={(e) => upd(r.key, { batchNo: e.target.value })} maxLength={40} /></td>
            {serialised && <td>{parsed[i].item?.trackSerial && <SerialPick itemId={r.itemId} warehouseId={from || null} ariaLabel={tl("Line {n} serials", { n: i + 1 })} value={r.serials}
              onChange={(v) => upd(r.key, { serials: v })} needed={parsed[i].q} />}</td>}
            <td className="num muted">{parsed[i].item ? qtyFmt(parsed[i].item!.onHand) : ""}</td>
            <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
          </tr>
        ))}</tbody>
      </table></div>
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank()])}>{tl("+ Add line")}</Button></div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button></div>
    </div>
  );
}
