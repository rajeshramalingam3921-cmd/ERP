"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, rupees, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { EMPLOYMENT_TYPES, type Designation, type EmploymentType } from "@/lib/hrTypes";
import type { Department } from "@/lib/types";
import { defaultBranchId } from "@/components/purchasing";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";

type RequisitionStatus = "Draft" | "Submitted" | "Approved" | "Open" | "Closed" | "Cancelled";
type CandidateStage = "Applied" | "Screening" | "Interview" | "Offer" | "Hired" | "Rejected" | "Withdrawn";
type TabId = "requisitions" | "candidates";

type JobRequisitionView = {
  id: string;
  branchId: string;
  branchName: string;
  code: string;
  title: string;
  departmentId: string | null;
  departmentName: string | null;
  designationId: string | null;
  designationName: string | null;
  openings: number;
  employmentType: EmploymentType;
  budgetCtcMin: number | null;
  budgetCtcMax: number | null;
  targetJoinDate: string | null;
  justification: string | null;
  jobDescription: string | null;
  status: RequisitionStatus;
  createdBy: string | null;
  createdAt: string;
  approvedBy: string | null;
  approvedAt: string | null;
  rejectionReason: string | null;
  candidateCount: number;
  hiredCount: number;
};

type CandidateApplicationView = {
  id: string;
  requisitionId: string;
  requisitionCode: string;
  requisitionTitle: string;
  candidateName: string;
  email: string;
  phone: string | null;
  source: string | null;
  experienceYears: number | null;
  expectedCtc: number | null;
  stage: CandidateStage;
  interviewAt: string | null;
  interviewerName: string | null;
  interviewRating: number | null;
  interviewFeedback: string | null;
  offeredCtc: number | null;
  offeredJoinDate: string | null;
  notes: string | null;
  convertedEmployeeId: string | null;
  convertedEmployeeCode: string | null;
  createdAt: string;
};

type ConvertCandidateResult = {
  candidate: CandidateApplicationView;
  employeeId: string;
  employeeCode: string;
  employeeName: string;
};

const REQ_STATUSES: RequisitionStatus[] = ["Draft", "Submitted", "Approved", "Open", "Closed", "Cancelled"];
const CAND_STAGES: CandidateStage[] = ["Applied", "Screening", "Interview", "Offer", "Hired", "Rejected", "Withdrawn"];

const reqTone = (s: RequisitionStatus): "neutral" | "good" | "warn" | "bad" | "info" => {
  switch (s) {
    case "Approved": return "good";
    case "Open": return "info";
    case "Submitted": return "warn";
    case "Cancelled": return "bad";
    default: return "neutral";
  }
};

const stageTone = (s: CandidateStage): "neutral" | "good" | "warn" | "bad" | "info" => {
  switch (s) {
    case "Hired": return "good";
    case "Offer": return "info";
    case "Interview":
    case "Screening": return "warn";
    case "Rejected":
    case "Withdrawn": return "bad";
    default: return "neutral";
  }
};

