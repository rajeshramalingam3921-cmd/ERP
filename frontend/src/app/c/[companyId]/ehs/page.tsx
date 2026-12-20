"use client";
import Link from "next/link";
import { useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type IncidentKind = "SafetyIncident" | "NearMiss" | "EnvironmentalIncident";
type IncidentSeverity = "Low" | "Medium" | "High" | "Critical";
type IncidentStatus = "Reported" | "UnderInvestigation" | "ActionAssigned" | "Closed";

type SafetyIncident = {
  id: string;
  branchId: string;
  branchCode: string;
  branchName: string;
  number: string;
  kind: IncidentKind;
  occurredAt: string;
  location: string;
  severity: IncidentSeverity;
  injuryReported: boolean;
  propertyDamage: boolean;
  isConfidential: boolean;
  confidentialRedacted: boolean;
  title: string;
  description: string;
  confidentialInjuryDetails: string | null;
  rootCause: string | null;
  investigationNotes: string | null;
  status: IncidentStatus;
  closedBy: string | null;
  closedAt: string | null;
  createdAt: string;
};

type CountBucket = { key: string; count: number };
type MonthlyTrendPoint = {
  month: string;
  safetyIncidents: number;
  nearMisses: number;
  environmentalIncidents: number;
  total: number;
};

type EhsDashboard = {
  totalIncidents: number;
  openIncidents: number;
  nearMissCount: number;
  confidentialIncidents: number;
  openCapas: number;
  overdueCapas: number;
  verificationPendingCapas: number;
  totalHazards: number;
  highRiskHazards: number;
  overdueHazardReviews: number;
  totalInspections: number;
  scheduledInspections: number;
  actionRequiredInspections: number;
  inspectionPassRatePercent: number | null;
  activePermits: number;
  expiringSoonPermits: number;
  expiredPermits: number;
  incidentsByKind: CountBucket[];
  incidentsBySeverity: CountBucket[];
  incidentsByStatus: CountBucket[];
  monthlyTrend: MonthlyTrendPoint[];
};

const KIND_LABEL: Record<IncidentKind, string> = {
  SafetyIncident: "Safety incident",
  NearMiss: "Near-miss",
  EnvironmentalIncident: "Environmental",
};

const STATUS_LABEL: Record<IncidentStatus, string> = {
  Reported: "Reported",
  UnderInvestigation: "Under investigation",
  ActionAssigned: "Action assigned",
  Closed: "Closed",
};

const SEVERITY_TONE: Record<IncidentSeverity, "neutral" | "info" | "warn" | "bad"> = {
  Low: "neutral",
  Medium: "info",
  High: "warn",
  Critical: "bad",
};

const STATUS_TONE: Record<IncidentStatus, "neutral" | "info" | "warn" | "good"> = {
  Reported: "warn",
  UnderInvestigation: "info",
  ActionAssigned: "info",
  Closed: "good",
};

type ReportForm = {
  branchId: string;
  kind: IncidentKind;
  occurredAt: string;
  location: string;
  severity: IncidentSeverity;
  injuryReported: boolean;
  propertyDamage: boolean;
  isConfidential: boolean;
  title: string;
  description: string;
  confidentialInjuryDetails: string;
};

function nowLocalInput(): string {
  const d = new Date();
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

export default function EhsOverviewPage() {
  const c = useCompany();
  const canManage = c.has("ehs.manage");
  const canApprove = c.has("ehs.approve");

  const [branchFilter, setBranchFilter] = useState("");
  const [kindFilter, setKindFilter] = useState("");
  const [severityFilter, setSeverityFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [search, setSearch] = useState("");

  const dashUrl = `${c.base}/ehs/dashboard${qs({ branchId: branchFilter })}`;
  const listUrl = `${c.base}/ehs/incidents${qs({
    branchId: branchFilter,
    kind: kindFilter,
    severity: severityFilter,
    status: statusFilter,
    search: search.trim() || undefined,
  })}`;

  const dash = useApi<EhsDashboard>(dashUrl);
  const incidents = useApi<SafetyIncident[]>(listUrl);
  const act = useAction();

  const [reportForm, setReportForm] = useState<ReportForm | null>(null);
  const [selected, setSelected] = useState<SafetyIncident | null>(null);
  const [rootCause, setRootCause] = useState("");
  const [invNotes, setInvNotes] = useState("");
  const [assignAction, setAssignAction] = useState(false);
  const [closureNotes, setClosureNotes] = useState("");

  const reloadAll = async () => {
    await Promise.all([dash.reload(), incidents.reload()]);
  };

  const openReport = () => {
    act.setError(null);
    setReportForm({
      branchId: branchFilter || c.branches[0]?.id || "",
      kind: "SafetyIncident",
      occurredAt: nowLocalInput(),
      location: "",
      severity: "Medium",
      injuryReported: false,
      propertyDamage: false,
      isConfidential: false,
      title: "",
      description: "",
      confidentialInjuryDetails: "",
    });
  };

  const openDetail = (inc: SafetyIncident) => {
    act.setError(null);
    setSelected(inc);
    setRootCause(inc.rootCause ?? "");
    setInvNotes(inc.investigationNotes ?? "");
    setAssignAction(inc.status === "ActionAssigned");
    setClosureNotes("");
  };

  const submitReport = () =>
    act.run(async () => {
      if (!reportForm) return;
      const occurredIso = reportForm.occurredAt ? new Date(reportForm.occurredAt).toISOString() : undefined;
      await api<SafetyIncident>(`${c.base}/ehs/incidents`, {
        method: "POST",
        body: {
          branchId: reportForm.branchId || null,
          kind: reportForm.kind,
          occurredAt: occurredIso,
          location: reportForm.location,
          severity: reportForm.severity,
          injuryReported: reportForm.injuryReported,
          propertyDamage: reportForm.propertyDamage,
          isConfidential: reportForm.isConfidential,
          title: reportForm.title,
          description: reportForm.description,
          confidentialInjuryDetails: reportForm.confidentialInjuryDetails || null,
        },
      });
      setReportForm(null);
      await reloadAll();
    }, "Incident reported.");

  const submitInvestigation = () =>
    act.run(async () => {
      if (!selected) return;
      const updated = await api<SafetyIncident>(`${c.base}/ehs/incidents/${selected.id}/investigate`, {
        method: "POST",
        body: {
          rootCause: rootCause || null,
          investigationNotes: invNotes || null,
          assignAction,
        },
      });
      setSelected(updated);
      await reloadAll();
    }, "Investigation updated.");

  const submitClose = () =>
    act.run(async () => {
      if (!selected) return;
      const updated = await api<SafetyIncident>(`${c.base}/ehs/incidents/${selected.id}/close`, {
        method: "POST",
        body: {
          rootCause: rootCause || null,
          closureNotes: closureNotes || null,
        },
      });
      setSelected(updated);
      await reloadAll();
    }, "Incident closed.");

  const exportCsv = () =>
    act.run(async () => {
      await download(
        `${c.base}/ehs/incidents${qs({
          branchId: branchFilter,
          kind: kindFilter,
          severity: severityFilter,
          status: statusFilter,
          search: search.trim() || undefined,
          format: "csv",
        })}`,
        "ehs-incidents.csv",
      );
    });

  const d = dash.data;
  const maxTrend = Math.max(1, ...(d?.monthlyTrend.map((m) => m.total) ?? [1]));

  return (
    <div className="stack">
      <PageHeader
        title="Environment, Health & Safety (EHS)"
        subtitle="Workplace safety incidents, near-misses, risk controls, inspections, CAPA and environmental compliance."
        actions={
          <>
            <Link className="btn btn-secondary" href={`${c.path}/ehs/risks`}>5×5 Risk Matrix</Link>
            <Link className="btn btn-secondary" href={`${c.path}/ehs/inspections`}>Inspections</Link>
            <Link className="btn btn-secondary" href={`${c.path}/ehs/capa`}>EHS CAPA</Link>
            <Link className="btn btn-secondary" href={`${c.path}/ehs/environment`}>Permits</Link>
            <Button onClick={() => void exportCsv()} busy={act.busy}>Export CSV</Button>
            {canManage && <Button variant="primary" onClick={openReport}>Report incident</Button>}
          </>
        }
      />

      <Alert>{dash.error ?? incidents.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      {dash.loading && !d ? (
        <Loading />
      ) : d && (
        <>
          <div className="grid grid-4">
            <div className="stat card">
              <div className="stat-label">Open incidents</div>
              <div className="stat-value">{d.openIncidents}</div>
              <div className="stat-sub">{d.totalIncidents} total · {d.nearMissCount} near-misses</div>
            </div>
            <Link href={`${c.path}/ehs/capa`} className="stat card">
              <div className="stat-label">Open EHS CAPAs</div>
              <div className="stat-value">
                {d.openCapas}
                {d.overdueCapas > 0 && <span className="small neg"> · {d.overdueCapas} overdue</span>}
              </div>
              <div className="stat-sub">{d.verificationPendingCapas} awaiting verification</div>
            </Link>
            <Link href={`${c.path}/ehs/risks`} className="stat card">
              <div className="stat-label">High-risk hazards (≥ 12)</div>
              <div className="stat-value">
                {d.highRiskHazards}
                {d.overdueHazardReviews > 0 && <span className="small neg"> · {d.overdueHazardReviews} review due</span>}
              </div>
              <div className="stat-sub">{d.totalHazards} registered hazards</div>
            </Link>
            <Link href={`${c.path}/ehs/environment`} className="stat card">
              <div className="stat-label">Inspection pass rate</div>
              <div className="stat-value">{d.inspectionPassRatePercent === null ? "—" : `${d.inspectionPassRatePercent}%`}</div>
              <div className="stat-sub">
                Permits: {d.expiringSoonPermits} expiring · {d.expiredPermits} expired
              </div>
            </Link>
          </div>

          <div className="grid grid-2">
            <div className="card">
              <div className="card-head">
                <h2>6-month incident trend</h2>
                <span className="small muted">Safety · Near-miss · Environmental</span>
              </div>
              <div className="card-body">
                <div style={{ display: "grid", gridTemplateColumns: `repeat(${d.monthlyTrend.length}, 1fr)`, gap: 10, alignItems: "end", minHeight: 120 }}>
                  {d.monthlyTrend.map((m) => {
                    const pct = Math.round((m.total / maxTrend) * 86);
                    return (
                      <div key={m.month} style={{ display: "flex", flexDirection: "column", alignItems: "center", gap: 4 }}>
                        <span className="small muted">{m.total}</span>
                        <div
                          title={`${m.month}: ${m.safetyIncidents} safety, ${m.nearMisses} near-miss, ${m.environmentalIncidents} environmental`}
                          style={{
                            width: "100%",
                            maxWidth: 40,
                            height: Math.max(6, pct),
                            borderRadius: "6px 6px 2px 2px",
                            background: m.total === 0 ? "var(--surface-2)" : "var(--accent)",
                          }}
                        />
                        <span className="small mono muted">{m.month.slice(5)}</span>
                      </div>
                    );
                  })}
                </div>
              </div>
            </div>

            <div className="card">
              <div className="card-head">
                <h2>Incident breakdown</h2>
                <span className="small muted">{d.confidentialIncidents} confidential</span>
              </div>
              <div className="card-body stack">
                <div className="row wrap gap-sm">
                  {d.incidentsBySeverity.map((b) => (
                    <Badge key={b.key} tone={SEVERITY_TONE[b.key as IncidentSeverity] ?? "neutral"}>
                      {b.key}: {b.count}
                    </Badge>
                  ))}
                </div>
                <div className="row wrap gap-sm">
                  {d.incidentsByKind.map((b) => (
                    <Badge key={b.key} tone="info">
                      {KIND_LABEL[b.key as IncidentKind] ?? b.key}: {b.count}
                    </Badge>
                  ))}
                </div>
                <div className="row wrap gap-sm">
                  {d.incidentsByStatus.map((b) => (
                    <Badge key={b.key} tone={STATUS_TONE[b.key as IncidentStatus] ?? "neutral"}>
                      {STATUS_LABEL[b.key as IncidentStatus] ?? b.key}: {b.count}
                    </Badge>
                  ))}
                </div>
              </div>
            </div>
          </div>
        </>
      )}

      <div className="card">
        <div className="card-head">
          <h2>Safety incidents & near-misses register</h2>
          <div className="row wrap gap-sm">
            <select aria-label="Branch" value={branchFilter} onChange={(e) => setBranchFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All branches</option>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
            <select aria-label="Kind" value={kindFilter} onChange={(e) => setKindFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All kinds</option>
              <option value="SafetyIncident">Safety incident</option>
              <option value="NearMiss">Near-miss</option>
              <option value="EnvironmentalIncident">Environmental</option>
            </select>
            <select aria-label="Severity" value={severityFilter} onChange={(e) => setSeverityFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All severities</option>
              <option value="Low">Low</option>
              <option value="Medium">Medium</option>
              <option value="High">High</option>
              <option value="Critical">Critical</option>
            </select>
            <select aria-label="Status" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All statuses</option>
              <option value="Reported">Reported</option>
              <option value="UnderInvestigation">Under investigation</option>
              <option value="ActionAssigned">Action assigned</option>
              <option value="Closed">Closed</option>
            </select>
            <input
              aria-label="Search incidents"
              placeholder="Search number, title, location…"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              style={{ width: 220 }}
            />
          </div>
        </div>

        {incidents.loading && !incidents.data ? (
          <Loading />
        ) : !incidents.data?.length ? (
          <Empty title="No incidents recorded.">Report a safety incident, near-miss or environmental event to start tracking.</Empty>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Number</th>
                  <th>Occurred</th>
                  <th>Branch</th>
                  <th>Kind</th>
                  <th>Title &amp; location</th>
                  <th>Severity</th>
                  <th>Flags</th>
                  <th>Status</th>
                  <th className="num">Actions</th>
                </tr>
              </thead>
              <tbody>
                {incidents.data.map((inc) => (
                  <tr key={inc.id} className="clickable" onClick={() => openDetail(inc)}>
                    <td className="mono">{inc.number}</td>
                    <td>{dateTime(inc.occurredAt)}</td>
                    <td>{inc.branchCode}</td>
                    <td>{KIND_LABEL[inc.kind]}</td>
                    <td>
                      <strong>{inc.title}</strong>
                      <div className="small muted">{inc.location}</div>
                    </td>
                    <td><Badge tone={SEVERITY_TONE[inc.severity]}>{inc.severity}</Badge></td>
                    <td>
                      <div className="row wrap gap-sm">
                        {inc.injuryReported && <Badge tone="bad">Injury</Badge>}
                        {inc.propertyDamage && <Badge tone="warn">Damage</Badge>}
                        {inc.isConfidential && <Badge tone="neutral">{inc.confidentialRedacted ? "Confidential (redacted)" : "Confidential"}</Badge>}
                      </div>
                    </td>
                    <td><Badge tone={STATUS_TONE[inc.status]}>{STATUS_LABEL[inc.status]}</Badge></td>
                    <td className="num">
                      <Button variant="ghost" onClick={(e) => { e.stopPropagation(); openDetail(inc); }}>View</Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Report Incident Modal */}
      <Modal
        title="Report safety incident or near-miss"
        open={reportForm !== null}
        onClose={() => setReportForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setReportForm(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitReport()}>Submit report</Button>
          </>
        }
      >
        {reportForm && (
          <div className="form-grid">
            <Field label="Branch" required>
              <select value={reportForm.branchId} onChange={(e) => setReportForm({ ...reportForm, branchId: e.target.value })}>
                {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
              </select>
            </Field>
            <Field label="Kind" required>
              <select value={reportForm.kind} onChange={(e) => setReportForm({ ...reportForm, kind: e.target.value as IncidentKind })}>
                <option value="SafetyIncident">Safety incident</option>
                <option value="NearMiss">Near-miss</option>
                <option value="EnvironmentalIncident">Environmental incident</option>
              </select>
            </Field>
            <Field label="Severity" required>
              <select value={reportForm.severity} onChange={(e) => setReportForm({ ...reportForm, severity: e.target.value as IncidentSeverity })}>
                <option value="Low">Low</option>
                <option value="Medium">Medium</option>
                <option value="High">High</option>
                <option value="Critical">Critical</option>
              </select>
            </Field>
            <Field label="Occurred at" required>
              <input type="datetime-local" value={reportForm.occurredAt} onChange={(e) => setReportForm({ ...reportForm, occurredAt: e.target.value })} />
            </Field>
            <Field label="Location" required wide>
              <input maxLength={160} value={reportForm.location} placeholder="e.g. Press Shop Bay 2" onChange={(e) => setReportForm({ ...reportForm, location: e.target.value })} />
            </Field>
            <Field label="Title" required wide>
              <input maxLength={200} value={reportForm.title} placeholder="Short summary of what happened" onChange={(e) => setReportForm({ ...reportForm, title: e.target.value })} />
            </Field>
            <Field label="Description" required wide>
              <textarea maxLength={2000} value={reportForm.description} placeholder="Sequence of events, people involved, immediate containment taken" onChange={(e) => setReportForm({ ...reportForm, description: e.target.value })} />
            </Field>
            <div className="field wide">
              <div className="row wrap gap">
                <label className="check">
                  <input type="checkbox" checked={reportForm.injuryReported} onChange={(e) => setReportForm({ ...reportForm, injuryReported: e.target.checked })} />
                  Injury reported
                </label>
                <label className="check">
                  <input type="checkbox" checked={reportForm.propertyDamage} onChange={(e) => setReportForm({ ...reportForm, propertyDamage: e.target.checked })} />
                  Property damage
                </label>
                <label className="check">
                  <input type="checkbox" checked={reportForm.isConfidential} onChange={(e) => setReportForm({ ...reportForm, isConfidential: e.target.checked })} />
                  Confidential medical/injury record (restricted to ehs.approve)
                </label>
              </div>
            </div>
            {(reportForm.injuryReported || reportForm.isConfidential) && (
              <Field label="Confidential injury / medical details" hint="Stored securely; only users with ehs.approve can read this field when marked confidential." wide>
                <textarea
                  maxLength={2000}
                  value={reportForm.confidentialInjuryDetails}
                  onChange={(e) => setReportForm({ ...reportForm, confidentialInjuryDetails: e.target.value })}
                />
              </Field>
            )}
          </div>
        )}
      </Modal>

      {/* Detail / Investigate / Close Modal */}
      <Modal
        title={selected ? `${selected.number} · ${selected.title}` : "Incident"}
        open={selected !== null}
        onClose={() => setSelected(null)}
        size="lg"
        footer={
          selected && (
            <>
              <Button onClick={() => setSelected(null)}>Close dialog</Button>
              {canManage && selected.status !== "Closed" && (
                <Button variant="secondary" busy={act.busy} onClick={() => void submitInvestigation()}>
                  Save investigation
                </Button>
              )}
              {canApprove && selected.status !== "Closed" && (
                <Button variant="primary" busy={act.busy} onClick={() => void submitClose()}>
                  Approve &amp; close incident
                </Button>
              )}
            </>
          )
        }
      >
        {selected && (
          <div className="stack">
            <div className="row wrap gap-sm">
              <Badge tone={SEVERITY_TONE[selected.severity]}>{selected.severity}</Badge>
              <Badge tone={STATUS_TONE[selected.status]}>{STATUS_LABEL[selected.status]}</Badge>
              <Badge tone="info">{KIND_LABEL[selected.kind]}</Badge>
              <span className="small muted">{selected.branchCode} · {selected.location} · {dateTime(selected.occurredAt)}</span>
            </div>

            <div>
              <h3>Description</h3>
              <p style={{ margin: 0, whiteSpace: "pre-wrap" }}>{selected.description}</p>
            </div>

            {selected.isConfidential && selected.confidentialRedacted && (
              <Alert kind="warning">
                Confidential injury details are redacted. Viewing confidential medical information requires the <code>ehs.approve</code> permission.
              </Alert>
            )}
            {!selected.confidentialRedacted && selected.confidentialInjuryDetails && (
              <Alert kind="info">
                <strong>Confidential injury details:</strong> {selected.confidentialInjuryDetails}
              </Alert>
            )}

            <Field label="Root cause">
              <textarea
                maxLength={1500}
                disabled={!canManage || selected.status === "Closed"}
                value={rootCause}
                onChange={(e) => setRootCause(e.target.value)}
                placeholder="5-Why or fishbone root cause findings"
              />
            </Field>
            <Field label="Investigation notes">
              <textarea
                maxLength={2000}
                disabled={!canManage || selected.status === "Closed"}
                value={invNotes}
                onChange={(e) => setInvNotes(e.target.value)}
                placeholder="Witness interviews, equipment checks, containment"
              />
            </Field>

            {canManage && selected.status !== "Closed" && (
              <label className="check">
                <input type="checkbox" checked={assignAction} onChange={(e) => setAssignAction(e.target.checked)} />
                Mark status as Action Assigned (corrective/preventive action raised)
              </label>
            )}

            {canApprove && selected.status !== "Closed" && (
              <Field label="Closure sign-off notes (optional)">
                <textarea
                  maxLength={1500}
                  value={closureNotes}
                  onChange={(e) => setClosureNotes(e.target.value)}
                  placeholder="Verification summary before closing incident"
                />
              </Field>
            )}

            {selected.closedAt && (
              <div className="small muted">Closed on {dateTime(selected.closedAt)}.</div>
            )}
          </div>
        )}
      </Modal>
    </div>
  );
}
