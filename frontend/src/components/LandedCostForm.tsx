"use client";
import { useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { LANDED_COST_KINDS, type GoodsReceipt, type LandedCost, type Paged, type SupplierInvoice } from "@/lib/types";
import { Alert, Button, Field } from "./ui";
import { AccountSelect } from "./purchasing";
import { useT } from "@/lib/i18n";

type Kind = (typeof LANDED_COST_KINDS)[number];
type Charge = { key: number; kind: Kind; description: string; amount: string };
let k = 0;
const blank = (): Charge => ({ key: ++k, kind: "Freight", description: "", amount: "" });
/** Ledgers a landed-cost charge may be credited from: the clearing ledger (default) or an expense/asset ledger that is not stock, tax or a control account. */
const NOT_CHARGE = new Set(["Inventory", "Receivable", "Payable", "GrniClearing", "TaxInput", "TaxOutput", "InputCgst", "InputSgst", "InputIgst", "OutputCgst", "OutputSgst",
  "OutputIgst", "RetainedEarnings", "OpeningBalance", "GoodsInTransit", "TdsPayable", "TdsReceivable", "CostOfGoodsSold"]);

/** Landed cost voucher draft: charges, the goods receipts they are apportioned over, and the basis. */
export function LandedCostForm({ existing, onSaved }: { existing?: LandedCost; onSaved: (v: LandedCost) => void }) {
  const tl = useT();
  const c = useCompany();
  const branches = c.branches.filter((b) => b.isActive);
  const [branchId, setBranchId] = useState(existing?.branchId ?? branches.find((b) => b.isHeadOffice)?.id ?? branches[0]?.id ?? "");
  const [voucherDate, setDate] = useState(existing?.voucherDate ?? todayIso());
  const [basis, setBasis] = useState<LandedCost["basis"]>(existing?.basis ?? "Value");
  const [chargeAccountId, setAccount] = useState(existing?.chargeAccountId ?? "");
  const [invoiceId, setInvoiceId] = useState(existing?.supplierInvoiceId ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [charges, setCharges] = useState<Charge[]>(() => existing ? existing.charges.map((x) => ({ key: ++k, kind: x.kind, description: x.description, amount: String(x.amount) })) : [blank()]);
  const [grns, setGrns] = useState<string[]>(existing?.receipts.map((r) => r.goodsReceiptId) ?? []);
  const { data: receipts } = useApi<Paged<GoodsReceipt>>(`${c.base}/goods-receipts${qs({ status: "Posted", pageSize: 200 })}`);
  const { data: invoices } = useApi<Paged<SupplierInvoice>>(c.has("purchase.view") ? `${c.base}/supplier-invoices${qs({ status: "Posted", pageSize: 200 })}` : null);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const upd = (key: number, p: Partial<Charge>) => setCharges((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const parsed = charges.map((x) => parseDecimal(x.amount, 2));
  const total = sumPaise(parsed.map((x) => x ?? 0));
  const branchGrns = (receipts?.items ?? []).filter((g) => g.branchId === branchId && g.receiptDate <= voucherDate);
  const accounts = c.accounts.filter((a) => !a.isGroup && a.isActive && !NOT_CHARGE.has(a.subtype) && (a.type === "Expense" || a.type === "Asset" || a.type === "Liability"));

  const save = () => {
    if (!branchId) return act.setError(tl("Choose a branch."));
    for (const [i, x] of parsed.entries()) if (!x || x <= 0) return act.setError(tl("Charge {n}: enter an amount in rupees and paise.", { n: i + 1 }));
    if (grns.length === 0) return act.setError(tl("Choose at least one goods receipt to apportion the charges over."));
    void act.run(async () => {
      const body = { branchId, voucherDate, basis, chargeAccountId: chargeAccountId || null, supplierInvoiceId: invoiceId || null, notes: notes.trim() || null,
        charges: charges.map((x, i) => ({ kind: x.kind, description: x.description.trim() || null, amount: parsed[i] })), goodsReceiptIds: grns };
      onSaved(existing
        ? await api<LandedCost>(`${c.base}/landed-costs/${existing.id}`, { method: "PUT", body })
        : await api<LandedCost>(`${c.base}/landed-costs`, { method: "POST", body, headers: { "Idempotency-Key": key.current } }));
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <Field label="Branch"><select aria-label={tl("Branch")} value={branchId} disabled={!!existing} onChange={(e) => { setBranchId(e.target.value); setGrns([]); }}>
          {branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
        <Field label="Voucher date"><input type="date" aria-label={tl("Voucher date")} value={voucherDate} onChange={(e) => setDate(e.target.value)} /></Field>
        <Field label="Apportion by"><select aria-label={tl("Apportion by")} value={basis} onChange={(e) => setBasis(e.target.value as LandedCost["basis"])}>
          <option value="Value">{tl("Value of the goods received")}</option><option value="Quantity">{tl("Quantity received (stock units)")}</option></select></Field>
        <AccountSelect label={tl("Credit ledger (charges booked to)")} ariaLabel={tl("Charge ledger")} value={chargeAccountId} onChange={setAccount} accounts={accounts} />
        <Field label="Service bill (optional)"><select aria-label={tl("Service supplier invoice")} value={invoiceId} onChange={(e) => setInvoiceId(e.target.value)}>
          <option value="">{tl("— Separate bill / none —")}</option>
          {(invoices?.items ?? []).filter((x) => x.branchId === branchId).map((x) => <option key={x.id} value={x.id}>{x.number} · {x.supplierName} · {x.supplierInvoiceNumber} · {money(x.totalAmount)}</option>)}
        </select></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        <p className="muted small">{tl("Leave the credit ledger blank to use Landed Cost Clearing — book the freight forwarder's or customs bill to that ledger, then pick the bill here so the voucher can never apportion more than was billed.")}</p>
      </div></div>
      <div className="card"><div className="card-body"><h2>{tl("Charges")}</h2></div>
        <div className="table-wrap"><table className="lines-table">
          <thead><tr><th>#</th><th>{tl("Kind")}</th><th>{tl("Description")}</th><th className="num">{tl("Amount")}</th><th /></tr></thead>
          <tbody>{charges.map((x, i) => (
            <tr key={x.key}><td className="muted">{i + 1}</td>
              <td><select aria-label={tl("Charge {n} kind", { n: i + 1 })} value={x.kind} onChange={(e) => upd(x.key, { kind: e.target.value as Kind })}>{LANDED_COST_KINDS.map((y) => <option key={y} value={y}>{tl(y)}</option>)}</select></td>
              <td><input aria-label={tl("Charge {n} description", { n: i + 1 })} value={x.description} onChange={(e) => upd(x.key, { description: e.target.value })} maxLength={200} /></td>
              <td className="amount"><input aria-label={tl("Charge {n} amount", { n: i + 1 })} inputMode="decimal" value={x.amount} aria-invalid={x.amount !== "" && parsed[i] === null} onChange={(e) => upd(x.key, { amount: e.target.value })} /></td>
              <td><button className="icon-btn" aria-label={tl("Remove charge {n}", { n: i + 1 })} disabled={charges.length <= 1} onClick={() => setCharges(charges.filter((y) => y.key !== x.key))}>✕</button></td></tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={3}>{tl("Total charges")}</td><td className="num"><strong>{money(total)}</strong></td><td /></tr></tfoot>
        </table></div>
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setCharges([...charges, blank()])}>{tl("+ Add charge")}</Button></div>
      </div>
      <div className="card"><div className="card-body"><h2>{tl("Goods receipts")}</h2><p className="muted small">{tl("Posted receipts of this branch dated on or before the voucher.")}</p></div>
        {branchGrns.length === 0 ? <div className="card-body muted">{tl("No posted goods receipts.")}</div> : <div className="table-wrap"><table>
          <thead><tr><th /><th>{tl("Receipt")}</th><th>{tl("Date")}</th><th>{tl("Supplier")}</th><th>{tl("Warehouse")}</th><th className="num">{tl("Value")}</th></tr></thead>
          <tbody>{branchGrns.map((g) => (
            <tr key={g.id}><td><input type="checkbox" aria-label={tl("Include {number}", { number: g.number })} checked={grns.includes(g.id)}
              onChange={(e) => setGrns(e.target.checked ? [...grns, g.id] : grns.filter((x) => x !== g.id))} /></td>
              <td className="mono">{g.number}</td><td>{date(g.receiptDate)}</td><td>{g.supplierName}</td><td className="mono">{g.warehouseCode}</td><td className="num">{money(g.totalAmount)}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button>
        <span className="muted small">{tl("Nothing is posted until an approver posts the voucher; the draft shows a preview of the apportionment.")}</span></div>
    </div>
  );
}