export default function RecruitmentPage() {
  const c = useCompany();
  const canManage = c.has("hr.manage");
  const canApprove = c.has("hr.approve");
  const act = useAction();

  const [tab, setTab] = useState<TabId>("requisitions");
  const [reqStatus, setReqStatus] = useState<string>("");
  const [reqSearch, setReqSearch] = useState("");
  const [candReqId, setCandReqId] = useState<string>("");
  const [candStage, setCandStage] = useState<string>("");
  const [candSearch, setCandSearch] = useState("");

  // Create Requisition Modal
  const [creatingReq, setCreatingReq] = useState(false);
  const [reqForm, setReqForm] = useState({
    branchId: defaultBranchId(c.branches),
    code: "",
    title: "",
    departmentId: "",
    designationId: "",
    openings: "1",
    employmentType: "Permanent" as EmploymentType,
    budgetCtcMin: "",
    budgetCtcMax: "",
    targetJoinDate: "",
    justification: "",
    jobDescription: "",
  });

  // Reject Requisition Modal
  const [rejectTarget, setRejectTarget] = useState<JobRequisitionView | null>(null);
  const [rejectReason, setRejectReason] = useState("");

  // Add Candidate Modal
  const [addingCand, setAddingCand] = useState(false);
  const [candForm, setCandForm] = useState({
    requisitionId: "",
    candidateName: "",
    email: "",
    phone: "",
    source: "",
    experienceYears: "",
    expectedCtc: "",
    notes: "",
  });

  // Stage Update Modal
  const [stageTarget, setStageTarget] = useState<CandidateApplicationView | null>(null);
  const [stageForm, setStageForm] = useState({
    stage: "Screening" as CandidateStage,
    interviewAt: "",
    interviewerName: "",
    interviewRating: "",
    interviewFeedback: "",
    offeredCtc: "",
    offeredJoinDate: "",
    notes: "",
  });

  // Convert to Employee Modal
  const [convertTarget, setConvertTarget] = useState<CandidateApplicationView | null>(null);
  const [convertForm, setConvertForm] = useState({
    employeeCode: "",
    dateOfJoining: todayIso(),
    workEmail: "",
    workPhone: "",
  });

  const reqApi = useApi<JobRequisitionView[]>(
    `${c.base}/recruitment/requisitions${qs({ status: reqStatus || undefined, search: reqSearch.trim() || undefined })}`,
  );
  const candApi = useApi<CandidateApplicationView[]>(
    `${c.base}/recruitment/candidates${qs({
      requisitionId: candReqId || undefined,
      stage: candStage || undefined,
      search: candSearch.trim() || undefined,
    })}`,
  );
  const { data: departments } = useApi<Department[]>(canManage ? `${c.base}/departments` : null);
  const { data: designations } = useApi<Designation[]>(canManage ? `${c.base}/designations` : null);

  const requisitions = reqApi.data ?? [];
  const candidates = candApi.data ?? [];

  const openReqs = useMemo(
    () => requisitions.filter((r) => r.status === "Approved" || r.status === "Open"),
    [requisitions],
  );
  const totalOpenings = useMemo(
    () => openReqs.reduce((sum, r) => sum + r.openings, 0),
    [openReqs],
  );
  const activePipeline = useMemo(
    () => candidates.filter((x) => x.stage === "Applied" || x.stage === "Screening" || x.stage === "Interview" || x.stage === "Offer").length,
    [candidates],
  );
  const hiredCount = useMemo(
    () => candidates.filter((x) => x.stage === "Hired" || x.convertedEmployeeId !== null).length,
    [candidates],
  );

  const reloadAll = async () => {
    await Promise.all([reqApi.reload(), candApi.reload()]);
  };

  const openNewReq = () => {
    setReqForm({
      branchId: defaultBranchId(c.branches),
      code: "",
      title: "",
      departmentId: "",
      designationId: "",
      openings: "1",
      employmentType: "Permanent",
      budgetCtcMin: "",
      budgetCtcMax: "",
      targetJoinDate: "",
      justification: "",
      jobDescription: "",
    });
    act.setError(null);
    setCreatingReq(true);
  };

  const submitNewReq = () => {
    if (!reqForm.title.trim()) {
      act.setError("Job requisition title is required.");
      return;
    }
    const openings = Number(reqForm.openings);
    if (!Number.isInteger(openings) || openings <= 0) {
      act.setError("Openings must be a positive whole number.");
      return;
    }
    void act.run(async () => {
      await api(`${c.base}/recruitment/requisitions`, {
        method: "POST",
        body: {
          branchId: reqForm.branchId,
          code: reqForm.code.trim() || null,
          title: reqForm.title.trim(),
          departmentId: reqForm.departmentId || null,
          designationId: reqForm.designationId || null,
          openings,
          employmentType: reqForm.employmentType,
          budgetCtcMin: reqForm.budgetCtcMin ? Number(reqForm.budgetCtcMin) : null,
          budgetCtcMax: reqForm.budgetCtcMax ? Number(reqForm.budgetCtcMax) : null,
          targetJoinDate: reqForm.targetJoinDate || null,
          justification: reqForm.justification.trim() || null,
          jobDescription: reqForm.jobDescription.trim() || null,
        },
      });
      setCreatingReq(false);
      await reloadAll();
    }, "Job requisition created.");
  };

  const reqAction = (id: string, action: "submit" | "approve" | "close", message: string) => {
    void act.run(async () => {
      await api(`${c.base}/recruitment/requisitions/${id}/${action}`, { method: "POST", body: {} });
      await reloadAll();
    }, message);
  };

  const confirmRejectReq = () => {
    if (!rejectTarget) return;
    if (!rejectReason.trim()) {
      act.setError("Provide a rejection reason.");
      return;
    }
    void act.run(async () => {
      await api(`${c.base}/recruitment/requisitions/${rejectTarget.id}/reject`, {
        method: "POST",
        body: { reason: rejectReason.trim() },
      });
      setRejectTarget(null);
      setRejectReason("");
      await reloadAll();
    }, "Requisition returned to draft.");
  };

  const openAddCand = (requisitionId?: string) => {
    setCandForm({
      requisitionId: requisitionId ?? openReqs[0]?.id ?? "",
      candidateName: "",
      email: "",
      phone: "",
      source: "",
      experienceYears: "",
      expectedCtc: "",
      notes: "",
    });
    act.setError(null);
    setAddingCand(true);
  };

  const submitAddCand = () => {
    if (!candForm.requisitionId || !candForm.candidateName.trim() || !candForm.email.trim()) {
      act.setError("Requisition, candidate name, and email are required.");
      return;
    }
    void act.run(async () => {
      await api(`${c.base}/recruitment/candidates`, {
        method: "POST",
        body: {
          requisitionId: candForm.requisitionId,
          candidateName: candForm.candidateName.trim(),
          email: candForm.email.trim(),
          phone: candForm.phone.trim() || null,
          source: candForm.source.trim() || null,
          experienceYears: candForm.experienceYears ? Number(candForm.experienceYears) : null,
          expectedCtc: candForm.expectedCtc ? Number(candForm.expectedCtc) : null,
          notes: candForm.notes.trim() || null,
        },
      });
      setAddingCand(false);
      await reloadAll();
    }, "Candidate added to pipeline.");
  };

  const openStageModal = (cand: CandidateApplicationView) => {
    const nextDefault: CandidateStage =
      cand.stage === "Applied" ? "Screening"
        : cand.stage === "Screening" ? "Interview"
          : cand.stage === "Interview" ? "Offer"
            : cand.stage;
    setStageTarget(cand);
    setStageForm({
      stage: nextDefault,
      interviewAt: cand.interviewAt ? cand.interviewAt.slice(0, 16) : "",
      interviewerName: cand.interviewerName ?? "",
      interviewRating: cand.interviewRating ? String(cand.interviewRating) : "",
      interviewFeedback: cand.interviewFeedback ?? "",
      offeredCtc: cand.offeredCtc ? String(cand.offeredCtc) : "",
      offeredJoinDate: cand.offeredJoinDate ?? "",
      notes: cand.notes ?? "",
    });
    act.setError(null);
  };

  const submitStageUpdate = () => {
    if (!stageTarget) return;
    void act.run(async () => {
      await api(`${c.base}/recruitment/candidates/${stageTarget.id}/stage`, {
        method: "POST",
        body: {
          stage: stageForm.stage,
          interviewAt: stageForm.interviewAt ? new Date(stageForm.interviewAt).toISOString() : null,
          interviewerName: stageForm.interviewerName.trim() || null,
          interviewRating: stageForm.interviewRating ? Number(stageForm.interviewRating) : null,
          interviewFeedback: stageForm.interviewFeedback.trim() || null,
          offeredCtc: stageForm.offeredCtc ? Number(stageForm.offeredCtc) : null,
          offeredJoinDate: stageForm.offeredJoinDate || null,
          notes: stageForm.notes.trim() || null,
        },
      });
      setStageTarget(null);
      await reloadAll();
    }, "Candidate stage updated.");
  };

  const openConvertModal = (cand: CandidateApplicationView) => {
    setConvertTarget(cand);
    setConvertForm({
      employeeCode: "",
      dateOfJoining: cand.offeredJoinDate ?? todayIso(),
      workEmail: cand.email,
      workPhone: cand.phone ?? "",
    });
    act.setError(null);
  };

  const submitConvert = () => {
    if (!convertTarget) return;
    void act.run(async () => {
      const res = await api<ConvertCandidateResult>(`${c.base}/recruitment/candidates/${convertTarget.id}/convert`, {
        method: "POST",
        body: {
          employeeCode: convertForm.employeeCode.trim() || null,
          dateOfJoining: convertForm.dateOfJoining || null,
          workEmail: convertForm.workEmail.trim() || null,
          workPhone: convertForm.workPhone.trim() || null,
        },
      });
      setConvertTarget(null);
      await reloadAll();
      act.setNotice(`Candidate converted to employee ${res.employeeCode} (${res.employeeName}).`);
    });
  };

  return (
    <div className="stack">
      <PageHeader
        title="Recruitment & Hiring"
        subtitle={`${c.company.name} · Job requisitions, approval workflow, interview pipeline, and one-click hire conversion.`}
        actions={
          canManage && (
            <>
              <Button onClick={() => openAddCand()} disabled={openReqs.length === 0}>
                Add candidate
              </Button>
              <Button variant="primary" onClick={openNewReq}>
                New requisition
              </Button>
            </>
          )
        }
      />

      <Alert>{reqApi.error ?? candApi.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-4">
        <div className="card stat">
          <div className="stat-label">Open / Approved Requisitions</div>
          <div className="stat-value">{openReqs.length}</div>
          <div className="stat-sub">{requisitions.length} total requisition(s)</div>
        </div>
        <div className="card stat">
          <div className="stat-label">Approved Headcount Openings</div>
          <div className="stat-value">{totalOpenings}</div>
          <div className="stat-sub">Across open requisitions</div>
        </div>
        <div className="card stat">
          <div className="stat-label">Active Pipeline Candidates</div>
          <div className="stat-value">{activePipeline}</div>
          <div className="stat-sub">{candidates.length} total application(s)</div>
        </div>
        <div className="card stat">
          <div className="stat-label">Hired &amp; Converted</div>
          <div className="stat-value">{hiredCount}</div>
          <div className="stat-sub">Onboarded to employee master</div>
        </div>
      </div>

      <Tabs
        value={tab}
        onChange={setTab}
        tabs={[
          { id: "requisitions", label: `Job requisitions (${requisitions.length})` },
          { id: "candidates", label: `Candidate pipeline (${candidates.length})` },
        ]}
      />

      {tab === "requisitions" && (
        <>
          <div className="filters">
            <Field label="Search" wide>
              <input
                type="search"
                placeholder="Code or job title"
                value={reqSearch}
                onChange={(e) => setReqSearch(e.target.value)}
              />
            </Field>
            <Field label="Status">
              <select value={reqStatus} onChange={(e) => setReqStatus(e.target.value)}>
                <option value="">All statuses</option>
                {REQ_STATUSES.map((s) => (
                  <option key={s} value={s}>{s}</option>
                ))}
              </select>
            </Field>
          </div>

          <div className="card">
            {reqApi.loading && !reqApi.data ? (
              <Loading />
            ) : requisitions.length === 0 ? (
              <Empty title="No job requisitions found.">
                {canManage ? "Create a job requisition to start hiring." : "No requisitions match the selected filters."}
              </Empty>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Code</th>
                      <th>Role &amp; Department</th>
                      <th>Branch</th>
                      <th className="num">Filled / Openings</th>
                      <th className="num">Budget CTC</th>
                      <th>Target Join</th>
                      <th>Status</th>
                      <th>Actions</th>
                    </tr>
                  </thead>
                  <tbody>
                    {requisitions.map((r) => (
                      <tr key={r.id}>
                        <td className="mono"><strong>{r.code}</strong></td>
                        <td>
                          <div><strong>{r.title}</strong></div>
                          <div className="muted small">
                            {[r.departmentName, r.designationName, r.employmentType].filter(Boolean).join(" · ")}
                          </div>
                          {r.rejectionReason && (
                            <div className="small" style={{ color: "var(--bad)" }}>
                              Returned: {r.rejectionReason}
                            </div>
                          )}
                        </td>
                        <td>{r.branchName}</td>
                        <td className="num">
                          <button
                            type="button"
                            className="btn btn-ghost"
                            style={{ height: 28, padding: "0 8px" }}
                            onClick={() => { setCandReqId(r.id); setTab("candidates"); }}
                          >
                            {r.hiredCount} / {r.openings} ({r.candidateCount} cand.)
                          </button>
                        </td>
                        <td className="num small">
                          {r.budgetCtcMin || r.budgetCtcMax
                            ? `${r.budgetCtcMin ? rupees(r.budgetCtcMin) : "—"} – ${r.budgetCtcMax ? rupees(r.budgetCtcMax) : "—"}`
                            : <span className="muted">—</span>}
                        </td>
                        <td>{r.targetJoinDate ? date(r.targetJoinDate) : <span className="muted">—</span>}</td>
                        <td><Badge tone={reqTone(r.status)}>{r.status}</Badge></td>
                        <td>
                          <div className="row gap-sm wrap">
                            {canManage && r.status === "Draft" && (
                              <Button variant="primary" busy={act.busy} onClick={() => reqAction(r.id, "submit", `Requisition ${r.code} submitted.`)}>
                                Submit
                              </Button>
                            )}
                            {canApprove && r.status === "Submitted" && (
                              <>
                                <Button variant="primary" busy={act.busy} onClick={() => reqAction(r.id, "approve", `Requisition ${r.code} approved.`)}>
                                  Approve
                                </Button>
                                <Button variant="danger" busy={act.busy} onClick={() => { setRejectTarget(r); setRejectReason(""); act.setError(null); }}>
                                  Reject
                                </Button>
                              </>
                            )}
                            {canManage && (r.status === "Approved" || r.status === "Open") && (
                              <>
                                <Button onClick={() => openAddCand(r.id)}>+ Candidate</Button>
                                <Button variant="ghost" busy={act.busy} onClick={() => reqAction(r.id, "close", `Requisition ${r.code} closed.`)}>
                                  Close
                                </Button>
                              </>
                            )}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </>
      )}

      {tab === "candidates" && (
        <>
          <div className="filters">
            <Field label="Requisition">
              <select value={candReqId} onChange={(e) => setCandReqId(e.target.value)}>
                <option value="">All requisitions</option>
                {requisitions.map((r) => (
                  <option key={r.id} value={r.id}>{r.code} · {r.title}</option>
                ))}
              </select>
            </Field>
            <Field label="Stage">
              <select value={candStage} onChange={(e) => setCandStage(e.target.value)}>
                <option value="">All stages</option>
                {CAND_STAGES.map((s) => (
                  <option key={s} value={s}>{s}</option>
                ))}
              </select>
            </Field>
            <Field label="Search" wide>
              <input
                type="search"
                placeholder="Candidate name, email or source"
                value={candSearch}
                onChange={(e) => setCandSearch(e.target.value)}
              />
            </Field>
          </div>

          <div className="card">
            {candApi.loading && !candApi.data ? (
              <Loading />
            ) : candidates.length === 0 ? (
              <Empty title="No candidates in pipeline.">
                {canManage ? "Add a candidate to any approved or open requisition." : "No candidates match the selected filters."}
              </Empty>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Candidate</th>
                      <th>Requisition</th>
                      <th>Experience / Expected</th>
                      <th>Stage</th>
                      <th>Interview</th>
                      <th>Offer</th>
                      <th>Actions</th>
                    </tr>
                  </thead>
                  <tbody>
                    {candidates.map((cand) => (
                      <tr key={cand.id}>
                        <td>
                          <div><strong>{cand.candidateName}</strong></div>
                          <div className="muted small">{cand.email}{cand.phone ? ` · ${cand.phone}` : ""}</div>
                          {cand.source && <div className="muted small">Source: {cand.source}</div>}
                        </td>
                        <td>
                          <div className="mono small">{cand.requisitionCode}</div>
                          <div className="small">{cand.requisitionTitle}</div>
                        </td>
                        <td className="small">
                          <div>{cand.experienceYears !== null ? `${cand.experienceYears} yrs` : <span className="muted">—</span>}</div>
                          <div className="muted">{cand.expectedCtc !== null ? rupees(cand.expectedCtc) : ""}</div>
                        </td>
                        <td>
                          <Badge tone={stageTone(cand.stage)}>{cand.stage}</Badge>
                          {cand.convertedEmployeeId && (
                            <div className="small" style={{ marginTop: 4 }}>
                              <Link href={`${c.path}/employees/${cand.convertedEmployeeId}`}>
                                {cand.convertedEmployeeCode ?? "View employee"}
                              </Link>
                            </div>
                          )}
                        </td>
                        <td className="small">
                          {cand.interviewAt ? <div>{dateTime(cand.interviewAt)}</div> : <span className="muted">—</span>}
                          {cand.interviewerName && <div className="muted">{cand.interviewerName}</div>}
                          {cand.interviewRating !== null && <Badge tone="info">{cand.interviewRating}/5</Badge>}
                        </td>
                        <td className="small">
                          {cand.offeredCtc !== null ? <div><strong>{rupees(cand.offeredCtc)}</strong></div> : <span className="muted">—</span>}
                          {cand.offeredJoinDate && <div className="muted">Join: {date(cand.offeredJoinDate)}</div>}
                        </td>
                        <td>
                          <div className="row gap-sm wrap">
                            {canManage && !cand.convertedEmployeeId && cand.stage !== "Hired" && (
                              <Button onClick={() => openStageModal(cand)}>Update stage</Button>
                            )}
                            {canManage && !cand.convertedEmployeeId && (cand.stage === "Offer" || cand.stage === "Hired") && (
                              <Button variant="primary" onClick={() => openConvertModal(cand)}>
                                Convert to employee
                              </Button>
                            )}
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </>
      )}

      {/* Create Requisition Modal */}
      <Modal
        title="New job requisition"
        open={creatingReq}
        onClose={() => setCreatingReq(false)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setCreatingReq(false)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={submitNewReq}>Create requisition</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Branch" required>
            <select value={reqForm.branchId} onChange={(e) => setReqForm({ ...reqForm, branchId: e.target.value })}>
              {c.branches.filter((b) => b.isActive).map((b) => (
                <option key={b.id} value={b.id}>{b.code} · {b.name}</option>
              ))}
            </select>
          </Field>
          <Field label="Code" hint="Leave blank to auto-generate">
            <input value={reqForm.code} maxLength={40} placeholder="e.g. REQ-2026-001" onChange={(e) => setReqForm({ ...reqForm, code: e.target.value })} />
          </Field>
          <Field label="Job title" required wide>
            <input value={reqForm.title} maxLength={160} placeholder="e.g. Senior Mechanical Engineer" onChange={(e) => setReqForm({ ...reqForm, title: e.target.value })} />
          </Field>
          <Field label="Department">
            <select value={reqForm.departmentId} onChange={(e) => setReqForm({ ...reqForm, departmentId: e.target.value })}>
              <option value="">None</option>
              {(departments ?? []).filter((d) => d.isActive).map((d) => (
                <option key={d.id} value={d.id}>{d.code} · {d.name}</option>
              ))}
            </select>
          </Field>
          <Field label="Designation">
            <select value={reqForm.designationId} onChange={(e) => setReqForm({ ...reqForm, designationId: e.target.value })}>
              <option value="">None</option>
              {(designations ?? []).filter((d) => d.isActive).map((d) => (
                <option key={d.id} value={d.id}>{d.code} · {d.name}</option>
              ))}
            </select>
          </Field>
          <Field label="Openings" required>
            <input type="number" min={1} max={1000} value={reqForm.openings} onChange={(e) => setReqForm({ ...reqForm, openings: e.target.value })} />
          </Field>
          <Field label="Employment type">
            <select value={reqForm.employmentType} onChange={(e) => setReqForm({ ...reqForm, employmentType: e.target.value as EmploymentType })}>
              {EMPLOYMENT_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
            </select>
          </Field>
          <Field label="Budget CTC min (₹)">
            <input type="number" min={0} step="0.01" value={reqForm.budgetCtcMin} onChange={(e) => setReqForm({ ...reqForm, budgetCtcMin: e.target.value })} />
          </Field>
          <Field label="Budget CTC max (₹)">
            <input type="number" min={0} step="0.01" value={reqForm.budgetCtcMax} onChange={(e) => setReqForm({ ...reqForm, budgetCtcMax: e.target.value })} />
          </Field>
          <Field label="Target joining date">
            <input type="date" value={reqForm.targetJoinDate} onChange={(e) => setReqForm({ ...reqForm, targetJoinDate: e.target.value })} />
          </Field>
          <Field label="Justification" wide>
            <textarea rows={2} maxLength={1000} value={reqForm.justification} onChange={(e) => setReqForm({ ...reqForm, justification: e.target.value })} />
          </Field>
          <Field label="Job description" wide>
            <textarea rows={3} maxLength={4000} value={reqForm.jobDescription} onChange={(e) => setReqForm({ ...reqForm, jobDescription: e.target.value })} />
          </Field>
        </div>
      </Modal>

      {/* Reject Requisition Modal */}
      <Modal
        title={rejectTarget ? `Reject requisition ${rejectTarget.code}` : "Reject requisition"}
        open={rejectTarget !== null}
        onClose={() => setRejectTarget(null)}
        footer={
          <>
            <Button onClick={() => setRejectTarget(null)}>Cancel</Button>
            <Button variant="danger" busy={act.busy} onClick={confirmRejectReq}>Reject to draft</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <Field label="Reason for rejection" required>
          <textarea rows={3} maxLength={500} value={rejectReason} onChange={(e) => setRejectReason(e.target.value)} />
        </Field>
      </Modal>

      {/* Add Candidate Modal */}
      <Modal
        title="Add candidate"
        open={addingCand}
        onClose={() => setAddingCand(false)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setAddingCand(false)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={submitAddCand}>Add candidate</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Job requisition" required wide>
            <select value={candForm.requisitionId} onChange={(e) => setCandForm({ ...candForm, requisitionId: e.target.value })}>
              <option value="">Select requisition…</option>
              {openReqs.map((r) => (
                <option key={r.id} value={r.id}>{r.code} · {r.title}</option>
              ))}
            </select>
          </Field>
          <Field label="Candidate name" required>
            <input value={candForm.candidateName} maxLength={140} onChange={(e) => setCandForm({ ...candForm, candidateName: e.target.value })} />
          </Field>
          <Field label="Email" required>
            <input type="email" value={candForm.email} maxLength={200} onChange={(e) => setCandForm({ ...candForm, email: e.target.value })} />
          </Field>
          <Field label="Phone">
            <input value={candForm.phone} maxLength={30} onChange={(e) => setCandForm({ ...candForm, phone: e.target.value })} />
          </Field>
          <Field label="Source">
            <input value={candForm.source} maxLength={60} placeholder="Referral, LinkedIn, Portal…" onChange={(e) => setCandForm({ ...candForm, source: e.target.value })} />
          </Field>
          <Field label="Experience (years)">
            <input type="number" min={0} max={80} step="0.5" value={candForm.experienceYears} onChange={(e) => setCandForm({ ...candForm, experienceYears: e.target.value })} />
          </Field>
          <Field label="Expected CTC (₹)">
            <input type="number" min={0} step="0.01" value={candForm.expectedCtc} onChange={(e) => setCandForm({ ...candForm, expectedCtc: e.target.value })} />
          </Field>
          <Field label="Notes" wide>
            <textarea rows={2} maxLength={1000} value={candForm.notes} onChange={(e) => setCandForm({ ...candForm, notes: e.target.value })} />
          </Field>
        </div>
      </Modal>

      {/* Update Candidate Stage Modal */}
      <Modal
        title={stageTarget ? `Update stage · ${stageTarget.candidateName}` : "Update stage"}
        open={stageTarget !== null}
        onClose={() => setStageTarget(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setStageTarget(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={submitStageUpdate}>Save update</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Stage" required>
            <select value={stageForm.stage} onChange={(e) => setStageForm({ ...stageForm, stage: e.target.value as CandidateStage })}>
              {CAND_STAGES.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
          </Field>
          <Field label="Interview date & time">
            <input type="datetime-local" value={stageForm.interviewAt} onChange={(e) => setStageForm({ ...stageForm, interviewAt: e.target.value })} />
          </Field>
          <Field label="Interviewer name">
            <input value={stageForm.interviewerName} maxLength={120} onChange={(e) => setStageForm({ ...stageForm, interviewerName: e.target.value })} />
          </Field>
          <Field label="Interview rating (1–5)">
            <input type="number" min={1} max={5} value={stageForm.interviewRating} onChange={(e) => setStageForm({ ...stageForm, interviewRating: e.target.value })} />
          </Field>
          <Field label="Offered CTC (₹)">
            <input type="number" min={0} step="0.01" value={stageForm.offeredCtc} onChange={(e) => setStageForm({ ...stageForm, offeredCtc: e.target.value })} />
          </Field>
          <Field label="Offered joining date">
            <input type="date" value={stageForm.offeredJoinDate} onChange={(e) => setStageForm({ ...stageForm, offeredJoinDate: e.target.value })} />
          </Field>
          <Field label="Interview feedback" wide>
            <textarea rows={2} maxLength={2000} value={stageForm.interviewFeedback} onChange={(e) => setStageForm({ ...stageForm, interviewFeedback: e.target.value })} />
          </Field>
          <Field label="Notes" wide>
            <textarea rows={2} maxLength={1000} value={stageForm.notes} onChange={(e) => setStageForm({ ...stageForm, notes: e.target.value })} />
          </Field>
        </div>
      </Modal>

      {/* Convert Candidate to Employee Modal */}
      <Modal
        title={convertTarget ? `Convert ${convertTarget.candidateName} to employee` : "Convert to employee"}
        open={convertTarget !== null}
        onClose={() => setConvertTarget(null)}
        footer={
          <>
            <Button onClick={() => setConvertTarget(null)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={submitConvert}>Create employee record</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <p className="muted small" style={{ marginTop: 0 }}>
          Creates an active employee record linked to this requisition&apos;s branch, department, and designation, and marks the candidate as Hired.
        </p>
        <div className="form-grid">
          <Field label="Employee code" hint="Leave blank to auto-generate">
            <input value={convertForm.employeeCode} maxLength={20} placeholder="e.g. EMP0105" onChange={(e) => setConvertForm({ ...convertForm, employeeCode: e.target.value })} />
          </Field>
          <Field label="Date of joining" required>
            <input type="date" value={convertForm.dateOfJoining} onChange={(e) => setConvertForm({ ...convertForm, dateOfJoining: e.target.value })} />
          </Field>
          <Field label="Work email">
            <input type="email" value={convertForm.workEmail} maxLength={254} onChange={(e) => setConvertForm({ ...convertForm, workEmail: e.target.value })} />
          </Field>
          <Field label="Work phone">
            <input value={convertForm.workPhone} maxLength={30} onChange={(e) => setConvertForm({ ...convertForm, workPhone: e.target.value })} />
          </Field>
        </div>
      </Modal>
    </div>
  );
}
