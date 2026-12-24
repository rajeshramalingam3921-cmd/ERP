"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { FinanceOverview, PnlFigures } from "@/lib/overviewTypes";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { AgingTable, KpiRow, MonthPicker, Panel, QuickLinks, thisMonth } from "@/components/Overview";
import { useT } from "@/lib/i18n";

const TYPE_LABEL: Record<string, string> = { Asset: "Assets", Liability: "Liabilities", Equity: "Equity", Income: "Income", Expense: "Expenses" };

function PnlRows({ m, y }: { m: PnlFigures; y: PnlFigures }) {
  const tl = useT();
  const rows: [string, number, number, boolean?][] = [[tl("Revenue"), m.revenue, y.revenue], [tl("Cost of goods sold"), m.costOfGoodsSold, y.costOfGoodsSold],
    [tl("Gross profit"), m.grossProfit, y.grossProfit, true], [tl("Other income less other expenses"), m.other, y.other], [tl("Net profit"), m.netProfit, y.netProfit, true]];
  return (
    <tbody>
      {rows.map(([l, a, b, strong]) => <tr key={l}><td>{strong ? <strong>{l}</strong> : l}</td><td className={`num ${a < 0 ? "neg" : ""}`}>{money(a)}</td><td className={`num ${b < 0 ? "neg" : ""}`}>{money(b)}</td></tr>)}
      <tr><td>{tl("Net profit margin")}</td><td className="num">{m.netMarginPercent === null ? "—" : `${m.netMarginPercent}%`}</td><td className="num">{y.netMarginPercent === null ? "—" : `${y.netMarginPercent}%`}</td></tr>
    </tbody>
  );
}

