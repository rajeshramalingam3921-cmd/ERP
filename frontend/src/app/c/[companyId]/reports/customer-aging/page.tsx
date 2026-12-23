"use client";
import Link from "@/components/Link";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { CustomerAging } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

function Aging() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<CustomerAging>(`${c.base}/reports/sales/customer-aging${qs({ asOf: p.asOf })}`);
  return (
    <>
      <PageHeader title="Receivables aging" subtitle={tl("Customer outstanding by days past due, as of {date}.", { date: date(p.asOf) })} />
      <div className="filters no-print">
        <Field label="As of"><input type="date" value={p.asOf} onChange={(e) => p.set({ asOf: e.target.value })} /></Field>
        <ExportButtons path={`${c.base}/reports/sales/customer-aging${qs({ asOf: p.asOf })}`} name="receivables-aging" />
        <Button onClick={() => window.print()}>{tl("Print")}</Button>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        {data.isReconciled
          ? <Alert kind="success">{tl("Customer balances agree with the receivables control account ({amount}).", { amount: rupees(data.controlAccountBalance) })}</Alert>
          : <Alert kind="warning">{tl("Receivables control account ({control}) differs from the sum of customer balances ({total}): some receivables entries have no customer.", { control: rupees(data.controlAccountBalance), total: rupees(data.totalLedgerBalance) })}</Alert>}
        <div className="card">
          {data.rows.length === 0 ? <Empty title="No customer balances." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Customer")}</th><th className="num">{tl("Not due")}</th><th className="num">1–30</th><th className="num">31–60</th><th className="num">61–90</th><th className="num">{tl("Over 90")}</th>
              <th className="num">{tl("Open invoices")}</th><th className="num" title={tl("Advances, unapplied receipts, manual entries")}>{tl("Other")}</th><th className="num">{tl("Ledger balance")}</th><th className="num">{tl("Credit limit")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.customerId}>
                <td><Link href={`${c.path}/reports/customer-ledger?customer=${r.customerId}`}>{r.name}</Link> <span className="muted mono small">{r.code}</span></td>
                <td className="num">{moneyOrBlank(r.notDue)}</td><td className="num">{moneyOrBlank(r.days1To30)}</td><td className="num">{moneyOrBlank(r.days31To60)}</td>
                <td className="num">{moneyOrBlank(r.days61To90)}</td><td className={`num ${r.over90 ? "neg" : ""}`}>{moneyOrBlank(r.over90)}</td>
                <td className="num">{money(r.openInvoices)}</td><td className="num">{moneyOrBlank(r.unapplied)}</td><td className="num"><strong>{money(r.ledgerBalance)}</strong></td>
                <td className="num">{r.creditLimit === null ? "" : <>{money(r.creditLimit)} {r.ledgerBalance > r.creditLimit && <Badge tone="bad">{tl("Over")}</Badge>}</>}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td>{tl("Total")}</td><td className="num">{money(data.totalNotDue)}</td><td className="num">{money(data.totalDays1To30)}</td><td className="num">{money(data.totalDays31To60)}</td>
              <td className="num">{money(data.totalDays61To90)}</td><td className="num">{money(data.totalOver90)}</td><td className="num">{money(data.totalOpenInvoices)}</td>
              <td className="num">{money(data.totalUnapplied)}</td><td className="num">{money(data.totalLedgerBalance)}</td><td /></tr></tfoot>
          </table></div>}
          <div className="card-body muted small">{tl("Balances are amounts customers owe (debit positive). Open invoices are net of receipts and credit/debit notes. “Other” = ledger balance − open invoices: advances and unapplied receipts show as negative.")}</div>
        </div>
      </>}
    </>
  );
}
export default function CustomerAgingPage() { return <Suspense fallback={<Loading />}><Aging /></Suspense>; }
