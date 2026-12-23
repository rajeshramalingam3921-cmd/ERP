"use client";
import { Suspense, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import { pct, type RejectionReport } from "@/lib/mfgReportTypes";
import { Alert, Field, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { useT } from "@/lib/i18n";

function Rejection() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const [groupBy, setGroupBy] = useState<"Supplier" | "Item" | "Origin">("Supplier");
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId, groupBy });
  const { data, error, loading } = useApi<RejectionReport>(`${c.base}/reports/rejection-rate${query}`);
  return (
    <>
      <PageHeader title="Rejection rate" subtitle={tl("Inspection lots with a usage decision, inspected {from} to {to}", { from: date(p.from), to: date(p.to) })} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/rejection-rate${query}&format=csv`} csvName="rejection-rate.csv">
        <Field label="Group by">
          <select aria-label={tl("Group by")} value={groupBy} onChange={(e) => setGroupBy(e.target.value as typeof groupBy)}>
            <option value="Supplier">{tl("Supplier")}</option><option value="Item">{tl("Item")}</option><option value="Origin">{tl("Inspection type")}</option>
          </select>
        </Field>
      </ReportToolbar>
      <p className="muted small no-print">{tl("Rejection % = rejected ÷ (accepted + rejected) in the usage decisions. Lots still open are left out. The supplier comes from the goods receipt inspected; in-process and final lots have none. NCRs are counted by their reported date.")}</p>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">{tl("Lots decided")}</div><div className="stat-value">{data.lots}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Inspected")}</div><div className="stat-value">{qtyFmt(data.inspected)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Rejected")}</div><div className="stat-value">{qtyFmt(data.rejected)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Rejection rate")}</div><div className="stat-value" data-testid="total-rejection">{pct(data.rejectionPercent)}</div>
              <div className="stat-sub">{tl("{ncrs} NCR(s)", { ncrs: data.ncrs })}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table data-testid="rejection-rows">
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th className="num">{tl("Lots")}</th><th className="num">{tl("Rejected lots")}</th><th className="num">{tl("Partly accepted")}</th>
              <th className="num">{tl("Inspected")}</th><th className="num">{tl("Accepted")}</th><th className="num">{tl("Rejected")}</th><th className="num">{tl("Rejection %")}</th><th className="num">{tl("NCRs")}</th></tr></thead>
            <tbody>{data.rows.length === 0 ? <tr><td colSpan={10} className="muted">{tl("No inspection decisions in this period.")}</td></tr> : data.rows.map((r) => (
              <tr key={r.key}><td className="mono">{r.code}</td><td>{groupBy === "Origin" || r.code === "—" ? tl(r.name) : r.name}</td><td className="num">{r.lots}</td><td className="num">{r.lotsRejected}</td><td className="num">{r.lotsPartial}</td>
                <td className="num">{qtyFmt(r.inspected)}</td><td className="num">{qtyFmt(r.accepted)}</td><td className="num">{qtyFmt(r.rejected)}</td>
                <td className={`num ${(r.rejectionPercent ?? 0) > 0 ? "text-bad" : ""}`}>{pct(r.rejectionPercent)}</td><td className="num">{r.ncrs}</td></tr>))}</tbody>
            <tfoot><tr><td colSpan={2}>{tl("Total")}</td><td className="num">{data.lots}</td><td /><td /><td className="num">{qtyFmt(data.inspected)}</td><td className="num">{qtyFmt(data.accepted)}</td>
              <td className="num">{qtyFmt(data.rejected)}</td><td className="num">{pct(data.rejectionPercent)}</td><td className="num">{data.ncrs}</td></tr></tfoot>
          </table></div></div>
        </>
      )}
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Rejection /></Suspense>; }
