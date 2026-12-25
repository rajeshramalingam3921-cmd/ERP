"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, fyRange, money, qtyFmt, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { AgingSummary, ExecutiveDashboard, PartyTotal } from "@/lib/types";
import { Alert, Badge, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { useT } from "@/lib/i18n";

/** Where each kind of pending approval is decided. */
const APPROVAL_PATH: Record<string, string> = {
  journals: "journals?status=PendingApproval", "purchase-requisitions": "purchase-requisitions", "purchase-orders": "purchase-orders",
  "po-amendments": "purchase-orders", "supplier-invoices": "supplier-invoices", "supplier-payments": "supplier-payments",
  "payment-proposals": "payment-proposals", "supplier-banks": "suppliers", "tds-challans": "tds-challans", "sales-orders": "sales-orders",
  "sales-invoices": "sales-invoices", "customer-notes": "customer-notes", "stock-adjustments": "stock-adjustments",
  "standard-costs": "standard-costs", "engineering-changes": "engineering-changes", leave: "attendance",
  advances: "payroll", reimbursements: "payroll", payroll: "payroll", "asset-transactions": "assets", depreciation: "depreciation",
  budgets: "budgets", "year-end": "year-end",
  "supplier-debit-notes": "supplier-debit-notes?status=PendingApproval", "contra-vouchers": "contra-vouchers?status=PendingApproval",
  "customer-refunds": "customer-refunds?status=PendingApproval",
};

const pct = (n: number | null | undefined) => (n === null || n === undefined ? "—" : `${n.toFixed(1)}%`);

function change(tl: ReturnType<typeof useT>, cur: number, prev: number) {
  if (prev === 0) return cur === 0 ? tl("No change on the previous period") : tl("Previous period: {previous}", { previous: rupees(prev) });
  const pctDiff = ((cur - prev) / Math.abs(prev)) * 100;
  return tl("{change} on the previous period ({previous})", { change: `${pctDiff >= 0 ? "▲" : "▼"} ${Math.abs(pctDiff).toFixed(1)}%`, previous: rupees(prev) });
}

function Tile({ label, value, sub, href, tone }: { label: string; value: number; sub?: string; href?: string; tone?: boolean }) {
  return (
    <div className="card stat">
      <div className="stat-label">{label}</div>
      <div className={`stat-value ${tone && value < 0 ? "neg" : ""}`}>{href ? <Link href={href} style={{ color: "inherit" }}>{rupees(value)}</Link> : rupees(value)}</div>
      {sub && <div className="stat-sub">{sub}</div>}
    </div>
  );
}

function Aging({ title, a, href }: { title: string; a: AgingSummary; href: string }) {
  const tl = useT();
  return (
    <div className="card">
      <div className="card-head"><h2>{title}</h2><Link href={href}>{tl("Aging report")}</Link></div>
      <table><tbody>
        <tr><td>{tl("Not yet due")}</td><td className="num">{money(a.notDue)}</td></tr>
        <tr><td>{tl("Overdue")}</td><td className="num">{money(a.overdue)}</td></tr>
        <tr><td className="muted">{tl("of which over 90 days")}</td><td className="num muted">{money(a.over90)}</td></tr>
        <tr><td><strong>{tl("Open documents")}</strong></td><td className="num"><strong>{money(a.openDocuments)}</strong></td></tr>
      </tbody></table>
      <div className="card-body small muted">{tl("As at {asOf}", { asOf: date(a.asOf) })}</div>
    </div>
  );
}

function Parties({ title, rows, link }: { title: string; rows: PartyTotal[]; link: (id: string) => string }) {
  return (
    <div className="card">
      <div className="card-head"><h2>{title}</h2></div>
      {rows.length === 0 ? <Empty title="None in this period." /> : (
        <table><tbody>{rows.map((r) => <tr key={r.id}><td><Link href={link(r.id)}>{r.name}</Link></td><td className="num">₹{money(r.amount)}</td></tr>)}</tbody></table>
      )}
    </div>
  );
}

export default function DashboardPage() {
  const tl = useT();
  const c = useCompany();
  const fy = useMemo(() => fyRange(c.company.financialYearStartMonth), [c.company.financialYearStartMonth]);
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const [branchId, setBranchId] = useState("");
  const { data, error, loading } = useApi<ExecutiveDashboard>(`${c.base}/reports/executive${qs({ from, to, branchId })}`, { written: true });
  const range = `from=${from}&to=${to}${branchId ? `&branchId=${branchId}` : ""}`;
  const ledger = (id: string) => `${c.path}/reports/ledger?account=${id}&${range}`;
  const f = data?.finance, s = data?.sales, p = data?.purchases, inv = data?.inventory, tax = data?.tax;
  const mfg = data?.manufacturing, qm = data?.quality, pm = data?.maintenance;
  const pending = data?.approvals.reduce((n, a) => n + a.count, 0) ?? 0;
  const nothing = data && !f && !s && !p && !inv && !tax && !data.budget && !mfg && !qm && !pm && data.approvals.length === 0;

  return (
    <>
      <PageHeader
        title="Dashboard"
        subtitle={[c.company.name, tl("every figure comes from posted transactions; follow a link to see its source"), data?.generatedAtUtc ? tl("Updated {generatedAtUtc}", { generatedAtUtc: dateTime(data.generatedAtUtc) }) : ""].filter(Boolean).join(" · ")}
      />
      <div className="filters">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{c.membership.allBranches ? tl("All branches") : tl("My branches")}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
      </div>
      <Alert>{error}</Alert>
      {data?.notes.map((n) => <Alert key={n} kind="info">{n}</Alert>)}
      {loading && !data ? <Loading /> : nothing ? <Alert kind="info">{tl("Your role does not include any of the reports shown on the dashboard.")}</Alert> : data && (
        <div className="stack">
          {(f || s || p) && (
            <div className="grid grid-4">
              {f && <Tile label={tl("Net profit")} value={f.netProfit} tone sub={change(tl, f.netProfit, f.previousNetProfit)} href={`${c.path}/reports/profit-and-loss?${range}`} />}
              {s && <Tile label={tl("Net sales (before tax)")} value={s.netSales} sub={change(tl, s.netSales, s.previousNetSales)} href={`${c.path}/reports/sales-register?from=${from}&to=${to}`} />}
              {p && <Tile label={tl("Purchases (before tax)")} value={p.netPurchases} sub={change(tl, p.netPurchases, p.previousNetPurchases)} href={`${c.path}/supplier-invoices`} />}
              {f && <Tile label={tl("Cash and bank")} value={f.cashAndBankTotal} tone sub={tl("As at {to}", { to: date(to) })} />}
            </div>
          )}

          {data.approvals.length > 0 && (
            <div className="card">
              <div className="card-head"><h2>{tl("Waiting for approval")}</h2><span className="muted small">{tl("{pending} in total", { pending })}</span></div>
              {pending === 0 ? <div className="card-body muted">{tl("Nothing is waiting for a decision you can take.")}</div> : (
                <div className="table-wrap"><table><tbody>
                  {data.approvals.filter((a) => a.count > 0).map((a) => (
                    <tr key={a.kind}><td><Link href={`${c.path}/${APPROVAL_PATH[a.kind] ?? ""}`}>{tl(a.label)}</Link></td><td className="num"><strong>{a.count}</strong></td></tr>
                  ))}
                </tbody></table></div>
              )}
            </div>
          )}

          {(f || inv || tax) && (
            <div className="grid grid-4">
              {f && <Tile label={tl("Receivables")} value={f.receivables} sub={tl("Trade debtors (ledger)")} href={c.has("sales.view") ? `${c.path}/reports/customer-aging` : undefined} />}
              {f && <Tile label={tl("Payables")} value={f.payables} sub={tl("Trade creditors (ledger)")} href={c.has("purchase.view") ? `${c.path}/reports/supplier-aging` : undefined} />}
              {inv && <Tile label={tl("Stock value")} value={inv.stockValue} sub={tl("{itemsInStock} item(s) in stock · {belowReorder} at or below reorder level", { itemsInStock: inv.itemsInStock, belowReorder: inv.belowReorder })} href={`${c.path}/inventory/stock-summary`} />}
              {tax && <Tile label={tl("Net GST payable")} value={tax.netGst} tone sub={tl("Output {outputGst} − input {inputGst}, before set-off rules", { outputGst: rupees(tax.outputGst), inputGst: rupees(tax.inputGst) })} href={`${c.path}/reports/tax?r=gst-summary`} />}
            </div>
          )}

          {(mfg || qm || pm) && (
            <div className="grid" style={{ gridTemplateColumns: "repeat(auto-fit, minmax(min(100%, 320px), 1fr))" }}>
              {mfg && (
                <div className="card">
                  <div className="card-head">
                    <h2>{tl("Manufacturing overview")}</h2>
                    <div className="row-actions small">
                      <Link href={`${c.path}/production-orders`}>{tl("Orders")}</Link>
                      <Link href={`${c.path}/shop-floor`}>{tl("Shop floor")}</Link>
                      <Link href={`${c.path}/capacity-planning`}>{tl("Capacity")}</Link>
                    </div>
                  </div>
                  <div className="table-wrap"><table><tbody>
                    <tr><td><Link href={`${c.path}/production-orders`}>{tl("Not released / Released / In progress")}</Link></td>
                      <td className="num">{mfg.draftOrders} / {mfg.releasedOrders} / {mfg.inProgressOrders}</td></tr>
                    <tr><td>{tl("On hold")}</td>
                      <td className="num">{mfg.onHoldOrders > 0 ? <Badge tone="warn">{mfg.onHoldOrders}</Badge> : 0}</td></tr>
                    <tr><td>{tl("Completed in period")}</td><td className="num">{mfg.completedInPeriod}</td></tr>
                    <tr><td>{tl("Open WIP (material cost)")}</td><td className="num">{rupees(mfg.openWipCost)}</td></tr>
                    <tr><td><Link href={`${c.path}/shop-floor`}>{tl("Confirmed output (good / scrap)")}</Link></td>
                      <td className="num">{qtyFmt(mfg.goodQuantity)} / {qtyFmt(mfg.scrapQuantity)}</td></tr>
                    <tr><td>{tl("Yield")}</td><td className="num">{pct(mfg.yieldPercent)}</td></tr>
                    <tr><td>{tl("Average OEE")}</td>
                      <td className="num">{mfg.averageOeePercent === null ? "—" : <Badge tone={mfg.averageOeePercent >= 85 ? "good" : mfg.averageOeePercent >= 60 ? "warn" : "bad"}>{pct(mfg.averageOeePercent)}</Badge>}</td></tr>
                    <tr><td>{tl("Downtime")}</td><td className="num">{tl("{downtimeMinutes} min", { downtimeMinutes: qtyFmt(mfg.downtimeMinutes) })}</td></tr>
                  </tbody></table></div>
                  <div className="card-body small muted">{tl("From production orders and recorded shop-floor confirmations.")}</div>
                </div>
              )}

              {qm && (
                <div className="card">
                  <div className="card-head">
                    <h2>{tl("Quality overview")}</h2>
                    <div className="row-actions small">
                      <Link href={`${c.path}/quality`}>{tl("Overview")}</Link>
                      <Link href={`${c.path}/inspection-lots`}>{tl("Lots")}</Link>
                      <Link href={`${c.path}/ncrs`}>{tl("NCRs")}</Link>
                      <Link href={`${c.path}/gauges`}>{tl("Gauges")}</Link>
                    </div>
                  </div>
                  <div className="table-wrap"><table><tbody>
                    <tr><td><Link href={`${c.path}/inspection-lots`}>{tl("Open inspection lots")}</Link></td><td className="num">{qm.openLots}</td></tr>
                    <tr><td>{tl("Lots decided in period")}</td><td className="num">{qm.lotsDecided}</td></tr>
                    <tr><td>{tl("Acceptance rate")}</td><td className="num">{pct(qm.acceptancePercent)}</td></tr>
                    <tr><td><Link href={`${c.path}/ncrs`}>{tl("Open non-conformances")}</Link></td><td className="num">{qm.openNcrs}</td></tr>
                    <tr><td>{tl("Overdue CAPA actions")}</td>
                      <td className="num">{qm.overdueCapaActions > 0 ? <Badge tone="bad">{qm.overdueCapaActions}</Badge> : 0}</td></tr>
                    <tr><td><Link href={`${c.path}/gauges`}>{tl("Gauges due for calibration")}</Link></td>
                      <td className="num">{qm.gaugesDue > 0 ? <Badge tone="warn">{qm.gaugesDue}</Badge> : 0}</td></tr>
                    <tr><td>{tl("Quality-held stock")}</td><td className="num">{qtyFmt(qm.qualityHeldStock)}</td></tr>
                    <tr><td>{tl("Blocked stock")}</td>
                      <td className={`num ${qm.blockedStock > 0 ? "neg" : ""}`}>{qtyFmt(qm.blockedStock)}</td></tr>
                  </tbody></table></div>
                  <div className="card-body small muted">{tl("Decided lots in period and live inspection, CAPA and stock holds.")}</div>
                </div>
              )}

              {pm && (
                <div className="card">
                  <div className="card-head">
                    <h2>{tl("Plant maintenance overview")}</h2>
                    <div className="row-actions small">
                      <Link href={`${c.path}/maintenance`}>{tl("Overview")}</Link>
                      <Link href={`${c.path}/maintenance-orders`}>{tl("Work orders")}</Link>
                      <Link href={`${c.path}/maintenance-plans`}>{tl("Plans")}</Link>
                    </div>
                  </div>
                  <div className="table-wrap"><table><tbody>
                    <tr><td><Link href={`${c.path}/maintenance-orders`}>{tl("Open work orders")}</Link></td><td className="num">{pm.openWorkOrders}</td></tr>
                    <tr><td>{tl("Overdue work orders")}</td>
                      <td className="num">{pm.overdueWorkOrders > 0 ? <Badge tone="bad">{pm.overdueWorkOrders}</Badge> : 0}</td></tr>
                    <tr><td><Link href={`${c.path}/maintenance-plans`}>{tl("PM plans due (no open WO)")}</Link></td>
                      <td className="num">{pm.plansDue > 0 ? <Badge tone="warn">{pm.plansDue}</Badge> : 0}</td></tr>
                    <tr><td>{tl("Breakdowns in period")}</td><td className="num">{pm.breakdownsInPeriod}</td></tr>
                    <tr><td>{tl("Downtime in period")}</td><td className="num">{qtyFmt(pm.downtimeHoursInPeriod)} h</td></tr>
                    <tr><td>{tl("Preventive share")}</td><td className="num">{pct(pm.preventiveSharePercent)}</td></tr>
                  </tbody></table></div>
                  <div className="card-body small muted">{tl("From preventive plans and completed maintenance work orders.")}</div>
                </div>
              )}
            </div>
          )}

          {(f || data.trade) && (
            <div className="grid grid-2">
              {f && (
                <div className="card">
                  <div className="card-head"><h2>{tl("Income and expenses by month")}</h2></div>
                  <div className="card-body">
                    {f.trend.every((t) => t.income === 0 && t.expenses === 0) ? <Empty title="No income or expense postings in this period." /> : <TrendChart data={f.trend} />}
                  </div>
                </div>
              )}
              {data.trade && (
                <div className="card">
                  <div className="card-head"><h2>{tl("Sales and purchases by month")}</h2></div>
                  <div className="card-body">
                    {data.trade.every((t) => !t.sales && !t.purchases) ? <Empty title="No sales or purchases in this period." /> : (
                      <TrendChart data={data.trade.map((t) => ({ month: t.month, income: t.sales ?? 0, expenses: t.purchases ?? 0 }))}
                        labels={[s ? tl("Sales") : tl("Sales (no access)"), p ? tl("Purchases") : tl("Purchases (no access)")]} net={null} title={tl("Monthly sales and purchases before tax")} />
                    )}
                  </div>
                </div>
              )}
            </div>
          )}

          {(s?.receivables || p?.payables) && (
            <div className="grid grid-2">
              {s?.receivables && <Aging title={tl("Receivables aging")} a={s.receivables} href={`${c.path}/reports/customer-aging`} />}
              {p?.payables && <Aging title={tl("Payables aging")} a={p.payables} href={`${c.path}/reports/supplier-aging`} />}
            </div>
          )}

          {(s || p) && (
            <div className="grid grid-2">
              {s && <Parties title={tl("Top customers (net sales)")} rows={s.topCustomers} link={(id) => `${c.path}/reports/customer-ledger?customer=${id}&from=${from}&to=${to}`} />}
              {p && <Parties title={tl("Top suppliers (purchases)")} rows={p.topSuppliers} link={(id) => `${c.path}/reports/supplier-ledger?supplier=${id}&from=${from}&to=${to}`} />}
            </div>
          )}

          {(f || tax) && (
            <div className="grid grid-2">
              {f && (
                <div className="card">
                  <div className="card-head"><h2>{tl("Cash and bank balances")}</h2></div>
                  {f.cashAndBank.length === 0 ? <Empty title="No cash or bank ledgers with a balance." /> : (
                    <table><tbody>{f.cashAndBank.map((a) => <tr key={a.accountId}><td><Link href={ledger(a.accountId)}>{a.code} · {a.name}</Link></td>
                      <td className={`num ${a.balance < 0 ? "neg" : ""}`}>{money(a.balance)}</td></tr>)}</tbody>
                      <tfoot><tr><td>{tl("Total")}</td><td className="num">{money(f.cashAndBankTotal)}</td></tr></tfoot></table>
                  )}
                </div>
              )}
              {tax && (
                <div className="card">
                  <div className="card-head"><h2>{tl("Tax liabilities")}</h2><Link href={`${c.path}/reports/tax?r=gst-summary`}>{tl("GST reconciliation")}</Link></div>
                  <table><tbody>
                    <tr><td>{tl("Output GST")}</td><td className="num">{money(tax.outputGst)}</td></tr>
                    <tr><td>{tl("Input GST")}</td><td className="num">{money(tax.inputGst)}</td></tr>
                    <tr><td><strong>{tl("Net GST (before set-off rules)")}</strong></td><td className="num"><strong>{money(tax.netGst)}</strong></td></tr>
                    <tr><td><Link href={`${c.path}/reports/tax?r=tds-register`}>{tl("TDS payable")}</Link></td><td className="num">{money(tax.tdsPayable)}</td></tr>
                    <tr><td><Link href={`${c.path}/reports/tax?r=tds-receivable`}>{tl("TDS receivable")}</Link></td><td className="num">{money(tax.tdsReceivable)}</td></tr>
                  </tbody></table>
                  <div className="card-body small muted">{tl("Ledger balances as at {asOf}. Check them against the returns before paying.", { asOf: date(tax.asOf) })}</div>
                </div>
              )}
            </div>
          )}

          {data.budget && (
            <div className="card">
              <div className="card-head"><h2>{tl("Budget vs actual")} · {data.budget.financialYear}</h2>
                <Link href={`${c.path}/reports/budget-vs-actual?fy=${data.budget.financialYearId}${branchId ? `&branchId=${branchId}` : ""}`}>{tl("Full report")}</Link></div>
              <div className="table-wrap"><table>
                <thead><tr><th /><th className="num">{tl("Budget")}</th><th className="num">{tl("Actual")}</th><th className="num">{tl("Variance")}</th></tr></thead>
                <tbody>
                  <tr><td>{tl("Income")}</td><td className="num">{money(data.budget.incomeBudget)}</td><td className="num">{money(data.budget.incomeActual)}</td>
                    <td className={`num ${data.budget.incomeActual >= data.budget.incomeBudget ? "pos" : "neg"}`}>{money(data.budget.incomeActual - data.budget.incomeBudget)}</td></tr>
                  <tr><td>{tl("Expenses")}</td><td className="num">{money(data.budget.expenseBudget)}</td><td className="num">{money(data.budget.expenseActual)}</td>
                    <td className={`num ${data.budget.expenseActual <= data.budget.expenseBudget ? "pos" : "neg"}`}>{money(data.budget.expenseActual - data.budget.expenseBudget)}</td></tr>
                  <tr><td><strong>{tl("Net profit")}</strong></td><td className="num"><strong>{money(data.budget.netBudget)}</strong></td><td className="num"><strong>{money(data.budget.netActual)}</strong></td>
                    <td className={`num ${data.budget.netActual >= data.budget.netBudget ? "pos" : "neg"}`}><strong>{money(data.budget.netActual - data.budget.netBudget)}</strong></td></tr>
                </tbody>
              </table></div>
              <div className="card-body small muted">{tl(data.budget.basis)}{" "}{tl("Whole months {from} to {to}.", { from: date(data.budget.from), to: date(data.budget.to) })}</div>
            </div>
          )}

          {inv && inv.lowStock.length > 0 && (
            <div className="card">
              <div className="card-head"><h2>{tl("Low stock")}</h2><Link href={`${c.path}/inventory/availability`}>{tl("Availability")}</Link></div>
              <div className="table-wrap"><table>
                <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Available")}</th><th className="num">{tl("Reorder level")}</th><th className="num">{tl("Reorder quantity")}</th></tr></thead>
                <tbody>{inv.lowStock.map((i) => <tr key={i.itemId}><td>{i.code} · {i.name}</td><td className={`num ${i.onHand <= 0 ? "neg" : ""}`}>{i.onHand}</td>
                  <td className="num">{i.reorderLevel}</td><td className="num">{i.reorderQuantity}</td></tr>)}</tbody>
              </table></div>
              {inv.belowReorder > inv.lowStock.length && <div className="card-body small muted">{tl("Showing {count} of {belowReorder}.", { count: inv.lowStock.length, belowReorder: inv.belowReorder })}</div>}
            </div>
          )}

          {data.branches && (
            <div className="card">
              <div className="card-head"><h2>{tl("Branch performance")}</h2></div>
              <div className="table-wrap"><table>
                <thead><tr><th>{tl("Branch")}</th>{s && <th className="num">{tl("Net sales")}</th>}<th className="num">{tl("Income")}</th><th className="num">{tl("Expenses")}</th><th className="num">{tl("Net profit")}</th></tr></thead>
                <tbody>{data.branches.map((b) => (
                  <tr key={b.branchId}><td><Link href={`${c.path}/reports/profit-and-loss?from=${from}&to=${to}&branchId=${b.branchId}`}>{b.code} · {b.name}</Link></td>
                    {s && <td className="num">{money(b.netSales ?? 0)}</td>}<td className="num">{money(b.income)}</td><td className="num">{money(b.expenses)}</td>
                    <td className={`num ${b.netProfit < 0 ? "neg" : ""}`}>{money(b.netProfit)}</td></tr>
                ))}</tbody>
              </table></div>
            </div>
          )}

          {f && (
            <div className="grid grid-3">
              <div className="card">
                <div className="card-head"><h2>{tl("Recent journals")}</h2><Link href={`${c.path}/journals`}>{tl("View all")}{f.draftJournals > 0 ? tl(" · {draftJournals} draft(s)", { draftJournals: f.draftJournals }) : ""}</Link></div>
                {f.recentJournals.length === 0 ? <Empty title="No journals yet." /> : (
                  <div className="table-wrap"><table>
                    <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Narration")}</th><th>{tl("Status")}</th><th className="num">{tl("Amount")}</th></tr></thead>
                    <tbody>{f.recentJournals.map((j) => (
                      <tr key={j.id}><td>{date(j.date)}</td><td className="mono"><Link href={`${c.path}/journals/${j.id}`}>{j.number ?? tl("(draft)")}</Link></td><td>{j.narration}</td>
                        <td><StatusBadge status={j.status} /></td><td className="num">{money(j.amount)}</td></tr>
                    ))}</tbody>
                  </table></div>
                )}
              </div>
              <div className="card">
                <div className="card-head"><h2>{tl("Largest expenses")}</h2></div>
                {f.topExpenses.length === 0 ? <Empty title="No expenses posted." /> : (
                  <table><tbody>{f.topExpenses.map((e) => <tr key={e.accountId}><td><Link href={ledger(e.accountId)}>{e.name}</Link></td><td className="num">₹{money(e.amount)}</td></tr>)}</tbody></table>
                )}
              </div>
            </div>
          )}
        </div>
      )}
    </>
  );
}
