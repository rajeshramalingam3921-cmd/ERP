"use client";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { GstComponent, GstSummary, HsnSummary, InwardRegister, OutwardRegister, TaxTotals, TdsReceivableRegister, TdsRegister } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, Tabs } from "@/components/ui";
import { DEDUCTEE_LABEL } from "@/components/tax";

type Report = "gst-outward" | "hsn-summary" | "gst-inward" | "gst-summary" | "tds-register" | "tds-receivable";
const REPORTS: { id: Report; label: string; branch: boolean; note: string }[] = [
  { id: "gst-outward", label: "Outward supplies", branch: true, note: "Sales invoices and credit/debit notes by GSTR-1 table. A working aid for preparing the return, not a filing format." },
  { id: "hsn-summary", label: "HSN summary", branch: true, note: "Outward supplies by HSN/SAC, unit and rate. Quantities count goods returned on credit notes only." },
  { id: "gst-inward", label: "Inward supplies", branch: true, note: "Posted supplier bills and their input GST, by supplier registration." },
  { id: "gst-summary", label: "GST reconciliation", branch: true, note: "Tax in the registers against the GST ledgers for the same period. Differences usually mean manual journals to GST ledgers." },
  { id: "tds-register", label: "TDS payable", branch: false, note: "TDS deducted from suppliers and deposited by challan, with the balance reconciled to the TDS payable ledgers." },
  { id: "tds-receivable", label: "TDS receivable", branch: false, note: "TDS customers deducted from their payments to us, against the TDS receivable ledger." },
];
const SECTION_LABEL: Record<string, string> = {
  B2B: "B2B — registered buyers", B2CL: "B2CL — inter-state B2C, large", B2CS: "B2CS — other B2C", SEZWP: "SEZ with payment", SEZWOP: "SEZ without payment",
  EXPWP: "Export with payment", EXPWOP: "Export without payment", CDNR: "Notes — registered", CDNUR: "Notes — unregistered", Unregistered: "Unregistered suppliers",
};
const DOC_PATH: Record<string, string> = { Invoice: "sales-invoices", CreditNote: "customer-notes", DebitNote: "customer-notes" };
const DOC_LABEL: Record<string, string> = { Invoice: "Invoice", CreditNote: "Credit note", DebitNote: "Debit note", Cancellation: "Cancellation", Bill: "Bill", Challan: "Challan", Receipt: "Receipt" };

function Reconciled({ ok, what }: { ok: boolean; what: string }) {
  return ok ? <Badge tone="good">Agrees with {what}</Badge> : <Badge tone="warn">Differs from {what}</Badge>;
}

function TotalsTable({ rows, total, label = "Section" }: { rows: TaxTotals[]; total: TaxTotals; label?: string }) {
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>{label}</th><th className="num">Documents</th><th className="num">Taxable</th><th className="num">CGST</th><th className="num">SGST</th><th className="num">IGST</th><th className="num">Total tax</th></tr></thead>
      <tbody>{rows.map((t) => (
        <tr key={t.key}><td>{SECTION_LABEL[t.key] ?? t.key}</td><td className="num">{t.documents}</td><td className="num">{money(t.taxableAmount)}</td><td className="num">{money(t.cgst)}</td>
          <td className="num">{money(t.sgst)}</td><td className="num">{money(t.igst)}</td><td className="num">{money(t.tax)}</td></tr>
      ))}</tbody>
      <tfoot><tr><td>Total</td><td className="num">{total.documents}</td><td className="num">{money(total.taxableAmount)}</td><td className="num">{money(total.cgst)}</td><td className="num">{money(total.sgst)}</td><td className="num">{money(total.igst)}</td><td className="num">{money(total.tax)}</td></tr></tfoot>
    </table></div>
  );
}

