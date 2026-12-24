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
import { useT, rich } from "@/lib/i18n";

function History() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const [type, setType] = useState("");
  const { data, error, loading } = useApi<WorkOrderHistory>(`${c.base}/maintenance/registers/history${qs({ from: p.from, to: p.to, type: type || undefined })}`);
  return (
    <>
      <PageHeader title="Maintenance reports" subtitle={tl("Completed work orders {from} to {to}", { from: date(p.from), to: date(p.to) })} />
      <div className="card no-print"><div className="card-body row wrap gap-sm">
        <label className="field"><span>{tl("From")}</span><input type="date" aria-label={tl("From")} value={p.from} onChange={(e) => p.set({ from: e.target.value })} /></label>
        <label className="field"><span>{tl("To")}</span><input type="date" aria-label={tl("To")} value={p.to} onChange={(e) => p.set({ to: e.target.value })} /></label>
        <label className="field"><span>{tl("Type")}</span><select aria-label={tl("Type")} value={type} onChange={(e) => setType(e.target.value)}>
          <option value="">{tl("All types")}</option><option value="Breakdown">{tl("Breakdown")}</option><option value="Preventive">{tl("Preventive")}</option><option value="Corrective">{tl("Corrective")}</option></select></label>
      </div></div>
      <p className="muted small">{rich(tl("Cost is outside parts and services noted on the work order plus spares issued from stock (net of returns). Reliability by equipment (MTTR, MTBF) is on the {link}. Ranges are limited to a year."), { link: <Link href={`${c.path}/maintenance`}>{tl("maintenance overview")}</Link> })}</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="kpi-row" aria-label={tl("Maintenance summary")}>
            <div className="card stat"><div className="stat-label">{tl("Completed work orders")}</div><div className="stat-value">{data.completed}</div></div>
            <div className="card stat"><div className="stat-label">{tl("Downtime")}</div><div className="stat-value">{data.downtimeHours} h</div></div>
            <div className="card stat"><div className="stat-label">{tl("Labour")}</div><div className="stat-value">{data.labourHours} h</div></div>
            <div className="card stat"><div className="stat-label">{tl("Cost")}</div><div className="stat-value">{money(data.cost)}</div></div>
          </div>
          <div className="card"><div className="card-head"><h2>{tl("By month")}</h2></div><div className="table-wrap"><table className="table" aria-label={tl("Maintenance by month")}>
            <thead><tr><th>{tl("Month")}</th><th className="num">{tl("Breakdowns")}</th><th className="num">{tl("Preventive")}</th><th className="num">{tl("Corrective")}</th>
              <th className="num">{tl("Downtime h")}</th><th className="num">{tl("Labour h")}</th><th className="num">{tl("Cost")}</th></tr></thead>
            <tbody>{data.months.map((m) => (
              <tr key={m.month}><td>{m.month}</td><td className="num">{m.breakdowns}</td><td className="num">{m.preventive}</td><td className="num">{m.corrective}</td>
                <td className="num">{m.downtimeHours}</td><td className="num">{m.labourHours}</td><td className="num">{money(m.cost)}</td></tr>))}</tbody>
          </table></div></div>
          <div className="card"><div className="card-head"><h2>{tl("Work orders")}</h2></div><div className="table-wrap"><table className="table" aria-label={tl("Completed work orders")}>
            <thead><tr><th>{tl("Work order")}</th><th>{tl("Equipment")}</th><th>{tl("Type")}</th><th>{tl("Completed")}</th><th className="num">{tl("Downtime h")}</th><th className="num">{tl("Labour h")}</th>
              <th className="num">{tl("Outside parts")}</th><th className="num">{tl("Spares")}</th><th className="num">{tl("Total")}</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={9} className="muted">{tl("No completed work orders in this period.")}</td></tr> : data.rows.map((r) => (
              <tr key={r.id}><td className="mono"><Link href={`${c.path}/maintenance-orders/${r.id}`}>{r.number ?? "—"}</Link></td>
                <td>{r.equipmentCode} · {r.equipmentName}</td><td>{tl(r.type)}</td><td>{r.completedDate ? date(r.completedDate) : "—"}</td>
                <td className="num">{r.downtimeHours}</td><td className="num">{r.labourHours}</td><td className="num">{money(r.partsCost)}</td>
                <td className="num">{money(r.sparesCost)}</td><td className="num">{money(r.totalCost)}</td></tr>))}</tbody>
          </table></div></div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><History /></Suspense>; }
