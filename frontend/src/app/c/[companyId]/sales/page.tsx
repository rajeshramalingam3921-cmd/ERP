"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money, monthShort } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SalesOverview } from "@/lib/overviewTypes";
import { Alert, Badge, Empty, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { KpiRow, MonthPicker, Panel, QuickLinks, fmtKpi, thisMonth } from "@/components/Overview";
import { useT } from "@/lib/i18n";

const conv = (a: number | null | undefined, b: number | null | undefined) => (a && b !== null && b !== undefined ? `${((b / a) * 100).toFixed(1)}%` : "—");

export default function SalesOverviewPage() {
  const tl = useT();
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<SalesOverview>(`${c.base}/overview/sales?month=${month}`);
  const p = c.path;
  const v = (key: string) => data?.kpis.find((k) => k.key === key)?.value ?? null;
  const steps: [string, string, string][] = [["enquiries", tl("Enquiry"), "crm"], ["quotations", tl("Quotation"), "quotations"], ["orders", tl("Sales order"), "sales-orders"],
    ["dispatch", tl("Dispatch"), "deliveries"], ["invoices", tl("Invoice"), "sales-invoices"]];
  return (
    <div className="stack">
      <PageHeader title="Sales & Distribution" subtitle="Enquiry to invoice for the month, open orders, dispatch, collections and returns. Values are before tax unless stated." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months}
          links={{ enquiries: `${p}/crm`, quotations: `${p}/quotations`, orders: `${p}/sales-orders`, dispatch: `${p}/deliveries`, invoices: `${p}/sales-invoices` }} />

        <div className="grid grid-2">
          <Panel title={tl("Sales pipeline (month)")}>
            <table>
              <thead><tr><th>{tl("Stage")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("From the previous stage")}</th></tr></thead>
              <tbody>{steps.map(([k, label, href], i) => (
                <tr key={k}><td><Link href={`${p}/${href}`}>{label}</Link></td><td className="num">{fmtKpi("inr", v(k))}</td>
                  <td className="num">{i === 0 ? "" : conv(v(steps[i - 1][0]), v(k))}</td></tr>
              ))}</tbody>
            </table>
            <div className="card-body small muted">{data.crmOn ? tl("Enquiries are CRM leads created in the month, at their expected value.") : tl("CRM is switched off, so enquiries are not counted.")}{" "}{tl("Stages are documents dated in the month, not a cohort followed through.")}</div>
          </Panel>
          <Panel title={tl("Quotations (recent)")} link={`${p}/quotations`}>
            {data.quotations.length === 0 ? <Empty title="No quotations yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Quotation")}</th><th>{tl("Customer")}</th><th className="num">{tl("Value")}</th><th>{tl("Valid till")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.quotations.map((q) => <tr key={q.id}><td className="mono"><Link href={`${p}/quotations/${q.id}`}>{q.number ?? tl("(draft)")}</Link></td><td>{q.customer}</td>
                <td className="num">{money(q.value)}</td><td>{q.validUntil ? date(q.validUntil) : "—"}</td><td><StatusBadge status={q.status} /></td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Open sales orders · {openOrderCount}", { openOrderCount: data.openOrderCount })} link={`${p}/reports/pending-orders`} linkLabel={tl("Pending orders")}>
            {data.openOrders.length === 0 ? <Empty title="No orders waiting for delivery." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Order")}</th><th>{tl("Customer")}</th><th className="num">{tl("Value")}</th><th>{tl("Delivery by")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.openOrders.map((o) => <tr key={o.id}><td className="mono"><Link href={`${p}/sales-orders/${o.id}`}>{o.number}</Link></td><td>{o.customer}</td>
                <td className="num">{money(o.value)}</td><td>{o.expectedDeliveryDate ? date(o.expectedDeliveryDate) : "—"}{o.late && <span className="neg small">{" "}{tl("· late")}</span>}</td>
                <td><Badge tone={o.state === "Open" ? "warn" : "info"}>{o.state === "Open" ? tl("Open") : tl("Partly delivered")}</Badge></td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Dispatch and delivery")} link={`${p}/deliveries`}>
            <div className="board">
              <div><strong>{data.dispatch.toPick}</strong><span className="small muted">{tl("Pick lists open")}</span></div>
              <div><strong>{data.dispatch.toDispatch}</strong><span className="small muted">{tl("Deliveries to dispatch")}</span></div>
              <div><strong>{data.dispatch.inTransit}</strong><span className="small muted">{tl("In transit")}</span></div>
              <div><strong>{data.dispatch.deliveredInMonth}</strong><span className="small muted">{tl("Delivered in month")}</span></div>
            </div>
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Invoices of the month: settlement")} link={`${p}/reports/customer-aging`} linkLabel={tl("Receivables aging")}>
            <table><tbody>
              <tr><td>{tl("Invoiced ({count}, with tax)", { count: data.invoices.invoices })}</td><td className="num">{money(data.invoices.invoiced)}</td></tr>
              <tr><td>{tl("Settled by receipts and credit notes")}</td><td className="num">{money(data.invoices.settled)}</td></tr>
              <tr><td>{tl("Still open")}</td><td className="num">{money(data.invoices.open)}</td></tr>
              <tr><td>{tl("of which overdue")}</td><td className="num neg">{money(data.invoices.overdue)}</td></tr>
            </tbody></table>
            <div className="card-body small muted">{tl("{paid} paid · {partly} partly paid · {unpaid} unpaid.", { paid: data.invoices.paid, partly: data.invoices.partlyPaid, unpaid: data.invoices.unpaid })}</div>
          </Panel>
          <Panel title={tl("Customer returns (month)")} link={`${p}/customer-notes`} linkLabel={tl("Credit notes")}>
            <table><tbody>
              <tr><td>{tl("Return credit notes")}</td><td className="num">{data.returns.notes}</td></tr>
              <tr><td>{tl("Value (with tax)")}</td><td className="num">{money(data.returns.value)}</td></tr>
              <tr><td>{tl("Posted")}</td><td className="num">{data.returns.posted}</td></tr>
              <tr><td>{tl("Draft or waiting for approval")}</td><td className="num">{data.returns.pending}</td></tr>
            </tbody></table>
          </Panel>
        </div>

        <div className="grid grid-2">
          {data.margin && (
            <Panel title={tl("Revenue and gross margin by month")} link={`${p}/reports/sales-margin`} linkLabel={tl("Sales margin")}>
              <div className="card-body">
                {data.margin.every((m) => m.revenue === 0) ? <Empty title="No invoiced sales in these months." /> : (
                  <TrendChart data={data.margin.map((m) => ({ month: m.month, income: m.revenue, expenses: m.margin }))} labels={[tl("Revenue"), tl("Gross margin")]} net={null}
                    title={tl("Monthly revenue and gross margin")} />
                )}
                <p className="small muted">{tl("Margin %:")}{" "}{data.margin.map((m) => `${monthShort(m.month)} ${m.marginPercent === null ? "—" : m.marginPercent.toFixed(1) + "%"}`).join(" · ")}</p>
              </div>
            </Panel>
          )}
          <Panel title={tl("Top customers (month)")} link={`${p}/reports/sales-register`} linkLabel={tl("Sales register")}>
            {data.topCustomers.length === 0 ? <Empty title="No invoiced sales this month." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Customer")}</th><th className="num">{tl("Sales")}</th><th className="num">{tl("Share")}</th><th className="num">{tl("Last month")}</th></tr></thead>
              <tbody>{data.topCustomers.map((t) => <tr key={t.customerId}><td>{t.name}</td><td className="num">{money(t.sales)}</td>
                <td className="num">{t.sharePercent === null ? "—" : `${t.sharePercent}%`}</td><td className="num">{money(t.previous)}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>

        <QuickLinks base={p} links={[
          { href: "customers", label: "Customer master", sub: "Customers, credit and tax settings" },
          { href: "sales-orders", label: "Sales order", sub: "Create and approve orders" },
          { href: "pick-lists", label: "Pick list", sub: "Pick and pack for dispatch" },
          { href: "deliveries", label: "Delivery", sub: "Dispatch and proof of delivery" },
          { href: "sales-invoices", label: "Sales invoice", sub: "Bill deliveries and services" },
        ]} />
      </>}
    </div>
  );
}
