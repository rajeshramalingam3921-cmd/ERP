"use client";
import { useCompany } from "@/lib/company";
import { date, money, sumPaise } from "@/lib/format";
import type { Customer } from "@/lib/types";
import { useT } from "@/lib/i18n";

type DocLine = { id: string; lineNo: number; description: string; hsnCode: string | null; quantity: number; uom: string; rate: number; discountPercent?: number;
  taxableAmount: number; gstRate: number; cgst: number; sgst: number; igst: number };

/** GST tax invoice / credit note / debit note layout. Printed through the browser (Print → Save as PDF). */
export function TaxDocument({ title, number, docDate, branchId, customer, customerName, billing, shipping, placeOfSupply, doc, amountInWords, lines, notes, extra }: {
  title: string; number: string | null; docDate: string; branchId: string; customer: Customer | null; customerName: string; billing?: string | null; shipping?: string | null;
  placeOfSupply: string | null; doc: { isInterState: boolean; taxableAmount: number; cgst: number; sgst: number; igst: number; totalAmount: number; discountAmount?: number };
  amountInWords: string; lines: DocLine[]; notes?: string | null; extra?: React.ReactNode;
}) {
  const tl = useT();
  const c = useCompany();
  const branch = c.branches.find((b) => b.id === branchId);
  const gstin = branch?.gstin || c.company.gstin;
  const hasDiscount = lines.some((l) => (l.discountPercent ?? 0) > 0);
  // HSN-wise tax summary, as printed on GST invoices.
  const hsn = new Map<string, { taxable: number; cgst: number; sgst: number; igst: number; rate: number }>();
  for (const l of lines) {
    const k = `${l.hsnCode ?? "—"}|${l.gstRate}`;
    const h = hsn.get(k) ?? { taxable: 0, cgst: 0, sgst: 0, igst: 0, rate: l.gstRate };
    h.taxable = sumPaise([h.taxable, l.taxableAmount]); h.cgst = sumPaise([h.cgst, l.cgst]); h.sgst = sumPaise([h.sgst, l.sgst]); h.igst = sumPaise([h.igst, l.igst]);
    hsn.set(k, h);
  }
  const span = hasDiscount ? 6 : 5;
  return (
    <div className="invoice-doc">
      <div className="doc-head">
        <div>
          <h2>{c.company.legalName || c.company.name}</h2>
          <p style={{ margin: 0, whiteSpace: "pre-line" }}>{branch?.address || c.company.address}</p>
          {gstin && <p style={{ margin: 0 }}>{tl("GSTIN")}{" "}<span className="mono">{gstin}</span>{c.company.pan && <>{" "}{tl("· PAN")}{" "}<span className="mono">{c.company.pan}</span></>}</p>}
        </div>
        <div className="doc-title">
          <h3>{title}</h3>
          <p style={{ margin: 0 }}>{tl("No.")}{" "}<strong className="mono">{number ?? "—"}</strong></p>
          <p style={{ margin: 0 }}>{tl("Date")}{" "}{date(docDate)}</p>
          {extra && <p style={{ margin: 0 }} className="small">{extra}</p>}
        </div>
      </div>
      <div className="parties">
        <div><h4>{tl("Bill to")}</h4><p><strong>{customer?.legalName || customerName}</strong></p><p>{billing ?? customer?.billingAddress}</p>
          {customer?.gstin ? <p>{tl("GSTIN")}{" "}<span className="mono">{customer.gstin}</span></p> : <p className="muted">{tl("Unregistered")}</p>}</div>
        {shipping && shipping !== billing && <div><h4>{tl("Ship to")}</h4><p>{shipping}</p></div>}
        <div><h4>{tl("Place of supply")}</h4><p>{tl("State code")}{" "}{placeOfSupply ?? "—"} · {doc.isInterState ? tl("inter-state (IGST)") : tl("intra-state (CGST + SGST)")}</p></div>
      </div>
      <div className="table-wrap"><table>
        <thead><tr><th>#</th><th>{tl("Description")}</th><th>{tl("HSN/SAC")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate")}</th>{hasDiscount && <th className="num">{tl("Disc %")}</th>}
          <th className="num">{tl("Taxable")}</th><th className="num">{tl("GST %")}</th>{doc.isInterState ? <th className="num">{tl("IGST")}</th> : <><th className="num">{tl("CGST")}</th><th className="num">{tl("SGST")}</th></>}</tr></thead>
        <tbody>{lines.map((l) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="mono">{l.hsnCode}</td><td className="num">{l.quantity} {l.uom}</td>
            <td className="num">{money(l.rate)}</td>{hasDiscount && <td className="num">{l.discountPercent || ""}</td>}
            <td className="num">{money(l.taxableAmount)}</td><td className="num">{l.gstRate}</td>
            {doc.isInterState ? <td className="num">{money(l.igst)}</td> : <><td className="num">{money(l.cgst)}</td><td className="num">{money(l.sgst)}</td></>}</tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={span}>{tl("Totals")}</td><td className="num">{money(doc.taxableAmount)}</td><td />
            {doc.isInterState ? <td className="num">{money(doc.igst)}</td> : <><td className="num">{money(doc.cgst)}</td><td className="num">{money(doc.sgst)}</td></>}</tr>
          <tr><td colSpan={span}>{tl("Grand total")}</td><td className="num" colSpan={doc.isInterState ? 3 : 4}><strong>₹ {money(doc.totalAmount)}</strong></td></tr>
        </tfoot>
      </table></div>
      <p className="words">{amountInWords}</p>
      {hsn.size > 1 && <div className="table-wrap"><table>
        <thead><tr><th>{tl("HSN/SAC")}</th><th className="num">{tl("GST %")}</th><th className="num">{tl("Taxable")}</th>{doc.isInterState ? <th className="num">{tl("IGST")}</th> : <><th className="num">{tl("CGST")}</th><th className="num">{tl("SGST")}</th></>}</tr></thead>
        <tbody>{[...hsn.entries()].map(([k, h]) => <tr key={k}><td className="mono">{k.split("|")[0]}</td><td className="num">{h.rate}</td><td className="num">{money(h.taxable)}</td>
          {doc.isInterState ? <td className="num">{money(h.igst)}</td> : <><td className="num">{money(h.cgst)}</td><td className="num">{money(h.sgst)}</td></>}</tr>)}</tbody>
      </table></div>}
      {notes && <p><strong>{tl("Notes:")}</strong> {notes}</p>}
      <div className="sign"><div>{tl("For")}{" "}{c.company.legalName || c.company.name}<br /><br /><br />{tl("Authorised signatory")}</div></div>
    </div>
  );
}
