"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { StandardCostVarianceReport } from "@/lib/phase10Types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";

const pct = (n: number | null) => (n === null ? "—" : `${n.toFixed(2)}%`);

function Variance() {
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<StandardCostVarianceReport>(`${c.base}/reports/standard-cost-variance${query}`);
  return (
    <>
      <PageHeader title="Standard cost variance" subtitle={`Actual against released standards · ${date(p.from)} to ${date(p.to)}`} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/standard-cost-variance${query}&format=csv`} csvName="standard-cost-variance.csv" />
      <p className="muted small no-print">
        Purchase price variance compares goods receipts at their actual cost with the item&apos;s standard on the receipt date; production variance compares the cost of
        finished goods received from production orders with the standard. A positive variance means actual cost was above standard (adverse). Items with no released
        standard on the date are left out.
      </p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-3">
            <div className="stat card"><div className="stat-label">Purchase price variance</div><div className="stat-value" data-testid="ppv">{money(data.purchasePriceVariance)}</div></div>
            <div className="stat card"><div className="stat-label">Production variance</div><div className="stat-value" data-testid="production-variance">{money(data.productionVariance)}</div></div>
            <div className="stat card"><div className="stat-label">Items without a standard</div><div className="stat-value">{data.itemsWithoutStandard}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table data-testid="variance-rows">
            <thead><tr><th>Kind</th><th>Code</th><th>Name</th><th className="num">Quantity</th><th className="num">Actual</th><th className="num">Standard</th>
              <th className="num">Variance</th><th className="num">Variance %</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={8} className="muted">No receipts of standard-costed items in this period.</td></tr> : data.rows.map((r) => (
              <tr key={`${r.kind}-${r.itemId}`}>
                <td>{r.kind}</td><td className="mono">{r.itemCode}</td><td>{r.itemName}</td><td className="num">{qtyFmt(r.quantity)}</td>
                <td className="num">{money(r.actualValue)}</td><td className="num">{money(r.standardValue)}</td>
                <td className={`num ${r.variance > 0 ? "text-bad" : ""}`}>{money(r.variance)}</td><td className="num">{pct(r.variancePercent)}</td>
              </tr>))}</tbody>
          </table></div></div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Variance /></Suspense>; }
