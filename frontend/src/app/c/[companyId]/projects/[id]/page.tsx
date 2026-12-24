"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ProjectView } from "@/lib/phase12Types";
import type { Paged } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { useT, rich } from "@/lib/i18n";

type ProjectTaskStatus = "Todo" | "InProgress" | "Blocked" | "Completed" | "Cancelled";
type ProjectPriority = "Low" | "Medium" | "High" | "Critical";
type ProjectRiskKind = "Risk" | "Issue";
type ProjectRiskStatus = "Open" | "Mitigating" | "Escalated" | "Closed";

type ProjectTaskView = {
  id: string;
  projectId: string;
  wbsElementId: string | null;
  wbsCode: string | null;
  wbsName: string | null;
  code: string;
  title: string;
  description: string | null;
  assigneeEmployeeId: string | null;
  assigneeEmployeeCode: string | null;
  assigneeEmployeeName: string | null;
  dependsOnTaskId: string | null;
  dependsOnTaskCode: string | null;
  startDate: string | null;
  dueDate: string | null;
  plannedHours: number;
  actualHours: number;
  percentComplete: number;
  priority: ProjectPriority;
  status: ProjectTaskStatus;
  isOverdue: boolean;
  createdAt: string;
};

type ProjectRiskView = {
  id: string;
  projectId: string;
  kind: ProjectRiskKind;
  title: string;
  description: string | null;
  severity: ProjectPriority;
  likelihood: number;
  riskScore: number;
  mitigationPlan: string | null;
  ownerEmployeeId: string | null;
  ownerEmployeeCode: string | null;
  ownerEmployeeName: string | null;
  dueDate: string | null;
  status: ProjectRiskStatus;
  createdAt: string;
};

type ProjectWbsSummaryRow = {
  id: string;
  parentId: string | null;
  code: string;
  name: string;
  isActive: boolean;
  budgetHours: number;
  budgetCost: number;
  taskPlannedHours: number;
  taskActualHours: number;
  timesheetApprovedHours: number;
  tasksTotal: number;
  tasksCompleted: number;
};

type ProjectResourceRow = {
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  assignedTasksCount: number;
  plannedTaskHours: number;
  actualTaskHours: number;
  approvedTimesheetHours: number;
  pendingTimesheetHours: number;
};

type ProjectSummary = {
  project: ProjectView;
  financials: {
    contractValue: number;
    budgetCost: number;
    actualRevenue: number;
    actualCost: number;
    grossMargin: number;
    marginPercent: number | null;
    budgetVariance: number;
    budgetUtilizationPercent: number | null;
    approvedTimesheetHours: number;
    pendingTimesheetHours: number;
    timesheetLabourCost: number | null;
    totalMilestoneBilling: number;
    completedMilestoneBilling: number;
  };
  taskStats: {
    total: number;
    todo: number;
    inProgress: number;
    blocked: number;
    completed: number;
    cancelled: number;
    plannedHours: number;
    actualHours: number;
    overallProgressPercent: number;
  };
  riskStats: {
    total: number;
    risksCount: number;
    issuesCount: number;
    openCount: number;
    mitigatingCount: number;
    escalatedCount: number;
    closedCount: number;
    highOrCriticalOpenCount: number;
  };
  wbsElements: ProjectWbsSummaryRow[];
  tasks: ProjectTaskView[];
  risks: ProjectRiskView[];
  resources: ProjectResourceRow[];
};

type EmployeeRef = { id: string; code: string; name: string };
type TabId = "overview" | "tasks" | "risks" | "milestones";

type TaskForm = {
  id: string | null;
  code: string;
  title: string;
  wbsElementId: string;
  assigneeEmployeeId: string;
  dependsOnTaskId: string;
  startDate: string;
  dueDate: string;
  plannedHours: string;
  actualHours: string;
  percentComplete: string;
  priority: ProjectPriority;
  status: ProjectTaskStatus;
  description: string;
};

type RiskForm = {
  id: string | null;
  kind: ProjectRiskKind;
  title: string;
  severity: ProjectPriority;
  likelihood: string;
  mitigationPlan: string;
  ownerEmployeeId: string;
  dueDate: string;
  status: ProjectRiskStatus;
  description: string;
};

const TASK_STATUSES: ProjectTaskStatus[] = ["Todo", "InProgress", "Blocked", "Completed", "Cancelled"];
const PRIORITIES: ProjectPriority[] = ["Low", "Medium", "High", "Critical"];
const RISK_STATUSES: ProjectRiskStatus[] = ["Open", "Mitigating", "Escalated", "Closed"];

