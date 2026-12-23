"use client";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Account, Customer, Paged, SalesLine, Salesperson } from "@/lib/types";
import { Badge, Field } from "./ui";
import { useT } from "@/lib/i18n";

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
  const tl = useT();
  return (
    <Field label={label}>
      <select aria-label={tl(label)} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
        <option value="">{allowAll ? tl("All") : tl("Select customer…")}</option>
        {customers.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}{x.stateCode ? ` (${tl("state {code}", { code: x.stateCode })})` : ""}</option>)}
      </select>
    </Field>
  );
}

export function SalespersonSelect({ value, onChange, salespersons, disabled }: { value: string; onChange: (id: string) => void; salespersons: Salesperson[]; disabled?: boolean }) {
  const tl = useT();
  return (
    <Field label="Salesperson">
      <select aria-label={tl("Salesperson")} value={value} onChange={(e) => onChange(e.target.value)} disabled={disabled}>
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
  const tl = useT();
  const cols = progress ? 10 : 8;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>#</th><th>{tl("Description")}</th><th>{tl("HSN/SAC")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("Disc %")}</th><th className="num">{tl("GST %")}</th>
        {progress && <><th className="num">{tl("Delivered")}</th><th className="num">{tl("Invoiced")}</th></>}<th className="num">{tl("Taxable")}</th></tr></thead>
      <tbody>{lines.map((l) => (
        <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="mono">{l.hsnCode}</td>
          <td className="num">{l.quantity} {l.uom}</td><td className="num">{money(l.rate)}</td><td className="num">{l.discountPercent || ""}</td><td className="num">{l.gstRate}</td>
          {progress && <><td className="num">{l.deliveredQuantity ?? 0}</td><td className="num">{l.invoicedQuantity ?? 0}</td></>}
          <td className="num">{money(l.taxableAmount)}</td></tr>
      ))}</tbody>
      <tfoot>
        {doc.discountAmount > 0 && <tr><td colSpan={cols - 1}>{tl("Discount given")}</td><td className="num">{money(doc.discountAmount)}</td></tr>}
        <tr><td colSpan={cols - 1}>{tl("Taxable value")}</td><td className="num">{money(doc.taxableAmount)}</td></tr>
        {doc.isInterState ? <tr><td colSpan={cols - 1}>{tl("IGST")}</td><td className="num">{money(doc.igst)}</td></tr> : <>
          <tr><td colSpan={cols - 1}>{tl("CGST")}</td><td className="num">{money(doc.cgst)}</td></tr>
          <tr><td colSpan={cols - 1}>{tl("SGST")}</td><td className="num">{money(doc.sgst)}</td></tr></>}
        <tr><td colSpan={cols - 1}>{tl("Total")}</td><td className="num"><strong>{money(doc.totalAmount)}</strong></td></tr>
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
