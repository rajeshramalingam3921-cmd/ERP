"use client";
import { useMemo, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, fyRange } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Employee } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type CycleStatus = "Draft" | "Active" | "Closed";
type ReviewStatus = "GoalSetting" | "SelfReview" | "ManagerReview" | "Completed";
type TabId = "cycles" | "reviews";

type PerformanceCycleView = {
  id: string;
  code: string;
  name: string;
  periodStart: string;
  periodEnd: string;
  status: CycleStatus;
  notes: string | null;
  reviewCount: number;
  completedCount: number;
  averageFinalRating: number | null;
  createdAt: string;
};

type PerformanceGoalView = {
  id: string;
  title: string;
  metric: string | null;
  weightPercent: number;
  selfScore: number | null;
  managerScore: number | null;
  comments: string | null;
};

type PerformanceReviewView = {
  id: string;
  cycleId: string;
  cycleCode: string;
  cycleName: string;
  cycleStatus: CycleStatus;
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  departmentName: string | null;
  designationName: string | null;
  reviewerEmployeeId: string | null;
  reviewerName: string | null;
  status: ReviewStatus;
  selfRating: number | null;
  selfComments: string | null;
  managerRating: number | null;
  managerComments: string | null;
  finalRating: number | null;
  developmentPlan: string | null;
  selfSubmittedAt: string | null;
  completedAt: string | null;
  goals: PerformanceGoalView[];
  createdAt: string;
};

type GoalDraft = { title: string; metric: string; weightPercent: string };

const REVIEW_STATUSES: ReviewStatus[] = ["GoalSetting", "SelfReview", "ManagerReview", "Completed"];

const cycleTone = (s: CycleStatus): "neutral" | "good" | "warn" =>
  s === "Active" ? "good" : s === "Draft" ? "warn" : "neutral";

const reviewTone = (s: ReviewStatus): "neutral" | "good" | "warn" | "info" => {
  switch (s) {
    case "Completed": return "good";
    case "ManagerReview": return "info";
    case "SelfReview": return "warn";
    default: return "neutral";
  }
};

const reviewLabel: Record<ReviewStatus, string> = {
  GoalSetting: "Goal setting",
  SelfReview: "Self review",
  ManagerReview: "Manager review",
  Completed: "Completed",
};

