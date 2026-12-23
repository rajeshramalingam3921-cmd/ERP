"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { ProcurementOverview } from "@/lib/overviewTypes";
import { Alert, Badge, Empty, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";
import { KpiRow, MonthPicker, Panel, QuickLinks, ShareBars, thisMonth } from "@/components/Overview";
import { useT } from "@/lib/i18n";

/** Names the API gives to spend that has no category; category names themselves are company data and are not translated. */
const NO_CATEGORY = ["Uncategorised", "Services and other (no item)"];
const PO_STATE: Record<string, [string, "warn" | "info" | "bad"]> = { Overdue: ["Overdue", "bad"], PartiallyReceived: ["Partly received", "info"], Open: ["Open", "warn"] };
const pct = (v: number | null) => (v === null ? "—" : `${v.toFixed(1)}%`);

export default function ProcurementOverviewPage() {
  const tl = useT();
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<ProcurementOverview>(`${c.base}/overview/procurement?month=${month}`);
  const p = c.path;
  const spend = data?.kpis.find((k) => k.key === "spend");
  const po = data?.kpis.find((k) => k.key === "po-value");
  return (
    <div className="stack">
      <PageHeader title="Materials Management (Procurement)" subtitle="Requisitions, RFQs, orders, receipts and spend, from saved purchasing documents. Values are before tax." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months}
          links={{ "pr-value": `${p}/purchase-requisitions`, rfqs: `${p}/rfqs`, "po-value": `${p}/purchase-orders`, "grn-value": `${p}/goods-receipts`, spend: `${p}/supplier-invoices` }} />

        <div className="grid grid-2">
          <Panel title={tl("Requisitions (recent)")} link={`${p}/purchase-requisitions`}>
            {data.requisitions.length === 0 ? <Empty title="No requisitions yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("PR")}</th><th>{tl("Date")}</th><th>{tl("Material / description")}</th><th className="num">{tl("Amount")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.requisitions.map((r) => <tr key={r.id}><td className="mono"><Link href={`${p}/purchase-requisitions/${r.id}`}>{r.number ?? tl("(draft)")}</Link></td>
                <td>{date(r.date)}</td><td>{r.description}</td><td className="num">{money(r.amount)}</td><td><StatusBadge status={r.status} /></td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("RFQs (recent)")} link={`${p}/rfqs`}>
            {data.rfqs.length === 0 ? <Empty title="No RFQs yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("RFQ")}</th><th>{tl("Material")}</th><th className="num">{tl("Suppliers invited")}</th><th className="num">{tl("Quotes received")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.rfqs.map((r) => <tr key={r.id}><td className="mono"><Link href={`${p}/rfqs/${r.id}`}>{r.number ?? tl("(draft)")}</Link></td><td>{r.description}</td>
                <td className="num">{r.suppliersInvited}</td><td className="num">{r.quotesReceived}</td><td><StatusBadge status={r.status} /></td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Open purchase orders · {openPurchaseOrders} open, {overduePurchaseOrders} overdue", { openPurchaseOrders: data.openPurchaseOrders, overduePurchaseOrders: data.overduePurchaseOrders })} link={`${p}/purchase-orders`}>
            {data.openOrders.length === 0 ? <Empty title="No purchase orders waiting for goods." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("PO")}</th><th>{tl("Supplier")}</th><th className="num">{tl("Value")}</th><th>{tl("Expected")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.openOrders.map((o) => <tr key={o.id}><td className="mono"><Link href={`${p}/purchase-orders/${o.id}`}>{o.number}</Link></td><td>{o.supplier}</td>
                <td className="num">{money(o.value)}</td><td>{o.expectedDate ? date(o.expectedDate) : "—"}</td><td><Badge tone={PO_STATE[o.state]?.[1] ?? "neutral"}>{PO_STATE[o.state]?.[0] ?? o.state}</Badge></td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Goods receipts (recent)")} link={`${p}/goods-receipts`}>
            {data.receipts.length === 0 ? <Empty title="No goods receipts yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("GRN")}</th><th>{tl("PO")}</th><th>{tl("Supplier")}</th><th>{tl("Date")}</th><th className="num">{tl("Value")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.receipts.map((r) => <tr key={r.id}><td className="mono"><Link href={`${p}/goods-receipts/${r.id}`}>{r.number ?? tl("(draft)")}</Link></td><td className="mono">{r.purchaseOrderNumber}</td>
                <td>{r.supplier}</td><td>{date(r.date)}</td><td className="num">{money(r.value)}</td><td><StatusBadge status={r.status} /></td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Contract expiry")} link={`${p}/purchase-contracts`}>
            {data.contracts.length === 0 ? <Empty title="No active contracts." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Contract")}</th><th>{tl("Supplier")}</th><th>{tl("Valid till")}</th><th className="num">{tl("Days left")}</th></tr></thead>
              <tbody>{data.contracts.map((x) => <tr key={x.id}><td className="mono"><Link href={`${p}/purchase-contracts/${x.id}`}>{x.number}</Link></td><td>{x.supplier}</td><td>{date(x.validTo)}</td>
                <td className="num">{x.daysLeft < 0 ? <Badge tone="bad">{tl("Expired")}</Badge> : x.daysLeft <= 30 ? <Badge tone="warn">{x.daysLeft}</Badge> : x.daysLeft}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Supplier performance (since {supplierFrom})", { supplierFrom: date(data.supplierFrom) })} link={`${p}/reports/supplier-scorecard`} linkLabel={tl("Scorecard")}>
            {data.suppliers.length === 0 ? <Empty title="No scored suppliers yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Supplier")}</th><th className="num">{tl("On time")}</th><th className="num">{tl("Returns")}</th><th className="num">{tl("Score")}</th><th>{tl("Grade")}</th></tr></thead>
              <tbody>{data.suppliers.map((s) => <tr key={s.supplierId}><td>{s.name}</td><td className="num">{pct(s.onTimePercent)}</td><td className="num">{pct(s.returnPercent)}</td>
                <td className="num">{s.score === null ? "—" : s.score.toFixed(1)}</td><td>{s.grade}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Spend and orders by month")}>
            <div className="card-body">
              {spend && po && (spend.trend.some((v) => v) || po.trend.some((v) => v)) ? (
                <TrendChart data={data.period.months.map((m, i) => ({ month: m, income: spend.trend[i] ?? 0, expenses: po.trend[i] ?? 0 }))}
                  labels={[tl("Spend (posted bills)"), tl("PO value")]} net={null} title={tl("Monthly spend and purchase-order value")} />
              ) : <Empty title="No spend or orders in these months." />}
            </div>
          </Panel>
          <Panel title={tl("Spend by category (month)")}>
            {data.spendByCategory.length === 0 ? <Empty title="No posted supplier bills this month." /> : <ShareBars rows={data.spendByCategory.map((x) => (NO_CATEGORY.includes(x.name) ? { ...x, name: tl(x.name) } : x))} />}
          </Panel>
        </div>

        <QuickLinks base={p} links={[
          { href: "items", label: "Material master", sub: "Create or update items" },
          { href: "suppliers", label: "Supplier profile", sub: "Add or maintain suppliers" },
          { href: "purchase-orders", label: "PO approval queue", sub: "Orders waiting for approval" },
          { href: "goods-receipts", label: "Goods receipt", sub: "Receive material against a PO" },
          { href: "supplier-debit-notes", label: "Returns register", sub: "Supplier returns and debit notes" },
        ]} />
      </>}
    </div>
  );
}
