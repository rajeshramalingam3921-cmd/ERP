"use client";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useMemo, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date as fmtDate, lineAmount, money, parseDecimal, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GoodsReceipt, Paged, SupplierInvoice } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { AccountSelect, BranchSelect, defaultBranchId, purchaseAccounts, SupplierSelect, useSuppliers } from "@/components/purchasing";
import { GST_RATES, gstPreview } from "@/components/PurchaseOrderForm";
import { useTdsSections } from "@/components/tax";
import { useT } from "@/lib/i18n";

type Matched = { grnLineId: string; selected: boolean; qty: string; rate: string; gst: string };
type Direct = { key: number; accountId: string; description: string; qty: string; rate: string; gst: string };
let k = 0;
const blankDirect = (): Direct => ({ key: ++k, accountId: "", description: "", qty: "1", rate: "", gst: "18" });

function NewInvoice() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { suppliers } = useSuppliers();
  const [supplierId, setSupplierId] = useState(useSearchParams().get("supplier") ?? "");
  const [branchId, setBranchId] = useState(defaultBranchId(c.branches));
  const [number, setNumber] = useState("");
  const [invoiceDate, setInvoiceDate] = useState(todayIso());
  const [postingDate, setPostingDate] = useState(todayIso());
  const [dueDate, setDueDate] = useState("");
  const [notes, setNotes] = useState("");
  const [tds, setTds] = useState("");          // "" = supplier default, "none" = do not deduct, else a section id
  const [waiver, setWaiver] = useState("");
  const { sections } = useTdsSections();
  const [matched, setMatched] = useState<Record<string, Matched>>({});
  const [direct, setDirect] = useState<Direct[]>([]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const { data: grns, loading } = useApi<Paged<GoodsReceipt>>(supplierId ? `${c.base}/goods-receipts${qs({ supplierId, status: "Posted", pageSize: 200 })}` : null);

  const openLines = useMemo(() => (grns?.items ?? []).filter((g) => g.branchId === branchId).flatMap((g) => g.lines
    .filter((l) => l.quantity > l.invoicedQuantity)
    .map((l) => ({ g, l, open: Number((l.quantity - l.invoicedQuantity).toFixed(3)) }))), [grns, branchId]);
  const m = (id: string, open: number, rate: number, gst: number): Matched => matched[id] ?? { grnLineId: id, selected: false, qty: String(open), rate: String(rate), gst: String(gst) };
  const setM = (id: string, cur: Matched, patch: Partial<Matched>) => setMatched({ ...matched, [id]: { ...cur, ...patch } });

  const supplier = suppliers.find((s) => s.id === supplierId);
  const ourState = c.branches.find((b) => b.id === branchId)?.stateCode || c.company.stateCode;
  const inter = !!supplier?.stateCode && !!ourState && supplier.stateCode !== ourState;

  const chosen = openLines.map((x) => ({ x, v: m(x.l.id, x.open, x.l.rate, x.l.gstRate) })).filter((y) => y.v.selected);
  const rowsForTotal = [
    ...chosen.map(({ v }) => ({ q: parseDecimal(v.qty, 3), r: parseDecimal(v.rate, 4), g: Number(v.gst) })),
    ...direct.map((d) => ({ q: parseDecimal(d.qty, 3), r: parseDecimal(d.rate, 4), g: Number(d.gst) })),
  ];
  const taxable = rowsForTotal.reduce((a, r) => a + (r.q && r.r !== null ? lineAmount(r.q, r.r) : 0), 0);
  const tax = rowsForTotal.reduce((a, r) => a + (r.q && r.r !== null ? gstPreview(lineAmount(r.q, r.r), r.g, inter) : 0), 0);
  const accounts = purchaseAccounts(c.accounts);

  const save = (post: boolean) => {
    if (!supplierId) return act.setError(tl("Choose a supplier."));
    if (!number.trim()) return act.setError(tl("Enter the supplier's invoice number."));
    if (chosen.length + direct.length === 0) return act.setError(tl("Select received goods to invoice, or add a direct expense line."));
    for (const { x, v } of chosen) {
      const q = parseDecimal(v.qty, 3);
      if (!q || q > x.open) return act.setError(tl("{number} line {n}: quantity must be between 0 and {open}.", { number: x.g.number, n: x.l.lineNo, open: qtyFmt(x.open) }));
      if (parseDecimal(v.rate, 4) === null) return act.setError(tl("{number} line {n}: invalid rate.", { number: x.g.number, n: x.l.lineNo }));
    }
    for (const [i, d] of direct.entries()) {
      if (!d.accountId || !d.description.trim()) return act.setError(tl("Direct line {n}: account and description are required.", { n: i + 1 }));
      if (!parseDecimal(d.qty, 3) || parseDecimal(d.rate, 4) === null) return act.setError(tl("Direct line {n}: invalid quantity or rate.", { n: i + 1 }));
    }
    const defaultSection = supplier?.tdsSectionId ?? null;
    if (tds === "none" && defaultSection && !waiver.trim()) return act.setError(tl("Give the reason TDS is not deducted (for example a lower-deduction certificate)."));
    const body = {
      branchId, supplierId, supplierInvoiceNumber: number.trim(), invoiceDate, postingDate, dueDate: dueDate || null, notes: notes || null,
      tdsSectionId: tds && tds !== "none" ? tds : null, deductTds: tds === "none" ? false : tds ? true : null, tdsWaiverReason: tds === "none" && waiver.trim() ? waiver.trim() : null,
      lines: [
        ...chosen.map(({ v }) => ({ goodsReceiptLineId: v.grnLineId, quantity: parseDecimal(v.qty, 3), rate: parseDecimal(v.rate, 4), gstRate: Number(v.gst) })),
        ...direct.map((d) => ({ accountId: d.accountId, description: d.description.trim(), quantity: parseDecimal(d.qty, 3), rate: parseDecimal(d.rate, 4), gstRate: Number(d.gst) })),
      ],
    };
    void act.run(async () => {
      let inv = await api<SupplierInvoice>(`${c.base}/supplier-invoices`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      if (post) inv = await api<SupplierInvoice>(`${c.base}/supplier-invoices/${inv.id}/post`, { method: "POST", body: {} });
      router.replace(`${c.path}/supplier-invoices/${inv.id}`);
    });
  };

  return (
    <>
      <PageHeader title="Record supplier invoice" subtitle="Match the bill to goods received (three-way match) or post direct expenses." />
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <SupplierSelect value={supplierId} onChange={(v) => { setSupplierId(v); setMatched({}); }} suppliers={suppliers} />
        <BranchSelect value={branchId} onChange={(v) => { setBranchId(v); setMatched({}); }} />
        <Field label="Supplier invoice number"><input value={number} onChange={(e) => setNumber(e.target.value)} maxLength={50} /></Field>
        <Field label="Invoice date"><input type="date" value={invoiceDate} onChange={(e) => setInvoiceDate(e.target.value)} /></Field>
        <Field label="Posting date"><input type="date" value={postingDate} min={invoiceDate} onChange={(e) => setPostingDate(e.target.value)} /></Field>
        <Field label="Due date" hint={supplier ? tl("Default: invoice date + {paymentTermsDays} days", { paymentTermsDays: supplier.paymentTermsDays }) : undefined}><input type="date" value={dueDate} min={invoiceDate} onChange={(e) => setDueDate(e.target.value)} /></Field>
        <Field label="TDS" hint="The amount is worked out when saved, from the section's rate and thresholds on the posting date.">
          <select aria-label={tl("TDS section")} value={tds} onChange={(e) => setTds(e.target.value)}>
            <option value="">{supplier?.tdsSectionId ? tl("Supplier default ({code})", { code: sections.find((x) => x.id === supplier.tdsSectionId)?.code ?? "TDS" }) : tl("No TDS (supplier has no section)")}</option>
            {sections.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            <option value="none">{tl("Do not deduct TDS")}</option>
          </select>
        </Field>
        {tds === "none" && supplier?.tdsSectionId && <Field label="Reason TDS is not deducted" hint="Needs purchase approval or tax management permission." wide>
          <textarea value={waiver} onChange={(e) => setWaiver(e.target.value)} maxLength={500} placeholder={tl("e.g. lower-deduction certificate number and validity")} />
        </Field>}
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div></div></div>

      {supplierId && <div className="card">
        <div className="card-head"><h2>{tl("Received, not yet invoiced")}</h2></div>
        {loading ? <Loading /> : openLines.length === 0 ? <div className="card-body muted">{tl("No open goods receipts for this supplier and branch.")}</div> : (
          <div className="table-wrap"><table className="lines-table">
            <thead><tr><th /><th>{tl("GRN")}</th><th>{tl("Description")}</th><th className="num">{tl("Open qty")}</th><th className="num">{tl("PO rate")}</th><th className="num" style={{ width: 120 }}>{tl("Invoice qty")}</th><th className="num" style={{ width: 130 }}>{tl("Invoice rate")}</th><th style={{ width: 90 }}>{tl("GST %")}</th><th className="num">{tl("Taxable")}</th></tr></thead>
            <tbody>{openLines.map((x) => {
              const v = m(x.l.id, x.open, x.l.rate, x.l.gstRate);
              const q = parseDecimal(v.qty, 3), r = parseDecimal(v.rate, 4);
              const diff = r !== null && r !== x.l.rate;
              return (
                <tr key={x.l.id}>
                  <td><input type="checkbox" aria-label={tl("Invoice {number} line {n}", { number: x.g.number, n: x.l.lineNo })} checked={v.selected} onChange={(e) => setM(x.l.id, v, { selected: e.target.checked })} /></td>
                  <td className="mono">{x.g.number}<div className="muted small">{fmtDate(x.g.receiptDate)}</div></td>
                  <td>{x.l.description}</td>
                  <td className="num">{qtyFmt(x.open)} {x.l.uom}</td>
                  <td className="num">{money(x.l.rate)}</td>
                  <td className="amount"><input aria-label={tl("Quantity {number} line {n}", { number: x.g.number, n: x.l.lineNo })} inputMode="decimal" disabled={!v.selected} value={v.qty} aria-invalid={v.selected && (!q || q > x.open)} onChange={(e) => setM(x.l.id, v, { qty: e.target.value })} /></td>
                  <td className="amount"><input aria-label={tl("Rate {number} line {n}", { number: x.g.number, n: x.l.lineNo })} inputMode="decimal" disabled={!v.selected} value={v.rate} aria-invalid={v.selected && r === null} onChange={(e) => setM(x.l.id, v, { rate: e.target.value })} />
                    {v.selected && diff && <div className="small" style={{ color: "var(--warn)" }}>{tl("≠ PO rate")}</div>}</td>
                  <td><select aria-label={tl("GST {number} line {n}", { number: x.g.number, n: x.l.lineNo })} disabled={!v.selected} value={v.gst} onChange={(e) => setM(x.l.id, v, { gst: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></td>
                  <td className="num">{v.selected && q && r !== null ? money(lineAmount(q, r)) : ""}</td>
                </tr>
              );
            })}</tbody>
          </table></div>
        )}
      </div>}

      <div className="card">
        <div className="card-head"><h2>{tl("Direct expense lines (no PO)")}</h2></div>
        {direct.length > 0 && <div className="table-wrap"><table className="lines-table">
          <thead><tr><th style={{ minWidth: 200 }}>{tl("Account")}</th><th style={{ minWidth: 200 }}>{tl("Description")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate")}</th><th>{tl("GST %")}</th><th className="num">{tl("Taxable")}</th><th /></tr></thead>
          <tbody>{direct.map((d, i) => {
            const q = parseDecimal(d.qty, 3), r = parseDecimal(d.rate, 4);
            const up = (p: Partial<Direct>) => setDirect(direct.map((x) => (x.key === d.key ? { ...x, ...p } : x)));
            return (
              <tr key={d.key}>
                <td><AccountSelect ariaLabel={tl("Direct line {n} account", { n: i + 1 })} value={d.accountId} onChange={(v) => up({ accountId: v })} accounts={accounts} /></td>
                <td><input aria-label={tl("Direct line {n} description", { n: i + 1 })} value={d.description} onChange={(e) => up({ description: e.target.value })} maxLength={500} /></td>
                <td className="amount"><input aria-label={tl("Direct line {n} quantity", { n: i + 1 })} inputMode="decimal" value={d.qty} onChange={(e) => up({ qty: e.target.value })} /></td>
                <td className="amount"><input aria-label={tl("Direct line {n} rate", { n: i + 1 })} inputMode="decimal" value={d.rate} onChange={(e) => up({ rate: e.target.value })} /></td>
                <td style={{ width: 90 }}><select aria-label={tl("Direct line {n} GST", { n: i + 1 })} value={d.gst} onChange={(e) => up({ gst: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></td>
                <td className="num">{q && r !== null ? money(lineAmount(q, r)) : ""}</td>
                <td><button className="icon-btn" aria-label={tl("Remove direct line {n}", { n: i + 1 })} onClick={() => setDirect(direct.filter((x) => x.key !== d.key))}>✕</button></td>
              </tr>
            );
          })}</tbody>
        </table></div>}
        <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setDirect([...direct, blankDirect()])}>{tl("+ Add direct line")}</Button></div>
      </div>

      <div className="card"><div className="card-body">
        <div className="totals">
          <span>{tl("Taxable")}{" "}<strong className="num">{money(taxable)}</strong></span>
          <span>{inter ? tl("IGST") : tl("CGST + SGST")}{" "}{tl("(estimate)")}{" "}<strong className="num">{money(tax)}</strong></span>
          <span>{tl("Total")}{" "}<strong className="num">{money(taxable + tax)}</strong></span>
        </div>
      </div></div>
      <div className="row gap-sm">
        <Button variant="primary" busy={act.busy} onClick={() => save(true)}>{tl("Save & post")}</Button>
        <Button busy={act.busy} onClick={() => save(false)}>{tl("Save draft")}</Button>
        <span className="muted small">{tl("Rate, GST or supply-type differences from the PO send the invoice for approval instead of posting.")}</span>
      </div>
    </>
  );
}

export default function NewSupplierInvoice() { return <Suspense fallback={<Loading />}><NewInvoice /></Suspense>; }
