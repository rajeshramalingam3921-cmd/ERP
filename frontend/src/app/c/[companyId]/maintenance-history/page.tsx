"use client";
import Link from "@/components/Link";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { WorkOrderHistory } from "@/lib/registerTypes";
import { useReportParams } from "@/lib/useReportParams";
import { Alert, Loading, PageHeader } from "@/components/ui";

function History() {
  const c = useCompany();
  const p = useReportParams();
  const [type, setType] = useState("");
  const { data, error, loading } = useApi<WorkOrderHistory>(`${c.base}/maintenance/registers/history${qs({ from: p.from, to: p.to, type: type || undefined })}`);
  return (
    <>
      <PageHeader title="Maintenance reports" subtitle={`Completed work orders ${date(p.from)} to ${date(p.to)}`} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>From</span><input type="date" aria-label="From" value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>To</span><input type="date" aria-label="To" value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
        <label className="field"><span>Type</span><select aria-label="Type" value={type} onChange={(e) => setType(e.target.value)}>
          <option value="">All types</option><option>Breakdown</option><option>Preventive</option><option>Corrective</option></select></label>
      </div></div>
      <p className="muted small">Cost is outside parts and services noted on the work order plus spares issued from stock (net of returns). Reliability by
        equipment (MTTR, MTBF) is on the <Link href={`${c.path}/maintenance`}>maintenance overview</Link>. Ranges are limited to a year.</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="kpi-row" aria-label="Maintenance summary">
            <div className="card stat"><div className="stat-label">Completed work orders</div><div className="stat-value">{data.completed}</div></div>
            <div className="card stat"><div className="stat-label">Downtime</div><div className="stat-value">{data.downtimeHours} h</div></div>
            <div className="card stat"><div className="stat-label">Labour</div><div className="stat-value">{data.labourHours} h</div></div>
            <div className="card stat"><div className="stat-label">Cost</div><div className="stat-value">{money(data.cost)}</div></div>
          </div>
          <div className="card"><div className="card-head"><h2>By month</h2></div><div className="table-wrap"><table className="table" aria-label="Maintenance by month">
            <thead><tr><th>Month</th><th className="num">Breakdowns</th><th className="num">Preventive</th><th className="num">Corrective</th>
              <th className="num">Downtime h</th><th className="num">Labour h</th><th className="num">Cost</th></tr></thead>
            <tbody>{data.months.map((m) => (
              <tr key={m.month}><td>{m.month}</td><td className="num">{m.breakdowns}</td><td className="num">{m.preventive}</td><td className="num">{m.corrective}</td>
                <td className="num">{m.downtimeHours}</td><td className="num">{m.labourHours}</td><td className="num">{money(m.cost)}</td></tr>))}</tbody>
          </table></div></div>
          <div className="card"><div className="card-head"><h2>Work orders</h2></div><div className="table-wrap"><table className="table" aria-label="Completed work orders">
            <thead><tr><th>Work order</th><th>Equipment</th><th>Type</th><th>Completed</th><th className="num">Downtime h</th><th className="num">Labour h</th>
              <th className="num">Outside parts</th><th className="num">Spares</th><th className="num">Total</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={9} className="muted">No completed work orders in this period.</td></tr> : data.rows.map((r) => (
              <tr key={r.id}><td className="mono"><Link href={`${c.path}/maintenance-orders/${r.id}`}>{r.number ?? "—"}</Link></td>
                <td>{r.equipmentCode} · {r.equipmentName}</td><td>{r.type}</td><td>{r.completedDate ? date(r.completedDate) : "—"}</td>
                <td className="num">{r.downtimeHours}</td><td className="num">{r.labourHours}</td><td className="num">{money(r.partsCost)}</td>
                <td className="num">{money(r.sparesCost)}</td><td className="num">{money(r.totalCost)}</td></tr>))}</tbody>
          </table></div></div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><History /></Suspense>; }
