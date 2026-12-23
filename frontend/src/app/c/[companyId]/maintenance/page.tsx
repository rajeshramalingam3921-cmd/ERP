"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { CRITICALITY_TONE, pct, type MaintenanceReport } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Empty, Field, Loading, PageHeader } from "@/components/ui";

const daysAgo = (n: number) => { const d = new Date(`${todayIso()}T00:00:00Z`); d.setUTCDate(d.getUTCDate() - n); return d.toISOString().slice(0, 10); };
const hrs = (n: number | null) => (n === null ? "—" : `${n} h`);

export default function MaintenanceOverviewPage() {
  const c = useCompany();
  const [from, setFrom] = useState(() => daysAgo(89));
  const [to, setTo] = useState(todayIso);
  const { data, error, loading } = useApi<MaintenanceReport>(`${c.base}/maintenance/report?from=${from}&to=${to}`);
  return (
    <>
      <PageHeader title="Maintenance overview" subtitle="Breakdowns, downtime, MTTR and MTBF per equipment, from completed work orders." />
      <div className="filters">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="grid grid-4">
          <div className="stat card"><div className="stat-label">Open work orders</div><div className="stat-value"><Link href={`${c.path}/maintenance-orders`}>{data.openWorkOrders}</Link></div></div>
          <div className="stat card"><div className="stat-label">Overdue work orders</div><div className="stat-value">{data.overdueWorkOrders}</div></div>
          <div className="stat card"><div className="stat-label">Plans due, no work order</div><div className="stat-value"><Link href={`${c.path}/maintenance-plans`}>{data.plansDue}</Link></div></div>
          <div className="stat card"><div className="stat-label">Preventive share</div><div className="stat-value">{pct(data.preventiveShare)}</div></div>
        </div>
        <div className="card">
          {!data.equipment.length ? <Empty title="No equipment yet." /> : <div className="table-wrap"><table>
            <thead><tr><th>Equipment</th><th>Criticality</th><th className="num">Breakdowns</th><th className="num">Downtime</th><th className="num">MTTR</th><th className="num">MTBF</th>
              <th className="num">Preventive done</th><th className="num">Preventive overdue</th><th className="num">Labour</th><th className="num">Parts</th></tr></thead>
            <tbody>{data.equipment.map((e) => (
              <tr key={e.equipmentId}><td>{e.code} · {e.name}</td><td><Badge tone={CRITICALITY_TONE[e.criticality]}>{e.criticality}</Badge></td>
                <td className="num">{e.breakdowns}</td><td className="num">{hrs(e.downtimeHours)}</td><td className="num">{hrs(e.mttrHours)}</td><td className="num">{hrs(e.mtbfHours)}</td>
                <td className="num">{e.preventiveDone}</td><td className="num">{e.preventiveOverdue > 0 ? <Badge tone="bad">{e.preventiveOverdue}</Badge> : 0}</td>
                <td className="num">{e.labourHours} h</td><td className="num">{money(e.partsCost)}</td></tr>
            ))}</tbody>
          </table></div>}
          <p className="small muted">{data.method}</p>
        </div>
      </>}
    </>
  );
}
