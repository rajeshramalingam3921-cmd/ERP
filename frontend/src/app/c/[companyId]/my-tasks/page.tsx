"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { MyTaskList, TaskAssignee, UserTask, UserTaskPriority } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";

type View = "mine" | "assigned";
type Status = "open" | "closed";
const PRIORITY_TONE: Record<UserTaskPriority, "bad" | "info" | "neutral"> = { High: "bad", Normal: "info", Low: "neutral" };

export default function MyTasksPage() {
  const c = useCompany();
  const [view, setView] = useState<View>("mine");
  const [status, setStatus] = useState<Status>("open");
  const { data, error, loading, reload } = useApi<MyTaskList>(`${c.base}/my-tasks?view=${view}&status=${status}`);
  const [editing, setEditing] = useState<UserTask | "new" | null>(null);
  const [cancelling, setCancelling] = useState<UserTask | null>(null);
  const act = useAction();

  const post = (t: UserTask, action: "complete" | "reopen") =>
    void act.run(async () => { await api(`${c.base}/my-tasks/${t.id}/${action}`, { method: "POST" }); await reload(); });

  return (
    <div className="stack">
      <PageHeader title="My Tasks" subtitle="To-dos raised for you or by you, and service tickets assigned to you. A task is seen only by the person who raised it and the assignee."
        actions={<Button variant="primary" onClick={() => setEditing("new")}>New task</Button>} />
      <Alert>{error ?? act.error}</Alert>
      {data && (
        <div className="kpi-row" aria-label="Task summary">
          <div className="card stat"><div className="stat-label">Open tasks for me</div><div className="stat-value">{data.summary.open}</div></div>
          <div className="card stat"><div className="stat-label">Overdue</div><div className="stat-value">{data.summary.overdue}</div></div>
          <div className="card stat"><div className="stat-label">Due today</div><div className="stat-value">{data.summary.dueToday}</div></div>
          {data.tickets && <div className="card stat"><div className="stat-label">Open service tickets for me</div><div className="stat-value">{data.tickets.length}</div></div>}
        </div>
      )}
      <Tabs value={view} onChange={setView} tabs={[{ id: "mine", label: "Assigned to me" }, { id: "assigned", label: "Raised by me for others" }]} />
      <div className="card">
        <div className="card-head">
          <h2>{view === "mine" ? "My tasks" : "Tasks I gave others"}</h2>
          <Tabs value={status} onChange={setStatus} tabs={[{ id: "open", label: "Open" }, { id: "closed", label: "Done and cancelled" }]} />
        </div>
        {loading && !data ? <Loading /> : !data || data.tasks.length === 0 ? (
          <Empty title={status === "open" ? "No open tasks." : "No finished tasks."}>Use New task to note something to do, for yourself or a colleague.</Empty>
        ) : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>Task</th><th>{view === "mine" ? "Raised by" : "Assigned to"}</th><th>Due</th><th>Priority</th><th>Status</th><th /></tr></thead>
              <tbody>
                {data.tasks.map((t) => (
                  <tr key={t.id}>
                    <td>
                      <strong>{t.title}</strong>
                      {t.notes && <div className="muted small">{t.notes}</div>}
                      {t.link && <div className="small"><Link href={`${c.path}/${t.link}`}>Open {t.link}</Link></div>}
                      {t.cancelReason && <div className="muted small">Cancelled: {t.cancelReason}</div>}
                    </td>
                    <td>{view === "mine" ? (t.createdBy === t.assignedToUserId ? "Me" : (t.createdByName ?? "—")) : t.assignedToName}</td>
                    <td>{t.dueDate ? date(t.dueDate) : "—"} {t.overdue && <Badge tone="bad">Overdue</Badge>}</td>
                    <td><Badge tone={PRIORITY_TONE[t.priority]}>{t.priority}</Badge></td>
                    <td>{t.status}</td>
                    <td className="row-actions">
                      {t.status === "Open" && t.canComplete && <Button busy={act.busy} onClick={() => post(t, "complete")} aria-label={`Mark done: ${t.title}`}>Done</Button>}
                      {t.status === "Done" && <Button busy={act.busy} onClick={() => post(t, "reopen")} aria-label={`Reopen: ${t.title}`}>Reopen</Button>}
                      {t.canEdit && <Button variant="ghost" onClick={() => setEditing(t)} aria-label={`Edit: ${t.title}`}>Edit</Button>}
                      {t.canCancel && <Button variant="ghost" onClick={() => setCancelling(t)} aria-label={`Cancel: ${t.title}`}>Cancel</Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      {view === "mine" && data?.tickets && (
        <div className="card">
          <div className="card-head"><h2>Service tickets assigned to me</h2><Link href={`${c.path}/service-tickets`}>Service tickets →</Link></div>
          {data.tickets.length === 0 ? <Empty title="No open service tickets are assigned to you." /> : (
            <table className="table">
              <thead><tr><th>Ticket</th><th>Subject</th><th>Opened</th><th>Due</th><th>Priority</th><th>Status</th></tr></thead>
              <tbody>{data.tickets.map((t) => (
                <tr key={t.id}><td>{t.number}</td><td>{t.subject}</td><td>{date(t.openedOn)}</td>
                  <td>{t.dueOn ? date(t.dueOn) : "—"} {t.overdue && <Badge tone="bad">Overdue</Badge>}</td><td>{t.priority}</td><td>{t.status}</td></tr>
              ))}</tbody>
            </table>
          )}
        </div>
      )}
      {editing && <TaskForm task={editing === "new" ? null : editing} onClose={() => setEditing(null)} onSaved={() => { setEditing(null); void reload(); }} />}
      {cancelling && <CancelTask task={cancelling} onClose={() => setCancelling(null)} onDone={() => { setCancelling(null); void reload(); }} />}
    </div>
  );
}

function TaskForm({ task, onClose, onSaved }: { task: UserTask | null; onClose: () => void; onSaved: () => void }) {
  const c = useCompany();
  const people = useApi<TaskAssignee[]>(`${c.base}/my-tasks/assignees`);
  const [title, setTitle] = useState(task?.title ?? "");
  const [notes, setNotes] = useState(task?.notes ?? "");
  const [assignee, setAssignee] = useState(task?.assignedToUserId ?? "");
  const [due, setDue] = useState(task?.dueDate ?? "");
  const [priority, setPriority] = useState<UserTaskPriority>(task?.priority ?? "Normal");
  const [link, setLink] = useState(task?.link ?? "");
  const act = useAction();
  const save = () => void act.run(async () => {
    const body = { title, notes: notes || null, assignedToUserId: assignee || null, dueDate: due || null, priority, link: link || null };
    await api(task ? `${c.base}/my-tasks/${task.id}` : `${c.base}/my-tasks`, { method: task ? "PUT" : "POST", body });
    onSaved();
  });
  return (
    <Modal open title={task ? "Edit task" : "New task"} onClose={onClose}
      footer={<><Button onClick={onClose}>Close</Button><Button variant="primary" busy={act.busy} disabled={!title.trim()} onClick={save}>Save task</Button></>}>
      <div className="form-grid">
        <Alert>{act.error ?? people.error}</Alert>
        <Field label="Title" required wide><input value={title} maxLength={200} onChange={(e) => setTitle(e.target.value)} /></Field>
        <Field label="Assign to" hint="Leave as Me for your own reminder.">
          <select value={assignee} onChange={(e) => setAssignee(e.target.value)}>
            <option value="">Me</option>
            {(people.data ?? []).map((p) => <option key={p.userId} value={p.userId}>{p.name}</option>)}
          </select>
        </Field>
        <Field label="Due date"><input type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
        <Field label="Priority">
          <select value={priority} onChange={(e) => setPriority(e.target.value as UserTaskPriority)}>
            <option>Low</option><option>Normal</option><option>High</option>
          </select>
        </Field>
        <Field label="Page in this application (optional)" hint="For example purchase-orders">
          <input value={link} maxLength={200} onChange={(e) => setLink(e.target.value)} />
        </Field>
        <Field label="Notes" wide><textarea value={notes} maxLength={2000} rows={3} onChange={(e) => setNotes(e.target.value)} /></Field>
      </div>
    </Modal>
  );
}

function CancelTask({ task, onClose, onDone }: { task: UserTask; onClose: () => void; onDone: () => void }) {
  const c = useCompany();
  const [reason, setReason] = useState("");
  const act = useAction();
  return (
    <Modal open title={`Cancel task: ${task.title}`} onClose={onClose}
      footer={<><Button onClick={onClose}>Keep task</Button>
        <Button variant="danger" busy={act.busy} disabled={!reason.trim()}
          onClick={() => void act.run(async () => { await api(`${c.base}/my-tasks/${task.id}/cancel`, { method: "POST", body: { reason } }); onDone(); })}>Cancel task</Button></>}>
      <Alert>{act.error}</Alert>
      <Field label="Reason" required><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
    </Modal>
  );
}
