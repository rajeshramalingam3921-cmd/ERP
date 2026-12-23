"use client";
import Link from "@/components/Link";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import { pct, type YieldReport } from "@/lib/mfgReportTypes";
import { Alert, Badge, Field, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { useT, rich } from "@/lib/i18n";

function Yield() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const [groupBy, setGroupBy] = useState<"Item" | "Order">("Item");
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId, groupBy });
  const { data, error, loading } = useApi<YieldReport>(`${c.base}/reports/production-yield${query}`);
  const diff = data && data.wipLedgerBalance !== null ? data.wipLedgerBalance - data.wipValue : null;
  return (
    <>
      <PageHeader title="Production yield & WIP" subtitle={tl("Orders completed {from} to {to}, and work in progress now", { from: date(p.from), to: date(p.to) })} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/production-yield${query}&format=csv`} csvName="production-yield.csv">
        <Field label="Group by">
          <select aria-label={tl("Group by")} value={groupBy} onChange={(e) => setGroupBy(e.target.value as typeof groupBy)}>
            <option value="Item">{tl("Finished item")}</option><option value="Order">{tl("Production order")}</option>
          </select>
        </Field>
      </ReportToolbar>
      <p className="muted small no-print">{tl("Yield = good ÷ (good + scrap). Plan attained = good ÷ planned. Cost is the material issued plus overhead absorbed, per good unit. Work in progress lists orders whose materials are issued but not yet completed, valued at the material issued.")}</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">{tl("Orders completed")}</div><div className="stat-value">{data.orders}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Good / scrap")}</div><div className="stat-value">{qtyFmt(data.good)} / {qtyFmt(data.scrap)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Yield")}</div><div className="stat-value" data-testid="total-yield">{pct(data.yieldPercent)}</div>
              <div className="stat-sub">{tl("Plan attained {attainmentPercent}", { attainmentPercent: pct(data.attainmentPercent) })}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Work in progress")}</div><div className="stat-value" data-testid="wip-value">{money(data.wipValue)}</div>
              <div className="stat-sub">{tl("{count} open order(s)", { count: data.wip.length })}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table data-testid="yield-rows">
            <thead><tr><th>{groupBy === "Order" ? tl("Order") : tl("Code")}</th><th>{groupBy === "Order" ? tl("Item") : tl("Name")}</th>{groupBy === "Item" && <th className="num">{tl("Orders")}</th>}
              <th className="num">{tl("Planned")}</th><th className="num">{tl("Good")}</th><th className="num">{tl("Scrap")}</th><th className="num">{tl("Yield")}</th><th className="num">{tl("Plan attained")}</th>
              <th className="num">{tl("Material cost")}</th><th className="num">{tl("Total cost")}</th><th className="num">{tl("Per good unit")}</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={11} className="muted">{tl("No production orders completed in this period.")}</td></tr> : data.rows.map((r) => (
              <tr key={r.key}>
                <td className="mono">{r.orderId ? <Link href={`${c.path}/production-orders/${r.orderId}`}>{r.code}</Link> : r.code}</td><td>{r.name}</td>
                {groupBy === "Item" && <td className="num">{r.orders}</td>}
                <td className="num">{qtyFmt(r.planned)}</td><td className="num">{qtyFmt(r.good)}</td><td className="num">{qtyFmt(r.scrap)}</td>
                <td className={`num ${r.yieldPercent !== null && r.yieldPercent < 95 ? "text-bad" : ""}`}>{pct(r.yieldPercent)}</td><td className="num">{pct(r.attainmentPercent)}</td>
                <td className="num">{money(r.materialCost)}</td><td className="num">{money(r.totalCost)}</td><td className="num">{r.costPerGoodUnit === null ? "—" : money(r.costPerGoodUnit)}</td>
              </tr>))}</tbody>
            <tfoot><tr><td colSpan={groupBy === "Item" ? 3 : 2}>{tl("Total")}</td><td className="num">{qtyFmt(data.planned)}</td><td className="num">{qtyFmt(data.good)}</td><td className="num">{qtyFmt(data.scrap)}</td>
              <td className="num">{pct(data.yieldPercent)}</td><td className="num">{pct(data.attainmentPercent)}</td><td className="num">{money(data.materialCost)}</td><td className="num">{money(data.totalCost)}</td><td /></tr></tfoot>
          </table></div></div>
          <div className="card" aria-label={tl("Work in progress")}>
            <div className="card-head"><h2>{tl("Work in progress on {asOf}", { asOf: date(data.asOf) })}</h2></div>
            <div className="card-body stack">
              {data.wipLedgerBalance !== null
                ? <p>{rich(tl("WIP ledger balance {wipLedgerBalance}"), { wipLedgerBalance: <strong>{money(data.wipLedgerBalance)}</strong> })}{diff !== null && Math.abs(diff) >= 0.01
                  ? <>{" "}· <span className="text-bad">{tl("differs from the open orders by {diff}", { diff: money(diff) })}</span>{" "}{tl("(check manual journals to the WIP account)")}</> : <>{" "}{tl("· agrees with the open orders")}</>}</p>
                : <p className="muted small">{tl("The WIP ledger is company-wide, so it is compared only when all branches are shown.")}</p>}
              <div className="table-wrap"><table data-testid="wip-rows">
                <thead><tr><th>{tl("Order")}</th><th>{tl("Item")}</th><th>{tl("Order date")}</th><th>{tl("Planned date")}</th><th className="num">{tl("Planned qty")}</th><th className="num">{tl("Days open")}</th><th className="num">{tl("Material in WIP")}</th></tr></thead>
                <tbody>{data.wip.length === 0 ? <tr><td colSpan={7} className="muted">{tl("No orders in progress.")}</td></tr> : data.wip.map((w) => (
                  <tr key={w.orderId}><td className="mono"><Link href={`${c.path}/production-orders/${w.orderId}`}>{w.number}</Link>{w.onHold && <> <Badge tone="warn">{tl("On hold")}</Badge></>}</td>
                    <td>{w.itemCode} · {w.itemName}</td><td>{date(w.orderDate)}</td><td>{w.plannedDate ? date(w.plannedDate) : "—"}</td><td className="num">{qtyFmt(w.planned)}</td>
                    <td className="num">{w.daysOpen}</td><td className="num">{money(w.materialCost)}</td></tr>))}</tbody>
              </table></div>
            </div>
          </div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Yield /></Suspense>; }
