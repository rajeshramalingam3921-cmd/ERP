"use client";
import Link from "@/components/Link";
import { useSearchParams } from "next/navigation";
import { Suspense, useEffect, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { BudgetVarianceRow, BudgetVsActual } from "@/lib/types";
import { shortMonth, useYears, YearSelect } from "@/components/budgets";
import { MonthField } from "@/components/hr";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

function Report() {
  const tl = useT();
  const c = useCompany();
  const sp = useSearchParams();
  const { years, current } = useYears();
  const [fy, setFy] = useState(sp.get("fy") ?? "");
  const [range, setRange] = useState<{ from: string; to: string } | null>(null);
  const [branchId, setBranchId] = useState(sp.get("branchId") ?? "");
  useEffect(() => { if (!fy && current) setFy(current.id); }, [fy, current]);
  const year = years.find((y) => y.id === fy);
  useEffect(() => { if (year) setRange({ from: year.startDate.slice(0, 8) + "01", to: year.endDate.slice(0, 8) + "01" }); }, [year]);
  const query = fy && range ? qs({ financialYearId: fy, from: range.from, to: range.to, branchId }) : null;
  const { data, error, loading } = useApi<BudgetVsActual>(query ? `${c.base}/reports/budget-vs-actual${query}` : null);

  const section = (title: string, rows: BudgetVarianceRow[], budget: number, actual: number, income: boolean) => (
    <>
      <tr className="group-row"><td colSpan={6}><strong>{title}</strong></td></tr>
      {rows.map((r) => (
        <tr key={r.accountId}>
          <td><Link href={`${c.path}/reports/ledger?account=${r.accountId}&from=${data!.from}&to=${data!.to}${branchId ? `&branchId=${branchId}` : ""}`}>{r.code} · {r.name}</Link></td>
          <td className="num">{money(r.budget)}</td><td className="num">{money(r.actual)}</td>
          <td className={`num ${r.variance === 0 ? "" : r.favourable ? "pos" : "neg"}`}>{money(r.variance)}</td>
          <td className="num">{r.variancePercent === null ? "—" : `${r.variancePercent.toFixed(1)}%`}</td>
          <td>{r.variance === 0 ? tl("On budget") : r.favourable ? tl("Favourable") : tl("Adverse")}</td>
        </tr>
      ))}
      <tr><td><strong>{tl("Total")}{" "}{income ? tl("income") : tl("expenses")}</strong></td><td className="num"><strong>{money(budget)}</strong></td><td className="num"><strong>{money(actual)}</strong></td>
        <td className="num"><strong>{money(actual - budget)}</strong></td><td /><td /></tr>
    </>
  );

  return (
    <>
      <PageHeader title="Budget vs actual" subtitle="Approved budgets against posted ledger amounts, month by month. Favourable: income above budget or expenses below it." />
      <div className="filters">
        <YearSelect value={fy} onChange={setFy} years={years} />
        {range && <>
          <MonthField label={tl("From month")} value={range.from} onChange={(from) => setRange({ ...range, from })} />
          <MonthField label={tl("To month")} value={range.to} onChange={(to) => setRange({ ...range, to })} />
        </>}
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{c.membership.allBranches ? tl("All branches") : tl("My branches")}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
        <div className="row gap-sm">
          <ExportButtons disabled={!query} path={`${c.base}/reports/budget-vs-actual${query}`} name="budget-vs-actual" />
          <Button onClick={() => window.print()}>{tl("Print")}</Button>
        </div>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="stack">
          <Alert kind={data.budgets.length ? "info" : "warning"}>{tl(data.basis)}{data.budgets.length > 0 && <> {data.budgets.map((b) => (
            <span key={b.id}> <Link href={`${c.path}/budgets/${b.id}`}>{b.name}{" "}{tl("(revision")}{" "}{b.revision})</Link></span>))}</>}</Alert>
          <div className="grid grid-4">
            {[[tl("Income"), data.incomeBudget, data.incomeActual], [tl("Expenses"), data.expenseBudget, data.expenseActual], [tl("Net profit"), data.netBudget, data.netActual]].map(([l, b, a]) => (
              <div key={l as string} className="card stat"><div className="stat-label">{l as string}</div><div className={`stat-value ${(a as number) < 0 ? "neg" : ""}`}>{rupees(a as number)}</div>
                <div className="stat-sub">{tl("Budget")}{" "}{rupees(b as number)}{" "}{tl("· variance")}{" "}{rupees((a as number) - (b as number))}</div></div>
            ))}
          </div>
          <div className="card">
            <div className="card-head"><h2>{tl("Net profit by month: budget and actual")}</h2></div>
            <div className="card-body">
              <TrendChart data={data.months.map((m) => ({ month: shortMonth(m.month), income: m.incomeBudget - m.expenseBudget, expenses: m.incomeActual - m.expenseActual }))}
                labels={[tl("Budget"), tl("Actual")]} net={null} title={tl("Monthly net profit, budget and actual")} />
            </div>
          </div>
          <div className="card">
            {data.rows.length === 0 ? <Empty title="No budget or postings in these months." /> : (
              <div className="table-wrap"><table>
                <thead><tr><th>{tl("Ledger")}</th><th className="num">{tl("Budget")}</th><th className="num">{tl("Actual")}</th><th className="num">{tl("Variance")}</th><th className="num">{tl("Variance %")}</th><th>{tl("Result")}</th></tr></thead>
                <tbody>
                  {section(tl("Income"), data.rows.filter((r) => r.type === "Income"), data.incomeBudget, data.incomeActual, true)}
                  {section(tl("Expenses"), data.rows.filter((r) => r.type === "Expense"), data.expenseBudget, data.expenseActual, false)}
                </tbody>
                <tfoot><tr><td>{tl("Net profit")}</td><td className="num">{money(data.netBudget)}</td><td className="num">{money(data.netActual)}</td>
                  <td className={`num ${data.netActual >= data.netBudget ? "pos" : "neg"}`}>{money(data.netActual - data.netBudget)}</td><td /><td /></tr></tfoot>
              </table></div>
            )}
          </div>
        </div>
      )}
    </>
  );
}

export default function BudgetVsActualPage() {
  return <Suspense fallback={<Loading />}><Report /></Suspense>;
}
