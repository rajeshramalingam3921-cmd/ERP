"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt, SOURCE_LABEL } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { InventoryOverview } from "@/lib/overviewTypes";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";
import { KpiRow, MonthPicker, Panel, QuickLinks, ShareBars, thisMonth } from "@/components/Overview";
import { useT } from "@/lib/i18n";

export default function InventoryOverviewPage() {
  const tl = useT();
  const c = useCompany();
  const [month, setMonth] = useState(thisMonth());
  const { data, error, loading } = useApi<InventoryOverview>(`${c.base}/overview/inventory?month=${month}`);
  const p = c.path;
  return (
    <div className="stack">
      <PageHeader title="Inventory & Warehouse" subtitle="Stock value and quantity from the stock movement ledger; quality hold and blocked stock from current balances." />
      <MonthPicker month={month} setMonth={setMonth} period={data?.period} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <KpiRow kpis={data.kpis} months={data.period.months}
          links={{ "stock-value": `${p}/inventory/stock-summary`, "low-stock": `${p}/inventory/availability`, skus: `${p}/items`, "hold-value": `${p}/inspection-lots` }} />

        <div className="grid grid-2">
          <Panel title={tl("Stock by warehouse · as at {to}", { to: date(data.period.to) })} link={`${p}/inventory/stock-summary`} linkLabel={tl("Stock valuation")}>
            {data.warehouses.length === 0 ? <Empty title="No warehouses." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Warehouse")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Share")}</th></tr></thead>
              <tbody>{data.warehouses.map((w) => <tr key={w.warehouseId}><td>{w.code} · {w.name}</td><td className="num">{qtyFmt(w.quantity)}</td>
                <td className="num">{money(w.value)}</td><td className="num">{w.sharePercent === null ? "—" : `${w.sharePercent}%`}</td></tr>)}</tbody>
              <tfoot><tr><td>{tl("Total")}</td><td className="num">{qtyFmt(data.warehouses.reduce((n, w) => n + w.quantity, 0))}</td><td className="num">{money(data.warehouses.reduce((n, w) => n + w.value, 0))}</td><td /></tr></tfoot>
            </table></div>}
          </Panel>
          <Panel title={tl("Stock value by month end")}>
            {data.trend.every((t) => t.value === 0) ? <Empty title="No stock in these months." /> : <ShareBars rows={data.trend.map((t) => ({ name: t.month, amount: t.value }))} />}
            <div className="card-body small muted">{tl(data.binNote)}</div>
          </Panel>
        </div>

        <div className="grid grid-2">
          <Panel title={tl("Stock movements (recent)")} link={`${p}/inventory/movements`}>
            {data.movements.length === 0 ? <Empty title="No stock movements yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Date")}</th><th>{tl("Document")}</th><th>{tl("Item")}</th><th>{tl("Type")}</th><th>{tl("Warehouse")}</th><th className="num">{tl("Qty")}</th></tr></thead>
              <tbody>{data.movements.map((m, i) => <tr key={i}><td>{date(m.date)}</td><td className="mono">{m.sourceNumber}</td><td>{m.itemCode} · {m.itemName}</td>
                <td>{tl(SOURCE_LABEL[m.sourceType] ?? m.sourceType)}</td><td>{m.warehouse}</td><td className={`num ${m.quantity < 0 ? "neg" : ""}`}>{qtyFmt(m.quantity)}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Batches (recently received)")} link={`${p}/inventory/batch-expiry`} linkLabel={tl("Batch expiry")}>
            {data.batches.length === 0 ? <Empty title="No batch-tracked receipts yet." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Batch")}</th><th>{tl("Item")}</th><th>{tl("Received")}</th><th>{tl("Expiry")}</th><th className="num">{tl("On hand")}</th></tr></thead>
              <tbody>{data.batches.map((b) => <tr key={`${b.itemCode}-${b.batchNo}`}><td className="mono">{b.batchNo}</td><td>{b.itemCode} · {b.itemName}</td>
                <td>{date(b.firstReceived)}</td><td>{b.expiryDate ? date(b.expiryDate) : "—"}</td><td className="num">{qtyFmt(b.onHand)}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
        </div>

        <div className="grid grid-3">
          <Panel title={tl("Open cycle counts")} link={`${p}/cycle-counts`}>
            {data.cycleCounts.length === 0 ? <Empty title="No open counts." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Count")}</th><th>{tl("Warehouse")}</th><th className="num">{tl("Counted")}</th><th className="num">{tl("Variances")}</th></tr></thead>
              <tbody>{data.cycleCounts.map((x) => <tr key={x.id}><td className="mono"><Link href={`${p}/cycle-counts/${x.id}`}>{x.number}</Link></td><td>{x.warehouse}</td>
                <td className="num">{x.counted} / {x.lines}</td><td className="num">{x.variances}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Low stock · {belowReorder} item(s)", { belowReorder: data.belowReorder })} link={`${p}/inventory/availability`} linkLabel={tl("Availability")}>
            {data.lowStock.length === 0 ? <Empty title="Nothing at or below its reorder level." /> : <div className="table-wrap"><table>
              <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Available")}</th><th className="num">{tl("Reorder level")}</th><th className="num">{tl("Shortage")}</th></tr></thead>
              <tbody>{data.lowStock.map((i) => <tr key={i.itemId}><td>{i.code} · {i.name}</td><td className={`num ${i.onHand <= 0 ? "neg" : ""}`}>{qtyFmt(i.onHand)}</td>
                <td className="num">{qtyFmt(i.reorderLevel)}</td><td className="num">{qtyFmt(Math.max(0, i.reorderLevel - i.onHand))}</td></tr>)}</tbody>
            </table></div>}
          </Panel>
          <Panel title={tl("Quality hold and blocked stock (now)")} link={`${p}/inspection-lots`} linkLabel={tl("Inspection lots")}>
            <table><tbody>
              <tr><td>{tl("Quality inspection hold")}</td><td className="num">{qtyFmt(data.hold.qualityQuantity)}</td><td className="num">{money(data.hold.qualityValue)}</td></tr>
              <tr><td>{tl("Blocked")}</td><td className="num">{qtyFmt(data.hold.blockedQuantity)}</td><td className="num">{money(data.hold.blockedValue)}</td></tr>
            </tbody></table>
            <div className="card-body small muted">{tl("{count} item(s), valued at average cost.", { count: data.hold.items })}</div>
          </Panel>
        </div>

        <QuickLinks base={p} links={[
          { href: "goods-receipts", label: "Goods receipt", sub: "Receive against a purchase order" },
          { href: "stock-adjustments", label: "Goods issue / adjustment", sub: "Issue, receive or correct stock" },
          { href: "stock-transfers", label: "Transfer order", sub: "Move stock between warehouses" },
          { href: "cycle-counts", label: "Physical count", sub: "Cycle count and variances" },
          { href: "stock-adjustments", label: "Stock adjustment approval", sub: "Approve pending adjustments" },
        ]} />
      </>}
    </div>
  );
}
