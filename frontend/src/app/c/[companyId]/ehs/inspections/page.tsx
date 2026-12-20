"use client";
import Link from "next/link";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";

type SafetyInspectionStatus = "Scheduled" | "Completed" | "ActionRequired";

type ChecklistItem = {
  item: string;
  passed: boolean;
  notes?: string | null;
};

type SafetyInspection = {
  id: string;
  branchId: string;
  branchCode: string;
  branchName: string;
  number: string;
  title: string;
  area: string;
  scheduledDate: string;
  completedDate: string | null;
  inspectorName: string | null;
  checklistJson: string;
  checklist: ChecklistItem[];
  findings: string | null;
  passed: boolean | null;
  status: SafetyInspectionStatus;
  createdAt: string;
};

const DEFAULT_CHECKLIST: ChecklistItem[] = [
  { item: "Fire exits clear", passed: true },
  { item: "PPE compliance", passed: true },
  { item: "Machine guards OK", passed: true },
  { item: "Spill kit stocked", passed: true },
];

const STATUS_LABEL: Record<SafetyInspectionStatus, string> = {
  Scheduled: "Scheduled",
  Completed: "Completed (Passed)",
  ActionRequired: "Action required",
};

const STATUS_TONE: Record<SafetyInspectionStatus, "info" | "good" | "bad"> = {
  Scheduled: "info",
  Completed: "good",
  ActionRequired: "bad",
};