function TaxReports() {
  const c = useCompany();
  const router = useRouter();
  const sp = useSearchParams();
  const p = useReportParams();
  const [report, setReport] = useState<Report>((REPORTS.find((r) => r.id === sp.get("r"))?.id) ?? "gst-outward");
  const [err, setErr] = useState<string | null>(null);
  const meta = REPORTS.find((r) => r.id === report)!;
  const params = { from: p.from, to: p.to, branchId: meta.branch ? p.branchId : undefined };
  const path = `${c.base}/reports/tax/${report}`;
  const choose = (r: Report) => { setReport(r); router.replace(`${c.path}/reports/tax${qs({ r })}`); };
  return (
    <>
      <PageHeader title="Tax reports" subtitle={`${date(p.from)} – ${date(p.to)}. Built from posted documents; review before using for any return.`} />
      <Tabs value={report} onChange={choose} tabs={REPORTS.map((r) => ({ id: r.id, label: r.label }))} />
      <div className="filters no-print">
        <Field label="From"><input type="date" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></Field>
        {meta.branch && <Field label="Branch">
          <select value={p.branchId} onChange={(e) => p.set({ branchId: e.target.value })}>
            <option value="">{c.membership.allBranches ? "All branches" : "My branches"}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}{b.gstin ? ` (${b.gstin})` : ""}</option>)}
          </select>
        </Field>}
        <div className="row gap-sm">
          <Button onClick={() => { setErr(null); download(`${path}${qs({ ...params, format: "csv" })}`, `${report}.csv`).catch((e) => setErr(e.message)); }}>Export CSV</Button>
          <Button onClick={() => window.print()}>Print / PDF</Button>
        </div>
      </div>
      <p className="muted small">{meta.note}</p>
      <Alert>{err}</Alert>
      {report === "gst-outward" && <Outward url={`${path}${qs(params)}`} />}
      {report === "hsn-summary" && <Hsn url={`${path}${qs(params)}`} />}
      {report === "gst-inward" && <Inward url={`${path}${qs(params)}`} />}
      {report === "gst-summary" && <Summary url={`${path}${qs(params)}`} />}
      {report === "tds-register" && <Tds url={`${path}${qs(params)}`} />}
      {report === "tds-receivable" && <TdsReceivable url={`${path}${qs(params)}`} />}
    </>
  );
}

function useReport<T>(url: string) {
  const r = useApi<T>(url);
  const view = r.loading && !r.data ? <Loading /> : r.error ? <Alert>{r.error}</Alert> : null;
  return { data: r.loading ? null : r.data, view };
}

function DocLink({ type, id, number }: { type: string; id: string; number: string | null }) {
  const c = useCompany();
  return DOC_PATH[type] ? <Link href={`${c.path}/${DOC_PATH[type]}/${id}`}>{number}</Link> : <>{number}</>;
}

function Outward({ url }: { url: string }) {
  const { data, view } = useReport<OutwardRegister>(url);
  if (view || !data) return view;
  return <>
    {data.warnings.map((w) => <Alert key={w} kind="warning">{w}</Alert>)}
    <div className="card"><div className="card-head"><h2>By section</h2></div>
      {data.sections.length === 0 ? <Empty title="No outward supplies in this period." /> : <TotalsTable rows={data.sections} total={data.total} />}</div>
    {data.rows.length > 0 && <div className="card"><div className="card-head"><h2>Documents</h2></div>
      <div className="table-wrap"><table>
        <thead><tr><th>Section</th><th>Date</th><th>Type</th><th>Number</th><th>Customer</th><th>GSTIN</th><th>POS</th><th>Against</th><th className="num">Rate</th><th className="num">Taxable</th><th className="num">CGST</th><th className="num">SGST</th><th className="num">IGST</th><th className="num">Total</th></tr></thead>
        <tbody>{data.rows.map((r, i) => (
          <tr key={`${r.documentId}-${r.documentType}-${r.gstRate}-${i}`}>
            <td>{r.section}</td><td>{date(r.date)}</td><td>{DOC_LABEL[r.documentType] ?? r.documentType}</td>
            <td className="mono"><DocLink type={r.documentType} id={r.documentId} number={r.number} /></td><td>{r.customerName}</td><td className="mono small">{r.gstin}</td>
            <td>{r.placeOfSupply}</td><td className="mono small">{r.originalNumber}</td><td className="num">{r.gstRate}%</td>
            <td className="num">{money(r.taxableAmount)}</td><td className="num">{money(r.cgst)}</td><td className="num">{money(r.sgst)}</td><td className="num">{money(r.igst)}</td><td className="num">{money(r.totalAmount)}</td>
          </tr>
        ))}</tbody>
      </table></div></div>}
  </>;
}

function Hsn({ url }: { url: string }) {
  const { data, view } = useReport<HsnSummary>(url);
  if (view || !data) return view;
  return <>
    {data.linesWithoutHsn > 0 && <Alert kind="warning">{data.linesWithoutHsn} line(s) have no HSN/SAC code and are grouped under “(none)”.</Alert>}
    <div className="card">{data.rows.length === 0 ? <Empty title="No outward supplies in this period." /> : <div className="table-wrap"><table>
      <thead><tr><th>HSN/SAC</th><th>Unit</th><th className="num">Rate</th><th className="num">Quantity</th><th className="num">Taxable</th><th className="num">CGST</th><th className="num">SGST</th><th className="num">IGST</th></tr></thead>
      <tbody>{data.rows.map((r) => (
        <tr key={`${r.hsnCode}-${r.uom}-${r.gstRate}`}><td className="mono">{r.hsnCode || <span className="muted">(none)</span>}</td><td>{r.uom}</td><td className="num">{r.gstRate}%</td><td className="num">{r.quantity}</td>
          <td className="num">{money(r.taxableAmount)}</td><td className="num">{money(r.cgst)}</td><td className="num">{money(r.sgst)}</td><td className="num">{money(r.igst)}</td></tr>
      ))}</tbody>
      <tfoot><tr><td colSpan={4}>Total</td><td className="num">{money(data.total.taxableAmount)}</td><td className="num">{money(data.total.cgst)}</td><td className="num">{money(data.total.sgst)}</td><td className="num">{money(data.total.igst)}</td></tr></tfoot>
    </table></div>}</div>
  </>;
}

