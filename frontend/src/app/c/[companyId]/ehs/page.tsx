"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { fyRange, parseDecimal } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { INCIDENT_KIND_LABEL, type EhsSummary, type IncidentKind } from "@/lib/ehsTypes";
import { Alert, Field, Loading, PageHeader } from "@/components/ui";

function Stat({ label, value, href, tone }: { label: string; value: React.ReactNode; href?: string; tone?: "bad" | "warn" }) {
  const c = useCompany();
  const body = <><div className="stat-label">{label}</div><div className={`stat-value${tone === "bad" ? " neg" : ""}`}>{value}</div></>;
  return <div className="card stat">{href ? <Link href={`${c.path}/${href}`}>{body}</Link> : body}</div>;
}

/** EHS overview: incidents, lost time, actions, permits, inspections and environmental exceedances for a period. */
export default function EhsOverviewPage() {
  const c = useCompany();
  const fy = fyRange(4);
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const [branchId, setBranchId] = useState("");
  const [hours, setHours] = useState("");
  const h = hours.trim() === "" ? null : parseDecimal(hours, 2);
  const q = new URLSearchParams({ from, to });
  if (branchId) q.set("branchId", branchId);
  if (h && h > 0) q.set("hoursWorked", String(h));
  const { data: s, error, loading } = useApi<EhsSummary>(from && to ? `${c.base}/ehs/summary?${q}` : null);

  return (
    <>
      <PageHeader title="Environment, health & safety" subtitle="Incidents, permits to work, inspections and environmental monitoring" />
      <div className="card"><div className="card-body"><div className="form-grid">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch"><select aria-label="Branch" value={branchId} onChange={(e) => setBranchId(e.target.value)}>
          <option value="">All branches</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
        <Field label="Hours worked in the period" hint="From your attendance or payroll records; needed for frequency rates">
          <input aria-label="Hours worked" inputMode="decimal" value={hours} onChange={(e) => setHours(e.target.value)} placeholder="e.g. 250000" /></Field>
      </div></div></div>
      <Alert>{error}</Alert>
      {loading && !s ? <Loading /> : s && (
        <>
          <div className="grid grid-4" data-testid="ehs-summary">
            <Stat label="Incidents" value={s.incidents} href="ehs/incidents" />
            <Stat label="Open incidents" value={s.openIncidents} href="ehs/incidents" tone={s.openIncidents ? "warn" : undefined} />
            <Stat label="Lost-time injuries" value={s.lostTimeInjuries} tone={s.lostTimeInjuries ? "bad" : undefined} />
            <Stat label="Lost days" value={s.lostDays} />
            <Stat label="LTIFR (per million hours)" value={s.ltifr ?? "—"} />
            <Stat label="Severity rate (days per million hours)" value={s.severityRate ?? "—"} />
            <Stat label="Near misses" value={s.nearMisses} />
            <Stat label="Reportable to authorities" value={s.reportable} />
            <Stat label="Open actions" value={s.openActions} href="ehs/actions" />
            <Stat label="Overdue actions" value={s.overdueActions} href="ehs/actions" tone={s.overdueActions ? "bad" : undefined} />
            <Stat label="Permits active now" value={s.permitsActive} href="ehs/permits" />
            <Stat label="Expired permits not closed" value={s.permitsExpiredNotClosed} href="ehs/permits" tone={s.permitsExpiredNotClosed ? "bad" : undefined} />
            <Stat label="Permits approved in period" value={s.permitsIssued} href="ehs/permits" />
            <Stat label="Inspections completed" value={s.inspectionsCompleted} href="ehs/inspections" />
            <Stat label="Average inspection score" value={s.averageInspectionScore === null ? "—" : `${s.averageInspectionScore}%`} />
            <Stat label="Environmental exceedances" value={`${s.exceedances} of ${s.readings}`} href="ehs/environment" tone={s.exceedances ? "warn" : undefined} />
          </div>
          {s.ltifr === null && <p className="muted small">Frequency rates are shown only when you enter the hours worked; they are never estimated.</p>}
          {s.exceedancesWithoutAction > 0 && <Alert kind="warning">{s.exceedancesWithoutAction} exceedance(s) have no corrective action yet.</Alert>}
          {s.byKind.length > 0 && (
            <div className="card"><div className="table-wrap"><table>
              <thead><tr><th>Incident type</th><th className="num">Count</th></tr></thead>
              <tbody>{s.byKind.map((k) => <tr key={k.key}><td>{INCIDENT_KIND_LABEL[k.key as IncidentKind] ?? k.key}</td><td className="num">{k.count}</td></tr>)}</tbody>
            </table></div></div>
          )}
        </>
      )}
    </>
  );
}