export default function PerformancePage() {
  const tl = useT();
  const c = useCompany();
  const canManage = c.has("hr.manage");
  const canReview = canManage || c.has("hr.approve");
  const act = useAction();

  const defaultFy = useMemo(() => fyRange(c.company.financialYearStartMonth || 4), [c.company.financialYearStartMonth]);
  const [tab, setTab] = useState<TabId>("cycles");
  const [filterCycleId, setFilterCycleId] = useState("");
  const [filterStatus, setFilterStatus] = useState("");

  // Create Cycle Modal
  const [creatingCycle, setCreatingCycle] = useState(false);
  const [cycleForm, setCycleForm] = useState({
    code: "",
    name: "",
    periodStart: defaultFy.from,
    periodEnd: defaultFy.to,
    notes: "",
  });

  // Create Review Modal
  const [creatingReview, setCreatingReview] = useState(false);
  const [reviewForm, setReviewForm] = useState({
    cycleId: "",
    employeeId: "",
    reviewerEmployeeId: "",
    openSelfReview: false,
  });
  const [goalDrafts, setGoalDrafts] = useState<GoalDraft[]>([
    { title: "", metric: "", weightPercent: "50" },
    { title: "", metric: "", weightPercent: "50" },
  ]);

  // Self-Assessment Modal
  const [selfTarget, setSelfTarget] = useState<PerformanceReviewView | null>(null);
  const [selfScores, setSelfScores] = useState<Record<string, string>>({});
  const [selfRating, setSelfRating] = useState("");
  const [selfComments, setSelfComments] = useState("");

  // Manager Review Modal
  const [mgrTarget, setMgrTarget] = useState<PerformanceReviewView | null>(null);
  const [mgrScores, setMgrScores] = useState<Record<string, string>>({});
  const [mgrRating, setMgrRating] = useState("");
  const [finalRating, setFinalRating] = useState("");
  const [mgrComments, setMgrComments] = useState("");
  const [devPlan, setDevPlan] = useState("");

  // Detail Modal
  const [detailTarget, setDetailTarget] = useState<PerformanceReviewView | null>(null);

  const cyclesApi = useApi<PerformanceCycleView[]>(`${c.base}/performance/cycles`);
  const reviewsApi = useApi<PerformanceReviewView[]>(
    `${c.base}/performance/reviews${qs({
      cycleId: filterCycleId || undefined,
      status: filterStatus || undefined,
    })}`,
  );
  const employeesApi = useApi<Paged<Employee>>(canManage ? `${c.base}/employees?status=Active&pageSize=200` : null);

  const cycles = cyclesApi.data ?? [];
  const reviews = reviewsApi.data ?? [];
  const employees = employeesApi.data?.items ?? [];

  const openCycles = useMemo(() => cycles.filter((x) => x.status !== "Closed"), [cycles]);
  const activeCyclesCount = useMemo(() => cycles.filter((x) => x.status === "Active").length, [cycles]);
  const completedReviews = useMemo(() => reviews.filter((r) => r.status === "Completed"), [reviews]);
  const avgRating = useMemo(() => {
    const rated = completedReviews.filter((r) => r.finalRating !== null).map((r) => r.finalRating as number);
    if (rated.length === 0) return null;
    return (rated.reduce((s, v) => s + v, 0) / rated.length).toFixed(2);
  }, [completedReviews]);

  const totalDraftWeight = useMemo(
    () => goalDrafts.reduce((sum, g) => sum + (Number(g.weightPercent) || 0), 0),
    [goalDrafts],
  );

  const reloadAll = async () => {
    await Promise.all([cyclesApi.reload(), reviewsApi.reload()]);
  };

  const openCreateCycle = () => {
    setCycleForm({
      code: "",
      name: "",
      periodStart: defaultFy.from,
      periodEnd: defaultFy.to,
      notes: "",
    });
    act.setError(null);
    setCreatingCycle(true);
  };

  const submitCreateCycle = () => {
    if (!cycleForm.name.trim()) {
      act.setError(tl("Cycle name is required."));
      return;
    }
    void act.run(async () => {
      await api(`${c.base}/performance/cycles`, {
        method: "POST",
        body: {
          code: cycleForm.code.trim() || null,
          name: cycleForm.name.trim(),
          periodStart: cycleForm.periodStart,
          periodEnd: cycleForm.periodEnd,
          notes: cycleForm.notes.trim() || null,
        },
      });
      setCreatingCycle(false);
      await reloadAll();
    }, tl("Performance cycle created."));
  };

  const cycleAction = (id: string, action: "activate" | "close", message: string) => {
    void act.run(async () => {
      await api(`${c.base}/performance/cycles/${id}/${action}`, { method: "POST", body: {} });
      await reloadAll();
    }, message);
  };

  const openCreateReview = () => {
    setReviewForm({
      cycleId: openCycles[0]?.id ?? "",
      employeeId: "",
      reviewerEmployeeId: "",
      openSelfReview: false,
    });
    setGoalDrafts([
      { title: "", metric: "", weightPercent: "50" },
      { title: "", metric: "", weightPercent: "50" },
    ]);
    act.setError(null);
    setCreatingReview(true);
  };

  const submitCreateReview = () => {
    if (!reviewForm.cycleId || !reviewForm.employeeId) {
      act.setError(tl("Select both a performance cycle and an employee."));
      return;
    }
    const goals = goalDrafts
      .filter((g) => g.title.trim() !== "")
      .map((g) => ({
        title: g.title.trim(),
        metric: g.metric.trim() || null,
        weightPercent: Number(g.weightPercent) || 0,
      }));
    void act.run(async () => {
      await api(`${c.base}/performance/reviews`, {
        method: "POST",
        body: {
          cycleId: reviewForm.cycleId,
          employeeId: reviewForm.employeeId,
          reviewerEmployeeId: reviewForm.reviewerEmployeeId || null,
          goals,
          openSelfReview: reviewForm.openSelfReview,
        },
      });
      setCreatingReview(false);
      await reloadAll();
    }, tl("Performance review created."));
  };

  const openSelfReviewStage = (id: string) => {
    void act.run(async () => {
      await api(`${c.base}/performance/reviews/${id}/open-self-review`, { method: "POST", body: {} });
      await reloadAll();
    }, tl("Review opened for employee self-assessment."));
  };

  const openSelfModal = (rev: PerformanceReviewView) => {
    const scores: Record<string, string> = {};
    for (const g of rev.goals) scores[g.id] = g.selfScore !== null ? String(g.selfScore) : "";
    setSelfTarget(rev);
    setSelfScores(scores);
    setSelfRating(rev.selfRating !== null ? String(rev.selfRating) : "");
    setSelfComments(rev.selfComments ?? "");
    act.setError(null);
  };

  const submitSelfAssessment = () => {
    if (!selfTarget) return;
    const goalScores = selfTarget.goals
      .filter((g) => selfScores[g.id] !== undefined && selfScores[g.id].trim() !== "")
      .map((g) => ({ goalId: g.id, score: Number(selfScores[g.id]) }));
    void act.run(async () => {
      await api(`${c.base}/performance/reviews/${selfTarget.id}/self-assessment`, {
        method: "POST",
        body: {
          selfRating: selfRating.trim() ? Number(selfRating) : null,
          selfComments: selfComments.trim() || null,
          goalScores,
        },
      });
      setSelfTarget(null);
      await reloadAll();
    }, tl("Self-assessment recorded; review moved to manager evaluation."));
  };

  const openMgrModal = (rev: PerformanceReviewView) => {
    const scores: Record<string, string> = {};
    for (const g of rev.goals) scores[g.id] = g.managerScore !== null ? String(g.managerScore) : "";
    setMgrTarget(rev);
    setMgrScores(scores);
    setMgrRating(rev.managerRating !== null ? String(rev.managerRating) : "");
    setFinalRating(rev.finalRating !== null ? String(rev.finalRating) : "");
    setMgrComments(rev.managerComments ?? "");
    setDevPlan(rev.developmentPlan ?? "");
    act.setError(null);
  };

  const submitManagerReview = () => {
    if (!mgrTarget) return;
    const goalScores = mgrTarget.goals
      .filter((g) => mgrScores[g.id] !== undefined && mgrScores[g.id].trim() !== "")
      .map((g) => ({ goalId: g.id, score: Number(mgrScores[g.id]) }));
    void act.run(async () => {
      await api(`${c.base}/performance/reviews/${mgrTarget.id}/manager-review`, {
        method: "POST",
        body: {
          managerRating: mgrRating.trim() ? Number(mgrRating) : null,
          finalRating: finalRating.trim() ? Number(finalRating) : null,
          managerComments: mgrComments.trim() || null,
          developmentPlan: devPlan.trim() || null,
          goalScores,
        },
      });
      setMgrTarget(null);
      await reloadAll();
    }, tl("Manager review completed."));
  };

  return (
    <div className="stack">
      <PageHeader
        title="Performance & KPIs"
        subtitle={tl("{name} · Appraisal cycles, weighted KPI goals, self-assessments, and manager reviews.", { name: c.company.name })}
        actions={
          canManage && (
            <>
              <Button onClick={openCreateReview} disabled={openCycles.length === 0}>
                {tl("Assign review & KPIs")}
              </Button>
              <Button variant="primary" onClick={openCreateCycle}>
                {tl("New appraisal cycle")}
              </Button>
            </>
          )
        }
      />

      <Alert>{cyclesApi.error ?? reviewsApi.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-4">
        <div className="card stat">
          <div className="stat-label">{tl("Active Cycles")}</div>
          <div className="stat-value">{activeCyclesCount}</div>
          <div className="stat-sub">{tl("{count} total cycle(s)", { count: cycles.length })}</div>
        </div>
        <div className="card stat">
          <div className="stat-label">{tl("Assigned Reviews")}</div>
          <div className="stat-value">{reviews.length}</div>
          <div className="stat-sub">{tl("Matching current filter")}</div>
        </div>
        <div className="card stat">
          <div className="stat-label">{tl("Completed Reviews")}</div>
          <div className="stat-value">{completedReviews.length}</div>
          <div className="stat-sub">
            {reviews.length > 0 ? tl("{percent}% completion", { percent: Math.round((completedReviews.length / reviews.length) * 100) }) : tl("No reviews yet")}
          </div>
        </div>
        <div className="card stat">
          <div className="stat-label">{tl("Average Final Rating")}</div>
          <div className="stat-value">{avgRating ? `${avgRating} / 5` : "—"}</div>
          <div className="stat-sub">{tl("Weighted KPI score")}</div>
        </div>
      </div>

      <Tabs
        value={tab}
        onChange={setTab}
        tabs={[
          { id: "cycles", label: tl("Appraisal cycles ({length})", { length: cycles.length }) },
          { id: "reviews", label: tl("Employee reviews ({length})", { length: reviews.length }) },
        ]}
      />

      {tab === "cycles" && (
        <div className="card">
          {cyclesApi.loading && !cyclesApi.data ? (
            <Loading />
          ) : cycles.length === 0 ? (
            <Empty title="No performance cycles yet.">
              {canManage ? tl("Create an appraisal cycle to start tracking KPI reviews.") : tl("No cycles have been set up.")}
            </Empty>
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>{tl("Code")}</th>
                    <th>{tl("Cycle Name")}</th>
                    <th>{tl("Period")}</th>
                    <th>{tl("Status")}</th>
                    <th className="num">{tl("Completed / Total")}</th>
                    <th className="num">{tl("Avg Rating")}</th>
                    <th>{tl("Actions")}</th>
                  </tr>
                </thead>
                <tbody>
                  {cycles.map((cyc) => (
                    <tr key={cyc.id}>
                      <td className="mono"><strong>{cyc.code}</strong></td>
                      <td>
                        <div><strong>{cyc.name}</strong></div>
                        {cyc.notes && <div className="muted small">{cyc.notes}</div>}
                      </td>
                      <td className="small">{date(cyc.periodStart)} – {date(cyc.periodEnd)}</td>
                      <td><Badge tone={cycleTone(cyc.status)}>{cyc.status}</Badge></td>
                      <td className="num">{cyc.completedCount} / {cyc.reviewCount}</td>
                      <td className="num">
                        {cyc.averageFinalRating !== null ? <strong>{cyc.averageFinalRating.toFixed(2)} / 5</strong> : <span className="muted">—</span>}
                      </td>
                      <td>
                        <div className="row gap-sm wrap">
                          <Button variant="ghost" onClick={() => { setFilterCycleId(cyc.id); setTab("reviews"); }}>
                            {tl("Reviews")}
                          </Button>
                          {canManage && cyc.status === "Draft" && (
                            <Button variant="primary" busy={act.busy} onClick={() => cycleAction(cyc.id, "activate", tl("Cycle {code} activated.", { code: cyc.code }))}>
                              {tl("Activate")}
                            </Button>
                          )}
                          {canManage && cyc.status !== "Closed" && (
                            <Button variant="secondary" busy={act.busy} onClick={() => cycleAction(cyc.id, "close", tl("Cycle {code} closed.", { code: cyc.code }))}>
                              {tl("Close")}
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
      )}

      {tab === "reviews" && (
        <>
          <div className="filters">
            <Field label="Cycle">
              <select value={filterCycleId} onChange={(e) => setFilterCycleId(e.target.value)}>
                <option value="">{tl("All cycles")}</option>
                {cycles.map((cyc) => (
                  <option key={cyc.id} value={cyc.id}>{cyc.code} · {cyc.name}</option>
                ))}
              </select>
            </Field>
            <Field label="Status">
              <select value={filterStatus} onChange={(e) => setFilterStatus(e.target.value)}>
                <option value="">{tl("All statuses")}</option>
                {REVIEW_STATUSES.map((s) => (
                  <option key={s} value={s}>{reviewLabel[s]}</option>
                ))}
              </select>
            </Field>
          </div>

          <div className="card">
            {reviewsApi.loading && !reviewsApi.data ? (
              <Loading />
            ) : reviews.length === 0 ? (
              <Empty title="No performance reviews found.">
                {canManage ? tl("Assign a review with KPI goals to an active employee.") : tl("No reviews match the selected filters.")}
              </Empty>
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Employee")}</th>
                      <th>{tl("Cycle")}</th>
                      <th>{tl("Reviewer")}</th>
                      <th className="num">{tl("Goals")}</th>
                      <th>{tl("Status")}</th>
                      <th className="num">{tl("Self")}</th>
                      <th className="num">{tl("Final")}</th>
                      <th>{tl("Actions")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {reviews.map((rev) => (
                      <tr key={rev.id}>
                        <td>
                          <div><strong>{rev.employeeName}</strong> <span className="mono small muted">{rev.employeeCode}</span></div>
                          <div className="muted small">{[rev.departmentName, rev.designationName].filter(Boolean).join(" · ")}</div>
                        </td>
                        <td>
                          <div className="mono small">{rev.cycleCode}</div>
                          <div className="small">{rev.cycleName}</div>
                        </td>
                        <td className="small">{rev.reviewerName ?? <span className="muted">—</span>}</td>
                        <td className="num">{rev.goals.length}</td>
                        <td><Badge tone={reviewTone(rev.status)}>{reviewLabel[rev.status]}</Badge></td>
                        <td className="num">{rev.selfRating !== null ? rev.selfRating.toFixed(2) : <span className="muted">—</span>}</td>
                        <td className="num">
                          {rev.finalRating !== null ? <strong>{rev.finalRating.toFixed(2)}</strong> : <span className="muted">—</span>}
                        </td>
                        <td>
                          <div className="row gap-sm wrap">
                            <Button variant="ghost" onClick={() => setDetailTarget(rev)}>{tl("View")}</Button>
                            {canManage && rev.cycleStatus !== "Closed" && rev.status === "GoalSetting" && (
                              <Button onClick={() => openSelfReviewStage(rev.id)} busy={act.busy}>
                                {tl("Open self-review")}
                              </Button>
                            )}
                            {canManage && rev.cycleStatus !== "Closed" && (rev.status === "GoalSetting" || rev.status === "SelfReview") && (
                              <Button onClick={() => openSelfModal(rev)}>{tl("Self-assessment")}</Button>
                            )}
                            {canReview && rev.cycleStatus !== "Closed" && rev.status === "ManagerReview" && (
                              <Button variant="primary" onClick={() => openMgrModal(rev)}>
                                {tl("Manager review")}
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

      {/* Create Cycle Modal */}
      <Modal
        title="New performance cycle"
        open={creatingCycle}
        onClose={() => setCreatingCycle(false)}
        footer={
          <>
            <Button onClick={() => setCreatingCycle(false)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={submitCreateCycle}>{tl("Create cycle")}</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Cycle code" hint="Leave blank to auto-generate">
            <input value={cycleForm.code} maxLength={40} placeholder={tl("e.g. FY26-27")} onChange={(e) => setCycleForm({ ...cycleForm, code: e.target.value })} />
          </Field>
          <Field label="Cycle name" required wide>
            <input value={cycleForm.name} maxLength={140} placeholder={tl("e.g. FY 2026-27 Annual Review")} onChange={(e) => setCycleForm({ ...cycleForm, name: e.target.value })} />
          </Field>
          <Field label="Period start" required>
            <input type="date" value={cycleForm.periodStart} onChange={(e) => setCycleForm({ ...cycleForm, periodStart: e.target.value })} />
          </Field>
          <Field label="Period end" required>
            <input type="date" value={cycleForm.periodEnd} onChange={(e) => setCycleForm({ ...cycleForm, periodEnd: e.target.value })} />
          </Field>
          <Field label="Notes" wide>
            <textarea rows={2} maxLength={1000} value={cycleForm.notes} onChange={(e) => setCycleForm({ ...cycleForm, notes: e.target.value })} />
          </Field>
        </div>
      </Modal>

      {/* Create Review & KPI Goals Modal */}
      <Modal
        title="Assign performance review & KPI goals"
        open={creatingReview}
        onClose={() => setCreatingReview(false)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setCreatingReview(false)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={submitCreateReview}>{tl("Create review")}</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Performance cycle" required>
            <select value={reviewForm.cycleId} onChange={(e) => setReviewForm({ ...reviewForm, cycleId: e.target.value })}>
              <option value="">{tl("Select cycle…")}</option>
              {openCycles.map((cyc) => (
                <option key={cyc.id} value={cyc.id}>{cyc.code} · {cyc.name}</option>
              ))}
            </select>
          </Field>
          <Field label="Employee" required>
            <select value={reviewForm.employeeId} onChange={(e) => setReviewForm({ ...reviewForm, employeeId: e.target.value })}>
              <option value="">{tl("Select employee…")}</option>
              {employees.map((e) => (
                <option key={e.id} value={e.id}>{e.code} · {e.name}</option>
              ))}
            </select>
          </Field>
          <Field label="Reviewer (optional)" hint="Defaults to reporting manager">
            <select value={reviewForm.reviewerEmployeeId} onChange={(e) => setReviewForm({ ...reviewForm, reviewerEmployeeId: e.target.value })}>
              <option value="">{tl("Default (employee's manager)")}</option>
              {employees.filter((e) => e.id !== reviewForm.employeeId).map((e) => (
                <option key={e.id} value={e.id}>{e.code} · {e.name}</option>
              ))}
            </select>
          </Field>
          <label className="check" style={{ alignSelf: "end", minHeight: 36 }}>
            <input
              type="checkbox"
              checked={reviewForm.openSelfReview}
              onChange={(e) => setReviewForm({ ...reviewForm, openSelfReview: e.target.checked })}
            />
            <span>{tl("Open immediately for self-assessment")}</span>
          </label>
        </div>

        <div className="stack" style={{ marginTop: 16 }}>
          <div className="row" style={{ justifyContent: "space-between" }}>
            <strong>{tl("KPI Goals (Total weight: {totalDraftWeight}%)", { totalDraftWeight })}</strong>
            <Button
              variant="ghost"
              onClick={() => setGoalDrafts([...goalDrafts, { title: "", metric: "", weightPercent: "20" }])}
            >
              {tl("+ Add KPI goal")}
            </Button>
          </div>
          {goalDrafts.map((g, idx) => (
            <div key={idx} className="form-grid" style={{ alignItems: "end" }}>
              <Field label={tl("Goal {n} title", { n: idx + 1 })} required>
                <input
                  value={g.title}
                  maxLength={200}
                  placeholder={tl("e.g. On-time delivery")}
                  onChange={(e) => setGoalDrafts(goalDrafts.map((x, i) => (i === idx ? { ...x, title: e.target.value } : x)))}
                />
              </Field>
              <Field label="Success metric">
                <input
                  value={g.metric}
                  maxLength={200}
                  placeholder={tl("e.g. >= 95% SLA")}
                  onChange={(e) => setGoalDrafts(goalDrafts.map((x, i) => (i === idx ? { ...x, metric: e.target.value } : x)))}
                />
              </Field>
              <div className="row gap-sm" style={{ alignItems: "flex-end" }}>
                <Field label="Weight %">
                  <input
                    type="number"
                    min={1}
                    max={100}
                    step="0.5"
                    value={g.weightPercent}
                    onChange={(e) => setGoalDrafts(goalDrafts.map((x, i) => (i === idx ? { ...x, weightPercent: e.target.value } : x)))}
                  />
                </Field>
                {goalDrafts.length > 1 && (
                  <Button variant="ghost" onClick={() => setGoalDrafts(goalDrafts.filter((_, i) => i !== idx))}>
                    ✕
                  </Button>
                )}
              </div>
            </div>
          ))}
        </div>
      </Modal>

      {/* Self-Assessment Modal */}
      <Modal
        title={selfTarget ? tl("Self-assessment · {employeeName}", { employeeName: selfTarget.employeeName }) : tl("Self-assessment")}
        open={selfTarget !== null}
        onClose={() => setSelfTarget(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setSelfTarget(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={submitSelfAssessment}>{tl("Submit self-assessment")}</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        {selfTarget && (
          <div className="stack">
            {selfTarget.goals.length > 0 && (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("KPI Goal")}</th>
                      <th>{tl("Metric")}</th>
                      <th className="num">{tl("Weight")}</th>
                      <th className="num">{tl("Self score (1–5)")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {selfTarget.goals.map((g) => (
                      <tr key={g.id}>
                        <td><strong>{g.title}</strong></td>
                        <td className="small muted">{g.metric ?? "—"}</td>
                        <td className="num">{g.weightPercent}%</td>
                        <td className="num">
                          <input
                            type="number"
                            min={1}
                            max={5}
                            step="0.1"
                            style={{ width: 90 }}
                            value={selfScores[g.id] ?? ""}
                            onChange={(e) => setSelfScores({ ...selfScores, [g.id]: e.target.value })}
                          />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            <div className="form-grid">
              <Field label="Overall self rating (1–5)" hint="Leave blank to compute weighted average from KPI scores">
                <input type="number" min={1} max={5} step="0.05" value={selfRating} onChange={(e) => setSelfRating(e.target.value)} />
              </Field>
              <Field label="Self-assessment comments" wide>
                <textarea rows={3} maxLength={2000} value={selfComments} onChange={(e) => setSelfComments(e.target.value)} />
              </Field>
            </div>
          </div>
        )}
      </Modal>

      {/* Manager Review Modal */}
      <Modal
        title={mgrTarget ? tl("Manager review · {employeeName}", { employeeName: mgrTarget.employeeName }) : tl("Manager review")}
        open={mgrTarget !== null}
        onClose={() => setMgrTarget(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setMgrTarget(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={submitManagerReview}>{tl("Complete appraisal")}</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        {mgrTarget && (
          <div className="stack">
            {mgrTarget.selfComments && (
              <div className="card card-body">
                <div className="small muted">{tl("Employee self-assessment ({selfRating}/5)", { selfRating: mgrTarget.selfRating?.toFixed(2) ?? "—" })}</div>
                <div className="small" style={{ marginTop: 4 }}>{mgrTarget.selfComments}</div>
              </div>
            )}
            {mgrTarget.goals.length > 0 && (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("KPI Goal")}</th>
                      <th className="num">{tl("Weight")}</th>
                      <th className="num">{tl("Self")}</th>
                      <th className="num">{tl("Manager score (1–5)")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {mgrTarget.goals.map((g) => (
                      <tr key={g.id}>
                        <td>
                          <div><strong>{g.title}</strong></div>
                          {g.metric && <div className="small muted">{g.metric}</div>}
                        </td>
                        <td className="num">{g.weightPercent}%</td>
                        <td className="num">{g.selfScore !== null ? g.selfScore.toFixed(2) : "—"}</td>
                        <td className="num">
                          <input
                            type="number"
                            min={1}
                            max={5}
                            step="0.1"
                            style={{ width: 90 }}
                            value={mgrScores[g.id] ?? ""}
                            onChange={(e) => setMgrScores({ ...mgrScores, [g.id]: e.target.value })}
                          />
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            <div className="form-grid">
              <Field label="Manager rating (1–5)" hint="Auto-computed from KPI scores if blank">
                <input type="number" min={1} max={5} step="0.05" value={mgrRating} onChange={(e) => setMgrRating(e.target.value)} />
              </Field>
              <Field label="Final calibrated rating (1–5)" hint="Defaults to manager rating">
                <input type="number" min={1} max={5} step="0.05" value={finalRating} onChange={(e) => setFinalRating(e.target.value)} />
              </Field>
              <Field label="Manager feedback" wide>
                <textarea rows={3} maxLength={2000} value={mgrComments} onChange={(e) => setMgrComments(e.target.value)} />
              </Field>
              <Field label="Development plan" wide>
                <textarea rows={2} maxLength={2000} value={devPlan} onChange={(e) => setDevPlan(e.target.value)} />
              </Field>
            </div>
          </div>
        )}
      </Modal>

      {/* Review Detail Modal */}
      <Modal
        title={detailTarget ? `${detailTarget.employeeName} · ${detailTarget.cycleName}` : tl("Performance review")}
        open={detailTarget !== null}
        onClose={() => setDetailTarget(null)}
        size="lg"
        footer={<Button onClick={() => setDetailTarget(null)}>{tl("Close")}</Button>}
      >
        {detailTarget && (
          <div className="stack">
            <div className="grid grid-4">
              <div className="card stat">
                <div className="stat-label">{tl("Status")}</div>
                <div style={{ marginTop: 6 }}><Badge tone={reviewTone(detailTarget.status)}>{reviewLabel[detailTarget.status]}</Badge></div>
              </div>
              <div className="card stat">
                <div className="stat-label">{tl("Self Rating")}</div>
                <div className="stat-value">{detailTarget.selfRating !== null ? detailTarget.selfRating.toFixed(2) : "—"}</div>
              </div>
              <div className="card stat">
                <div className="stat-label">{tl("Manager Rating")}</div>
                <div className="stat-value">{detailTarget.managerRating !== null ? detailTarget.managerRating.toFixed(2) : "—"}</div>
              </div>
              <div className="card stat">
                <div className="stat-label">{tl("Final Rating")}</div>
                <div className="stat-value">{detailTarget.finalRating !== null ? detailTarget.finalRating.toFixed(2) : "—"}</div>
              </div>
            </div>

            {detailTarget.goals.length > 0 && (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("KPI Goal")}</th>
                      <th>{tl("Metric")}</th>
                      <th className="num">{tl("Weight")}</th>
                      <th className="num">{tl("Self")}</th>
                      <th className="num">{tl("Manager")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {detailTarget.goals.map((g) => (
                      <tr key={g.id}>
                        <td><strong>{g.title}</strong></td>
                        <td className="small muted">{g.metric ?? "—"}</td>
                        <td className="num">{g.weightPercent}%</td>
                        <td className="num">{g.selfScore !== null ? g.selfScore.toFixed(2) : "—"}</td>
                        <td className="num">{g.managerScore !== null ? g.managerScore.toFixed(2) : "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}

            {detailTarget.selfComments && (
              <div className="card card-body">
                <strong>{tl("Self-assessment")}</strong>
                {detailTarget.selfSubmittedAt && <span className="muted small"> · {dateTime(detailTarget.selfSubmittedAt)}</span>}
                <p className="small" style={{ marginBottom: 0 }}>{detailTarget.selfComments}</p>
              </div>
            )}
            {detailTarget.managerComments && (
              <div className="card card-body">
                <strong>{tl("Manager evaluation")}</strong>
                {detailTarget.completedAt && <span className="muted small"> · {dateTime(detailTarget.completedAt)}</span>}
                <p className="small" style={{ marginBottom: 0 }}>{detailTarget.managerComments}</p>
              </div>
            )}
            {detailTarget.developmentPlan && (
              <div className="card card-body">
                <strong>{tl("Development plan")}</strong>
                <p className="small" style={{ marginBottom: 0 }}>{detailTarget.developmentPlan}</p>
              </div>
            )}
          </div>
        )}
      </Modal>
    </div>
  );
}