const TASK_TONE: Record<ProjectTaskStatus, "neutral" | "info" | "warn" | "good" | "bad"> = {
  Todo: "neutral",
  InProgress: "info",
  Blocked: "bad",
  Completed: "good",
  Cancelled: "neutral",
};

const PRIORITY_TONE: Record<ProjectPriority, "neutral" | "info" | "warn" | "bad"> = {
  Low: "neutral",
  Medium: "info",
  High: "warn",
  Critical: "bad",
};

const RISK_TONE: Record<ProjectRiskStatus, "neutral" | "info" | "warn" | "good" | "bad"> = {
  Open: "warn",
  Mitigating: "info",
  Escalated: "bad",
  Closed: "good",
};

const blankTask = (): TaskForm => ({
  id: null,
  code: "",
  title: "",
  wbsElementId: "",
  assigneeEmployeeId: "",
  dependsOnTaskId: "",
  startDate: todayIso(),
  dueDate: "",
  plannedHours: "0",
  actualHours: "0",
  percentComplete: "0",
  priority: "Medium",
  status: "Todo",
  description: "",
});

const blankRisk = (): RiskForm => ({
  id: null,
  kind: "Risk",
  title: "",
  severity: "Medium",
  likelihood: "3",
  mitigationPlan: "",
  ownerEmployeeId: "",
  dueDate: "",
  status: "Open",
  description: "",
});

