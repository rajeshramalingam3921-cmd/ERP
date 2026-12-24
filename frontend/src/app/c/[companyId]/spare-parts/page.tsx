"use client";
import { Suspense } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { SparePartRegister } from "@/lib/registerTypes";
import { useReportParams } from "@/lib/useReportParams";
import { Alert, Badge, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

function Spares() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const { data, error, loading } = useApi<SparePartRegister>(`${c.base}/maintenance/registers/spares${qs({ from: p.from, to: p.to })}`);
  return (
    <>
      <PageHeader title="Spare parts register" subtitle={tl("Spares used by maintenance {from} to {to}", { from: date(p.from), to: date(p.to) })} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>{tl("From")}</span><input type="date" aria-label={tl("From")} value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>{tl("To")}</span><input type="date" aria-label={tl("To")} value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
      </div></div>
      <p className="muted small">{tl("Items issued to (less returned from) maintenance work orders by posted stock issues, items reserved for open work orders, and free stock in your branches against the item's reorder level. Spares are issued from the work order page.")}</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="card"><div className="card-head"><h2>{tl("Spares")}</h2><span className="muted">{tl("Issued value {issuedValue}", { issuedValue: money(data.issuedValue) })}</span></div>
          <div className="table-wrap"><table className="table" aria-label={tl("Spare parts")}>
            <thead><tr><th>{tl("Item")}</th><th className="num">{tl("Net issued")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Work orders")}</th><th>{tl("Equipment")}</th><th>{tl("Last issued")}</th>
              <th className="num">{tl("Reserved (open orders)")}</th>{data.stockShown && <><th className="num">{tl("Free stock")}</th><th className="num">{tl("Reorder level")}</th></>}</tr></thead>
            <tbody>{data.items.length === 0 ? <tr><td colSpan={9} className="muted">{tl("No spares were issued to work orders in this period.")}</td></tr> : data.items.map((r) => (
              <tr key={r.itemId}>
                <td>{r.itemCode} · {r.itemName}</td><td className="num">{r.issuedQuantity}</td><td className="num">{money(r.issuedValue)}</td>
                <td className="num">{r.workOrders}</td><td>{r.equipment.join(", ") || "—"}</td><td>{r.lastIssued ? date(r.lastIssued) : "—"}</td>
                <td className="num">{r.reservedOpen}</td>
                {data.stockShown && <><td className="num">{r.onHand}{r.belowReorder && <> <Badge tone="warn">{tl("Reorder")}</Badge></>}</td><td className="num">{r.reorderLevel || "—"}</td></>}
              </tr>))}</tbody>
          </table></div>
        </div>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Spares /></Suspense>; }
