"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, fyRange, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { BalanceSheet } from "@/lib/types";
import { Alert, Badge, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { StatementSection } from "@/components/Statement";
import { useT } from "@/lib/i18n";

function BS() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ asOf: p.asOf, branchId: p.branchId });
  const { data, error, loading } = useApi<BalanceSheet>(`${c.base}/reports/balance-sheet${query}`);
  const fy = fyRange(c.company.financialYearStartMonth, p.asOf);
  return (
    <>
      <PageHeader title="Balance sheet" subtitle={tl("{company} · as of {date}", { company: c.company.name, date: date(p.asOf) })}
        actions={data && (data.isBalanced ? <Badge tone="good">{tl("✓ Assets = Liabilities + Equity")}</Badge> : <Badge tone="bad">{tl("⚠ Does not balance")}</Badge>)} />
      <ReportToolbar asOf={p.asOf} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/balance-sheet${query}&format=csv`} csvName="balance-sheet.csv" />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="grid grid-2">
          <StatementSection title={tl("Assets")} lines={data.assets} total={data.totalAssets} from="2000-01-01" to={p.asOf} branchId={p.branchId} />
          <div className="stack" style={{ marginTop: 0 }}>
            <StatementSection title={tl("Liabilities")} lines={data.liabilities} total={data.totalLiabilities} from="2000-01-01" to={p.asOf} branchId={p.branchId} />
            <StatementSection title={tl("Equity")} lines={data.equity} total={data.totalEquity} from="2000-01-01" to={p.asOf} branchId={p.branchId}
              extra={[
                { label: tl("Profit & loss — prior years (not yet transferred)"), amount: data.retainedProfitPriorYears },
                { label: tl("Profit & loss — current year (from {date})", { date: date(fy.from) }), amount: data.profitCurrentYear },
              ]} />
            <div className="card stat"><div className="stat-label">{tl("Liabilities + equity")}</div><div className="stat-value">₹{money(data.totalLiabilities + data.totalEquity)}</div></div>
          </div>
        </div>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><BS /></Suspense>; }
