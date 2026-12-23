"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { Item } from "@/lib/types";
import type { PurchaseContract } from "@/lib/enterpriseP3Types";
import { Alert, Button, Field } from "./ui";
import { AccountSelect, BranchSelect, defaultBranchId, purchaseAccounts, SupplierSelect, useSuppliers } from "./purchasing";
import { ItemSelect, LineUnitInput, useItems } from "./inventory";
import { GST_RATES } from "./PurchaseOrderForm";
import { useT } from "@/lib/i18n";

type Row = { key: number; itemId: string; description: string; accountId: string; quantity: string; uom: string; rate: string; gstRate: string };
let k = 0;
const blank = (): Row => ({ key: ++k, itemId: "", description: "", accountId: "", quantity: "", uom: "NOS", rate: "", gstRate: "18" });
const plusYear = (d: string) => { const x = new Date(`${d}T00:00:00Z`); x.setUTCFullYear(x.getUTCFullYear() + 1); x.setUTCDate(x.getUTCDate() - 1); return x.toISOString().slice(0, 10); };

export function PurchaseContractForm({ existing, onSaved }: { existing?: PurchaseContract; onSaved: (p: PurchaseContract) => void }) {
  const tl = useT();
  const c = useCompany();
  const { suppliers } = useSuppliers();
  const today = todayIso();
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [supplierId, setSupplierId] = useState(existing?.supplierId ?? "");
  const [contractDate, setContractDate] = useState(existing?.contractDate ?? today);
  const [validFrom, setValidFrom] = useState(existing?.validFrom ?? today);
  const [validTo, setValidTo] = useState(existing?.validTo ?? plusYear(today));
  const [supplierReference, setRef] = useState(existing?.supplierReference ?? "");
  const [terms, setTerms] = useState(existing?.terms ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [rows, setRows] = useState<Row[]>(() => existing ? existing.lines.map((l) => ({ key: ++k, itemId: l.itemId ?? "", description: l.description, accountId: l.accountId ?? "",
    quantity: String(l.quantity), uom: l.uom, rate: String(l.rate), gstRate: String(l.gstRate) })) : [blank()]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const accounts = purchaseAccounts(c.accounts);
  const { items } = useItems();
  const itemOf = (r: Row) => items.find((i) => i.id === r.itemId);
  const upd = (key: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const pickItem = (r: Row, it: Item | null) => upd(r.key, it ? {
    itemId: it.id, description: r.description.trim() ? r.description : it.name, uom: it.unitCode, rate: it.purchaseRate !== null && !r.rate ? String(it.purchaseRate) : r.rate,
    gstRate: String(it.gstRate), accountId: (it.type === "Stock" ? "" : it.expenseAccountId) ?? r.accountId,
  } : { itemId: "" });
  const parsed = rows.map((r) => ({ q: parseDecimal(r.quantity, 3), rate: parseDecimal(r.rate, 4), gst: Number(r.gstRate) }));
  const amounts = parsed.map((p) => (p.q && p.rate !== null ? lineAmount(p.q, p.rate) : 0));

  const save = () => {
    if (!supplierId) return act.setError(tl("Choose a supplier."));
    if (validTo < validFrom) return act.setError(tl("The contract must end on or after its start date."));
    for (const [i, r] of rows.entries()) {
      if (!r.description.trim()) return act.setError(tl("Line {n}: description is required.", { n: i + 1 }));
      if (!r.accountId && itemOf(r)?.type !== "Stock") return act.setError(tl("Line {n}: choose the account to debit on receipt.", { n: i + 1 }));
      if (!parsed[i].q) return act.setError(tl("Line {n}: quantity must be positive (max 3 decimals).", { n: i + 1 }));
      if (parsed[i].rate === null) return act.setError(tl("Line {n}: rate is required (max 4 decimals).", { n: i + 1 }));
    }
    void act.run(async () => {
      const body = { branchId, supplierId, contractDate, validFrom, validTo, supplierReference: supplierReference || null, terms: terms || null, notes: notes || null,
        lines: rows.map((r, i) => ({ description: r.description.trim(), itemId: r.itemId || null, accountId: itemOf(r)?.type === "Stock" ? null : r.accountId || null,
          uom: r.uom || "NOS", quantity: parsed[i].q, rate: parsed[i].rate, gstRate: parsed[i].gst })) };
      onSaved(existing
        ? await api<PurchaseContract>(`${c.base}/purchase-contracts/${existing.id}`, { method: "PUT", body })
        : await api<PurchaseContract>(`${c.base}/purchase-contracts`, { method: "POST", body, headers: { "Idempotency-Key": key.current } }));
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} />
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <Field label="Contract date"><input type="date" value={contractDate} onChange={(e) => setContractDate(e.target.value)} /></Field>
        <Field label="Supplier reference"><input value={supplierReference} onChange={(e) => setRef(e.target.value)} maxLength={100} /></Field>
        <Field label="Valid from"><input type="date" value={validFrom} onChange={(e) => setValidFrom(e.target.value)} /></Field>
        <Field label="Valid to"><input type="date" value={validTo} min={validFrom} onChange={(e) => setValidTo(e.target.value)} /></Field>
        <Field label="Terms" wide><textarea value={terms} onChange={(e) => setTerms(e.target.value)} maxLength={2000} placeholder={tl("Price basis, delivery schedule, penalties")} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div></div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 180 }}>{tl("Item")}</th><th style={{ minWidth: 200 }}>{tl("Description")}</th><th style={{ minWidth: 200 }}>{tl("Debit account")}</th><th className="num">{tl("Agreed qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("Rate")}</th><th>{tl("GST %")}</th><th className="num">{tl("Value")}</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={r.key}>
            <td className="muted">{i + 1}</td>
            <td><ItemSelect ariaLabel={tl("Line {n} item", { n: i + 1 })} value={r.itemId} items={items} allowNone onChange={(it) => pickItem(r, it)} /></td>
            <td><input aria-label={tl("Line {n} description", { n: i + 1 })} value={r.description} onChange={(e) => upd(r.key, { description: e.target.value })} maxLength={500} /></td>
            <td>{itemOf(r)?.type === "Stock" ? <span className="small">{tl("Item's inventory ledger")}</span>
              : <AccountSelect ariaLabel={tl("Line {n} account", { n: i + 1 })} value={r.accountId} onChange={(v) => upd(r.key, { accountId: v })} accounts={accounts} />}</td>
            <td className="amount"><input aria-label={tl("Line {n} quantity", { n: i + 1 })} inputMode="decimal" value={r.quantity} aria-invalid={r.quantity !== "" && !parsed[i].q} onChange={(e) => upd(r.key, { quantity: e.target.value })} /></td>
            <td style={{ width: 80 }}><LineUnitInput ariaLabel={tl("Line {n} unit", { n: i + 1 })} item={itemOf(r)} value={r.uom} onChange={(uom) => upd(r.key, { uom })} /></td>
            <td className="amount"><input aria-label={tl("Line {n} rate", { n: i + 1 })} inputMode="decimal" value={r.rate} aria-invalid={r.rate !== "" && parsed[i].rate === null} onChange={(e) => upd(r.key, { rate: e.target.value })} /></td>
            <td style={{ width: 90 }}><select aria-label={tl("Line {n} GST rate", { n: i + 1 })} value={r.gstRate} onChange={(e) => upd(r.key, { gstRate: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></td>
            <td className="num">{amounts[i] ? money(amounts[i]) : ""}</td>
            <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
          </tr>
        ))}</tbody>
        <tfoot><tr><td colSpan={8}>{tl("Contract value (before GST)")}</td><td className="num"><strong>{money(amounts.reduce((a, b) => a + b, 0))}</strong></td><td /></tr></tfoot>
      </table></div>
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank()])}>{tl("+ Add line")}</Button></div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button>
        <span className="muted small">{tl("Rates, units and quantities are locked once the contract is submitted.")}</span></div>
    </div>
  );
}
