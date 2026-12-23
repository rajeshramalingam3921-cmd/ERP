"use client";
import Link from "@/components/Link";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { CashFlowLine, CashFlowStatement } from "@/lib/types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { useT } from "@/lib/i18n";

function CashFlow() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<CashFlowStatement>(`${c.base}/reports/cash-flow${query}`);
  const ledger = (id: string) => `${c.path}/reports/ledger?account=${id}&from=${p.from}&to=${p.to}${p.branchId ? `&branchId=${p.branchId}` : ""}`;
  const section = (title: string, net: string, lines: CashFlowLine[], total: number, lead?: React.ReactNode) => (
    <>
      <tr className="group-row"><td colSpan={2}><strong>{title}</strong></td></tr>
      {lead}
      {lines.map((l) => (
        <tr key={l.accountId}>
          <td><Link href={ledger(l.accountId)}>{l.code} · {l.name}</Link>{!l.defaultRule && <span className="muted small">{" "}{tl("· section set on ledger")}</span>}</td>
          <td className={`num ${l.amount < 0 ? "neg" : ""}`}>{money(l.amount)}</td>
        </tr>
      ))}
      <tr><td><strong>{net}</strong></td><td className="num"><strong>{money(total)}</strong></td></tr>
    </>
  );
  return (
    <>
      <PageHeader title="Cash flow statement" subtitle={tl("{company} · {from} to {to}", { company: c.company.name, from: date(p.from), to: date(p.to) })} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/cash-flow${query}&format=csv`} csvName="cash-flow.csv" />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="stack">
          {data.reconciles
            ? <Alert kind="success">{tl("Reconciled: both methods equal the change in cash and bank ledgers ({amount}).", { amount: rupees(data.closingCash - data.openingCash) })}</Alert>
            : <Alert>{tl("Does not reconcile to the cash and bank ledgers. Check the ledger entries for this period.")}</Alert>}
          <div className="grid grid-4">
            {[[tl("Operating"), data.operatingTotal], [tl("Investing"), data.investingTotal], [tl("Financing"), data.financingTotal], [tl("Net change"), data.netChange]].map(([l, v]) => (
              <div key={l as string} className="card stat"><div className="stat-label">{l as string}</div>
                <div className={`stat-value ${(v as number) < 0 ? "neg" : ""}`}>{rupees(v as number)}</div></div>
            ))}
          </div>
          <div className="grid grid-2">
            <div className="card">
              <div className="card-head"><h2>{tl("Indirect method")}</h2></div>
              <div className="table-wrap"><table>
                <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Amount")}</th></tr></thead>
                <tbody>
                  {section(tl("Operating activities"), tl("Net cash from operating activities"), data.operating, data.operatingTotal,
                    <tr><td><Link href={`${c.path}/reports/profit-and-loss?from=${p.from}&to=${p.to}${p.branchId ? `&branchId=${p.branchId}` : ""}`}>{tl("Net profit for the period")}</Link></td>
                      <td className={`num ${data.netProfit < 0 ? "neg" : ""}`}>{money(data.netProfit)}</td></tr>)}
                  {section(tl("Investing activities"), tl("Net cash from investing activities"), data.investing, data.investingTotal)}
                  {section(tl("Financing activities"), tl("Net cash from financing activities"), data.financing, data.financingTotal)}
                </tbody>
                <tfoot>
                  <tr><td>{tl("Net change in cash and bank")}</td><td className="num">{money(data.netChange)}</td></tr>
                  <tr><td>{tl("Opening cash and bank")}</td><td className="num">{money(data.openingCash)}</td></tr>
                  <tr><td>{tl("Closing cash and bank")}</td><td className="num">{money(data.closingCash)}</td></tr>
                </tfoot>
              </table></div>
              <div className="card-body small muted">{tl("Positive amounts are cash coming in. A rise in an asset ledger uses cash; a rise in a liability or equity ledger provides it.")}</div>
            </div>
            <div className="stack">
              <div className="card">
                <div className="card-head"><h2>{tl("Direct method")}</h2><span className="muted small">{tl("Cash and bank movements by source document")}</span></div>
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Source")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Paid")}</th><th className="num">{tl("Entries")}</th></tr></thead>
                  <tbody>{data.direct.length === 0 ? <tr><td colSpan={4} className="muted">{tl("No cash or bank movements.")}</td></tr> : data.direct.map((d) => (
                    <tr key={d.sourceType}><td>{tl(d.label)}</td><td className="num">{money(d.receipts)}</td><td className="num">{money(d.payments)}</td><td className="num">{d.journals}</td></tr>
                  ))}</tbody>
                  <tfoot><tr><td>{tl("Total")}</td><td className="num">{money(data.directReceipts)}</td><td className="num">{money(data.directPayments)}</td><td /></tr>
                    <tr><td>{tl("Net")}</td><td className="num" colSpan={2}>{money(data.directReceipts - data.directPayments)}</td><td /></tr></tfoot>
                </table></div>
              </div>
              <div className="card">
                <div className="card-head"><h2>{tl("Cash and bank ledgers")}</h2></div>
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Ledger")}</th><th className="num">{tl("Opening")}</th><th className="num">{tl("Closing")}</th></tr></thead>
                  <tbody>{data.cashAccounts.map((a) => (
                    <tr key={a.accountId}><td><Link href={ledger(a.accountId)}>{a.code} · {a.name}</Link></td><td className="num">{money(a.opening)}</td><td className="num">{money(a.closing)}</td></tr>
                  ))}</tbody>
                </table></div>
              </div>
            </div>
          </div>
          <p className="small muted">{tl(data.basis)}</p>
        </div>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><CashFlow /></Suspense>; }