function Inward({ url }: { url: string }) {
  const c = useCompany();
  const { data, view } = useReport<InwardRegister>(url);
  if (view || !data) return view;
  return <>
    <div className="card"><div className="card-head"><h2>By supplier registration</h2></div>
      {data.sections.length === 0 ? <Empty title="No supplier bills in this period." /> : <TotalsTable rows={data.sections} total={data.total} />}</div>
    {data.rows.length > 0 && <div className="card"><div className="card-head"><h2>Bills</h2></div>
      <div className="table-wrap"><table>
        <thead><tr><th>Section</th><th>Posted</th><th>Type</th><th>Our number</th><th>Bill no.</th><th>Bill date</th><th>Supplier</th><th>GSTIN</th><th className="num">Rate</th><th className="num">Taxable</th><th className="num">CGST</th><th className="num">SGST</th><th className="num">IGST</th><th className="num">Total</th></tr></thead>
        <tbody>{data.rows.map((r, i) => (
          <tr key={`${r.documentId}-${r.documentType}-${r.gstRate}-${i}`}>
            <td>{r.section}</td><td>{date(r.postingDate)}</td><td>{DOC_LABEL[r.documentType] ?? r.documentType}</td>
            <td className="mono"><Link href={`${c.path}/supplier-invoices/${r.documentId}`}>{r.number}</Link></td><td className="mono">{r.supplierInvoiceNumber}</td><td>{date(r.invoiceDate)}</td>
            <td>{r.supplierName}</td><td className="mono small">{r.gstin}</td><td className="num">{r.gstRate}%</td>
            <td className="num">{money(r.taxableAmount)}</td><td className="num">{money(r.cgst)}</td><td className="num">{money(r.sgst)}</td><td className="num">{money(r.igst)}</td><td className="num">{money(r.totalAmount)}</td>
          </tr>
        ))}</tbody>
      </table></div></div>}
  </>;
}

function ComponentTable({ title, rows }: { title: string; rows: GstComponent[] }) {
  return (
    <div className="card"><div className="card-head"><h2>{title}</h2></div>
      <div className="table-wrap"><table>
        <thead><tr><th>Component</th><th className="num">Per register</th><th className="num">Per ledger</th><th className="num">Difference</th></tr></thead>
        <tbody>{rows.map((r) => (
          <tr key={r.component}><td>{r.component}</td><td className="num">{money(r.register)}</td><td className="num">{money(r.ledger)}</td>
            <td className="num">{r.difference === 0 ? "—" : <strong>{money(r.difference)}</strong>}</td></tr>
        ))}</tbody>
      </table></div>
    </div>
  );
}

function Summary({ url }: { url: string }) {
  const { data, view } = useReport<GstSummary>(url);
  if (view || !data) return view;
  return <>
    <div className="row gap-sm"><Reconciled ok={data.isReconciled} what="the GST ledgers" /></div>
    <div className="grid grid-2">
      <ComponentTable title="Output tax (sales)" rows={data.output} />
      <ComponentTable title="Input tax (purchases)" rows={data.input} />
    </div>
    <div className="card"><div className="card-body">
      <h2>Net per register (output − input)</h2>
      <dl className="meta-list">
        <dt>CGST</dt><dd>{money(data.netCgst)}</dd><dt>SGST</dt><dd>{money(data.netSgst)}</dd><dt>IGST</dt><dd>{money(data.netIgst)}</dd>
      </dl>
      <p className="muted small">Before set-off of input credit across heads and any balance in the electronic credit ledger; the return decides the cash payable.</p>
    </div></div>
  </>;
}

