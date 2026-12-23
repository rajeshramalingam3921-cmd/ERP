"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { DOWNTIME_LABEL, pct, type ShopFloorReport } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const weekAgo = () => { const d = new Date(); d.setDate(d.getDate() - 6); return d.toISOString().slice(0, 10); };

export default function ShopFloorPage() {
  const tl = useT();
  const c = useCompany();
  const [from, setFrom] = useState(weekAgo());
  const [to, setTo] = useState(todayIso());
  const [branchId, setBranchId] = useState("");
  const { data, error, loading } = useApi<ShopFloorReport>(from && to ? `${c.base}/manufacturing/shop-floor${qs({ from, to, branchId })}` : null);
  const active = data?.workCentres.filter((w) => w.confirmations > 0) ?? [];
  return (
    <>
      <PageHeader title="Shop floor" subtitle="Output, downtime and OEE by work centre, from recorded production confirmations." />
      <div className="filters">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch"><select aria-label={tl("Branch")} value={branchId} onChange={(e) => setBranchId(e.target.value)}><option value="">{tl("All branches")}</option>
          {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
      </div>
      <Alert>{error}</Alert>
      {data && <Alert kind="info"><b>{tl("Data source:")}</b> {tl(data.dataSource)}</Alert>}
      <div className="card">
        <div className="card-head"><h2>{tl("Work centres")}</h2></div>
        {loading && !data ? <Loading /> : !data?.workCentres.length ? <Empty title="No work centres yet."><Link href={`${c.path}/work-centres`}>{tl("Set up work centres")}</Link></Empty> :
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Work centre")}</th><th className="num">{tl("Confirmations")}</th><th className="num">{tl("Good")}</th><th className="num">{tl("Scrap")}</th><th className="num">{tl("Run + setup h")}</th>
              <th className="num">{tl("Down h")}</th><th className="num">{tl("Utilisation")}</th><th className="num">{tl("Availability")}</th><th className="num">{tl("Performance")}</th><th className="num">{tl("Quality")}</th><th className="num">{tl("OEE")}</th></tr></thead>
            <tbody>{data.workCentres.map((w) => (
              <tr key={w.workCentreId}><td><span className="mono">{w.code}</span> · {w.name}</td><td className="num">{w.confirmations}</td>
                <td className="num">{qtyFmt(w.goodQuantity)}</td><td className="num">{qtyFmt(w.scrapQuantity)}</td>
                <td className="num">{qtyFmt(Math.round((w.setupMinutes + w.runMinutes) / 6) / 10)}</td><td className="num">{qtyFmt(Math.round(w.downtimeMinutes / 6) / 10)}</td>
                <td className="num">{w.confirmations ? pct(w.utilisationPercent) : "—"}</td><td className="num">{pct(w.availabilityPercent)}</td>
                <td className="num">{pct(w.performancePercent)}</td><td className="num">{pct(w.qualityPercent)}</td>
                <td className="num">{w.oeePercent === null ? "—" : <Badge tone={w.oeePercent >= 85 ? "good" : w.oeePercent >= 60 ? "warn" : "bad"}>{pct(w.oeePercent)}</Badge>}</td></tr>
            ))}</tbody>
          </table></div>}
        {data && active.length === 0 && data.workCentres.length > 0 && <p className="muted">{tl("No confirmations in this range, so there is nothing to measure.")}</p>}
        {data && <p className="small muted">{tl(data.method)}</p>}
      </div>
      {data && data.downtime.length > 0 && <div className="card">
        <div className="card-head"><h2>{tl("Downtime by reason")}</h2></div>
        <div className="table-wrap"><table><thead><tr><th>{tl("Reason")}</th><th className="num">{tl("Events")}</th><th className="num">{tl("Minutes")}</th></tr></thead>
          <tbody>{data.downtime.map((d) => <tr key={d.reason}><td>{tl(DOWNTIME_LABEL[d.reason])}</td><td className="num">{d.events}</td><td className="num">{qtyFmt(d.minutes)}</td></tr>)}</tbody></table></div>
      </div>}
      {data && data.recent.length > 0 && <div className="card">
        <div className="card-head"><h2>{tl("Latest confirmations")}</h2></div>
        <div className="table-wrap"><table><thead><tr><th>{tl("Date")}</th><th>{tl("Order")}</th><th>{tl("Work centre")}</th><th>{tl("Operator")}</th><th className="num">{tl("Good")}</th><th className="num">{tl("Scrap")}</th><th className="num">{tl("Down min")}</th></tr></thead>
          <tbody>{data.recent.map((r) => <tr key={r.id}><td>{date(r.confirmationDate)}</td>
            <td className="mono"><Link href={`${c.path}/production-orders/${r.productionOrderId}`}>{r.orderNumber}</Link></td><td>{r.workCentreCode}</td><td>{r.operator ?? ""}</td>
            <td className="num">{qtyFmt(r.goodQuantity)}</td><td className="num">{qtyFmt(r.scrapQuantity)}</td><td className="num">{r.downtimeMinutes ? qtyFmt(r.downtimeMinutes) : ""}</td></tr>)}</tbody></table></div>
      </div>}
    </>
  );
}
