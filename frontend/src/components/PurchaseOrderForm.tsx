"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { PurchaseOrder, Requisition } from "@/lib/types";
import type { PurchaseContract } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Field } from "./ui";
import { AccountSelect, BranchSelect, defaultBranchId, purchaseAccounts, SupplierSelect, useSuppliers } from "./purchasing";
import { ItemSelect, LineUnitInput, useItems } from "./inventory";
import type { Item } from "@/lib/types";

export const GST_RATES = [0, 0.1, 0.25, 1, 1.5, 3, 5, 6, 7.5, 12, 18, 28, 40];

type Row = { key: number; itemId: string; requisitionLineId: string | null; contractLineId: string | null; description: string; accountId: string; quantity: string; uom: string; rate: string; gstRate: string };
let k = 0;
const blank = (): Row => ({ key: ++k, itemId: "", requisitionLineId: null, contractLineId: null, description: "", accountId: "", quantity: "", uom: "NOS", rate: "", gstRate: "18" });

/** Mirrors the server: intra-state splits GST into CGST+SGST rounded separately. */
export function gstPreview(taxable: number, rate: number, inter: boolean) {
  if (inter) return lineAmount(taxable, rate / 100);
  return 2 * lineAmount(taxable, rate / 200);
}

export function PurchaseOrderForm({ existing, requisition, contract, onSaved }: { existing?: PurchaseOrder; requisition?: Requisition; contract?: PurchaseContract; onSaved: (p: PurchaseOrder) => void }) {
  const c = useCompany();
  const { suppliers } = useSuppliers();
  const [branchId, setBranchId] = useState(existing?.branchId ?? requisition?.branchId ?? contract?.branchId ?? defaultBranchId(c.branches));
  const [supplierId, setSupplierId] = useState(existing?.supplierId ?? contract?.supplierId ?? "");
  const [orderDate, setOrderDate] = useState(existing?.orderDate ?? todayIso());
  const [expectedDate, setExpected] = useState(existing?.expectedDate ?? requisition?.requiredBy ?? "");
  const [terms, setTerms] = useState(existing?.terms ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? (requisition ? `From requisition ${requisition.number}` : contract ? `Release against contract ${contract.number}` : ""));
  const [rows, setRows] = useState<Row[]>(() => {
    if (existing) return existing.lines.map((l) => ({ key: ++k, itemId: l.itemId ?? "", requisitionLineId: l.requisitionLineId, contractLineId: l.contractLineId ?? null, description: l.description, accountId: l.accountId, quantity: String(l.quantity), uom: l.uom, rate: String(l.rate), gstRate: String(l.gstRate) }));
    if (requisition) return requisition.lines.filter((l) => l.quantity > l.orderedQuantity).map((l) => ({
      key: ++k, itemId: "", requisitionLineId: l.id, contractLineId: null, description: l.description, accountId: l.accountId ?? "", quantity: String(Number((l.quantity - l.orderedQuantity).toFixed(3))),
      uom: l.uom, rate: l.estimatedRate ? String(l.estimatedRate) : "", gstRate: "18" }));
    if (contract) return contract.lines.filter((l) => l.remainingQuantity > 0).map((l) => ({
      key: ++k, itemId: l.itemId ?? "", requisitionLineId: null, contractLineId: l.id, description: l.description, accountId: l.accountId ?? "",
      quantity: String(l.remainingQuantity), uom: l.uom, rate: String(l.rate), gstRate: String(l.gstRate) }));
    return [blank()];
  });
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const accounts = purchaseAccounts(c.accounts);
  const { items } = useItems();
  const itemOf = (r: Row) => items.find((i) => i.id === r.itemId);
  const pickItem = (r: Row, it: Item | null) => upd(r.key, it ? {
    itemId: it.id, description: r.description.trim() ? r.description : it.name, uom: it.unitCode, rate: it.purchaseRate !== null && !r.rate ? String(it.purchaseRate) : r.rate,
    gstRate: String(it.gstRate), accountId: (it.type === "Stock" ? it.inventoryAccountId : it.expenseAccountId) ?? r.accountId,
  } : { itemId: "" });
  const accountName = (id: string | null) => { const a = c.accounts.find((x) => x.id === id); return a ? `${a.code} · ${a.name}` : "Item's inventory ledger"; };
  const upd = (key: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));

  const supplier = suppliers.find((s) => s.id === supplierId);
  const ourState = c.branches.find((b) => b.id === branchId)?.stateCode || c.company.stateCode;
  const inter = !!supplier?.stateCode && !!ourState && supplier.stateCode !== ourState;
  const parsed = rows.map((r) => ({ q: parseDecimal(r.quantity, 3), rate: parseDecimal(r.rate, 4), gst: Number(r.gstRate) }));
  const amounts = parsed.map((p) => (p.q && p.rate !== null ? lineAmount(p.q, p.rate) : 0));
  const taxable = amounts.reduce((a, b) => a + b, 0);
  const tax = amounts.reduce((a, v, i) => a + gstPreview(v, parsed[i].gst, inter), 0);

  const save = () => {
    if (!supplierId) return act.setError("Choose a supplier.");
    for (const [i, r] of rows.entries()) {
      if (!r.description.trim()) return act.setError(`Line ${i + 1}: description is required.`);
      if (!r.accountId && itemOf(r)?.type !== "Stock") return act.setError(`Line ${i + 1}: choose the account to debit on receipt.`);
      const it = itemOf(r);
      if (it && !it.allowsFraction && parsed[i].q && parsed[i].q !== Math.trunc(parsed[i].q!)) return act.setError(`Line ${i + 1}: ${it.unitCode} takes whole numbers only.`);
      if (!parsed[i].q) return act.setError(`Line ${i + 1}: quantity must be positive (max 3 decimals).`);
      if (parsed[i].rate === null) return act.setError(`Line ${i + 1}: rate is required (max 4 decimals).`);
    }
    void act.run(async () => {
      const body = { branchId, supplierId, orderDate, expectedDate: expectedDate || null, terms: terms || null, notes: notes || null,
        lines: rows.map((r, i) => ({ requisitionLineId: r.requisitionLineId, contractLineId: r.contractLineId, description: r.description.trim(), accountId: r.accountId || itemOf(r)?.inventoryAccountId, quantity: parsed[i].q, uom: r.uom || "NOS", rate: parsed[i].rate, gstRate: parsed[i].gst, itemId: r.itemId || null })) };
      onSaved(existing
        ? await api<PurchaseOrder>(`${c.base}/purchase-orders/${existing.id}`, { method: "PUT", body })
        : await api<PurchaseOrder>(`${c.base}/purchase-orders`, { method: "POST", body, headers: { "Idempotency-Key": key.current } }));
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} disabled={!!contract || rows.some((r) => r.contractLineId)} />
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing || !!requisition || !!contract} />
        <Field label="Order date"><input type="date" value={orderDate} onChange={(e) => setOrderDate(e.target.value)} /></Field>
        <Field label="Expected delivery"><input type="date" value={expectedDate} min={orderDate} onChange={(e) => setExpected(e.target.value)} /></Field>
        <Field label="Terms" wide><textarea value={terms} onChange={(e) => setTerms(e.target.value)} maxLength={2000} placeholder="Delivery, payment and warranty terms" /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        {supplier && <p className="muted small">GST: {inter ? "inter-state supply (IGST)" : "intra-state supply (CGST + SGST)"}{!supplier.stateCode && " — supplier has no state code; treated as intra-state"}.</p>}
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 180 }}>Item</th><th style={{ minWidth: 200 }}>Description</th><th style={{ minWidth: 200 }}>Debit account</th><th className="num">Qty</th><th>UoM</th><th className="num">Rate</th><th>GST %</th><th className="num">Taxable</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={r.key}>
            <td className="muted">{i + 1}</td>
            <td>{r.contractLineId ? <span className="small" title="Item, rate, unit and GST come from the contract">{itemOf(r)?.name ?? "—"} <Badge tone="info">Contract</Badge></span> : <ItemSelect ariaLabel={`Line ${i + 1} item`} value={r.itemId} items={items} allowNone onChange={(it) => pickItem(r, it)} />}</td>
            <td><input aria-label={`Line ${i + 1} description`} value={r.description} onChange={(e) => upd(r.key, { description: e.target.value })} maxLength={500} /></td>
            <td>{itemOf(r)?.type === "Stock" ? <span className="small" title="Stock items always debit their inventory ledger">{accountName(itemOf(r)!.inventoryAccountId)}</span>
              : <AccountSelect ariaLabel={`Line ${i + 1} account`} value={r.accountId} onChange={(v) => upd(r.key, { accountId: v })} accounts={accounts} />}</td>
            <td className="amount"><input aria-label={`Line ${i + 1} quantity`} inputMode="decimal" value={r.quantity} aria-invalid={r.quantity !== "" && !parsed[i].q} onChange={(e) => upd(r.key, { quantity: e.target.value })} /></td>
            <td style={{ width: 80 }}><LineUnitInput ariaLabel={`Line ${i + 1} unit`} item={itemOf(r)} value={r.uom} onChange={(uom) => upd(r.key, { uom })} /></td>
            <td className="amount"><input aria-label={`Line ${i + 1} rate`} inputMode="decimal" value={r.rate} readOnly={!!r.contractLineId} aria-invalid={r.rate !== "" && parsed[i].rate === null} onChange={(e) => upd(r.key, { rate: e.target.value })} /></td>
            <td style={{ width: 90 }}><select aria-label={`Line ${i + 1} GST rate`} disabled={!!r.contractLineId} value={r.gstRate} onChange={(e) => upd(r.key, { gstRate: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></td>
            <td className="num">{amounts[i] ? money(amounts[i]) : ""}</td>
            <td><button className="icon-btn" aria-label={`Remove line ${i + 1}`} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
          </tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={8}>Taxable value</td><td className="num">{money(taxable)}</td><td /></tr>
          <tr><td colSpan={8}>GST (estimate)</td><td className="num">{money(tax)}</td><td /></tr>
          <tr><td colSpan={8}>Order total</td><td className="num"><strong>{money(taxable + tax)}</strong></td><td /></tr>
        </tfoot>
      </table></div>
        {!requisition && !contract && <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank()])}>+ Add line</Button></div>}
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? "Save changes" : "Save draft"}</Button>
        <span className="muted small">Totals are calculated by the server when saved.</span></div>
    </div>
  );
}
