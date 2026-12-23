"use client";
import { useEffect, useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { lineAmount, money, parseDecimal, sumPaise, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { Quotation, SalesOrder } from "@/lib/types";
import type { SalesContract, SalesContractDoc } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Field } from "./ui";
import { AccountSelect, BranchSelect, defaultBranchId } from "./purchasing";
import { GST_RATES, gstPreview } from "./PurchaseOrderForm";
import { CustomerSelect, incomeAccounts, SalespersonSelect, useCustomers, useSalespersons } from "./sales";
import { ItemSelect, LineUnitInput, useItems } from "./inventory";
import type { Item } from "@/lib/types";
import type { EnquiryQuoteResult, SalesEnquiry } from "@/lib/phase2DocTypes";
import { useT } from "@/lib/i18n";

type Row = { key: number; itemId: string; sourceLineId: string | null; contractLineId: string | null; description: string; hsnCode: string; accountId: string; quantity: string; uom: string; rate: string; discount: string; gstRate: string; incl: boolean };
let k = 0;
const blank = (accountId = ""): Row => ({ key: ++k, itemId: "", sourceLineId: null, contractLineId: null, description: "", hsnCode: "", accountId, quantity: "", uom: "NOS", rate: "", discount: "", gstRate: "18", incl: false });

/**
 * Mirrors the server: discount on gross rounded to paise, GST on the discounted (taxable) value. When the rate includes tax, the
 * net inclusive amount is kept and the tax backed out of it (equal CGST/SGST halves); discount is then shown tax-exclusive.
 */
export function priceLine(qty: number, rate: number, discountPct: number, gst: number, inter: boolean, inclusive = false) {
  const gross = lineAmount(qty, rate);
  const discount = lineAmount(gross, discountPct / 100);
  const net = sumPaise([gross, -discount]);
  if (!inclusive) return { gross, discount, taxable: net, tax: gstPreview(net, gst, inter) };
  const backedOut = sumPaise([net, -lineAmount(net * 100, 1 / (100 + gst))]);
  const tax = inter ? backedOut : 2 * lineAmount(backedOut, 0.5);
  const discountExcl = lineAmount(discount * 100, 1 / (100 + gst));
  return { gross: sumPaise([net, -tax, discountExcl]), discount: discountExcl, taxable: sumPaise([net, -tax]), tax };
}

type Kind = "quotation" | "order" | "contract";
const plusYear = (d: string) => { const x = new Date(`${d}T00:00:00Z`); x.setUTCFullYear(x.getUTCFullYear() + 1); x.setUTCDate(x.getUTCDate() - 1); return x.toISOString().slice(0, 10); };

/**
 * Draft form for quotations, sales orders and sales contracts (an order may start from a quotation or release a contract; a quotation
 * may start from a sales enquiry, and is then saved through the enquiry so the two are linked).
 */
export function SalesDocForm({ kind, existing, quotation, contract, enquiry, onSaved }: {
  kind: Kind; existing?: Quotation | SalesOrder | SalesContractDoc; quotation?: Quotation; contract?: SalesContract; enquiry?: SalesEnquiry; onSaved: (id: string) => void;
}) {
  const tl = useT();
  const c = useCompany();
  const { customers } = useCustomers();
  const { salespersons } = useSalespersons();
  const accounts = incomeAccounts(c.accounts);
  const defaultIncome = accounts[0]?.id ?? "";
  const src = existing ?? quotation;
  const so = kind === "order" ? (existing as SalesOrder | undefined) : undefined;
  const qt = kind === "quotation" ? (existing as Quotation | undefined) : undefined;
  const sc = kind === "contract" ? (existing as SalesContractDoc | undefined) : undefined;
  const [branchId, setBranchId] = useState(src?.branchId ?? contract?.branchId ?? enquiry?.branchId ?? defaultBranchId(c.branches));
  const [customerId, setCustomerId] = useState(src?.customerId ?? contract?.customerId ?? enquiry?.customerId ?? "");
  const [salespersonId, setSalespersonId] = useState(src?.salespersonId ?? contract?.salespersonId ?? enquiry?.salespersonId ?? "");
  const [pos, setPos] = useState(src?.placeOfSupply ?? contract?.placeOfSupply ?? "");
  const [docDate, setDocDate] = useState(qt?.quoteDate ?? so?.orderDate ?? sc?.contractDate ?? todayIso());
  const [secondDate, setSecondDate] = useState(qt?.validUntil ?? so?.expectedDeliveryDate ?? "");
  const [validFrom, setValidFrom] = useState(sc?.validFrom ?? todayIso());
  const [validTo, setValidTo] = useState(sc?.validTo ?? plusYear(todayIso()));
  const [customerRef, setCustomerRef] = useState(sc?.customerReference ?? "");
  const [poNumber, setPoNumber] = useState(so?.customerPoNumber ?? "");
  const [terms, setTerms] = useState(src?.terms ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? (quotation ? tl("From quotation {number}", { number: quotation.number }) : contract ? tl("Release against contract {number}", { number: contract.number }) : enquiry ? tl("From enquiry {number}: {subject}", { number: enquiry.number, subject: enquiry.subject }) : ""));
  const [rows, setRows] = useState<Row[]>(() => !src && contract
    ? contract.lines.filter((l) => l.remainingQuantity > 0).map(({ line: l, remainingQuantity }) => ({ key: ++k, itemId: l.itemId ?? "", sourceLineId: null, contractLineId: l.id,
        description: l.description, hsnCode: l.hsnCode ?? "", accountId: l.accountId, quantity: String(remainingQuantity), uom: l.uom, rate: String(l.rate),
        discount: l.discountPercent ? String(l.discountPercent) : "", gstRate: String(l.gstRate), incl: l.priceIncludesTax }))
    : src
    ? src.lines.map((l) => ({ key: ++k, itemId: l.itemId ?? "", sourceLineId: existing ? l.sourceLineId : l.id, contractLineId: existing ? l.contractLineId ?? null : null, description: l.description, hsnCode: l.hsnCode ?? "", accountId: l.accountId,
        quantity: String(l.quantity), uom: l.uom, rate: String(l.rate), discount: l.discountPercent ? String(l.discountPercent) : "", gstRate: String(l.gstRate), incl: l.priceIncludesTax }))
    : enquiry
    ? enquiry.lines.map((l) => ({ ...blank(defaultIncome), itemId: l.itemId ?? "", description: l.description, quantity: String(l.quantity), uom: l.uom,
        rate: l.targetRate !== null ? String(l.targetRate) : "" }))
    : [blank(defaultIncome)]);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const upd = (key: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...p } : r)));
  const { items } = useItems();
  const itemOf = (r: Row) => items.find((i) => i.id === r.itemId);
  const pickItem = (r: Row, it: Item | null) => upd(r.key, it ? {
    itemId: it.id, description: r.description.trim() ? r.description : it.name, hsnCode: it.hsnCode ?? r.hsnCode, uom: it.unitCode,
    rate: it.salesRate !== null && !r.rate ? String(it.salesRate) : r.rate, gstRate: String(it.gstRate), accountId: it.incomeAccountId ?? r.accountId,
  } : { itemId: "" });
  // Enquiry lines carry only the item; once items load, take HSN, GST, income account and (if no target rate) the selling rate from it.
  const enquiryFilled = useRef(false);
  useEffect(() => {
    if (!enquiry || enquiryFilled.current || items.length === 0) return;
    enquiryFilled.current = true;
    setRows((rs) => rs.map((r) => {
      const it = items.find((i) => i.id === r.itemId);
      return it ? { ...r, hsnCode: it.hsnCode ?? r.hsnCode, gstRate: String(it.gstRate), accountId: it.incomeAccountId ?? r.accountId,
        rate: r.rate || (it.salesRate !== null ? String(it.salesRate) : "") } : r;
    }));
  }, [enquiry, items]);
  const fromEnquiry = !!enquiry;
  const fromQuotation = kind === "order" && !!(quotation ?? so?.quotationId);
  const fromContract = kind === "order" && (!!contract || rows.some((r) => r.contractLineId));

  const customer = customers.find((x) => x.id === customerId);
  const ourState = c.branches.find((b) => b.id === branchId)?.stateCode || c.company.stateCode;
  const supply = pos || customer?.stateCode || "";
  const inter = !!supply && !!ourState && supply !== ourState;
  const parsed = rows.map((r) => ({ q: parseDecimal(r.quantity, 3), rate: parseDecimal(r.rate, 4), disc: r.discount === "" ? 0 : parseDecimal(r.discount, 2), gst: Number(r.gstRate) }));
  const priced = parsed.map((p, i) => (p.q && p.rate !== null && p.disc !== null && p.disc <= 100 ? priceLine(p.q, p.rate, p.disc, p.gst, inter, rows[i].incl) : null));
  const taxable = sumPaise(priced.map((x) => x?.taxable ?? 0));
  const tax = sumPaise(priced.map((x) => x?.tax ?? 0));
  const discount = sumPaise(priced.map((x) => x?.discount ?? 0));

  const chooseCustomer = (id: string) => {
    setCustomerId(id);
    const cu = customers.find((x) => x.id === id);
    if (cu?.salespersonId && !salespersonId) setSalespersonId(cu.salespersonId);
  };

  const save = () => {
    if (!customerId) return act.setError(tl("Choose a customer."));
    if (pos && !/^\d{2}$/.test(pos)) return act.setError(tl("Place of supply must be a two-digit state code."));
    if (kind === "contract" && validTo < validFrom) return act.setError(tl("The contract must end on or after its start date."));
    for (const [i, r] of rows.entries()) {
      if (!r.description.trim()) return act.setError(tl("Line {n}: description is required.", { n: i + 1 }));
      if (!r.accountId) return act.setError(tl("Line {n}: choose the income account.", { n: i + 1 }));
      if (!parsed[i].q) return act.setError(tl("Line {n}: quantity must be positive (max 3 decimals).", { n: i + 1 }));
      const it = itemOf(r);
      if (it && !it.allowsFraction && parsed[i].q !== Math.trunc(parsed[i].q!)) return act.setError(tl("Line {n}: {unitCode} takes whole numbers only.", { n: i + 1, unitCode: it.unitCode }));
      if (parsed[i].rate === null) return act.setError(tl("Line {n}: rate is required (max 4 decimals).", { n: i + 1 }));
      if (parsed[i].disc === null || (parsed[i].disc ?? 0) > 100) return act.setError(tl("Line {n}: discount must be 0–100% (max 2 decimals).", { n: i + 1 }));
    }
    void act.run(async () => {
      const lines = rows.map((r, i) => ({ sourceLineId: r.sourceLineId, contractLineId: r.contractLineId, accountId: r.accountId, description: r.description.trim(), hsnCode: r.hsnCode.trim() || null,
        quantity: parsed[i].q, uom: r.uom || "NOS", rate: parsed[i].rate, discountPercent: parsed[i].disc ?? 0, gstRate: parsed[i].gst, itemId: r.itemId || null, priceIncludesTax: r.incl }));
      const common = { branchId, customerId, salespersonId: salespersonId || null, placeOfSupply: pos || null, terms: terms || null, notes: notes || null, lines };
      const body = kind === "quotation"
        ? { ...common, quoteDate: docDate, validUntil: secondDate || null }
        : kind === "contract"
        ? { ...common, contractDate: docDate, validFrom, validTo, customerReference: customerRef || null }
        : { ...common, quotationId: quotation?.id ?? so?.quotationId ?? null, orderDate: docDate, expectedDeliveryDate: secondDate || null, customerPoNumber: poNumber || null };
      const path = kind === "quotation" ? "quotations" : kind === "contract" ? "sales-contracts" : "sales-orders";
      const saved = enquiry
        ? (await api<EnquiryQuoteResult>(`${c.base}/sales-enquiries/${enquiry.id}/quotation`, { method: "POST", body })).quotation
        : existing
        ? await api<{ id: string }>(`${c.base}/${path}/${existing.id}`, { method: "PUT", body })
        : await api<{ id: string }>(`${c.base}/${path}`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(saved.id);
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <CustomerSelect value={customerId} onChange={chooseCustomer} customers={customers} disabled={fromQuotation || fromContract || !!enquiry?.customerId} />
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing || fromQuotation || fromContract || fromEnquiry} />
        <SalespersonSelect value={salespersonId} onChange={setSalespersonId} salespersons={salespersons} />
        <Field label="Place of supply" hint={customer?.stateCode ? tl("State code; defaults to the customer's ({code}).", { code: customer.stateCode }) : tl("State code; defaults to the customer's.")}>
          <input value={pos} onChange={(e) => setPos(e.target.value.replace(/\D/g, ""))} maxLength={2} inputMode="numeric" placeholder={customer?.stateCode ?? ""} />
        </Field>
        <Field label={kind === "quotation" ? tl("Quote date") : kind === "contract" ? tl("Contract date") : tl("Order date")}><input type="date" value={docDate} onChange={(e) => setDocDate(e.target.value)} /></Field>
        {kind === "contract" ? <>
          <Field label="Valid from"><input type="date" value={validFrom} onChange={(e) => setValidFrom(e.target.value)} /></Field>
          <Field label="Valid to"><input type="date" value={validTo} min={validFrom} onChange={(e) => setValidTo(e.target.value)} /></Field>
          <Field label="Customer reference"><input value={customerRef} onChange={(e) => setCustomerRef(e.target.value)} maxLength={100} /></Field>
        </> : <Field label={kind === "quotation" ? tl("Valid until") : tl("Expected delivery")}><input type="date" value={secondDate} min={docDate} onChange={(e) => setSecondDate(e.target.value)} /></Field>}
        {kind === "order" && <Field label="Customer PO number"><input value={poNumber} onChange={(e) => setPoNumber(e.target.value)} maxLength={50} /></Field>}
        <Field label="Terms" wide><textarea value={terms} onChange={(e) => setTerms(e.target.value)} maxLength={2000} placeholder={tl("Delivery, payment and warranty terms")} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={1000} /></Field>
      </div>
        {customer && <p className="muted small">{tl("GST:")}{" "}{inter ? tl("inter-state supply to state {supply} (IGST)", { supply }) : tl("intra-state supply (CGST + SGST)")}.
          {customer.creditLimit !== null && tl(" Credit limit {creditLimit}.", { creditLimit: money(customer.creditLimit) })}</p>}
      </div></div>
      <div className="card"><div className="table-wrap"><table className="lines-table">
        <thead><tr><th>#</th><th style={{ minWidth: 170 }}>{tl("Item")}</th><th style={{ minWidth: 180 }}>{tl("Description")}</th><th style={{ width: 90 }}>{tl("HSN/SAC")}</th><th style={{ minWidth: 170 }}>{tl("Income account")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th>
          <th className="num">{tl("Rate")}</th><th title={tl("Rate includes GST")}>{tl("Incl.")}</th><th className="num" style={{ width: 80 }}>{tl("Disc %")}</th><th>{tl("GST %")}</th><th className="num">{tl("Taxable")}</th><th /></tr></thead>
        <tbody>{rows.map((r, i) => (
          <tr key={r.key}>
            <td className="muted">{i + 1}</td>
            <td>{r.contractLineId ? <span className="small" title={tl("Item, price, discount and GST come from the contract")}>{itemOf(r)?.name ?? "—"} <Badge tone="info">{tl("Contract")}</Badge></span>
              : <ItemSelect ariaLabel={tl("Line {n} item", { n: i + 1 })} value={r.itemId} items={items} allowNone onChange={(it) => pickItem(r, it)} />}</td>
            <td><input aria-label={tl("Line {n} description", { n: i + 1 })} value={r.description} onChange={(e) => upd(r.key, { description: e.target.value })} maxLength={500} /></td>
            <td><input aria-label={tl("Line {n} HSN", { n: i + 1 })} value={r.hsnCode} onChange={(e) => upd(r.key, { hsnCode: e.target.value })} maxLength={10} /></td>
            <td><AccountSelect ariaLabel={tl("Line {n} account", { n: i + 1 })} value={r.accountId} onChange={(v) => upd(r.key, { accountId: v })} accounts={accounts} /></td>
            <td className="amount"><input aria-label={tl("Line {n} quantity", { n: i + 1 })} inputMode="decimal" value={r.quantity} aria-invalid={r.quantity !== "" && !parsed[i].q} onChange={(e) => upd(r.key, { quantity: e.target.value })} /></td>
            <td style={{ width: 80 }}><LineUnitInput ariaLabel={tl("Line {n} unit", { n: i + 1 })} item={itemOf(r)} value={r.uom} onChange={(uom) => upd(r.key, { uom })} /></td>
            <td className="amount"><input aria-label={tl("Line {n} rate", { n: i + 1 })} inputMode="decimal" value={r.rate} readOnly={!!r.contractLineId} aria-invalid={r.rate !== "" && parsed[i].rate === null} onChange={(e) => upd(r.key, { rate: e.target.value })} /></td>
            <td><input type="checkbox" aria-label={tl("Line {n} price includes GST", { n: i + 1 })} checked={r.incl} disabled={!!r.contractLineId} onChange={(e) => upd(r.key, { incl: e.target.checked })} /></td>
            <td className="amount"><input aria-label={tl("Line {n} discount", { n: i + 1 })} inputMode="decimal" value={r.discount} readOnly={!!r.contractLineId} aria-invalid={parsed[i].disc === null} onChange={(e) => upd(r.key, { discount: e.target.value })} /></td>
            <td style={{ width: 90 }}><select aria-label={tl("Line {n} GST rate", { n: i + 1 })} disabled={!!r.contractLineId} value={r.gstRate} onChange={(e) => upd(r.key, { gstRate: e.target.value })}>{GST_RATES.map((g) => <option key={g} value={g}>{g}%</option>)}</select></td>
            <td className="num">{priced[i] ? money(priced[i]!.taxable) : ""}</td>
            <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={rows.length <= 1} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
          </tr>
        ))}</tbody>
        <tfoot>
          {discount > 0 && <tr><td colSpan={11}>{tl("Discount")}</td><td className="num">{money(discount)}</td><td /></tr>}
          <tr><td colSpan={11}>{tl("Taxable value")}</td><td className="num">{money(taxable)}</td><td /></tr>
          <tr><td colSpan={11}>{tl("GST (estimate)")}</td><td className="num">{money(tax)}</td><td /></tr>
          <tr><td colSpan={11}>{tl("Total")}</td><td className="num"><strong>{money(sumPaise([taxable, tax]))}</strong></td><td /></tr>
        </tfoot>
      </table></div>
        {!contract && <div style={{ padding: "10px 16px" }}><Button variant="ghost" onClick={() => setRows([...rows, blank(defaultIncome)])}>{tl("+ Add line")}</Button></div>}
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button>
        <span className="muted small">{tl("Totals are calculated by the server when saved.")}</span></div>
    </div>
  );
}
