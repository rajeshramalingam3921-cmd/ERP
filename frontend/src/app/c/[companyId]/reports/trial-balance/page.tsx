"use client";
import Link from "@/components/Link";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { TrialBalance } from "@/lib/types";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { useT } from "@/lib/i18n";

function TB() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<TrialBalance>(`${c.base}/reports/trial-balance${query}`);
  return (
    <>
      <PageHeader title="Trial balance" subtitle={tl("{company} · {from} to {to}", { company: c.company.name, from: date(p.from), to: date(p.to) })}
        actions={data && (data.isBalanced ? <Badge tone="good">{tl("✓ Balanced")}</Badge> : <Badge tone="bad">{tl("⚠ Not balanced")}</Badge>)} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/trial-balance${query}&format=csv`} csvName="trial-balance.csv" />
      <Alert>{error}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data || data.rows.length === 0 ? <Empty title="No posted entries for this selection." /> : (
          <div className="table-wrap"><table>
            <thead>
              <tr><th rowSpan={2}>{tl("Code")}</th><th rowSpan={2}>{tl("Account")}</th><th colSpan={2} className="num">{tl("Opening")}</th><th colSpan={2} className="num">{tl("During period")}</th><th colSpan={2} className="num">{tl("Closing")}</th></tr>
              <tr><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th></tr>
            </thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.accountId}>
                <td className="mono">{r.code}</td>
                <td><Link href={`${c.path}/reports/ledger${qs({ account: r.accountId, from: p.from, to: p.to, branchId: p.branchId })}`}>{r.name}</Link></td>
                <td className="num">{moneyOrBlank(r.openingDebit)}</td><td className="num">{moneyOrBlank(r.openingCredit)}</td>
                <td className="num">{moneyOrBlank(r.periodDebit)}</td><td className="num">{moneyOrBlank(r.periodCredit)}</td>
                <td className="num">{moneyOrBlank(r.closingDebit)}</td><td className="num">{moneyOrBlank(r.closingCredit)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={2}>{tl("Total")}</td>
              <td className="num">{money(data.totalOpeningDebit)}</td><td className="num">{money(data.totalOpeningCredit)}</td>
              <td className="num">{money(data.totalPeriodDebit)}</td><td className="num">{money(data.totalPeriodCredit)}</td>
              <td className="num">{money(data.totalClosingDebit)}</td><td className="num">{money(data.totalClosingCredit)}</td></tr></tfoot>
          </table></div>
        )}
      </div>
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><TB /></Suspense>; }
