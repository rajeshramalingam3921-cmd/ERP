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
import { useT } from "@/lib/i18n";

const GROUPS: FinancialRatio["group"][] = ["Liquidity", "Leverage", "Profitability", "Efficiency"];

function show(r: FinancialRatio, tl: ReturnType<typeof useT>) {
  if (r.value === null) return "n/a";
  if (r.unit === "%") return `${r.value.toFixed(2)}%`;
  if (r.unit === "days") return tl("{days} days", { days: r.value });
  return `${r.value.toFixed(2)}×`;
}

function Ratios() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<FinancialRatios>(`${c.base}/reports/financial-ratios${query}`);
  return (
    <>
      <PageHeader title="Financial ratios" subtitle={tl("Balance sheet as at {to} · profit and loss {from} to {to}", { from: date(p.from), to: date(p.to) })} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/financial-ratios${query}&format=csv`} csvName="financial-ratios.csv" />
      <p className="muted small no-print">
        {tl("Computed from posted ledger balances. Current vs non-current follows each account's cash-flow category: Operating balances are working capital, Investing assets are non-current, and Financing liabilities count as borrowings — set long-term loan accounts to Financing in the chart of accounts. A ratio whose denominator is zero shows n/a. Returns are for the period chosen, not annualised.")}
      </p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">{tl("Current assets")}</div><div className="stat-value">{money(data.basis.currentAssets)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Current liabilities")}</div><div className="stat-value">{money(data.basis.currentLiabilities)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Equity")}</div><div className="stat-value">{money(data.basis.equity)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Net profit ({days} days)", { days: data.basis.periodDays })}</div><div className="stat-value">{money(data.basis.netProfit)}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table data-testid="ratios">
            <thead><tr><th>{tl("Ratio")}</th><th className="num">{tl("Value")}</th><th>{tl("Formula")}</th><th className="num">{tl("Numerator")}</th><th className="num">{tl("Denominator")}</th></tr></thead>
            {GROUPS.map((g) => (
              <tbody key={g}>
                <tr><th colSpan={5}>{tl(g)}</th></tr>
                {data.ratios.filter((r) => r.group === g).map((r) => (
                  <tr key={r.key} data-testid={`ratio-${r.key}`}>
                    <td>{tl(r.name)}{r.note && <div className="muted small">{tl(r.note)}</div>}</td>
                    <td className="num" data-testid={`ratio-value-${r.key}`}><strong>{show(r, tl)}</strong></td>
                    <td className="small">{tl(r.formula.replace(/ \d+ days$/, " {days} days"), { days: data.basis.periodDays })}</td>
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
