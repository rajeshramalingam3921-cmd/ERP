"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { INCIDENT_KIND_LABEL, isoToLocal, type EhsLookups, type Incident, type IncidentSeverity } from "@/lib/ehsTypes";
import { IncidentFields, incidentBody, type IncidentForm } from "@/components/EhsIncidentForm";
import { Alert, Badge, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const SEVERITY_TONE: Record<IncidentSeverity, "neutral" | "warn" | "bad"> = { Minor: "neutral", Moderate: "warn", Major: "bad", Fatal: "bad" };

/** Incident register: report injuries, near misses, damage, spills and fires. */
export default function IncidentsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error, loading } = useApi<Incident[]>(`${c.base}/ehs/incidents`);
  const canReport = c.has("ehs.manage");
  const lookups = useApi<EhsLookups>(canReport ? `${c.base}/ehs/lookups` : null);
  const [open, setOpen] = useState(false);
  const [f, setF] = useState<IncidentForm>(() => ({
    branchId: c.branches[0]?.id ?? "", kind: "NearMiss", severity: "Minor", occurredAt: isoToLocal(new Date().toISOString()), title: "", description: "",
    location: "", immediateAction: "", employeeId: "", equipmentId: "", injuryNature: "", bodyPart: "", lostTime: false, lostDays: "0", reportable: false,
    authorityReference: "",
  }));
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const report = () => void act.run(async () => {
    const r = await api<Incident>(`${c.base}/ehs/incidents`, { method: "POST", headers: { "Idempotency-Key": key.current }, body: incidentBody(f) });
    router.push(`${c.path}/ehs/incidents/${r.id}`);
  });

  return (
    <>
      <PageHeader title="Incidents" subtitle="Injuries, near misses, damage, spills and fires" actions={canReport && !open ? <Button variant="primary" onClick={() => setOpen(true)}>{tl("Report an incident")}</Button> : undefined} />
      {open && (
        <div className="card"><div className="card-body">
          <IncidentFields f={f} set={(p) => setF((x) => ({ ...x, ...p }))} lookups={lookups.data} branches={c.branches} />
          <Alert>{act.error}</Alert>
          <Button variant="primary" busy={act.busy} disabled={!f.title.trim() || !f.branchId || !f.occurredAt} onClick={report}>{tl("Report")}</Button>
          <Button variant="ghost" onClick={() => setOpen(false)}>{tl("Close")}</Button>
        </div></div>
      )}
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="incidents">
          <thead><tr><th>{tl("Number")}</th><th>{tl("When")}</th><th>{tl("Type")}</th><th>{tl("Severity")}</th><th>{tl("Title")}</th><th>{tl("Lost days")}</th><th className="num">{tl("Open actions")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={8} className="muted">{tl("No incidents recorded.")}</td></tr> : (data ?? []).map((i) => (
            <tr key={i.id}>
              <td><Link className="mono" href={`${c.path}/ehs/incidents/${i.id}`}>{i.number}</Link><div className="muted small">{tl("reported {reportedDate}", { reportedDate: date(i.reportedDate) })}</div></td>
              <td>{dateTime(i.occurredAt)}</td><td>{tl(INCIDENT_KIND_LABEL[i.kind])}</td>
              <td><Badge tone={SEVERITY_TONE[i.severity]}>{i.severity}</Badge></td><td>{i.title}{i.reportable && <Badge tone="info">{tl("Reportable")}</Badge>}</td>
              <td>{i.lostTime ? i.lostDays : "—"}</td><td className="num">{i.openActions}</td><td><StatusBadge status={i.status} /></td>
            </tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
