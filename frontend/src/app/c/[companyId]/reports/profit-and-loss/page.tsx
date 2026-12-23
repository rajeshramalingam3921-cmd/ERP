"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { ProfitAndLoss } from "@/lib/types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { StatementSection } from "@/components/Statement";
import { useT } from "@/lib/i18n";

function PL() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<ProfitAndLoss>(`${c.base}/reports/profit-and-loss${query}`);
  return (
    <>
      <PageHeader title="Profit and loss statement" subtitle={tl("{company} · {from} to {to}", { company: c.company.name, from: date(p.from), to: date(p.to) })} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/profit-and-loss${query}&format=csv`} csvName="profit-and-loss.csv" />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="stack">
          <div className="grid grid-2">
            <StatementSection title={tl("Income")} lines={data.income} total={data.totalIncome} from={p.from} to={p.to} branchId={p.branchId} />
            <StatementSection title={tl("Expenses")} lines={data.expenses} total={data.totalExpenses} from={p.from} to={p.to} branchId={p.branchId} />
          </div>
          <div className="card stat">
            <div className="stat-label">{data.netProfit >= 0 ? tl("Net profit") : tl("Net loss")}</div>
            <div className={`stat-value ${data.netProfit < 0 ? "neg" : "pos"}`}>₹{money(Math.abs(data.netProfit))}</div>
          </div>
        </div>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><PL /></Suspense>; }
