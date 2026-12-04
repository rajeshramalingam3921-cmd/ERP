"use client";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Account, Customer, Paged, SalesLine, Salesperson } from "@/lib/types";
import { Badge, Field } from "./ui";

/** Customers for pickers (first 200 by name). */
export function useCustomers(includeInactive = false) {
  const c = useCompany();
  const { data, error } = useApi<Paged<Customer>>(c.has("customers.view") ? `${c.base}/customers${qs({ active: includeInactive ? undefined : true, pageSize: 200 })}` : null);
  return { customers: data?.items ?? [], error };
}

export function useSalespersons() {
  const c = useCompany();
  const { data, reload } = useApi<Salesperson[]>(c.has("customers.view") ? `${c.base}/salespersons` : null);
  return { salespersons: data ?? [], reload };
}

export function CustomerSelect({ value, onChange, customers, label = "Customer", disabled, allowAll }: {
  value: string; onChange: (id: string) => void; customers: Customer[]; label?: string; disabled?: boolean; allowAll?: boolean;
}) {
  return (
    <Field label={label}>
      <select aria-label={label} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        <option value="">{allowAll ? "All" : "Select customer…"}</option>
        {customers.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}{x.stateCode ? ` (state ${x.stateCode})` : ""}</option>)}
      </select>
    </Field>
  );
}

export function SalespersonSelect({ value, onChange, salespersons, disabled }: { value: string; onChange: (id: string) => void; salespersons: Salesperson[]; disabled?: boolean }) {
  return (
    <Field label="Salesperson">
      <select aria-label="Salesperson" value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        <option value="">—</option>
        {salespersons.filter((s) => s.isActive || s.id === value).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}
      </select>
    </Field>
  );
}

/** Income ledgers a sales line may credit (mirrors the server rule). */
export const incomeAccounts = (accounts: Account[]) => accounts.filter((a) => !a.isGroup && a.isActive && a.type === "Income");

/** Read-only priced lines with a GST breakup footer; used by quotation, order and invoice detail pages. */
export function SalesLinesTable({ lines, doc, progress }: {
  lines: SalesLine[]; doc: { isInterState: boolean; discountAmount: number; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number };
  progress?: "order";
}) {
  const cols = progress ? 10 : 8;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>#</th><th>Description</th><th>HSN/SAC</th><th className="num">Qty</th><th className="num">Rate</th><th className="num">Disc %</th><th className="num">GST %</th>
        {progress && <><th className="num">Delivered</th><th className="num">Invoiced</th></>}<th className="num">Taxable</th></tr></thead>
      <tbody>{lines.map((l) => (
        <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="mono">{l.hsnCode}</td>
          <td className="num">{l.quantity} {l.uom}</td><td className="num">{money(l.rate)}</td><td className="num">{l.discountPercent || ""}</td><td className="num">{l.gstRate}</td>
          {progress && <><td className="num">{l.deliveredQuantity ?? 0}</td><td className="num">{l.invoicedQuantity ?? 0}</td></>}
          <td className="num">{money(l.taxableAmount)}</td></tr>
      ))}</tbody>
      <tfoot>
        {doc.discountAmount > 0 && <tr><td colSpan={cols - 1}>Discount given</td><td className="num">{money(doc.discountAmount)}</td></tr>}
        <tr><td colSpan={cols - 1}>Taxable value</td><td className="num">{money(doc.taxableAmount)}</td></tr>
        {doc.isInterState ? <tr><td colSpan={cols - 1}>IGST</td><td className="num">{money(doc.igst)}</td></tr> : <>
          <tr><td colSpan={cols - 1}>CGST</td><td className="num">{money(doc.cgst)}</td></tr>
          <tr><td colSpan={cols - 1}>SGST</td><td className="num">{money(doc.sgst)}</td></tr></>}
        <tr><td colSpan={cols - 1}>Total</td><td className="num"><strong>{money(doc.totalAmount)}</strong></td></tr>
      </tfoot>
    </table></div>
  );
}

/** Delivery / invoicing progress of an approved or closed order. */
export function progressBadge(o: { status: string; fullyDelivered: boolean; fullyInvoiced: boolean }) {
  if (o.status !== "Approved" && o.status !== "Closed") return null;
  if (o.fullyInvoiced) return <Badge tone="good">Invoiced</Badge>;
  if (o.fullyDelivered) return <Badge tone="info">Delivered</Badge>;
  return null;
}
