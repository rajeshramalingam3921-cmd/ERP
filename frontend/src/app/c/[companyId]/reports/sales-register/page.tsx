"use client";
import Link from "@/components/Link";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, sumPaise } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { SalesRegister } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

const DOC: Record<string, { label: string; path: string }> = {
  Invoice: { label: "Invoice", path: "sales-invoices" }, CreditNote: { label: "Credit note", path: "customer-notes" }, DebitNote: { label: "Debit note", path: "customer-notes" },
};
const BY_LABEL: Record<string, string> = { customer: "By customer", salesperson: "By salesperson", branch: "By branch" };
const GROUPS = [["customer", "Customer"], ["salesperson", "Salesperson"], ["branch", "Branch"]] as const;

function Register() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const [groupBy, setGroupBy] = useState<string>("customer");
  const { data, error, loading } = useApi<SalesRegister>(`${c.base}/reports/sales/register${qs({ from: p.from, to: p.to, groupBy })}`, { written: true });
  const groupLabel = GROUPS.find(([v]) => v === groupBy)?.[1] ?? "";
  return (
    <>
      <PageHeader title="Sales register" subtitle={tl("Posted invoices and notes, {from} – {to}. Credit notes reduce sales.", { from: date(p.from), to: date(p.to) })} />
      <div className="filters no-print">
        <Field label="From"><input type="date" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></Field>
        <Field label="Summarise by"><select value={groupBy} onChange={(e) => setGroupBy(e.target.value)}>{GROUPS.map(([v, l]) => <option key={v} value={v}>{tl(l)}</option>)}</select></Field>
        <ExportButtons path={`${c.base}/reports/sales/register${qs({ from: p.from, to: p.to })}`} name="sales-register" />
        <Button onClick={() => window.print()}>{tl("Print")}</Button>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="card">
          <div className="card-head"><h2>{tl(BY_LABEL[groupBy])}</h2></div>
          {data.groups.length === 0 ? <Empty title="No sales in this period." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl(groupLabel)}</th><th className="num">{tl("Documents")}</th><th className="num">{tl("Taxable")}</th><th className="num">{tl("GST")}</th><th className="num">{tl("Total")}</th></tr></thead>
            <tbody>{data.groups.map((g) => <tr key={g.key ?? "none"}><td>{g.name}</td><td className="num">{g.documents}</td><td className="num">{money(g.taxableAmount)}</td><td className="num">{money(g.taxAmount)}</td><td className="num">{money(g.totalAmount)}</td></tr>)}</tbody>
            <tfoot><tr><td>{tl("Total")}</td><td /><td className="num">{money(data.totalTaxable)}</td><td className="num">{money(sumPaise([data.totalCgst, data.totalSgst, data.totalIgst]))}</td><td className="num">{money(data.totalAmount)}</td></tr></tfoot>
          </table></div>}
        </div>
        {data.rows.length > 0 && <div className="card">
          <div className="card-head"><h2>{tl("Documents")}</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Type")}</th><th>{tl("Number")}</th><th>{tl("Customer")}</th><th>{tl("GSTIN")}</th><th>{tl("Branch")}</th><th>{tl("Salesperson")}</th><th className="num">{tl("Taxable")}</th><th className="num">{tl("CGST")}</th><th className="num">{tl("SGST")}</th><th className="num">{tl("IGST")}</th><th className="num">{tl("Total")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={`${r.documentType}-${r.id}`}>
                <td>{date(r.date)}</td><td>{tl(DOC[r.documentType]?.label ?? r.documentType)}</td>
                <td className="mono">{DOC[r.documentType] ? <Link href={`${c.path}/${DOC[r.documentType].path}/${r.id}`}>{r.number}</Link> : r.number}</td>
                <td>{r.customerName}</td><td className="mono small">{r.customerGstin}</td><td>{r.branchName}</td><td>{r.salespersonName}</td>
                <td className="num">{money(r.taxableAmount)}</td><td className="num">{money(r.cgst)}</td><td className="num">{money(r.sgst)}</td><td className="num">{money(r.igst)}</td><td className="num">{money(r.totalAmount)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={7}>{tl("Total")}</td><td className="num">{money(data.totalTaxable)}</td><td className="num">{money(data.totalCgst)}</td><td className="num">{money(data.totalSgst)}</td><td className="num">{money(data.totalIgst)}</td><td className="num">{money(data.totalAmount)}</td></tr></tfoot>
          </table></div>
        </div>}
      </>}
    </>
  );
}
export default function SalesRegisterPage() { return <Suspense fallback={<Loading />}><Register /></Suspense>; }
