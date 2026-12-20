"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SparePartRegister } from "@/lib/registerTypes";
import { useReportParams } from "@/lib/useReportParams";
import { Alert, Badge, Loading, PageHeader } from "@/components/ui";

function Spares() {
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<SparePartRegister>(`${c.base}/maintenance/registers/spares${qs({ from: p.from, to: p.to })}`);
  return (
    <>
      <PageHeader title="Spare parts register" subtitle={`Spares used by maintenance ${date(p.from)} to ${date(p.to)}`} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>From</span><input type="date" aria-label="From" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>To</span><input type="date" aria-label="To" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
      </div></div>
      <p className="muted small">Items issued to (less returned from) maintenance work orders by posted stock issues, items reserved for open work orders,
        and free stock in your branches against the item&apos;s reorder level. Spares are issued from the work order page.</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="card"><div className="card-head"><h2>Spares</h2><span className="muted">Issued value {money(data.issuedValue)}</span></div>
          <div className="table-wrap"><table className="table" aria-label="Spare parts">
            <thead><tr><th>Item</th><th className="num">Net issued</th><th className="num">Value</th><th className="num">Work orders</th><th>Equipment</th><th>Last issued</th>
              <th className="num">Reserved (open orders)</th>{data.stockShown && <><th className="num">Free stock</th><th className="num">Reorder level</th></>}</tr></thead>
            <tbody>{data.items.length === 0 ? <tr><td colSpan={9} className="muted">No spares were issued to work orders in this period.</td></tr> : data.items.map((r) => (
              <tr key={r.itemId}>
                <td>{r.itemCode} · {r.itemName}</td><td className="num">{r.issuedQuantity}</td><td className="num">{money(r.issuedValue)}</td>
                <td className="num">{r.workOrders}</td><td>{r.equipment.join(", ") || "—"}</td><td>{r.lastIssued ? date(r.lastIssued) : "—"}</td>
                <td className="num">{r.reservedOpen}</td>
                {data.stockShown && <><td className="num">{r.onHand}{r.belowReorder && <> <Badge tone="warn">Reorder</Badge></>}</td><td className="num">{r.reorderLevel || "—"}</td></>}
              </tr>))}</tbody>
          </table></div>
        </div>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Spares /></Suspense>; }
