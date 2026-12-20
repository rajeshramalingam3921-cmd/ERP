"use client";
import Link from "next/link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { FinanceOverview, PnlFigures } from "@/lib/overviewTypes";
import { Alert, Badge, Empty, Loading, PageHeader } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { AgingTable, KpiRow, MonthPicker, Panel, QuickLinks, thisMonth } from "@/components/Overview";

const TYPE_LABEL: Record<string, string> = { Asset: "Assets", Liability: "Liabilities", Equity: "Equity", Income: "Income", Expense: "Expenses" };

function PnlRows({ m, y }: { m: PnlFigures; y: PnlFigures }) {
  const rows: [string, number, number, boolean?][] = [["Revenue", m.revenue, y.revenue], ["Cost of goods sold", m.costOfGoodsSold, y.costOfGoodsSold],
    ["Gross profit", m.grossProfit, y.grossProfit, true], ["Other income less other expenses", m.other, y.other], ["Net profit", m.netProfit, y.netProfit, true]];
  return (
    <tbody>
      {rows.map(([l, a, b, strong]) => <tr key={l}><td>{strong ? <strong>{l}</strong> : l}</td><td className={`num ${a < 0 ? "neg" : ""}`}>{money(a)}</td><td className={`num ${b < 0 ? "neg" : ""}`}>{money(b)}</td></tr>)}
      <tr><td>Net profit margin</td><td className="num">{m.netMarginPercent === null ? "—" : `${m.netMarginPercent}%`}</td><td className="num">{y.netMarginPercent === null ? "—" : `${y.netMarginPercent}%`}</td></tr>
    </tbody>
  );
}

export default function FinanceOverviewPage() {
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<FinanceOverview>(`${c.base}/overview/finance?month=${month}`);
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
          <Panel title="Trial balance summary" link={`${p}/reports/trial-balance`} linkLabel="Trial balance">
            <table>
              <thead><tr><th>Particulars</th><th className="num">Debit</th><th className="num">Credit</th></tr></thead>
              <tbody>{data.trialBalance.map((r) => <tr key={r.type}><td>{TYPE_LABEL[r.type] ?? r.type}</td><td className="num">{money(r.debit)}</td><td className="num">{money(r.credit)}</td></tr>)}</tbody>
              <tfoot><tr><td>Total {data.trialBalanceBalanced ? <Badge tone="good">Balanced</Badge> : <Badge tone="bad">Not balanced</Badge>}</td>
                <td className="num">{money(data.trialBalanceDebit)}</td><td className="num">{money(data.trialBalanceCredit)}</td></tr></tfoot>
            </table>
            <div className="card-body small muted">Closing balances {date(data.trialBalanceFrom)} to {date(data.period.to)}.</div>
          </Panel>
          <Panel title="Profit & loss snapshot" link={`${p}/reports/profit-and-loss`} linkLabel="Profit & loss">
            <table>
              <thead><tr><th /><th className="num">Month</th><th className="num">Year to date</th></tr></thead>
              <PnlRows m={data.month} y={data.yearToDate} />
            </table>
            <div className="card-body small muted">Year to date from {date(data.yearFrom)}. Revenue and cost of goods sold follow the financial ratios report.</div>
          </Panel>
        </div>

        <div className="grid grid-2">
          {data.payables && <Panel title={`Payables aging · as at ${date(data.payables.asOf)}`} link={`${p}/reports/supplier-aging`} linkLabel="Aging report"><AgingTable a={data.payables} /></Panel>}
          {data.receivables && <Panel title={`Receivables aging · as at ${date(data.receivables.asOf)}`} link={`${p}/reports/customer-aging`} linkLabel="Aging report"><AgingTable a={data.receivables} /></Panel>}
        </div>

        <div className="grid grid-2">
          {data.paymentsDue && (
            <Panel title="Supplier payments due (next 15 days and overdue)" link={`${p}/payment-proposals`} linkLabel="Payment proposals">
              {data.paymentsDue.length === 0 ? <Empty title="Nothing due." /> : <div className="table-wrap"><table>
                <thead><tr><th>Due</th><th>Supplier</th><th>Bill</th><th className="num">Outstanding</th></tr></thead>
                <tbody>{data.paymentsDue.map((b) => <tr key={b.supplierInvoiceId}><td>{date(b.dueDate)}{b.daysOverdue > 0 && <span className="neg small"> · {b.daysOverdue} d overdue</span>}</td>
                  <td>{b.supplierName}</td><td className="mono"><Link href={`${p}/supplier-invoices/${b.supplierInvoiceId}`}>{b.number}</Link></td><td className="num">{money(b.outstanding)}</td></tr>)}</tbody>
                <tfoot><tr><td colSpan={3}>Total due</td><td className="num">{money(data.paymentsDueTotal)}</td></tr></tfoot>
              </table></div>}
            </Panel>
          )}
          <Panel title="Cash and bank position" link={`${p}/reports/cash-book`} linkLabel="Cash and bank book">
            <table><tbody>
              <tr><td>Bank balances</td><td className="num">{money(data.bankBalance)}</td></tr>
              <tr><td>Cash in hand</td><td className="num">{money(data.cashBalance)}</td></tr>
            </tbody><tfoot><tr><td>Total</td><td className="num">{money(data.bankBalance + data.cashBalance)}</td></tr></tfoot></table>
            <div className="card-body small muted">Ledger balances as at {date(data.period.to)}.</div>
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title="Expenses vs budget" link={`${p}/reports/budget-vs-actual`} linkLabel="Budget vs actual">
            <div className="card-body">
              {data.expenseVsBudget.every((x) => x.actual === 0 && !x.budget) ? <Empty title="No expenses or budget in these months." /> : (
                <TrendChart data={data.expenseVsBudget.map((x) => ({ month: x.month, income: x.actual, expenses: x.budget ?? 0 }))}
                  labels={["Actual expenses", data.hasBudget ? "Budget" : "Budget (none approved)"]} net={null} title="Monthly expenses against budget" />
              )}
            </div>
          </Panel>
          <Panel title="Period close checklist" link={`${p}/year-end`} linkLabel="Period and year-end">
            <ul className="close-list">
              {data.periodClose.map((s) => (
                <li key={s.key}>
                  <Badge tone={s.state === "done" ? "good" : s.state === "pending" ? "warn" : "neutral"}>{s.state === "done" ? "Done" : s.state === "pending" ? "Pending" : "N/A"}</Badge>
                  <div><strong>{s.link ? <Link href={`${p}/${s.link}`}>{s.label}</Link> : s.label}</strong><div className="small muted">{s.detail}</div></div>
                </li>
              ))}
            </ul>
          </Panel>
        </div>

        <QuickLinks base={p} links={[
          { href: "journals", label: "Journal entry", sub: "Create, approve and post journals" },
          { href: "supplier-invoices", label: "Supplier invoice", sub: "Record supplier bills (AP)" },
          { href: "customer-receipts", label: "Customer receipt", sub: "Record payments from customers (AR)" },
          { href: "bank", label: "Bank reconciliation", sub: "Match statements with the books" },
          { href: "assets", label: "Asset register", sub: "Fixed assets and depreciation" },
          { href: "reports/gst-compliance", label: "Tax reconciliation", sub: "GST returns and 2B matching" },
        ]} />
      </>}
    </div>
  );
}
