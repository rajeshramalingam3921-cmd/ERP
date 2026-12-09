"use client";
import Link from "next/link";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { SupplierAging } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";

function Aging() {
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<SupplierAging>(`${c.base}/reports/purchasing/supplier-aging${qs({ asOf: p.asOf })}`);
  return (
    <>
      <PageHeader title="Payables aging" subtitle={`Open supplier invoices by days past due, as of ${date(p.asOf)}.`} />
      <div className="filters no-print">
        <Field label="As of"><input type="date" value={p.asOf} onChange={(e) => p.set({ asOf: e.target.value })} /></Field>
        <ExportButtons path={`${c.base}/reports/purchasing/supplier-aging${qs({ asOf: p.asOf })}`} name="payables-aging" />
        <Button onClick={() => window.print()}>Print</Button>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        {data.isReconciled
          ? <Alert kind="success">Supplier balances agree with the payables control account ({rupees(data.controlAccountBalance)}).</Alert>
          : <Alert kind="warning">Payables control account ({rupees(data.controlAccountBalance)}) differs from the sum of supplier balances ({rupees(data.totalLedgerBalance)}): some payables entries have no supplier.</Alert>}
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No supplier balances." /> : <div className="table-wrap"><table>
            <thead><tr><th>Supplier</th><th className="num">Not due</th><th className="num">1–30</th><th className="num">31–60</th><th className="num">61–90</th><th className="num">Over 90</th>
              <th className="num">Open invoices</th><th className="num" title="Advances, unallocated payments, manual entries">Other</th><th className="num">Ledger balance</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.supplierId}>
                <td><Link href={`${c.path}/reports/supplier-ledger?supplier=${r.supplierId}`}>{r.name}</Link> <span className="muted mono small">{r.code}</span></td>
                <td className="num">{moneyOrBlank(r.notDue)}</td><td className="num">{moneyOrBlank(r.days1To30)}</td><td className="num">{moneyOrBlank(r.days31To60)}</td>
                <td className="num">{moneyOrBlank(r.days61To90)}</td><td className={`num ${r.over90 ? "neg" : ""}`}>{moneyOrBlank(r.over90)}</td>
                <td className="num">{money(r.openInvoices)}</td><td className="num">{moneyOrBlank(r.unallocated)}</td><td className="num"><strong>{money(r.ledgerBalance)}</strong></td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td>Total</td><td className="num">{money(data.totalNotDue)}</td><td className="num">{money(data.totalDays1To30)}</td><td className="num">{money(data.totalDays31To60)}</td>
              <td className="num">{money(data.totalDays61To90)}</td><td className="num">{money(data.totalOver90)}</td><td className="num">{money(data.totalOpenInvoices)}</td>
              <td className="num">{money(data.totalUnallocated)}</td><td className="num">{money(data.totalLedgerBalance)}</td></tr></tfoot>
          </table></div>}
          <div className="card-body muted small">Balances are amounts owed to suppliers (credit positive). &ldquo;Other&rdquo; = ledger balance − open invoices: advances and unallocated payments show as negative.</div>
        </div>
      </>}
    </>
  );
}
export default function SupplierAgingPage() { return <Suspense fallback={<Loading />}><Aging /></Suspense>; }
