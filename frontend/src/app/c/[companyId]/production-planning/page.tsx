"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { ProductionOverview } from "@/lib/overviewTypes";
import { Alert, Badge, Empty, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { KpiRow, MonthPicker, Panel, QuickLinks, thisMonth } from "@/components/Overview";

const STATUS_LABEL: Record<string, string> = { Draft: "Draft", Released: "Released", InProgress: "In progress", Completed: "Completed", Cancelled: "Cancelled" };

export default function ProductionPlanningOverviewPage() {
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<ProductionOverview>(`${c.base}/manufacturing/overview?month=${month}`);
  const p = c.path;
  const planned = data?.kpis.find((k) => k.key === "planned");
  const completed = data?.kpis.find((k) => k.key === "completed");
  return (
    <div className="stack">
      <PageHeader title="Production Planning (PP)" subtitle="Planned and completed production, schedule adherence and material shortages, from production orders." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months} links={{ released: `${p}/production-orders`, shortages: `${p}/mrp` }} />

        <div className="grid grid-2">
          <Panel title="Planned vs completed quantity by month" link={`${p}/reports/production-yield`} linkLabel="Yield & WIP">
            <div className="card-body">
              {planned && completed && (planned.trend.some((v) => v) || completed.trend.some((v) => v)) ? (
                <TrendChart data={data.period.months.map((m, i) => ({ month: m, income: planned.trend[i] ?? 0, expenses: completed.trend[i] ?? 0 }))}
                  labels={["Planned", "Completed"]} net={null} title="Monthly planned and completed production quantity" />
              ) : <Empty title="No production in these months." />}
              <p className="small muted">Quantities of different items are added together.</p>
            </div>
          </Panel>
          <Panel title="Production orders by status" link={`${p}/production-orders`}>
            <table><tbody>
              {data.statuses.map((s) => <tr key={s.status}><td>{STATUS_LABEL[s.status] ?? s.status}</td><td className="num">{s.count}</td></tr>)}
              <tr><td>On hold</td><td className="num">{data.onHold}</td></tr>
            </tbody></table>
            <div className="card-body small muted">
              Average lead time of orders completed in the month: {data.averageLeadDays === null ? "—" : `${data.averageLeadDays} days`}.
              {" "}{data.boms} active BOM(s), {data.workCentres} work centre(s).
            </div>
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title="Production orders (recent)" link={`${p}/production-orders`}>
            {data.orders.length === 0 ? <Empty title="No production orders yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>Order</th><th>Item</th><th className="num">Planned</th><th className="num">Completed</th><th>Due</th><th>Status</th></tr></thead>
              <tbody>{data.orders.map((o) => <tr key={o.id}><td className="mono"><Link href={`${p}/production-orders/${o.id}`}>{o.number ?? "(draft)"}</Link></td>
                <td>{o.itemCode} · {o.itemName}</td><td className="num">{qtyFmt(o.plannedQuantity)}</td><td className="num">{qtyFmt(o.completedQuantity)}</td>
                <td>{o.plannedDate ? date(o.plannedDate) : "—"}</td><td><StatusBadge status={o.status} />{o.onHold && <> <Badge tone="warn">On hold</Badge></>}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title="Material shortages for open orders" link={`${p}/mrp`} linkLabel="MRP">
            {data.shortages.length === 0 ? <Empty title="No component is short for released orders." /> : <div className="table-wrap"><table>
              <thead><tr><th>Component</th><th>Warehouse</th><th className="num">Required</th><th className="num">Available</th><th className="num">Short</th></tr></thead>
              <tbody>{data.shortages.map((s) => <tr key={`${s.itemId}-${s.warehouse}`}><td>{s.itemCode} · {s.itemName}</td><td>{s.warehouse}</td>
                <td className="num">{qtyFmt(s.required)}</td><td className="num">{qtyFmt(s.available)}</td><td className="num neg">{qtyFmt(s.short)}</td></tr>)}</tbody>
            </table></div>}
            <div className="card-body small muted">Components still to issue on released and running orders, against unrestricted stock in each order&apos;s source warehouse.</div>
          </Panel>
        </div>

        <QuickLinks base={p} links={[
          { href: "boms", label: "BOM master", sub: "Bills of materials and versions" },
          { href: "work-centres", label: "Routing sheet", sub: "Work centres and operations" },
          { href: "mrp", label: "MRP run", sub: "Plan purchases and production" },
          { href: "production-orders", label: "Production order release", sub: "Create, release and complete" },
          { href: "shop-floor", label: "Shop floor", sub: "Confirmations, OEE and downtime" },
        ]} />
      </>}
    </div>
  );
}
