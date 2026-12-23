"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import { Alert, Button, Field } from "./ui";
import { AccountSelect, BranchSelect, defaultBranchId, purchaseAccounts } from "./purchasing";
import { useT } from "@/lib/i18n";

type Row = { key: number; description: string; quantity: string; uom: string; rate: string; accountId: string };
let k = 0;
const blank = (): Row => ({ key: ++k, description: "", quantity: "", uom: "NOS", rate: "", accountId: "" });

export function RequisitionForm({ existing, onSaved }: { existing?: Requisition; onSaved: (r: Requisition) => void }) {
  const tl = useT();
  const c = useCompany();
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [requisitionDate, setDate] = useState(existing?.requisitionDate ?? todayIso());
  const [requiredBy, setRequiredBy] = useState(existing?.requiredBy ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [rows, setRows] = useState<Row[]>(existing ? existing.lines.map((l) => ({ key: ++k, description: l.description, quantity: String(l.quantity), uom: l.uom, rate: String(l.estimatedRate), accountId: l.accountId ?? "" })) : [blank()]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const accounts = purchaseAccounts(c.accounts);
  const upd = (key: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const parsed = rows.map((r) => ({ q: parseDecimal(r.quantity, 3), rate: r.rate.trim() === "" ? 0 : parseDecimal(r.rate, 4) }));
  const total = parsed.reduce((a, p) => a + (p.q && p.rate !== null ? lineAmount(p.q, p.rate) : 0), 0);

  const save = () => {
    for (const [i, r] of rows.entries()) {
      if (!r.description.trim()) return act.setError(tl("Line {n}: description is required.", { n: i + 1 }));
      if (!parsed[i].q) return act.setError(tl("Line {n}: quantity must be a positive number (max 3 decimals).", { n: i + 1 }));
      if (parsed[i].rate === null) return act.setError(tl("Line {n}: estimated rate is invalid (max 4 decimals).", { n: i + 1 }));
    }
    void act.run(async () => {
      const body = { branchId, requisitionDate, requiredBy: requiredBy || null, notes: notes || null,
        lines: rows.map((r, i) => ({ description: r.description.trim(), quantity: parsed[i].q, uom: r.uom || "NOS", estimatedRate: parsed[i].rate ?? 0, accountId: r.accountId || null })) };
      onSaved(existing
        ? await api<Requisition>(`${c.base}/purchase-requisitions/${existing.id}`, { method: "PUT", body })
        : await api<Requisition>(`${c.base}/purchase-requisitions`, { method: "POST", body, headers: { "Idempotency-Key": key.current } }));
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <Field label="Requisition date"><input type="date" value={requisitionDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Required by"><input type="date" value={requiredBy} min={requisitionDate} onChange={(e) => setRequiredBy(e.target.value)} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} placeholder={tl("Purpose, specifications, preferred vendor…")} /></Field>
      </div></div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 220 }}>{tl("Item / description")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("Est. rate")}</th><th style={{ minWidth: 200 }}>{tl("Expense / asset account")}</th><th className="num">{tl("Est. value")}</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={r.key}>
            <td className="muted">{i + 1}</td>
            <td><input aria-label={tl("Line {n} description", { n: i + 1 })} value={r.description} onChange={(e) => upd(r.key, { description: e.target.value })} maxLength={500} /></td>
            <td className="amount"><input aria-label={tl("Line {n} quantity", { n: i + 1 })} inputMode="decimal" value={r.quantity} aria-invalid={r.quantity !== "" && !parsed[i].q} onChange={(e) => upd(r.key, { quantity: e.target.value })} /></td>
            <td style={{ width: 90 }}><input aria-label={tl("Line {n} unit", { n: i + 1 })} value={r.uom} onChange={(e) => upd(r.key, { uom: e.target.value.toUpperCase() })} maxLength={20} /></td>
            <td className="amount"><input aria-label={tl("Line {n} rate", { n: i + 1 })} inputMode="decimal" value={r.rate} aria-invalid={parsed[i].rate === null} onChange={(e) => upd(r.key, { rate: e.target.value })} /></td>
            <td><AccountSelect ariaLabel={tl("Line {n} account", { n: i + 1 })} value={r.accountId} onChange={(v) => upd(r.key, { accountId: v })} accounts={accounts} /></td>
            <td className="num">{parsed[i].q && parsed[i].rate !== null ? money(lineAmount(parsed[i].q!, parsed[i].rate!)) : ""}</td>
            <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
          </tr>
        ))}</tbody>
        <tfoot><tr><td colSpan={6}>{tl("Estimated total")}</td><td className="num">{money(total)}</td><td /></tr></tfoot>
      </table></div>
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank()])}>{tl("+ Add line")}</Button></div>
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button></div>
    </div>
  );
}