function Tds({ url }: { url: string }) {
  const c = useCompany();
  const { data, view } = useReport<TdsRegister>(url);
  if (view || !data) return view;
  return <>
    <div className="card"><div className="card-body">
      <dl className="meta-list">
        <dt>Deducted in period</dt><dd>{money(data.totalDeducted)}</dd>
        <dt>Deposited in period</dt><dd>{money(data.totalDeposited)}</dd>
        <dt>Outstanding at {date(data.to)}</dt><dd><strong>{money(data.outstandingAsOfTo)}</strong></dd>
        <dt>TDS payable ledger</dt><dd>{money(data.ledgerBalance)} <Reconciled ok={data.isReconciled} what="the ledger" /></dd>
      </dl>
    </div></div>
    {data.sections.length > 0 && <div className="card"><div className="card-head"><h2>By section</h2></div><div className="table-wrap"><table>
      <thead><tr><th>Section</th><th className="num">Deducted</th><th className="num">Deposited</th></tr></thead>
      <tbody>{data.sections.map((s) => <tr key={s.sectionCode}><td className="mono">{s.sectionCode}</td><td className="num">{money(s.deducted)}</td><td className="num">{money(s.deposited)}</td></tr>)}</tbody>
    </table></div></div>}
    <div className="card"><div className="card-head"><h2>Deductions</h2></div>
      {data.deductions.length === 0 ? <Empty title="No TDS deducted in this period." /> : <div className="table-wrap"><table>
        <thead><tr><th>Date</th><th>Type</th><th>Our number</th><th>Bill no.</th><th>Supplier</th><th>PAN</th><th>Deductee</th><th>Section</th><th className="num">Base</th><th className="num">Rate</th><th className="num">TDS</th></tr></thead>
        <tbody>{data.deductions.map((r, i) => (
          <tr key={`${r.documentId}-${r.documentType}-${i}`}><td>{date(r.date)}</td><td>{DOC_LABEL[r.documentType] ?? r.documentType}</td>
            <td className="mono"><Link href={`${c.path}/supplier-invoices/${r.documentId}`}>{r.number}</Link></td><td className="mono">{r.supplierInvoiceNumber}</td>
            <td>{r.supplierName}</td><td className="mono">{r.pan ?? <span className="muted">No PAN</span>}</td><td>{DEDUCTEE_LABEL[r.deducteeType] ?? r.deducteeType}</td>
            <td className="mono">{r.sectionCode}</td><td className="num">{money(r.base)}</td><td className="num">{r.rate}%</td><td className="num">{money(r.amount)}</td></tr>
        ))}</tbody>
      </table></div>}</div>
    <div className="card"><div className="card-head"><h2>Deposits</h2></div>
      {data.deposits.length === 0 ? <Empty title="No challans in this period." /> : <div className="table-wrap"><table>
        <thead><tr><th>Date</th><th>Type</th><th>Challan</th><th>For month</th><th>BSR</th><th>Serial</th><th>Section</th><th className="num">Amount</th></tr></thead>
        <tbody>{data.deposits.map((r, i) => (
          <tr key={`${r.challanId}-${r.documentType}-${r.sectionCode}-${i}`}><td>{date(r.date)}</td><td>{DOC_LABEL[r.documentType] ?? r.documentType}</td>
            <td className="mono"><Link href={`${c.path}/tds-challans/${r.challanId}`}>{r.number}</Link></td><td>{r.periodMonth.slice(0, 7)}</td>
            <td className="mono">{r.bsrCode}</td><td className="mono">{r.challanSerial}</td><td className="mono">{r.sectionCode}</td><td className="num">{money(r.amount)}</td></tr>
        ))}</tbody>
      </table></div>}</div>
  </>;
}

function TdsReceivable({ url }: { url: string }) {
  const c = useCompany();
  const { data, view } = useReport<TdsReceivableRegister>(url);
  if (view || !data) return view;
  return <>
    <div className="card"><div className="card-body">
      <dl className="meta-list">
        <dt>Deducted by customers in period</dt><dd>{money(data.total)}</dd>
        <dt>Outstanding at {date(data.to)}</dt><dd><strong>{money(data.outstandingAsOfTo)}</strong></dd>
        <dt>TDS receivable ledger</dt><dd>{money(data.ledgerBalance)} <Reconciled ok={data.isReconciled} what="the ledger" /></dd>
      </dl>
      <p className="muted small">Match these against the tax credit statement before claiming them; this report does not read government records.</p>
    </div></div>
    <div className="card">{data.rows.length === 0 ? <Empty title="No TDS deducted by customers in this period." /> : <div className="table-wrap"><table>
      <thead><tr><th>Date</th><th>Type</th><th>Receipt</th><th>Customer</th><th>Customer PAN</th><th>Section</th><th className="num">Amount</th></tr></thead>
      <tbody>{data.rows.map((r, i) => (
        <tr key={`${r.receiptId}-${r.documentType}-${i}`}><td>{date(r.date)}</td><td>{DOC_LABEL[r.documentType] ?? r.documentType}</td>
          <td className="mono"><Link href={`${c.path}/customer-receipts/${r.receiptId}`}>{r.number}</Link></td><td>{r.customerName}</td>
          <td className="mono">{r.customerPan}</td><td className="mono">{r.section}</td><td className="num">{money(r.amount)}</td></tr>
      ))}</tbody>
    </table></div>}</div>
  </>;
}

export default function TaxReportsPage() { return <Suspense fallback={<Loading />}><TaxReports /></Suspense>; }