export default function EhsInspectionsPage() {
  const c = useCompany();
  const canManage = c.has("ehs.manage");

  const [branchFilter, setBranchFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");

  const url = `${c.base}/ehs/inspections${qs({ branchId: branchFilter, status: statusFilter })}`;
  const inspections = useApi<SafetyInspection[]>(url);
  const act = useAction();

  // Schedule modal state
  const [schedOpen, setSchedOpen] = useState(false);
  const [branchId, setBranchId] = useState("");
  const [title, setTitle] = useState("");
  const [area, setArea] = useState("");
  const [scheduledDate, setScheduledDate] = useState(todayIso());
  const [inspectorName, setInspectorName] = useState("");
  const [schedChecklist, setSchedChecklist] = useState<ChecklistItem[]>(DEFAULT_CHECKLIST);

  // Complete / view modal state
  const [active, setActive] = useState<SafetyInspection | null>(null);
  const [compDate, setCompDate] = useState(todayIso());
  const [compInspector, setCompInspector] = useState("");
  const [compChecklist, setCompChecklist] = useState<ChecklistItem[]>([]);
  const [compFindings, setCompFindings] = useState("");
  const [newCheckItem, setNewCheckItem] = useState("");

  const openSchedule = () => {
    act.setError(null);
    setBranchId(branchFilter || c.branches[0]?.id || "");
    setTitle("");
    setArea("");
    setScheduledDate(todayIso());
    setInspectorName("");
    setSchedChecklist(DEFAULT_CHECKLIST.map((x) => ({ ...x })));
    setSchedOpen(true);
  };

  const openInspection = (insp: SafetyInspection) => {
    act.setError(null);
    setActive(insp);
    setCompDate(insp.completedDate ?? todayIso());
    setCompInspector(insp.inspectorName ?? "");
    setCompChecklist(
      insp.checklist.length > 0
        ? insp.checklist.map((x) => ({ ...x }))
        : DEFAULT_CHECKLIST.map((x) => ({ ...x })),
    );
    setCompFindings(insp.findings ?? "");
    setNewCheckItem("");
  };

  const submitSchedule = () =>
    act.run(async () => {
      await api<SafetyInspection>(`${c.base}/ehs/inspections`, {
        method: "POST",
        body: {
          branchId: branchId || null,
          title,
          area,
          scheduledDate,
          inspectorName: inspectorName.trim() || null,
          checklist: schedChecklist.filter((x) => x.item.trim().length > 0),
        },
      });
      setSchedOpen(false);
      await inspections.reload();
    }, "Safety inspection scheduled.");

  const submitComplete = () =>
    act.run(async () => {
      if (!active) return;
      const cleaned = compChecklist.filter((x) => x.item.trim().length > 0);
      const passed = cleaned.length === 0 || cleaned.every((x) => x.passed);
      await api<SafetyInspection>(`${c.base}/ehs/inspections/${active.id}/complete`, {
        method: "POST",
        body: {
          completedDate: compDate || null,
          inspectorName: compInspector.trim() || null,
          checklist: cleaned,
          findings: compFindings.trim() || null,
          passed,
        },
      });
      setActive(null);
      await inspections.reload();
    }, "Inspection results recorded.");

  const list = inspections.data ?? [];
  const scheduled = list.filter((x) => x.status === "Scheduled").length;
  const actionReq = list.filter((x) => x.status === "ActionRequired").length;
  const evaluated = list.filter((x) => x.status !== "Scheduled" && x.passed !== null);
  const passRate = evaluated.length ? Math.round((1000 * evaluated.filter((x) => x.passed).length) / evaluated.length) / 10 : null;

  const computedPass = compChecklist.length === 0 || compChecklist.every((x) => x.passed);

  return (
    <div className="stack">
      <PageHeader
        title="Safety Inspections"
        subtitle="Schedule workplace safety inspections, run interactive checklists and log corrective findings."
        actions={
          <>
            <Link className="btn btn-secondary" href={`${c.path}/ehs`}>← EHS Overview</Link>
            {canManage && <Button variant="primary" onClick={openSchedule}>Schedule inspection</Button>}
          </>
        }
      />

      <Alert>{inspections.error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-4">
        <div className="stat card">
          <div className="stat-label">Total inspections</div>
          <div className="stat-value">{list.length}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Scheduled</div>
          <div className="stat-value">{scheduled}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Action required</div>
          <div className="stat-value neg">{actionReq}</div>
        </div>
        <div className="stat card">
          <div className="stat-label">Pass rate</div>
          <div className="stat-value">{passRate === null ? "—" : `${passRate}%`}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <h2>Inspection schedule &amp; results</h2>
          <div className="row wrap gap-sm">
            <select aria-label="Branch" value={branchFilter} onChange={(e) => setBranchFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All branches</option>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
            <select aria-label="Status" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)} style={{ width: "auto" }}>
              <option value="">All statuses</option>
              <option value="Scheduled">Scheduled</option>
              <option value="Completed">Completed</option>
              <option value="ActionRequired">Action required</option>
            </select>
          </div>
        </div>

        {inspections.loading && !inspections.data ? (
          <Loading />
        ) : list.length === 0 ? (
          <Empty title="No safety inspections yet.">Schedule a workplace audit or safety walk-through to begin.</Empty>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Number</th>
                  <th>Title &amp; area</th>
                  <th>Branch</th>
                  <th>Scheduled</th>
                  <th>Completed</th>
                  <th>Inspector</th>
                  <th>Checklist</th>
                  <th>Status</th>
                  <th className="num">Actions</th>
                </tr>
              </thead>
              <tbody>
                {list.map((i) => {
                  const passedCount = i.checklist.filter((x) => x.passed).length;
                  return (
                    <tr key={i.id} className="clickable" onClick={() => openInspection(i)}>
                      <td className="mono">{i.number}</td>
                      <td>
                        <strong>{i.title}</strong>
                        <div className="small muted">{i.area}</div>
                      </td>
                      <td>{i.branchCode}</td>
                      <td>{date(i.scheduledDate)}</td>
                      <td>{i.completedDate ? date(i.completedDate) : "—"}</td>
                      <td>{i.inspectorName ?? "—"}</td>
                      <td>
                        {i.checklist.length === 0
                          ? "—"
                          : `${passedCount}/${i.checklist.length} passed`}
                      </td>
                      <td><Badge tone={STATUS_TONE[i.status]}>{STATUS_LABEL[i.status]}</Badge></td>
                      <td className="num">
                        <Button variant="ghost" onClick={(e) => { e.stopPropagation(); openInspection(i); }}>
                          {i.status === "Completed" ? "View" : canManage ? "Complete" : "View"}
                        </Button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Schedule Inspection Modal */}
      <Modal
        title="Schedule safety inspection"
        open={schedOpen}
        onClose={() => setSchedOpen(false)}
        size="lg"
        footer={
          <>
            <Button onClick={() => setSchedOpen(false)}>Cancel</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void submitSchedule()}>Schedule</Button>
          </>
        }
      >
        <div className="stack">
          <div className="form-grid">
            <Field label="Branch" required>
              <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
                {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
              </select>
            </Field>
            <Field label="Scheduled date" required>
              <input type="date" value={scheduledDate} onChange={(e) => setScheduledDate(e.target.value)} />
            </Field>
            <Field label="Title" required>
              <input maxLength={200} value={title} placeholder="e.g. Monthly Fire Safety Audit" onChange={(e) => setTitle(e.target.value)} />
            </Field>
            <Field label="Area" required>
              <input maxLength={140} value={area} placeholder="e.g. Assembly Shop" onChange={(e) => setArea(e.target.value)} />
            </Field>
            <Field label="Inspector" wide>
              <input maxLength={120} value={inspectorName} placeholder="Assigned inspector name" onChange={(e) => setInspectorName(e.target.value)} />
            </Field>
          </div>

          <div>
            <h3>Checklist template</h3>
            <div className="stack" style={{ gap: 8 }}>
              {schedChecklist.map((item, idx) => (
                <div key={idx} className="row gap-sm">
                  <input
                    value={item.item}
                    maxLength={80}
                    placeholder="Check item"
                    onChange={(e) => setSchedChecklist(schedChecklist.map((x, j) => (j === idx ? { ...x, item: e.target.value } : x)))}
                  />
                  <Button variant="ghost" onClick={() => setSchedChecklist(schedChecklist.filter((_, j) => j !== idx))}>✕</Button>
                </div>
              ))}
              <div>
                <Button variant="secondary" onClick={() => setSchedChecklist([...schedChecklist, { item: "", passed: true }])}>
                  + Add checklist item
                </Button>
              </div>
            </div>
          </div>
        </div>
      </Modal>

      {/* Complete / View Inspection Modal */}
      <Modal
        title={active ? `${active.number} · ${active.title}` : "Inspection"}
        open={active !== null}
        onClose={() => setActive(null)}
        size="lg"
        footer={
          active && (
            <>
              <Button onClick={() => setActive(null)}>Close</Button>
              {canManage && active.status !== "Completed" && (
                <Button variant="primary" busy={act.busy} onClick={() => void submitComplete()}>
                  Submit inspection ({computedPass ? "Pass" : "Action required"})
                </Button>
              )}
            </>
          )
        }
      >
        {active && (
          <div className="stack">
            <div className="row wrap gap-sm">
              <Badge tone={STATUS_TONE[active.status]}>{STATUS_LABEL[active.status]}</Badge>
              <span className="small muted">{active.branchCode} · {active.area} · Scheduled {date(active.scheduledDate)}</span>
            </div>

            <div className="form-grid">
              <Field label="Completed date">
                <input
                  type="date"
                  disabled={!canManage || active.status === "Completed"}
                  value={compDate}
                  onChange={(e) => setCompDate(e.target.value)}
                />
              </Field>
              <Field label="Inspector">
                <input
                  maxLength={120}
                  disabled={!canManage || active.status === "Completed"}
                  value={compInspector}
                  onChange={(e) => setCompInspector(e.target.value)}
                />
              </Field>
            </div>

            <div>
              <h3>Checklist verification</h3>
              <div className="table-wrap">
                <table>
                  <thead>
                    <tr>
                      <th>Check item</th>
                      <th style={{ width: 130 }}>Result</th>
                      <th>Note</th>
                    </tr>
                  </thead>
                  <tbody>
                    {compChecklist.map((row, idx) => (
                      <tr key={idx}>
                        <td>{row.item}</td>
                        <td>
                          {canManage && active.status !== "Completed" ? (
                            <select
                              aria-label={`Result for ${row.item}`}
                              value={row.passed ? "pass" : "fail"}
                              onChange={(e) =>
                                setCompChecklist(compChecklist.map((x, j) => (j === idx ? { ...x, passed: e.target.value === "pass" } : x)))
                              }
                            >
                              <option value="pass">Pass</option>
                              <option value="fail">Fail</option>
                            </select>
                          ) : (
                            <Badge tone={row.passed ? "good" : "bad"}>{row.passed ? "Pass" : "Fail"}</Badge>
                          )}
                        </td>
                        <td>
                          {canManage && active.status !== "Completed" ? (
                            <input
                              maxLength={60}
                              value={row.notes ?? ""}
                              placeholder="Optional note"
                              onChange={(e) =>
                                setCompChecklist(compChecklist.map((x, j) => (j === idx ? { ...x, notes: e.target.value || null } : x)))
                              }
                            />
                          ) : (
                            row.notes ?? "—"
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>

              {canManage && active.status !== "Completed" && (
                <div className="row gap-sm" style={{ marginTop: 10 }}>
                  <input
                    value={newCheckItem}
                    maxLength={80}
                    placeholder="Add extra checklist item…"
                    onChange={(e) => setNewCheckItem(e.target.value)}
                  />
                  <Button
                    variant="secondary"
                    onClick={() => {
                      if (!newCheckItem.trim()) return;
                      setCompChecklist([...compChecklist, { item: newCheckItem.trim(), passed: true }]);
                      setNewCheckItem("");
                    }}
                  >
                    Add
                  </Button>
                </div>
              )}
            </div>

            <Field label="Findings &amp; observations">
              <textarea
                maxLength={2000}
                disabled={!canManage || active.status === "Completed"}
                value={compFindings}
                placeholder="Summary of observations, non-conformities and immediate actions"
                onChange={(e) => setCompFindings(e.target.value)}
              />
            </Field>
          </div>
        )}
      </Modal>
    </div>
  );
}
