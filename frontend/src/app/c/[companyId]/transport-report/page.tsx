"use client";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { fyRange, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { TransportReport } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Empty, Field, Loading, PageHeader } from "@/components/ui";

export default function TransportReportPage() {
  const c = useCompany();
  const [range, setRange] = useState(() => fyRange(c.company.financialYearStartMonth));
  const { data, error, loading } = useApi<TransportReport>(`${c.base}/transport/report${qs({ from: range.from, to: range.to })}`);
  return (
    <>
      <PageHeader title="Carrier performance" subtitle="On-time delivery, transit days and freight by carrier." />
      <div className="row gap-sm">
        <Field label="From"><input type="date" value={range.from} onChange={(e) => setRange({ ...range, from: e.target.value })} /></Field>
        <Field label="To"><input type="date" value={range.to} onChange={(e) => setRange({ ...range, to: e.target.value })} /></Field>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="grid grid-4">
          <div className="stat card"><div className="stat-label">Freight in period</div><div className="stat-value">{money(data.freight)}</div></div>
          <div className="stat card"><div className="stat-label">In transit now</div><div className="stat-value">{data.inTransit}</div></div>
          <div className="stat card"><div className="stat-label">Past expected date</div><div className="stat-value">{data.lateInTransit > 0 ? <Badge tone="warn">{data.lateInTransit}</Badge> : 0}</div></div>
        </div>
        <div className="card">
          {!data.carriers.length ? <Empty title="No shipments in this period." /> : <div className="table-wrap"><table>
            <thead><tr><th>Carrier</th><th>Mode</th><th className="num">Shipments</th><th className="num">Delivered</th><th className="num">On time</th>
              <th className="num">Avg transit days</th><th className="num">Freight</th><th className="num">Per delivery</th></tr></thead>
            <tbody>{data.carriers.map((r) => (
              <tr key={r.carrierId}><td>{r.carrierName}</td><td>{r.mode}</td><td className="num">{r.shipments}</td><td className="num">{r.delivered}</td>
                <td className="num">{r.onTimePercent === null ? "—" : `${r.onTimePercent}%`}</td><td className="num">{r.averageTransitDays ?? "—"}</td>
                <td className="num">{money(r.freight)}</td><td className="num">{r.freightPerDelivery === null ? "—" : money(r.freightPerDelivery)}</td></tr>))}</tbody>
          </table></div>}
          <p className="small muted">{data.explanation}</p>
        </div>
      </>}
    </>
  );
}
