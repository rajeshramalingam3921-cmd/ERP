"use client";
import { useMemo, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, monthLabel, rupees, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { type EmploymentType, type LeaveApplication, type LeaveBalance, type Reimbursement } from "@/lib/hrTypes";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";
import { KIND_LABEL } from "@/components/hr";

type EssTab = "profile" | "payslips" | "leave" | "attendance" | "reimbursements" | "training" | "reviews";

type EssEmployeeDetails = {
  id: string;
  code: string;
  name: string;
  branchId: string;
  branchName: string;
  departmentId: string | null;
  departmentName: string | null;
  designationId: string | null;
  designationName: string | null;
  managerId: string | null;
  managerName: string | null;
  employmentType: EmploymentType;
  dateOfJoining: string;
  confirmationDate: string | null;
  workEmail: string | null;
  workPhone: string | null;
  status: "Active" | "Exited";
  exitDate: string | null;
};

type EssProfileView = {
  linked: boolean;
  userEmail: string;
  userFullName: string;
  employee: EssEmployeeDetails | null;
};

type EssPayslipLine = {
  kind: string;
  code: string;
  name: string;
  fullAmount: number;
  amount: number;
  basis: string | null;
};

type EssPayslipView = {
  id: string;
  payrollRunId: string;
  month: string;
  daysInMonth: number;
  payableDays: number;
  lopDays: number;
  gross: number;
  deductions: number;
  advanceRecovery: number;
  reimbursements: number;
  net: number;
  paid: boolean;
  paidOn: string | null;
  lines: EssPayslipLine[];
};

type EssLeaveTypeOption = {
  id: string;
  code: string;
  name: string;
  isPaid: boolean;
  allowHalfDay: boolean;
  allowNegativeBalance: boolean;
};

type EssLeaveOverview = {
  linked: boolean;
  balances: LeaveBalance[];
  applications: LeaveApplication[];
  leaveTypes: EssLeaveTypeOption[];
};

type AttendanceDayView = { date: string; status: string; notes: string | null };

type EssAttendanceView = {
  linked: boolean;
  month: string;
  entries: AttendanceDayView[];
  presentCount: number;
  absentCount: number;
  halfDayCount: number;
  onDutyCount: number;
};

type EssExpenseAccountOption = { id: string; code: string; name: string };

type EssReimbursementsView = {
  linked: boolean;
  claims: Reimbursement[];
  expenseAccounts: EssExpenseAccountOption[];
};

type TrainingRecordView = {
  id: string;
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  courseId: string;
  courseCode: string;
  courseName: string;
  completedOn: string;
  passed: boolean;
  expiresOn: string | null;
  trainer: string | null;
  certificateNo: string | null;
  notes: string | null;
  isVoided: boolean;
  voidReason: string | null;
  state: string;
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
  cycleStatus: "Draft" | "Active" | "Closed";
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  departmentName: string | null;
  designationName: string | null;
  reviewerEmployeeId: string | null;
  reviewerName: string | null;
  status: "GoalSetting" | "SelfReview" | "ManagerReview" | "Completed";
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

const trainingTone = (state: string): "good" | "warn" | "bad" | "neutral" => {
  switch (state) {
    case "Valid": return "good";
    case "Expiring": return "warn";
    case "Expired":
    case "Failed": return "bad";
    default: return "neutral";
  }
};

const attendanceTone = (status: string): "good" | "warn" | "bad" | "info" => {
  switch (status) {
    case "Present": return "good";
    case "OnDuty": return "info";
    case "HalfDay": return "warn";
    default: return "bad";
  }
};

export default function EssPage() {
  const tl = useT();
  const c = useCompany();
  const act = useAction();

  const [tab, setTab] = useState<EssTab>("profile");
  const [attMonth, setAttMonth] = useState(() => todayIso().slice(0, 7));

  // Payslip detail modal
  const [slipDetail, setSlipDetail] = useState<EssPayslipView | null>(null);

  // Apply leave modal
  const [applyingLeave, setApplyingLeave] = useState(false);
  const [leaveForm, setLeaveForm] = useState({
    leaveTypeId: "",
    fromDate: todayIso(),
    toDate: todayIso(),
    halfDayStart: false,
    halfDayEnd: false,
    reason: "",
  });

  // Submit reimbursement modal
  const [submittingClaim, setSubmittingClaim] = useState(false);
  const [claimForm, setClaimForm] = useState({
    claimDate: todayIso(),
    description: "",
    amount: "",
    expenseAccountId: "",
  });

  // Self-assessment modal
  const [selfTarget, setSelfTarget] = useState<PerformanceReviewView | null>(null);
  const [selfScores, setSelfScores] = useState<Record<string, string>>({});
  const [selfRating, setSelfRating] = useState("");
  const [selfComments, setSelfComments] = useState("");

  const profileApi = useApi<EssProfileView>(`${c.base}/ess/profile`);
  const linked = profileApi.data?.linked === true;
  const emp = profileApi.data?.employee ?? null;

  const payslipsApi = useApi<EssPayslipView[]>(linked ? `${c.base}/ess/payslips` : null, { written: true });
  const leaveApi = useApi<EssLeaveOverview>(linked ? `${c.base}/ess/leave` : null);
  const attApi = useApi<EssAttendanceView>(linked ? `${c.base}/ess/attendance${qs({ month: `${attMonth}-01` })}` : null);
  const reimbApi = useApi<EssReimbursementsView>(linked ? `${c.base}/ess/reimbursements` : null);
  const trainingApi = useApi<TrainingRecordView[]>(linked ? `${c.base}/ess/training` : null);
  const reviewsApi = useApi<PerformanceReviewView[]>(linked ? `${c.base}/ess/reviews` : null);

  const payslips = payslipsApi.data ?? [];
  const leaveData = leaveApi.data;
  const attData = attApi.data;
  const reimbData = reimbApi.data;
  const trainings = trainingApi.data ?? [];
  const reviews = reviewsApi.data ?? [];

  const totalLeaveAvailable = useMemo(
    () => (leaveData?.balances ?? []).reduce((sum, b) => sum + b.available, 0),
    [leaveData],
  );
  const pendingClaimsCount = useMemo(
    () => (reimbData?.claims ?? []).filter((x) => x.status === "Pending").length,
    [reimbData],
  );
  const openSelfReviewsCount = useMemo(
    () => reviews.filter((r) => r.cycleStatus !== "Closed" && (r.status === "GoalSetting" || r.status === "SelfReview")).length,
    [reviews],
  );

  const openLeaveModal = () => {
    setLeaveForm({
      leaveTypeId: leaveData?.leaveTypes[0]?.id ?? "",
      fromDate: todayIso(),
      toDate: todayIso(),
      halfDayStart: false,
      halfDayEnd: false,
      reason: "",
    });
    act.setError(null);
    setApplyingLeave(true);
  };

  const submitLeave = () => {
    if (!leaveForm.leaveTypeId || !leaveForm.fromDate || !leaveForm.toDate) {
      act.setError(tl("Select a leave type and date range."));
      return;
    }
    void act.run(async () => {
      await api(`${c.base}/ess/leave`, {
        method: "POST",
        body: {
          leaveTypeId: leaveForm.leaveTypeId,
          fromDate: leaveForm.fromDate,
          toDate: leaveForm.toDate,
          halfDayStart: leaveForm.halfDayStart,
          halfDayEnd: leaveForm.halfDayEnd,
          reason: leaveForm.reason.trim() || null,
        },
      });
      setApplyingLeave(false);
      await leaveApi.reload();
    }, tl("Leave request submitted for HR approval."));
  };

  const openClaimModal = () => {
    setClaimForm({
      claimDate: todayIso(),
      description: "",
      amount: "",
      expenseAccountId: reimbData?.expenseAccounts[0]?.id ?? "",
    });
    act.setError(null);
    setSubmittingClaim(true);
  };

  const submitClaim = () => {
    if (!claimForm.description.trim() || !claimForm.amount) {
      act.setError(tl("Enter a claim description and amount."));
      return;
    }
    void act.run(async () => {
      await api(`${c.base}/ess/reimbursements`, {
        method: "POST",
        body: {
          claimDate: claimForm.claimDate,
          description: claimForm.description.trim(),
          amount: Number(claimForm.amount),
          expenseAccountId: claimForm.expenseAccountId || null,
        },
      });
      setSubmittingClaim(false);
      await reimbApi.reload();
    }, tl("Reimbursement claim submitted for approval."));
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
      await api(`${c.base}/ess/reviews/${selfTarget.id}/self-assessment`, {
        method: "POST",
        body: {
          selfRating: selfRating.trim() ? Number(selfRating) : null,
          selfComments: selfComments.trim() || null,
          goalScores,
        },
      });
      setSelfTarget(null);
      await reviewsApi.reload();
    }, tl("Self-assessment submitted to your manager."));
  };

  const selectedLeaveType = leaveData?.leaveTypes.find((t) => t.id === leaveForm.leaveTypeId);

  return (
    <div className="stack">
      <PageHeader
        title="Employee Self-Service (ESS)"
        subtitle={
          emp
            ? `${emp.name} (${emp.code}) · ${[emp.designationName, emp.departmentName, emp.branchName].filter(Boolean).join(" · ")}`
            : tl("{name} · Personal workspace for payslips, leave, attendance, reimbursements, training, and appraisals.", { name: c.company.name })
        }
        actions={
          linked && emp?.status === "Active" && (
            <>
              <Button onClick={openClaimModal}>{tl("Submit claim")}</Button>
              <Button variant="primary" onClick={openLeaveModal}>{tl("Apply leave")}</Button>
            </>
          )
        }
      />

      <Alert>{profileApi.error ?? payslipsApi.error ?? leaveApi.error ?? attApi.error ?? reimbApi.error ?? trainingApi.error ?? reviewsApi.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      {profileApi.loading && !profileApi.data ? (
        <Loading />
      ) : profileApi.data && !linked ? (
        <div className="card card-body">
          <Alert kind="info">
            {tl("Your signed-in account ({userEmail}) is not yet linked to an employee profile in {name}. Ask your HR team to link your user account or set your work email on your employee master record.", { userEmail: profileApi.data.userEmail, name: c.company.name })}
          </Alert>
        </div>
      ) : emp && (
        <>
          <div className="grid grid-4">
            <div className="card stat">
              <div className="stat-label">{tl("Available Paid Leave")}</div>
              <div className="stat-value">{tl("{totalLeaveAvailable} days", { totalLeaveAvailable })}</div>
              <div className="stat-sub">{tl("{count} total request(s)", { count: leaveData?.applications.length ?? 0 })}</div>
            </div>
            <div className="card stat">
              <div className="stat-label">{tl("Latest Net Pay")}</div>
              <div className="stat-value">{payslips[0] ? rupees(payslips[0].net) : "—"}</div>
              <div className="stat-sub">{payslips[0] ? monthLabel(payslips[0].month) : tl("No approved payslips yet")}</div>
            </div>
            <div className="card stat">
              <div className="stat-label">{tl("Pending Claims")}</div>
              <div className="stat-value">{pendingClaimsCount}</div>
              <div className="stat-sub">{tl("{count} total claim(s)", { count: reimbData?.claims.length ?? 0 })}</div>
            </div>
            <div className="card stat">
              <div className="stat-label">{tl("Appraisals Action Needed")}</div>
              <div className="stat-value">{openSelfReviewsCount}</div>
              <div className="stat-sub">{tl("{count} total review(s)", { count: reviews.length })}</div>
            </div>
          </div>

          <Tabs
            value={tab}
            onChange={setTab}
            tabs={[
              { id: "profile", label: "My profile" },
              { id: "payslips", label: tl("Payslips ({length})", { length: payslips.length }) },
              { id: "leave", label: tl("Leave ({length})", { length: leaveData?.applications.length ?? 0 }) },
              { id: "attendance", label: "Attendance" },
              { id: "reimbursements", label: tl("Reimbursements ({length})", { length: reimbData?.claims.length ?? 0 }) },
              { id: "training", label: tl("Training ({length})", { length: trainings.length }) },
              { id: "reviews", label: tl("Appraisals ({length})", { length: reviews.length }) },
            ]}
          />

          {tab === "profile" && (
            <div className="card">
              <div className="card-head">
                <h2>{tl("Employment profile")}</h2>
                <StatusBadge status={emp.status} />
              </div>
              <div className="card-body">
                <div className="grid grid-2">
                  <div>
                    <div className="small muted">{tl("Employee Code")}</div>
                    <div className="mono"><strong>{emp.code}</strong></div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Full Name")}</div>
                    <div><strong>{emp.name}</strong></div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Branch")}</div>
                    <div>{emp.branchName}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Department")}</div>
                    <div>{emp.departmentName ?? "—"}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Designation")}</div>
                    <div>{emp.designationName ?? "—"}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Reporting Manager")}</div>
                    <div>{emp.managerName ?? "—"}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Employment Type")}</div>
                    <div>{tl(emp.employmentType)}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Date of Joining")}</div>
                    <div>{date(emp.dateOfJoining)}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Confirmation Date")}</div>
                    <div>{emp.confirmationDate ? date(emp.confirmationDate) : "—"}</div>
                  </div>
                  <div>
                    <div className="small muted">{tl("Work Contact")}</div>
                    <div>{[emp.workEmail, emp.workPhone].filter(Boolean).join(" · ") || "—"}</div>
                  </div>
                </div>
              </div>
            </div>
          )}

          {tab === "payslips" && (
            <div className="card">
              <div className="card-head">
                <h2>{tl("Approved payslips")}</h2>
                <span className="muted small">{tl("Only approved payroll runs are visible here.")}</span>
              </div>
              {payslipsApi.loading && !payslipsApi.data ? (
                <Loading />
              ) : payslips.length === 0 ? (
                <Empty title="No approved payslips available yet." />
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Month")}</th>
                        <th className="num">{tl("Payable / Days")}</th>
                        <th className="num">{tl("Gross")}</th>
                        <th className="num">{tl("Deductions")}</th>
                        <th className="num">{tl("Reimbursements")}</th>
                        <th className="num">{tl("Net Pay")}</th>
                        <th>{tl("Payment")}</th>
                        <th />
                      </tr>
                    </thead>
                    <tbody>
                      {payslips.map((p) => (
                        <tr key={p.id}>
                          <td><strong>{monthLabel(p.month)}</strong></td>
                          <td className="num">{p.payableDays} / {p.daysInMonth}</td>
                          <td className="num">{rupees(p.gross)}</td>
                          <td className="num">{rupees(p.deductions + p.advanceRecovery)}</td>
                          <td className="num">{rupees(p.reimbursements)}</td>
                          <td className="num"><strong>{rupees(p.net)}</strong></td>
                          <td>
                            {p.paid ? (
                              <Badge tone="good">{tl("Paid")}{p.paidOn ? ` ${date(p.paidOn)}` : ""}</Badge>
                            ) : (
                              <Badge tone="warn">{tl("Approved")}</Badge>
                            )}
                          </td>
                          <td>
                            <Button variant="ghost" onClick={() => setSlipDetail(p)}>{tl("Breakdown")}</Button>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}

          {tab === "leave" && (
            <div className="stack">
              <div className="card">
                <div className="card-head">
                  <h2>{tl("Leave balances")}</h2>
                  {emp.status === "Active" && (
                    <Button variant="primary" onClick={openLeaveModal}>{tl("Apply leave")}</Button>
                  )}
                </div>
                {leaveApi.loading && !leaveData ? (
                  <Loading />
                ) : (leaveData?.balances.length ?? 0) === 0 ? (
                  <Empty title="No paid leave balances configured." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("Leave Type")}</th>
                          <th className="num">{tl("Credited")}</th>
                          <th className="num">{tl("Taken")}</th>
                          <th className="num">{tl("Balance")}</th>
                          <th className="num">{tl("Pending")}</th>
                          <th className="num">{tl("Available")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {(leaveData?.balances ?? []).map((b) => (
                          <tr key={b.leaveTypeId}>
                            <td><strong className="mono">{b.code}</strong> · {b.name}</td>
                            <td className="num">{b.credited}</td>
                            <td className="num">{b.taken}</td>
                            <td className="num">{b.balance}</td>
                            <td className="num">{b.pending}</td>
                            <td className="num"><strong>{b.available}</strong></td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>

              <div className="card">
                <div className="card-head"><h2>{tl("My leave applications")}</h2></div>
                {(leaveData?.applications.length ?? 0) === 0 ? (
                  <Empty title="You have not submitted any leave applications yet." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("Type")}</th>
                          <th>{tl("Dates")}</th>
                          <th className="num">{tl("Days")}</th>
                          <th>{tl("Reason")}</th>
                          <th>{tl("Status")}</th>
                          <th>{tl("Decision Note")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {(leaveData?.applications ?? []).map((a) => (
                          <tr key={a.id}>
                            <td><strong className="mono">{a.leaveTypeCode}</strong></td>
                            <td className="small">{date(a.fromDate)} – {date(a.toDate)}</td>
                            <td className="num">{a.days}</td>
                            <td className="small">{a.reason ?? <span className="muted">—</span>}</td>
                            <td><StatusBadge status={a.status} /></td>
                            <td className="small muted">{a.decisionNote ?? "—"}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            </div>
          )}

          {tab === "attendance" && (
            <div className="stack">
              <div className="filters">
                <Field label="Month">
                  <input type="month" value={attMonth} onChange={(e) => setAttMonth(e.target.value)} />
                </Field>
              </div>
              {attData && (
                <div className="grid grid-4">
                  <div className="card stat"><div className="stat-label">{tl("Present")}</div><div className="stat-value">{attData.presentCount}</div></div>
                  <div className="card stat"><div className="stat-label">{tl("On Duty")}</div><div className="stat-value">{attData.onDutyCount}</div></div>
                  <div className="card stat"><div className="stat-label">{tl("Half Day")}</div><div className="stat-value">{attData.halfDayCount}</div></div>
                  <div className="card stat"><div className="stat-label">{tl("Absent")}</div><div className="stat-value">{attData.absentCount}</div></div>
                </div>
              )}
              <div className="card">
                <div className="card-head"><h2>{tl("Attendance marks ·")}{" "}{monthLabel(`${attMonth}-01`)}</h2></div>
                {attApi.loading && !attData ? (
                  <Loading />
                ) : (attData?.entries.length ?? 0) === 0 ? (
                  <Empty title="No attendance marks recorded for this month." />
                ) : (
                  <div className="table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{tl("Date")}</th>
                          <th>{tl("Status")}</th>
                          <th>{tl("Notes")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {(attData?.entries ?? []).map((e) => (
                          <tr key={e.date}>
                            <td>{date(e.date)}</td>
                            <td><Badge tone={attendanceTone(e.status)}>{tl(words(e.status))}</Badge></td>
                            <td className="small muted">{e.notes ?? "—"}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
              </div>
            </div>
          )}

          {tab === "reimbursements" && (
            <div className="card">
              <div className="card-head">
                <h2>{tl("My reimbursement claims")}</h2>
                {emp.status === "Active" && (
                  <Button variant="primary" onClick={openClaimModal}>{tl("Submit claim")}</Button>
                )}
              </div>
              {reimbApi.loading && !reimbData ? (
                <Loading />
              ) : (reimbData?.claims.length ?? 0) === 0 ? (
                <Empty title="No reimbursement claims submitted yet." />
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Claim Date")}</th>
                        <th>{tl("Description")}</th>
                        <th className="num">{tl("Amount")}</th>
                        <th>{tl("Status")}</th>
                        <th>{tl("Decision Note")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {(reimbData?.claims ?? []).map((cl) => (
                        <tr key={cl.id}>
                          <td>{date(cl.claimDate)}</td>
                          <td>{cl.description}</td>
                          <td className="num"><strong>{rupees(cl.amount)}</strong></td>
                          <td><StatusBadge status={cl.status} /></td>
                          <td className="small muted">{cl.decisionNote ?? "—"}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}

          {tab === "training" && (
            <div className="card">
              <div className="card-head"><h2>{tl("My training & certifications")}</h2></div>
              {trainingApi.loading && !trainingApi.data ? (
                <Loading />
              ) : trainings.length === 0 ? (
                <Empty title="No training records found." />
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Course")}</th>
                        <th>{tl("Completed On")}</th>
                        <th>{tl("Expires On")}</th>
                        <th>{tl("Trainer")}</th>
                        <th>{tl("Certificate")}</th>
                        <th>{tl("Status")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {trainings.map((t) => (
                        <tr key={t.id}>
                          <td><strong className="mono">{t.courseCode}</strong> · {t.courseName}</td>
                          <td>{date(t.completedOn)}</td>
                          <td>{t.expiresOn ? date(t.expiresOn) : <span className="muted">{tl("No expiry")}</span>}</td>
                          <td className="small">{t.trainer ?? <span className="muted">—</span>}</td>
                          <td className="mono small">{t.certificateNo ?? <span className="muted">—</span>}</td>
                          <td><Badge tone={trainingTone(t.state)}>{t.state}</Badge></td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}

          {tab === "reviews" && (
            <div className="card">
              <div className="card-head"><h2>{tl("My performance appraisals")}</h2></div>
              {reviewsApi.loading && !reviewsApi.data ? (
                <Loading />
              ) : reviews.length === 0 ? (
                <Empty title="No performance appraisals assigned to you yet." />
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Cycle")}</th>
                        <th>{tl("Reviewer")}</th>
                        <th className="num">{tl("KPI Goals")}</th>
                        <th>{tl("Status")}</th>
                        <th className="num">{tl("Self Rating")}</th>
                        <th className="num">{tl("Final Rating")}</th>
                        <th>{tl("Actions")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {reviews.map((rev) => (
                        <tr key={rev.id}>
                          <td>
                            <div className="mono small">{rev.cycleCode}</div>
                            <div><strong>{rev.cycleName}</strong></div>
                          </td>
                          <td className="small">{rev.reviewerName ?? <span className="muted">—</span>}</td>
                          <td className="num">{rev.goals.length}</td>
                          <td>
                            <Badge tone={rev.status === "Completed" ? "good" : rev.status === "ManagerReview" ? "info" : "warn"}>
                              {tl(words(rev.status))}
                            </Badge>
                          </td>
                          <td className="num">{rev.selfRating !== null ? `${rev.selfRating.toFixed(2)} / 5` : "—"}</td>
                          <td className="num">{rev.finalRating !== null ? <strong>{rev.finalRating.toFixed(2)} / 5</strong> : "—"}</td>
                          <td>
                            {rev.cycleStatus !== "Closed" && (rev.status === "GoalSetting" || rev.status === "SelfReview") ? (
                              <Button variant="primary" onClick={() => openSelfModal(rev)}>
                                {tl("Submit self-assessment")}
                              </Button>
                            ) : (
                              <span className="muted small">
                                {rev.completedAt ? tl("Completed {completedAt}", { completedAt: dateTime(rev.completedAt) }) : tl("Submitted")}
                              </span>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          )}
        </>
      )}

      {/* Payslip Breakdown Modal */}
      <Modal
        title={slipDetail ? tl("Payslip · {month}", { month: monthLabel(slipDetail.month) }) : tl("Payslip")}
        open={slipDetail !== null}
        onClose={() => setSlipDetail(null)}
        size="lg"
        footer={<Button onClick={() => setSlipDetail(null)}>{tl("Close")}</Button>}
      >
        {slipDetail && (
          <div className="stack">
            <div className="grid grid-4">
              <div className="card stat"><div className="stat-label">{tl("Payable Days")}</div><div className="stat-value">{slipDetail.payableDays} / {slipDetail.daysInMonth}</div></div>
              <div className="card stat"><div className="stat-label">{tl("Gross")}</div><div className="stat-value">{rupees(slipDetail.gross)}</div></div>
              <div className="card stat"><div className="stat-label">{tl("Deductions")}</div><div className="stat-value">{rupees(slipDetail.deductions + slipDetail.advanceRecovery)}</div></div>
              <div className="card stat"><div className="stat-label">{tl("Net Pay")}</div><div className="stat-value">{rupees(slipDetail.net)}</div></div>
            </div>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>{tl("Kind")}</th>
                    <th>{tl("Component")}</th>
                    <th className="num">{tl("Full Amount")}</th>
                    <th className="num">{tl("Amount")}</th>
                    <th>{tl("Basis")}</th>
                  </tr>
                </thead>
                <tbody>
                  {slipDetail.lines.map((l, idx) => (
                    <tr key={`${l.code}-${idx}`}>
                      <td className="small">{tl(KIND_LABEL[l.kind] ?? l.kind)}</td>
                      <td><strong className="mono">{l.code}</strong> · {l.name}</td>
                      <td className="num">{rupees(l.fullAmount)}</td>
                      <td className="num"><strong>{rupees(l.amount)}</strong></td>
                      <td className="small muted">{l.basis ?? "—"}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </Modal>

      {/* Apply Leave Modal */}
      <Modal
        title="Apply for leave"
        open={applyingLeave}
        onClose={() => setApplyingLeave(false)}
        footer={
          <>
            <Button onClick={() => setApplyingLeave(false)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={submitLeave}>{tl("Submit request")}</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Leave type" required wide>
            <select value={leaveForm.leaveTypeId} onChange={(e) => setLeaveForm({ ...leaveForm, leaveTypeId: e.target.value })}>
              <option value="">{tl("Select leave type…")}</option>
              {(leaveData?.leaveTypes ?? []).map((t) => (
                <option key={t.id} value={t.id}>{t.code} · {t.name}{t.isPaid ? "" : tl(" (Unpaid)")}</option>
              ))}
            </select>
          </Field>
          <Field label="From date" required>
            <input type="date" value={leaveForm.fromDate} onChange={(e) => setLeaveForm({ ...leaveForm, fromDate: e.target.value })} />
          </Field>
          <Field label="To date" required>
            <input type="date" value={leaveForm.toDate} onChange={(e) => setLeaveForm({ ...leaveForm, toDate: e.target.value })} />
          </Field>
          {selectedLeaveType?.allowHalfDay && (
            <>
              <label className="check">
                <input
                  type="checkbox"
                  checked={leaveForm.halfDayStart}
                  onChange={(e) => setLeaveForm({ ...leaveForm, halfDayStart: e.target.checked })}
                />
                <span>{tl("Half day on start date")}</span>
              </label>
              <label className="check">
                <input
                  type="checkbox"
                  checked={leaveForm.halfDayEnd}
                  onChange={(e) => setLeaveForm({ ...leaveForm, halfDayEnd: e.target.checked })}
                />
                <span>{tl("Half day on end date")}</span>
              </label>
            </>
          )}
          <Field label="Reason" wide>
            <textarea rows={3} maxLength={500} value={leaveForm.reason} onChange={(e) => setLeaveForm({ ...leaveForm, reason: e.target.value })} />
          </Field>
        </div>
      </Modal>

      {/* Submit Reimbursement Claim Modal */}
      <Modal
        title="Submit expense reimbursement"
        open={submittingClaim}
        onClose={() => setSubmittingClaim(false)}
        footer={
          <>
            <Button onClick={() => setSubmittingClaim(false)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={submitClaim}>{tl("Submit claim")}</Button>
          </>
        }
      >
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Claim date" required>
            <input type="date" value={claimForm.claimDate} onChange={(e) => setClaimForm({ ...claimForm, claimDate: e.target.value })} />
          </Field>
          <Field label="Amount (₹)" required>
            <input type="number" min={0.01} step="0.01" value={claimForm.amount} onChange={(e) => setClaimForm({ ...claimForm, amount: e.target.value })} />
          </Field>
          <Field label="Expense ledger" wide>
            <select value={claimForm.expenseAccountId} onChange={(e) => setClaimForm({ ...claimForm, expenseAccountId: e.target.value })}>
              <option value="">{tl("Default expense account")}</option>
              {(reimbData?.expenseAccounts ?? []).map((a) => (
                <option key={a.id} value={a.id}>{a.code} · {a.name}</option>
              ))}
            </select>
          </Field>
          <Field label="Description" required wide>
            <textarea rows={3} maxLength={300} placeholder={tl("e.g. Client travel taxi receipt")} value={claimForm.description} onChange={(e) => setClaimForm({ ...claimForm, description: e.target.value })} />
          </Field>
        </div>
      </Modal>

      {/* ESS Self-Assessment Modal */}
      <Modal
        title={selfTarget ? tl("Self-assessment · {cycleName}", { cycleName: selfTarget.cycleName }) : tl("Self-assessment")}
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
                      <th className="num">{tl("Your score (1–5)")}</th>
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
              <Field label="Overall self rating (1–5)" hint="Leave blank to compute from KPI scores">
                <input type="number" min={1} max={5} step="0.05" value={selfRating} onChange={(e) => setSelfRating(e.target.value)} />
              </Field>
              <Field label="Key achievements & comments" wide>
                <textarea rows={3} maxLength={2000} value={selfComments} onChange={(e) => setSelfComments(e.target.value)} />
              </Field>
            </div>
          </div>
        )}
      </Modal>
    </div>
  );
}