export default function ProjectDetailPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const [tab, setTab] = useState<TabId>("overview");
  const [taskStatusFilter, setTaskStatusFilter] = useState<string>("");
  const [riskKindFilter, setRiskKindFilter] = useState<string>("");

  const canWriteTasks = c.has("company.manage") || c.has("accounts.manage") || c.has("hr.manage");
  const canManageProject = c.has("company.manage");

  const { data, loading, error, reload } = useApi<ProjectSummary>(`${c.base}/projects/${id}/summary`);
  const { data: employeesPage } = useApi<Paged<EmployeeRef>>(c.has("hr.view") ? `${c.base}/employees?pageSize=200` : null);
  const employees = employeesPage?.items ?? [];
  const act = useAction();

  const [taskForm, setTaskForm] = useState<TaskForm | null>(null);
  const [riskForm, setRiskForm] = useState<RiskForm | null>(null);
  const [msOpen, setMsOpen] = useState(false);
  const [msTitle, setMsTitle] = useState("");
  const [msDue, setMsDue] = useState(todayIso());
  const [msAmount, setMsAmount] = useState("0");

  const openEditTask = (t: ProjectTaskView) => {
    setTaskForm({
      id: t.id,
      code: t.code,
      title: t.title,
      wbsElementId: t.wbsElementId ?? "",
      assigneeEmployeeId: t.assigneeEmployeeId ?? "",
      dependsOnTaskId: t.dependsOnTaskId ?? "",
      startDate: t.startDate ?? "",
      dueDate: t.dueDate ?? "",
      plannedHours: String(t.plannedHours),
      actualHours: String(t.actualHours),
      percentComplete: String(t.percentComplete),
      priority: t.priority,
      status: t.status,
      description: t.description ?? "",
    });
  };

  const openEditRisk = (r: ProjectRiskView) => {
    setRiskForm({
      id: r.id,
      kind: r.kind,
      title: r.title,
      severity: r.severity,
      likelihood: String(r.likelihood),
      mitigationPlan: r.mitigationPlan ?? "",
      ownerEmployeeId: r.ownerEmployeeId ?? "",
      dueDate: r.dueDate ?? "",
      status: r.status,
      description: r.description ?? "",
    });
  };

  const saveTask = async () => {
    if (!taskForm) return;
    if (!taskForm.title.trim()) {
      act.setError(tl("Task title is required."));
      return;
    }
    const body = {
      code: taskForm.code.trim() || null,
      title: taskForm.title.trim(),
      wbsElementId: taskForm.wbsElementId || null,
      assigneeEmployeeId: taskForm.assigneeEmployeeId || null,
      dependsOnTaskId: taskForm.dependsOnTaskId || null,
      startDate: taskForm.startDate || null,
      dueDate: taskForm.dueDate || null,
      plannedHours: Number(taskForm.plannedHours) || 0,
      actualHours: Number(taskForm.actualHours) || 0,
      percentComplete: Math.min(100, Math.max(0, Number(taskForm.percentComplete) || 0)),
      priority: taskForm.priority,
      status: taskForm.status,
      description: taskForm.description.trim() || null,
    };
    const path = taskForm.id ? `${c.base}/projects/${id}/tasks/${taskForm.id}` : `${c.base}/projects/${id}/tasks`;
    const res = await act.run(
      () => api<ProjectTaskView>(path, { method: taskForm.id ? "PUT" : "POST", body }),
      taskForm.id ? tl("Task updated.") : tl("Task created.")
    );
    if (res) {
      setTaskForm(null);
      await reload();
    }
  };

  const quickCompleteTask = async (t: ProjectTaskView) => {
    const res = await act.run(
      () => api<ProjectTaskView>(`${c.base}/projects/${id}/tasks/${t.id}`, {
        method: "PUT",
        body: {
          code: t.code,
          title: t.title,
          wbsElementId: t.wbsElementId,
          assigneeEmployeeId: t.assigneeEmployeeId,
          dependsOnTaskId: t.dependsOnTaskId,
          startDate: t.startDate,
          dueDate: t.dueDate,
          plannedHours: t.plannedHours,
          actualHours: t.actualHours,
          percentComplete: 100,
          priority: t.priority,
          status: "Completed",
          description: t.description,
        },
      }),
      tl("Completed task {code}.", { code: t.code })
    );
    if (res) await reload();
  };

  const deleteTask = async (t: ProjectTaskView) => {
    await act.run(async () => {
      await api(`${c.base}/projects/${id}/tasks/${t.id}`, { method: "DELETE" });
      await reload();
    }, tl("Deleted task {code}.", { code: t.code }));
  };

  const saveRisk = async () => {
    if (!riskForm) return;
    if (!riskForm.title.trim()) {
      act.setError(tl("Risk/Issue title is required."));
      return;
    }
    const body = {
      kind: riskForm.kind,
      title: riskForm.title.trim(),
      severity: riskForm.severity,
      likelihood: Math.min(5, Math.max(1, Number(riskForm.likelihood) || 3)),
      mitigationPlan: riskForm.mitigationPlan.trim() || null,
      ownerEmployeeId: riskForm.ownerEmployeeId || null,
      dueDate: riskForm.dueDate || null,
      status: riskForm.status,
      description: riskForm.description.trim() || null,
    };
    const path = riskForm.id ? `${c.base}/projects/${id}/risks/${riskForm.id}` : `${c.base}/projects/${id}/risks`;
    const res = await act.run(
      () => api<ProjectRiskView>(path, { method: riskForm.id ? "PUT" : "POST", body }),
      riskForm.id ? tl("Register item updated.") : tl("Register item logged.")
    );
    if (res) {
      setRiskForm(null);
      await reload();
    }
  };

  const deleteRisk = async (r: ProjectRiskView) => {
    await act.run(async () => {
      await api(`${c.base}/projects/${id}/risks/${r.id}`, { method: "DELETE" });
      await reload();
    }, tl("Removed risk/issue item."));
  };

  const addMilestone = async () => {
    if (!msTitle.trim()) return;
    const res = await act.run(
      () => api(`${c.base}/projects/${id}/milestones`, {
        method: "POST",
        body: { title: msTitle.trim(), dueDate: msDue, billingAmount: Number(msAmount) || 0, isCompleted: false },
      }),
      tl("Milestone added.")
    );
    if (res) {
      setMsOpen(false);
      setMsTitle("");
      setMsAmount("0");
      await reload();
    }
  };

  const toggleMilestone = async (milestoneId: string, isCompleted: boolean) => {
    await act.run(async () => {
      await api(`${c.base}/projects/${id}/milestones/${milestoneId}/toggle`, {
        method: "POST",
        body: { isCompleted },
      });
      await reload();
    });
  };

  if (loading && !data) return <Loading label="Loading project workspace…" />;
  if (error || !data) return <Alert>{error ?? tl("Project not found.")}</Alert>;

  const { project, financials, taskStats, riskStats, wbsElements, tasks, risks, resources } = data;
  const visibleTasks = taskStatusFilter ? tasks.filter((t) => t.status === taskStatusFilter) : tasks;
  const visibleRisks = riskKindFilter ? risks.filter((r) => r.kind === riskKindFilter) : risks;
  const activeRisksCount = riskStats.openCount + riskStats.mitigatingCount + riskStats.escalatedCount;

  return (
    <div className="stack">
      <PageHeader
        title={`${project.code} · ${project.name}`}
        subtitle={
          <span className="row wrap gap-sm">
            <StatusBadge status={project.status} />
            {project.customerName && (
              <>
                ·{" "}{tl("Customer:")}{" "}
                {project.customerId ? (
                  <Link href={`${c.path}/customers/${project.customerId}`}>{project.customerName}</Link>
                ) : (
                  project.customerName
                )}
              </>
            )}
            {project.costCentreCode && <>{" "}· {rich(tl("Cost Centre: {costCentreCode}"), { costCentreCode: <span className="mono">{project.costCentreCode}</span> })}</>}
            {" "}· {tl("Start {startDate}", { startDate: date(project.startDate) })}
            {project.targetEndDate && <>{" "}– {tl("Target {targetEndDate}", { targetEndDate: date(project.targetEndDate) })}</>}
          </span>
        }
        actions={
          <>
            <Link className="btn btn-ghost" href={`${c.path}/projects`}>{tl("All Projects")}</Link>
            <Link className="btn btn-ghost" href={`${c.path}/projects/${id}/wbs`}>{tl("WBS Budget")}</Link>
            {canWriteTasks && (
              <>
                <Button variant="secondary" onClick={() => setRiskForm(blankRisk())}>{tl("+ Risk / Issue")}</Button>
                <Button variant="primary" onClick={() => setTaskForm(blankTask())}>{tl("+ Task")}</Button>
              </>
            )}
          </>
        }
      />

      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert kind="success">{act.notice}</Alert>}

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">{tl("Task Progress")}</div>
          <div className="stat-value">{taskStats.overallProgressPercent}%</div>
          <div className="stat-sub">
            {tl("{completed}/{total} completed", { completed: taskStats.completed, total: taskStats.total })}{" "}· {tl("{blocked} blocked", { blocked: taskStats.blocked })}
          </div>
        </div>
        <div className="stat card">
          <div className="stat-label">{tl("Actual Cost vs Budget")}</div>
          <div className="stat-value">₹{money(financials.actualCost)}</div>
          <div className="stat-sub">
            {tl("Budget ₹{budgetCost}", { budgetCost: money(financials.budgetCost) })}{" "}· {rich(tl("Var {budgetVariance}"), { budgetVariance: <span className={financials.budgetVariance >= 0 ? "pos" : "neg"}>₹{money(financials.budgetVariance)}</span> })}
          </div>
        </div>
        <div className="stat card">
          <div className="stat-label">{tl("Revenue & Gross Margin")}</div>
          <div className="stat-value">₹{money(financials.actualRevenue)}</div>
          <div className="stat-sub">
            {rich(tl("Margin: {grossMargin}"), { grossMargin: <strong className={financials.grossMargin >= 0 ? "pos" : "neg"}>₹{money(financials.grossMargin)}</strong> })}
            {financials.marginPercent !== null && ` (${financials.marginPercent.toFixed(1)}%)`}
          </div>
        </div>
        <div className="stat card">
          <div className="stat-label">{tl("Risks & Timesheet Hours")}</div>
          <div className="stat-value">{tl("{activeRisksCount} Active", { activeRisksCount })}</div>
          <div className="stat-sub">
            {tl("{escalatedCount} escalated", { escalatedCount: riskStats.escalatedCount })}{" "}· {tl("{approvedTimesheetHours}h approved ({pendingTimesheetHours}h pending)", { approvedTimesheetHours: financials.approvedTimesheetHours, pendingTimesheetHours: financials.pendingTimesheetHours })}
          </div>
        </div>
      </div>

      <Tabs<TabId>
        tabs={[
          { id: "overview", label: "Overview & Profitability" },
          { id: "tasks", label: tl("WBS & Tasks ({length})", { length: tasks.length }) },
          { id: "risks", label: tl("Risks & Issues ({length})", { length: risks.length }) },
          { id: "milestones", label: tl("Milestones ({length})", { length: project.milestones.length }) },
        ]}
        value={tab}
        onChange={setTab}
      />

      {tab === "overview" && (
        <div className="stack">
          <div className="grid grid-2">
            <div className="card">
              <div className="card-head"><h2>{tl("Financial & Budget Profitability")}</h2></div>
              <div className="card-body">
                <table>
                  <tbody>
                    <tr><td className="muted">{tl("Contract Value")}</td><td className="num">₹{money(financials.contractValue)}</td></tr>
                    <tr><td className="muted">{tl("Budget Cost")}</td><td className="num">₹{money(financials.budgetCost)}</td></tr>
                    <tr><td className="muted">{tl("Actual GL Revenue (Cost Centre)")}</td><td className="num">₹{money(financials.actualRevenue)}</td></tr>
                    <tr><td className="muted">{tl("Actual GL Cost (Cost Centre)")}</td><td className="num">₹{money(financials.actualCost)}</td></tr>
                    <tr>
                      <td><strong>{tl("Gross Margin")}</strong></td>
                      <td className={`num ${financials.grossMargin >= 0 ? "pos" : "neg"}`}>
                        <strong>₹{money(financials.grossMargin)}</strong>
                        {financials.marginPercent !== null && ` (${financials.marginPercent.toFixed(1)}%)`}
                      </td>
                    </tr>
                    <tr>
                      <td className="muted">{tl("Budget Variance")}</td>
                      <td className={`num ${financials.budgetVariance >= 0 ? "pos" : "neg"}`}>
                        ₹{money(financials.budgetVariance)}
                        {financials.budgetUtilizationPercent !== null && tl(" ({value}% used)", { value: financials.budgetUtilizationPercent.toFixed(1) })}
                      </td>
                    </tr>
                    <tr><td className="muted">{tl("Timesheet Hours (Approved / Pending)")}</td><td className="num">{financials.approvedTimesheetHours}h / {financials.pendingTimesheetHours}h</td></tr>
                    {financials.timesheetLabourCost !== null && (
                      <tr><td className="muted">{tl("Costed Timesheet Labour (Ref.)")}</td><td className="num">₹{money(financials.timesheetLabourCost)}</td></tr>
                    )}
                    <tr><td className="muted">{tl("Milestones Billed / Total")}</td><td className="num">₹{money(financials.completedMilestoneBilling)} / ₹{money(financials.totalMilestoneBilling)}</td></tr>
                  </tbody>
                </table>
              </div>
            </div>

            <div className="card">
              <div className="card-head"><h2>{tl("Resource Allocation")}</h2></div>
              {resources.length === 0 ? (
                <Empty title="No employees assigned to tasks or timesheets yet." />
              ) : (
                <div className="table-wrap">
                  <table>
                    <thead>
                      <tr>
                        <th>{tl("Employee")}</th>
                        <th className="num">{tl("Tasks")}</th>
                        <th className="num">{tl("Planned h")}</th>
                        <th className="num">{tl("Task Act. h")}</th>
                        <th className="num">{tl("Timesheet h")}</th>
                      </tr>
                    </thead>
                    <tbody>
                      {resources.map((res) => (
                        <tr key={res.employeeId}>
                          <td><span className="mono small">{res.employeeCode}</span> {res.employeeName}</td>
                          <td className="num">{res.assignedTasksCount}</td>
                          <td className="num">{res.plannedTaskHours}</td>
                          <td className="num">{res.actualTaskHours}</td>
                          <td className="num">
                            {res.approvedTimesheetHours}
                            {res.pendingTimesheetHours > 0 && <span className="muted small"> (+{res.pendingTimesheetHours})</span>}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          </div>

          <div className="card">
            <div className="card-head">
              <h2>{tl("WBS Elements Rollup")}</h2>
              <Link className="btn btn-ghost" href={`${c.path}/projects/${id}/wbs`}>{tl("Manage WBS")}</Link>
            </div>
            {wbsElements.length === 0 ? (
              <Empty title="No WBS elements defined for this project." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Code")}</th>
                      <th>{tl("WBS Element")}</th>
                      <th className="num">{tl("Budget h")}</th>
                      <th className="num">{tl("Task Planned h")}</th>
                      <th className="num">{tl("Task Actual h")}</th>
                      <th className="num">{tl("Timesheet h")}</th>
                      <th className="num">{tl("Budget Cost (₹)")}</th>
                      <th className="num">{tl("Tasks Done")}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {wbsElements.map((w) => (
                      <tr key={w.id}>
                        <td className="mono">{w.code}</td>
                        <td>{w.name} {!w.isActive && <Badge>{tl("Inactive")}</Badge>}</td>
                        <td className="num">{w.budgetHours}</td>
                        <td className="num">{w.taskPlannedHours}</td>
                        <td className="num">{w.taskActualHours}</td>
                        <td className="num">{w.timesheetApprovedHours}</td>
                        <td className="num">{money(w.budgetCost)}</td>
                        <td className="num">{w.tasksCompleted} / {w.tasksTotal}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === "tasks" && (
        <div className="stack">
          <div className="row wrap gap-sm">
            <Button variant={taskStatusFilter === "" ? "primary" : "secondary"} onClick={() => setTaskStatusFilter("")}>
              {tl("All ({count})", { count: tasks.length })}
            </Button>
            {TASK_STATUSES.map((st) => (
              <Button key={st} variant={taskStatusFilter === st ? "primary" : "secondary"} onClick={() => setTaskStatusFilter(st)}>
                {tl(words(st))} ({tasks.filter((t) => t.status === st).length})
              </Button>
            ))}
          </div>

          <div className="card">
            {visibleTasks.length === 0 ? (
              <Empty title="No project tasks match this filter." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Code")}</th>
                      <th>{tl("Task & WBS")}</th>
                      <th>{tl("Assignee")}</th>
                      <th>{tl("Schedule")}</th>
                      <th className="num">{tl("Hours (Act / Plan)")}</th>
                      <th className="num">{tl("Progress")}</th>
                      <th>{tl("Priority")}</th>
                      <th>{tl("Status")}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {visibleTasks.map((t) => (
                      <tr key={t.id}>
                        <td className="mono">
                          {t.code}
                          {t.dependsOnTaskCode && <div className="small muted">{tl("After {dependsOnTaskCode}", { dependsOnTaskCode: t.dependsOnTaskCode })}</div>}
                        </td>
                        <td>
                          <strong>{t.title}</strong>
                          {t.wbsCode && <div className="small muted">{tl("WBS {wbsCode}", { wbsCode: t.wbsCode })}{" "}· {t.wbsName}</div>}
                        </td>
                        <td className="small">{t.assigneeEmployeeName ?? <span className="muted">{tl("Unassigned")}</span>}</td>
                        <td className="small">
                          {t.startDate ? date(t.startDate) : "—"} → {t.dueDate ? date(t.dueDate) : "—"}
                          {t.isOverdue && <> <Badge tone="bad">{tl("Overdue")}</Badge></>}
                        </td>
                        <td className="num">{t.actualHours} / {t.plannedHours}h</td>
                        <td className="num" style={{ minWidth: 96 }}>
                          <strong>{t.percentComplete}%</strong>
                          <div style={{ height: 5, background: "var(--surface-2)", borderRadius: 999, marginTop: 3, overflow: "hidden" }}>
                            <div style={{ height: "100%", width: `${t.percentComplete}%`, background: t.status === "Completed" ? "var(--good)" : "var(--accent)" }} />
                          </div>
                        </td>
                        <td><Badge tone={PRIORITY_TONE[t.priority]}>{t.priority}</Badge></td>
                        <td><Badge tone={TASK_TONE[t.status]}>{tl(words(t.status))}</Badge></td>
                        <td className="num">
                          {canWriteTasks && (
                            <div className="row gap-sm" style={{ justifyContent: "flex-end" }}>
                              {t.status !== "Completed" && (
                                <Button variant="ghost" busy={act.busy} onClick={() => void quickCompleteTask(t)}>{tl("✓ Done")}</Button>
                              )}
                              <Button variant="ghost" onClick={() => openEditTask(t)}>{tl("Edit")}</Button>
                              <Button variant="ghost" busy={act.busy} onClick={() => void deleteTask(t)}>{tl("Delete")}</Button>
                            </div>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === "risks" && (
        <div className="stack">
          <div className="row wrap gap-sm">
            <Button variant={riskKindFilter === "" ? "primary" : "secondary"} onClick={() => setRiskKindFilter("")}>{tl("All ({count})", { count: risks.length })}</Button>
            <Button variant={riskKindFilter === "Risk" ? "primary" : "secondary"} onClick={() => setRiskKindFilter("Risk")}>{tl("Risks ({risksCount})", { risksCount: riskStats.risksCount })}</Button>
            <Button variant={riskKindFilter === "Issue" ? "primary" : "secondary"} onClick={() => setRiskKindFilter("Issue")}>{tl("Issues ({issuesCount})", { issuesCount: riskStats.issuesCount })}</Button>
          </div>

          <div className="card">
            {visibleRisks.length === 0 ? (
              <Empty title="No risks or issues logged for this project." />
            ) : (
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>{tl("Kind")}</th>
                      <th>{tl("Title & Mitigation")}</th>
                      <th>{tl("Severity")}</th>
                      <th className="num">{tl("Likelihood")}</th>
                      <th className="num">{tl("Score")}</th>
                      <th>{tl("Owner")}</th>
                      <th>{tl("Due")}</th>
                      <th>{tl("Status")}</th>
                      <th />
                    </tr>
                  </thead>
                  <tbody>
                    {visibleRisks.map((r) => (
                      <tr key={r.id}>
                        <td><Badge tone={r.kind === "Issue" ? "bad" : "warn"}>{r.kind}</Badge></td>
                        <td>
                          <strong>{r.title}</strong>
                          {r.mitigationPlan && <div className="small muted">{r.mitigationPlan}</div>}
                        </td>
                        <td><Badge tone={PRIORITY_TONE[r.severity]}>{r.severity}</Badge></td>
                        <td className="num">{r.likelihood} / 5</td>
                        <td className="num">
                          <Badge tone={r.riskScore >= 12 ? "bad" : r.riskScore >= 6 ? "warn" : "good"}>{r.riskScore}</Badge>
                        </td>
                        <td className="small">{r.ownerEmployeeName ?? <span className="muted">{tl("Unassigned")}</span>}</td>
                        <td className="small">{r.dueDate ? date(r.dueDate) : "—"}</td>
                        <td><Badge tone={RISK_TONE[r.status]}>{r.status}</Badge></td>
                        <td className="num">
                          {canWriteTasks && (
                            <div className="row gap-sm" style={{ justifyContent: "flex-end" }}>
                              <Button variant="ghost" onClick={() => openEditRisk(r)}>{tl("Edit")}</Button>
                              <Button variant="ghost" busy={act.busy} onClick={() => void deleteRisk(r)}>{tl("Delete")}</Button>
                            </div>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>
        </div>
      )}

      {tab === "milestones" && (
        <div className="card">
          <div className="card-head">
            <h2>{tl("Project Milestones & Billing Schedule")}</h2>
            {canManageProject && <Button variant="primary" onClick={() => setMsOpen(true)}>{tl("+ Milestone")}</Button>}
          </div>
          {project.milestones.length === 0 ? (
            <Empty title="No milestones added yet." />
          ) : (
            <div className="table-wrap">
              <table>
                <thead>
                  <tr>
                    <th>{tl("Completed")}</th>
                    <th>{tl("Milestone")}</th>
                    <th>{tl("Due Date")}</th>
                    <th>{tl("Completed On")}</th>
                    <th className="num">{tl("Billing Amount (₹)")}</th>
                  </tr>
                </thead>
                <tbody>
                  {project.milestones.map((m) => (
                    <tr key={m.id}>
                      <td>
                        <input
                          type="checkbox"
                          checked={m.isCompleted}
                          disabled={!canManageProject || act.busy}
                          onChange={(e) => void toggleMilestone(m.id, e.target.checked)}
                        />
                      </td>
                      <td>
                        <strong>{m.title}</strong>
                        {m.notes && <div className="small muted">{m.notes}</div>}
                      </td>
                      <td>{date(m.dueDate)}</td>
                      <td>{m.completedOn ? date(m.completedOn) : "—"}</td>
                      <td className="num">{money(m.billingAmount)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {/* Task Modal */}
      <Modal
        title={taskForm?.id ? tl("Edit Task · {code}", { code: taskForm.code }) : tl("New Project Task")}
        open={taskForm !== null}
        onClose={() => setTaskForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setTaskForm(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void saveTask()}>{tl("Save Task")}</Button>
          </>
        }
      >
        {taskForm && (
          <div className="grid grid-2">
            <Field label="Task Code">
              <input value={taskForm.code} maxLength={40} placeholder={tl("Auto-generated if blank")} onChange={(e) => setTaskForm({ ...taskForm, code: e.target.value })} />
            </Field>
            <Field label="Task Title" required>
              <input value={taskForm.title} maxLength={200} placeholder={tl("Panel wiring & PLC logic")} onChange={(e) => setTaskForm({ ...taskForm, title: e.target.value })} />
            </Field>
            <Field label="WBS Element">
              <select value={taskForm.wbsElementId} onChange={(e) => setTaskForm({ ...taskForm, wbsElementId: e.target.value })}>
                <option value="">{tl("None")}</option>
                {wbsElements.map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}
              </select>
            </Field>
            <Field label="Assignee Employee">
              <select value={taskForm.assigneeEmployeeId} onChange={(e) => setTaskForm({ ...taskForm, assigneeEmployeeId: e.target.value })}>
                <option value="">{tl("Unassigned")}</option>
                {employees.map((emp) => <option key={emp.id} value={emp.id}>{emp.code} · {emp.name}</option>)}
              </select>
            </Field>
            <Field label="Depends On Task">
              <select value={taskForm.dependsOnTaskId} onChange={(e) => setTaskForm({ ...taskForm, dependsOnTaskId: e.target.value })}>
                <option value="">{tl("No dependency")}</option>
                {tasks.filter((t) => t.id !== taskForm.id).map((t) => (
                  <option key={t.id} value={t.id}>{t.code} · {t.title}</option>
                ))}
              </select>
            </Field>
            <Field label="Priority">
              <select value={taskForm.priority} onChange={(e) => setTaskForm({ ...taskForm, priority: e.target.value as ProjectPriority })}>
                {PRIORITIES.map((p) => <option key={p} value={p}>{tl(p)}</option>)}
              </select>
            </Field>
            <Field label="Start Date">
              <input type="date" value={taskForm.startDate} onChange={(e) => setTaskForm({ ...taskForm, startDate: e.target.value })} />
            </Field>
            <Field label="Due Date">
              <input type="date" value={taskForm.dueDate} onChange={(e) => setTaskForm({ ...taskForm, dueDate: e.target.value })} />
            </Field>
            <Field label="Planned Hours">
              <input type="number" min="0" step="0.5" value={taskForm.plannedHours} onChange={(e) => setTaskForm({ ...taskForm, plannedHours: e.target.value })} />
            </Field>
            <Field label="Actual Hours">
              <input type="number" min="0" step="0.5" value={taskForm.actualHours} onChange={(e) => setTaskForm({ ...taskForm, actualHours: e.target.value })} />
            </Field>
            <Field label="Percent Complete (0–100%)">
              <input type="number" min="0" max="100" value={taskForm.percentComplete} onChange={(e) => setTaskForm({ ...taskForm, percentComplete: e.target.value })} />
            </Field>
            <Field label="Status">
              <select value={taskForm.status} onChange={(e) => setTaskForm({ ...taskForm, status: e.target.value as ProjectTaskStatus })}>
                {TASK_STATUSES.map((s) => <option key={s} value={s}>{tl(words(s))}</option>)}
              </select>
            </Field>
            <Field label="Description" wide>
              <textarea rows={2} value={taskForm.description} maxLength={1000} onChange={(e) => setTaskForm({ ...taskForm, description: e.target.value })} />
            </Field>
          </div>
        )}
      </Modal>

      {/* Risk / Issue Modal */}
      <Modal
        title={riskForm?.id ? tl("Edit Risk / Issue") : tl("Log Risk or Issue")}
        open={riskForm !== null}
        onClose={() => setRiskForm(null)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setRiskForm(null)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void saveRisk()}>{tl("Save Item")}</Button>
          </>
        }
      >
        {riskForm && (
          <div className="grid grid-2">
            <Field label="Kind">
              <select value={riskForm.kind} onChange={(e) => setRiskForm({ ...riskForm, kind: e.target.value as ProjectRiskKind })}>
                <option value="Risk">{tl("Risk")}</option>
                <option value="Issue">{tl("Issue")}</option>
              </select>
            </Field>
            <Field label="Status">
              <select value={riskForm.status} onChange={(e) => setRiskForm({ ...riskForm, status: e.target.value as ProjectRiskStatus })}>
                {RISK_STATUSES.map((s) => <option key={s} value={s}>{tl(s)}</option>)}
              </select>
            </Field>
            <Field label="Title" required wide>
              <input value={riskForm.title} maxLength={200} placeholder={tl("Component lead-time delay or site permit blocker")} onChange={(e) => setRiskForm({ ...riskForm, title: e.target.value })} />
            </Field>
            <Field label="Severity">
              <select value={riskForm.severity} onChange={(e) => setRiskForm({ ...riskForm, severity: e.target.value as ProjectPriority })}>
                {PRIORITIES.map((p) => <option key={p} value={p}>{tl(p)}</option>)}
              </select>
            </Field>
            <Field label="Likelihood (1–5)">
              <input type="number" min="1" max="5" value={riskForm.likelihood} onChange={(e) => setRiskForm({ ...riskForm, likelihood: e.target.value })} />
            </Field>
            <Field label="Owner Employee">
              <select value={riskForm.ownerEmployeeId} onChange={(e) => setRiskForm({ ...riskForm, ownerEmployeeId: e.target.value })}>
                <option value="">{tl("Unassigned")}</option>
                {employees.map((emp) => <option key={emp.id} value={emp.id}>{emp.code} · {emp.name}</option>)}
              </select>
            </Field>
            <Field label="Target Resolution Date">
              <input type="date" value={riskForm.dueDate} onChange={(e) => setRiskForm({ ...riskForm, dueDate: e.target.value })} />
            </Field>
            <Field label="Mitigation / Action Plan" wide>
              <textarea rows={2} value={riskForm.mitigationPlan} maxLength={1000} onChange={(e) => setRiskForm({ ...riskForm, mitigationPlan: e.target.value })} />
            </Field>
            <Field label="Description" wide>
              <textarea rows={2} value={riskForm.description} maxLength={1000} onChange={(e) => setRiskForm({ ...riskForm, description: e.target.value })} />
            </Field>
          </div>
        )}
      </Modal>

      {/* Milestone Modal */}
      <Modal
        title="Add Milestone"
        open={msOpen}
        onClose={() => setMsOpen(false)}
        footer={
          <>
            <Button onClick={() => setMsOpen(false)}>{tl("Cancel")}</Button>
            <Button variant="primary" busy={act.busy} disabled={!msTitle.trim()} onClick={() => void addMilestone()}>{tl("Add Milestone")}</Button>
          </>
        }
      >
        <div className="stack">
          <Field label="Milestone Title" required>
            <input value={msTitle} onChange={(e) => setMsTitle(e.target.value)} />
          </Field>
          <div className="grid grid-2">
            <Field label="Due Date">
              <input type="date" value={msDue} onChange={(e) => setMsDue(e.target.value)} />
            </Field>
            <Field label="Billing Amount (₹)">
              <input type="number" min="0" step="0.01" value={msAmount} onChange={(e) => setMsAmount(e.target.value)} />
            </Field>
          </div>
        </div>
      </Modal>
    </div>
  );
}
