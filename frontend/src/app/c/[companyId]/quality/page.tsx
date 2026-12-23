"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { fyRange, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { pct, type QualitySummary } from "@/lib/enterpriseP4Types";
import { Alert, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function QualityPage() {
  const tl = useT();
  const c = useCompany();
  const fy = fyRange(4);
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const { data, error, loading } = useApi<QualitySummary>(`${c.base}/quality/summary${qs({ from, to })}`);
  const tile = (label: string, value: React.ReactNode, href: string) => (
    <Link href={`${c.path}/${href}`} className="stat card"><div className="stat-label">{tl(label)}</div><div className="stat-value">{value}</div></Link>);
  return (
    <>
      <PageHeader title="Quality" subtitle="Inspections, non-conformances, CAPA and calibration at a glance." />
      <div className="filters">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="grid grid-4">
          {tile("Open inspection lots", data.openLots, "inspection-lots")}
          {tile("Accepted (decided lots)", pct(data.acceptancePercent), "inspection-lots")}
          {tile("Open non-conformances", <>{data.openNcrs}{data.overdueActions > 0 && <span className="small">{" "}· {tl("{overdueActions} overdue actions", { overdueActions: data.overdueActions })}</span>}</>, "ncrs")}
          {tile("Gauges due for calibration", data.gaugesDue, "gauges")}
        </div>
        <div className="card">
          <div className="card-head"><h2>{tl("Supplier quality (incoming inspection)")}</h2></div>
          {data.suppliers.length === 0 ? <Empty title="No decided incoming lots in this period." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Supplier")}</th><th className="num">{tl("Lots")}</th><th className="num">{tl("Accepted")}</th><th className="num">{tl("Rejected")}</th><th className="num">{tl("Reject %")}</th><th className="num">{tl("NCRs")}</th></tr></thead>
            <tbody>{data.suppliers.map((s) => <tr key={s.supplierId}><td>{s.supplierName}</td><td className="num">{s.lots}</td><td className="num">{qtyFmt(s.accepted)}</td>
              <td className="num">{qtyFmt(s.rejected)}</td><td className="num">{pct(s.rejectPercent)}</td><td className="num">{s.ncrs}</td></tr>)}</tbody>
          </table></div>}
        </div>
      </>}
    </>
  );
}
