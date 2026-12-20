"use client";
import Link from "next/link";
import { useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type EhsCapaType = "Corrective" | "Preventive";
type EhsCapaStatus = "Open" | "InProgress" | "VerificationPending" | "Closed";
type Priority = "Low" | "Medium" | "High" | "Critical";

type EhsCapa = {
  id: string;
  branchId: string;
  branchCode: string;
  branchName: string;
  number: string;
  actionType: EhsCapaType;
  incidentId: string | null;
  incidentNumber: string | null;
  inspectionId: string | null;
  inspectionNumber: string | null;
  hazardId: string | null;
  hazardCode: string | null;
  title: string;
  description: string;
  ownerName: string;
  dueDate: string;
  priority: Priority;
  status: EhsCapaStatus;
  isOverdue: boolean;
  daysOverdue: number;
  completionNotes: string | null;
  verificationNotes: string | null;
  verifiedBy: string | null;
  verifiedAt: string | null;
  createdBy: string | null;
  createdAt: string;
};

type RefIncident = { id: string; number: string; title: string };
type RefInspection = { id: string; number: string; title: string };
type RefHazard = { id: string; code: string; hazard: string };

const STATUS_LABEL: Record<EhsCapaStatus, string> = {
  Open: "Open",
  InProgress: "In progress",
  VerificationPending: "Verification pending",
  Closed: "Closed",
};

const STATUS_TONE: Record<EhsCapaStatus, "warn" | "info" | "good" | "neutral"> = {
  Open: "warn",
  InProgress: "info",
  VerificationPending: "warn",
  Closed: "good",
};

const PRIORITY_TONE: Record<Priority, "neutral" | "info" | "warn" | "bad"> = {
  Low: "neutral",
  Medium: "info",
  High: "warn",
  Critical: "bad",
};

type CreateForm = {
  branchId: string;
  actionType: EhsCapaType;
  priority: Priority;
  title: string;
  description: string;
  ownerName: string;
  dueDate: string;
  incidentId: string;
  inspectionId: string;
  hazardId: string;
};

export default function EhsCapaPage() {
  const c = useCompany();
  const { me } = useAuth();
  const canManage = c.has("ehs.manage");
  const canApprove = c.has("ehs.approve");

  const [branchFilter, setBranchFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");
  const [overdueOnly, setOverdueOnly] = useState(false);

  const listUrl = `${c.base}/ehs/capas${qs({
    branchId: branchFilter,
    status: statusFilter,
    overdueOnly: overdueOnly || undefined,
  })}`;
  const capas = useApi<EhsCapa[]>(listUrl);
  const incidents = useApi<RefIncident[]>(canManage ? `${c.base}/ehs/incidents` : null);
  const inspections = useApi<RefInspection[]>(canManage ? `${c.base}/ehs/inspections` : null);
  const hazards = useApi<RefHazard[]>(canManage ? `${c.base}/ehs/hazards` : null);
  const act = useAction();

  const [createForm, setCreateForm] = useState<CreateForm | null>(null);
  const [completing, setCompleting] = useState<EhsCapa | null>(null);
  const [completionNotes, setCompletionNotes] = useState("");
  const [verifying, setVerifying] = useState<EhsCapa | null>(null);
  const [verifyApproved, setVerifyApproved] = useState(true);
  const [verifyNotes, setVerifyNotes] = useState("");

  const openCreate = () => {
    act.setError(null);
    setCreateForm({
      branchId: branchFilter || c.branches[0]?.id || "",
      actionType: "Corrective",
      priority: "High",
      title: "",
      description: "",
      ownerName: "",
      dueDate: todayIso(),
      incidentId: "",
      inspectionId: "",
      hazardId: "",
    });
  };

  const submitCreate = () =>
    act.run(async () => {
      if (!createForm) return;
      await api<EhsCapa>(`${c.base}/ehs/capas`, {
        method: "POST",
        body: {
          branchId: createForm.branchId || null,
          actionType: createForm.actionType,
          priority: createForm.priority,
          title: createForm.title,
          description: createForm.description,
          ownerName: createForm.ownerName,
          dueDate: createForm.dueDate,
          incidentId: createForm.incidentId || null,
          inspectionId: createForm.inspectionId || null,
          hazardId: createForm.hazardId || null,
        },
      });
      setCreateForm(null);
      await capas.reload();
    }, "EHS CAPA created.");

  const startCapa = (capa: EhsCapa) =>
    act.run(async () => {
      await api<EhsCapa>(`${c.base}/ehs/capas/${capa.id}/start`, { method: "POST", body: {} });
      await capas.reload();
    }, `${capa.number} marked in progress.`);

  const submitComplete = () =>
    act.run(async () => {
      if (!completing) return;
      await api<EhsCapa>(`${c.base}/ehs/capas/${completing.id}/complete`, {
        method: "POST",
        body: { completionNotes },
      });
      setCompleting(null);
      await capas.reload();
    }, "CAPA submitted for verification.");

  const submitVerify = () =>
    act.run(async () => {
      if (!verifying) return;
      await api<EhsCapa>(`${c.base}/ehs/capas/${verifying.id}/verify`, {
        method: "POST",
        body: {
          approved: verifyApproved,
          verificationNotes: verifyNotes.trim() || null,
        },
      });
      setVerifying(null);
      await capas.reload();
    }, verifyApproved ? "CAPA verified and closed." : "CAPA returned for rework.");

  const exportCsv = () =>
    act.run(async () => {
      await download(
        `${c.base}/ehs/capas${qs({
          branchId: branchFilter,
          status: statusFilter,
          overdueOnly: overdueOnly || undefined,
          format: "csv",
        })}`,
        "ehs-capas.csv",
      );
    });

  const list = capas.data ?? [];
  const openCount = list.filter((x) => x.status === "Open" || x.status === "InProgress").length;
  const pendingCount = list.filter((x) => x.status === "VerificationPending").length;
  const overdueCount = list.filter((x) => x.isOverdue).length;
  const closedCount = list.filter((x) => x.status === "Closed").length;

  const isMakerCheckerBlocked =
    verifying !== null &&
    c.company.requireJournalApproval &&
    me?.user.id !== undefined &&
    verifying.createdBy === me.user.id;

  return (
    <div className="stack">
      <PageHeader
        title="EHS Corrective & Preventive Actions (CAPA)"
        subtitle="Track actions linked to safety incidents, inspections or hazards through completion and independent verification."
        actions={
          <>
            <Link className="btn btn-secondary" href={`${c.path}/ehs`}>← EHS Overview</Link>
            <Button onClick={() => void exportCsv()} busy={act.busy}>Export CSV</Button>
            {canManage && <Button variant="primary" onClick={openCreate}>New CAPA</Button>}
          </>
        }
      />

      <Alert>{capas.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">Open / In progress</div>
          <div className="stat-value">{openCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Verification pending</div>
          <div className="stat-value">{pendingCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Overdue escalations</div>
          <div className="stat-value neg">{overdueCount}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Closed &amp; verified</div>
          <div className="stat-value pos">{closedCount}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <h2>CAPA register</h2>
          <div className="row wrap gap-sm">
            <select aria-label="Branch" value={branchFilter} onChange={(e) => setBranchFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All branches</option>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
            <select aria-label="Status" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All statuses</option>
              <option value="Open">Open</option>
              <option value="InProgress">In progress</option>
              <option value="VerificationPending">Verification pending</option>
              <option value="Closed">Closed</option>
            </select>
            <label className="check small">
              <input type="checkbox" checked={overdueOnly} onChange={(e) => setOverdueOnly(e.target.checked)} />
              Overdue only
            </label>
          </div>
        </div>

        {capas.loading && !capas.data ? (
          <Loading />
        ) : list.length === 0 ? (
          <Empty title="No CAPAs match the current filters." />
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Number</th>
                  <th>Type &amp; Priority</th>
                  <th>Action &amp; Links</th>
                  <th>Owner</th>
                  <th>Due date</th>
                  <th>Status</th>
                  <th className="num">Workflow</th>
                </tr>
              </thead>
              <tbody>
                {list.map((capa) => {
                  const refs = [capa.incidentNumber, capa.inspectionNumber, capa.hazardCode].filter(Boolean);
                  return (
                    <tr key={capa.id}>
                      <td className="mono">
                        {capa.number}
                        <div className="small muted">{capa.branchCode}</div>
                      </td>
                      <td>
                        <div className="row wrap gap-sm">
                          <Badge tone="neutral">{capa.actionType}</Badge>
                          <Badge tone={PRIORITY_TONE[capa.priority]}>{capa.priority}</Badge>
                        </div>
                      </td>
                      <td>
                        <strong>{capa.title}</strong>
                        <div className="small muted">{capa.description}</div>
                        {refs.length > 0 && <div className="small mono muted">Linked: {refs.join(" · ")}</div>}
                        {capa.completionNotes && <div className="small muted">Completion: {capa.completionNotes}</div>}
                        {capa.verificationNotes && (
                          <div className="small muted">
                            Verification: {capa.verificationNotes} {capa.verifiedAt ? `(${dateTime(capa.verifiedAt)})` : ""}
                          </div>
                        )}
                      </td>
                      <td>{capa.ownerName}</td>
                      <td>
                        {date(capa.dueDate)}
                        {capa.isOverdue && (
                          <div>
                            <Badge tone="bad">Overdue {capa.daysOverdue}d</Badge>
                          </div>
                        )}
                      </td>
                      <td><Badge tone={STATUS_TONE[capa.status]}>{STATUS_LABEL[capa.status]}</Badge></td>
                      <td className="num">
                        <div className="row gap-sm" style={{ justifyContent: "flex-end" }}>
                          {canManage && capa.status === "Open" && (
                            <Button variant="secondary" busy={act.busy} onClick={() => void startCapa(capa)}>Start</Button>
                          )}
                          {canManage && (capa.status === "Open" || capa.status === "InProgress") && (
                            <Button
                              variant="primary"
                              onClick={() => {
                                act.setError(null);
                                setCompleting(capa);
                                setCompletionNotes(capa.completionNotes ?? "");
                              }}
                            >
                              Submit completion
                            </Button>
                          )}
                          {canApprove && capa.status === "VerificationPending" && (
                            <Button
                              variant="primary"
                              onClick={() => {
                                act.setError(null);
                                setVerifying(capa);
                                setVerifyApproved(true);
                                setVerifyNotes("");
                              }}
                            >
                              Verify
                            </Button>
                          )}
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Create CAPA Modal */}
      <Modal
        title="New EHS CAPA"
        open={createForm !== null}
        onClose={() => setCreateForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setCreateForm(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitCreate()}>Create CAPA</Button>
          </>
        }
      >
        {createForm && (
          <div className="form-grid">
            <Field label="Branch" required>
              <select value={createForm.branchId} onChange={(e) => setCreateForm({ ...createForm, branchId: e.target.value })}>
                {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
              </select>
            </Field>
            <Field label="Action type" required>
              <select value={createForm.actionType} onChange={(e) => setCreateForm({ ...createForm, actionType: e.target.value as EhsCapaType })}>
                <option value="Corrective">Corrective</option>
                <option value="Preventive">Preventive</option>
              </select>
            </Field>
            <Field label="Priority" required>
              <select value={createForm.priority} onChange={(e) => setCreateForm({ ...createForm, priority: e.target.value as Priority })}>
                <option value="Low">Low</option>
                <option value="Medium">Medium</option>
                <option value="High">High</option>
                <option value="Critical">Critical</option>
              </select>
            </Field>
            <Field label="Due date" required>
              <input type="date" value={createForm.dueDate} onChange={(e) => setCreateForm({ ...createForm, dueDate: e.target.value })} />
            </Field>
            <Field label="Owner" required wide>
              <input maxLength={120} value={createForm.ownerName} placeholder="Responsible supervisor or engineer" onChange={(e) => setCreateForm({ ...createForm, ownerName: e.target.value })} />
            </Field>
            <Field label="Title" required wide>
              <input maxLength={200} value={createForm.title} placeholder="Action summary" onChange={(e) => setCreateForm({ ...createForm, title: e.target.value })} />
            </Field>
            <Field label="Description" required wide>
              <textarea maxLength={2000} value={createForm.description} placeholder="Detailed corrective or preventive steps" onChange={(e) => setCreateForm({ ...createForm, description: e.target.value })} />
            </Field>
            <Field label="Link incident (optional)">
              <select value={createForm.incidentId} onChange={(e) => setCreateForm({ ...createForm, incidentId: e.target.value })}>
                <option value="">— None —</option>
                {(incidents.data ?? []).map((i) => <option key={i.id} value={i.id}>{i.number} · {i.title}</option>)}
              </select>
            </Field>
            <Field label="Link inspection (optional)">
              <select value={createForm.inspectionId} onChange={(e) => setCreateForm({ ...createForm, inspectionId: e.target.value })}>
                <option value="">— None —</option>
                {(inspections.data ?? []).map((i) => <option key={i.id} value={i.id}>{i.number} · {i.title}</option>)}
              </select>
            </Field>
            <Field label="Link hazard (optional)">
              <select value={createForm.hazardId} onChange={(e) => setCreateForm({ ...createForm, hazardId: e.target.value })}>
                <option value="">— None —</option>
                {(hazards.data ?? []).map((h) => <option key={h.id} value={h.id}>{h.code} · {h.hazard}</option>)}
              </select>
            </Field>
          </div>
        )}
      </Modal>

      {/* Submit Completion Modal */}
      <Modal
        title={completing ? `Submit completion · ${completing.number}` : "Complete CAPA"}
        open={completing !== null}
        onClose={() => setCompleting(null)}
        footer={
          <>
            <Button onClick={() => setCompleting(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitComplete()}>Submit for verification</Button>
          </>
        }
      >
        {completing && (
          <div className="stack">
            <div className="small muted">{completing.title}</div>
            <Field label="Completion evidence &amp; notes" required>
              <textarea
                maxLength={1500}
                value={completionNotes}
                onChange={(e) => setCompletionNotes(e.target.value)}
                placeholder="Describe what was implemented and verified on site"
              />
            </Field>
          </div>
        )}
      </Modal>

      {/* Verify CAPA Modal */}
      <Modal
        title={verifying ? `Verify CAPA · ${verifying.number}` : "Verify CAPA"}
        open={verifying !== null}
        onClose={() => setVerifying(null)}
        footer={
          <>
            <Button onClick={() => setVerifying(null)}>Cancel</Button>
            <Button
              variant={verifyApproved ? "primary" : "danger"}
              busy={act.busy}
              disabled={isMakerCheckerBlocked}
              onClick={() => void submitVerify()}
            >
              {verifyApproved ? "Verify & close CAPA" : "Return for rework"}
            </Button>
          </>
        }
      >
        {verifying && (
          <div className="stack">
            {isMakerCheckerBlocked && (
              <Alert kind="warning">
                Maker-checker policy is enabled for this company: another user with <code>ehs.approve</code> must verify a CAPA that you created.
              </Alert>
            )}
            <div>
              <strong>{verifying.title}</strong>
              <div className="small muted" style={{ marginTop: 4 }}>Completion notes: {verifying.completionNotes ?? "—"}</div>
            </div>
            <Field label="Verification decision">
              <select value={verifyApproved ? "approve" : "rework"} onChange={(e) => setVerifyApproved(e.target.value === "approve")}>
                <option value="approve">Approve effectiveness &amp; close CAPA</option>
                <option value="rework">Return to In Progress for rework</option>
              </select>
            </Field>
            <Field label="Verification notes" required={!verifyApproved}>
              <textarea
                maxLength={1500}
                value={verifyNotes}
                onChange={(e) => setVerifyNotes(e.target.value)}
                placeholder={verifyApproved ? "Effectiveness check summary" : "Explain why rework is required"}
              />
            </Field>
          </div>
        )}
      </Modal>
    </div>
  );
}