export default function FinanceOverviewPage() {
  const tl = useT();
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<FinanceOverview>(`${c.base}/overview/finance?month=${month}`, { written: true });
  const p = c.path;
  return (
    <div className="stack">
      <PageHeader title="Finance & Accounting" subtitle="Balance sheet position, aging, cash, profit and the month-end close, from posted ledger entries." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months}
          links={{ assets: `${p}/reports/balance-sheet`, liabilities: `${p}/reports/balance-sheet`, equity: `${p}/reports/balance-sheet`, "current-ratio": `${p}/reports/financial-ratios`, "net-profit": `${p}/reports/profit-and-loss` }} />

        <div className="grid grid-2">
          <Panel title={tl("Trial balance summary")} link={`${p}/reports/trial-balance`} linkLabel={tl("Trial balance")}>
            <table>
              <thead><tr><th>{tl("Particulars")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th></tr></thead>
              <tbody>{data.trialBalance.map((r) => <tr key={r.type}><td>{tl(TYPE_LABEL[r.type] ?? r.type)}</td><td className="num">{money(r.debit)}</td><td className="num">{money(r.credit)}</td></tr>)}</tbody>
              <tfoot><tr><td>{tl("Total")}{" "}{data.trialBalanceBalanced ? <Badge tone="good">{tl("Balanced")}</Badge> : <Badge tone="bad">{tl("Not balanced")}</Badge>}</td>
                <td className="num">{money(data.trialBalanceDebit)}</td><td className="num">{money(data.trialBalanceCredit)}</td></tr></tfoot>
            </table>
            <div className="card-body small muted">{tl("Closing balances, {from} to {to}.", { from: date(data.trialBalanceFrom), to: date(data.period.to) })}</div>
          </Panel>
          <Panel title={tl("Profit & loss snapshot")} link={`${p}/reports/profit-and-loss`} linkLabel={tl("Profit & loss")}>
            <table>
              <thead><tr><th /><th className="num">{tl("Month")}</th><th className="num">{tl("Year to date")}</th></tr></thead>
              <PnlRows m={data.month} y={data.yearToDate} />
            </table>
            <div className="card-body small muted">{tl("Year to date from {date}. Revenue and cost of goods sold follow the financial ratios report.", { date: date(data.yearFrom) })}</div>
          </Panel>
        </div>

        <div className="grid grid-2">
          {data.payables && <Panel title={tl("Payables aging · as at {date}", { date: date(data.payables.asOf) })} link={`${p}/reports/supplier-aging`} linkLabel={tl("Aging report")}><AgingTable a={data.payables} /></Panel>}
          {data.receivables && <Panel title={tl("Receivables aging · as at {date}", { date: date(data.receivables.asOf) })} link={`${p}/reports/customer-aging`} linkLabel={tl("Aging report")}><AgingTable a={data.receivables} /></Panel>}
        </div>

        <div className="grid grid-2">
          {data.paymentsDue && (
            <Panel title={tl("Supplier payments due (next 15 days and overdue)")} link={`${p}/payment-proposals`} linkLabel={tl("Payment proposals")}>
              {data.paymentsDue.length === 0 ? <Empty title="Nothing due." /> : <div className="table-wrap"><table>
                <thead><tr><th>{tl("Due")}</th><th>{tl("Supplier")}</th><th>{tl("Bill")}</th><th className="num">{tl("Outstanding")}</th></tr></thead>
                <tbody>{data.paymentsDue.map((b) => <tr key={b.supplierInvoiceId}><td>{date(b.dueDate)}{b.daysOverdue > 0 && <span className="neg small"> · {b.daysOverdue}{" "}{tl("d overdue")}</span>}</td>
                  <td>{b.supplierName}</td><td className="mono"><Link href={`${p}/supplier-invoices/${b.supplierInvoiceId}`}>{b.number}</Link></td><td className="num">{money(b.outstanding)}</td></tr>)}</tbody>
                <tfoot><tr><td colSpan={3}>{tl("Total due")}</td><td className="num">{money(data.paymentsDueTotal)}</td></tr></tfoot>
              </table></div>}
            </Panel>
          )}
          <Panel title={tl("Cash and bank position")} link={`${p}/reports/cash-book`} linkLabel={tl("Cash and bank book")}>
            <table><tbody>
              <tr><td>{tl("Bank balances")}</td><td className="num">{money(data.bankBalance)}</td></tr>
              <tr><td>{tl("Cash in hand")}</td><td className="num">{money(data.cashBalance)}</td></tr>
            </tbody><tfoot><tr><td>{tl("Total")}</td><td className="num">{money(data.bankBalance + data.cashBalance)}</td></tr></tfoot></table>
            <div className="card-body small muted">{tl("Ledger balances as at {date}.", { date: date(data.period.to) })}</div>
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Expenses vs budget")} link={`${p}/reports/budget-vs-actual`} linkLabel={tl("Budget vs actual")}>
            <div className="card-body">
              {data.expenseVsBudget.every((x) => x.actual === 0 && !x.budget) ? <Empty title="No expenses or budget in these months." /> : (
                <TrendChart data={data.expenseVsBudget.map((x) => ({ month: x.month, income: x.actual, expenses: x.budget ?? 0 }))}
                  labels={[tl("Actual expenses"), data.hasBudget ? tl("Budget") : tl("Budget (none approved)")]} net={null} title={tl("Monthly expenses against budget")} />
              )}
            </div>
          </Panel>
          <Panel title={tl("Period close checklist")} link={`${p}/year-end`} linkLabel={tl("Period and year-end")}>
            <ul className="close-list">
              {data.periodClose.map((s) => (
                <li key={s.key}>
                  <Badge tone={s.state === "done" ? "good" : s.state === "pending" ? "warn" : "neutral"}>{s.state === "done" ? tl("Done") : s.state === "pending" ? tl("Pending") : "N/A"}</Badge>
                  <div><strong>{s.link ? <Link href={`${p}/${s.link}`}>{tl(s.label)}</Link> : tl(s.label)}</strong><div className="small muted">{tl(s.detail)}</div></div>
                </li>
              ))}
            </ul>
          </Panel>
        </div>

        <QuickLinks base={p} links={[
          { href: "journals", label: tl("Journal entry"), sub: tl("Create, approve and post journals") },
          { href: "supplier-invoices", label: tl("Supplier invoice"), sub: tl("Record supplier bills (AP)") },
          { href: "customer-receipts", label: tl("Customer receipt"), sub: tl("Record payments from customers (AR)") },
          { href: "bank", label: tl("Bank reconciliation"), sub: tl("Match statements with the books") },
          { href: "assets", label: tl("Asset register"), sub: tl("Fixed assets and depreciation") },
          { href: "reports/gst-compliance", label: tl("Tax reconciliation"), sub: tl("GST returns and 2B matching") },
        ]} />
      </>}
    </div>
  );
}
