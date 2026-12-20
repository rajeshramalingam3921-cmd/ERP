"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { FinancialRatio, FinancialRatios } from "@/lib/types";
import { Alert, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";

const GROUPS: FinancialRatio["group"][] = ["Liquidity", "Leverage", "Profitability", "Efficiency"];

function show(r: FinancialRatio) {
  if (r.value === null) return "n/a";
  if (r.unit === "%") return `${r.value.toFixed(2)}%`;
  if (r.unit === "days") return `${r.value} days`;
  return `${r.value.toFixed(2)}×`;
}

function Ratios() {
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<FinancialRatios>(`${c.base}/reports/financial-ratios${query}`);
  return (
    <>
      <PageHeader title="Financial ratios" subtitle={`Balance sheet as at ${date(p.to)} · profit and loss ${date(p.from)} to ${date(p.to)}`} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/financial-ratios${query}&format=csv`} csvName="financial-ratios.csv" />
      <p className="muted small no-print">
        Computed from posted ledger balances. Current vs non-current follows each account&apos;s cash-flow category: Operating balances are working capital, Investing
        assets are non-current, and Financing liabilities count as borrowings — set long-term loan accounts to Financing in the chart of accounts. A ratio whose
        denominator is zero shows n/a. Returns are for the period chosen, not annualised.
      </p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">Current assets</div><div className="stat-value">{money(data.basis.currentAssets)}</div></div>
            <div className="stat card"><div className="stat-label">Current liabilities</div><div className="stat-value">{money(data.basis.currentLiabilities)}</div></div>
            <div className="stat card"><div className="stat-label">Equity</div><div className="stat-value">{money(data.basis.equity)}</div></div>
            <div className="stat card"><div className="stat-label">Net profit ({data.basis.periodDays} days)</div><div className="stat-value">{money(data.basis.netProfit)}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table data-testid="ratios">
            <thead><tr><th>Ratio</th><th className="num">Value</th><th>Formula</th><th className="num">Numerator</th><th className="num">Denominator</th></tr></thead>
            {GROUPS.map((g) => (
              <tbody key={g}>
                <tr><th colSpan={5}>{g}</th></tr>
                {data.ratios.filter((r) => r.group === g).map((r) => (
                  <tr key={r.key} data-testid={`ratio-${r.key}`}>
                    <td>{r.name}{r.note && <div className="muted small">{r.note}</div>}</td>
                    <td className="num" data-testid={`ratio-value-${r.key}`}><strong>{show(r)}</strong></td>
                    <td className="small">{r.formula}</td>
                    <td className="num">{money(r.numerator)}</td><td className="num">{money(r.denominator)}</td>
                  </tr>))}
              </tbody>))}
          </table></div></div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Ratios /></Suspense>; }
