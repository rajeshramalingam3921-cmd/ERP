"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, words } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { MyTaskList, TaskAssignee, UserTask, UserTaskPriority } from "@/lib/types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type View = "mine" | "assigned";
type Status = "open" | "closed";
const PRIORITY_TONE: Record<UserTaskPriority, "bad" | "info" | "neutral"> = { High: "bad", Normal: "info", Low: "neutral" };

export default function MyTasksPage() {
  const tl = useT();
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
        actions={<Button variant="primary" onClick={() => setEditing("new")}>{tl("New task")}</Button>} />
      <Alert>{error ?? act.error}</Alert>
      {data && (
        <div className="kpi-row" aria-label={tl("Task summary")}>
          <div className="card stat"><div className="stat-label">{tl("Open tasks for me")}</div><div className="stat-value">{data.summary.open}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Overdue")}</div><div className="stat-value">{data.summary.overdue}</div></div>
          <div className="card stat"><div className="stat-label">{tl("Due today")}</div><div className="stat-value">{data.summary.dueToday}</div></div>
          {data.tickets && <div className="card stat"><div className="stat-label">{tl("Open service tickets for me")}</div><div className="stat-value">{data.tickets.length}</div></div>}
        </div>
      )}
      <Tabs value={view} onChange={setView} tabs={[{ id: "mine", label: "Assigned to me" }, { id: "assigned", label: "Raised by me for others" }]} />
      <div className="card">
        <div className="card-head">
          <h2>{view === "mine" ? tl("My tasks") : tl("Tasks I gave others")}</h2>
          <Tabs value={status} onChange={setStatus} tabs={[{ id: "open", label: "Open" }, { id: "closed", label: "Done and cancelled" }]} />
        </div>
        {loading && !data ? <Loading /> : !data || data.tasks.length === 0 ? (
          <Empty title={status === "open" ? tl("No open tasks.") : tl("No finished tasks.")}>{tl("Use New task to note something to do, for yourself or a colleague.")}</Empty>
        ) : (
          <div className="table-wrap">
            <table className="table">
              <thead><tr><th>{tl("Task")}</th><th>{view === "mine" ? tl("Raised by") : tl("Assigned to")}</th><th>{tl("Due")}</th><th>{tl("Priority")}</th><th>{tl("Status")}</th><th /></tr></thead>
              <tbody>
                {data.tasks.map((t) => (
                  <tr key={t.id}>
                    <td>
                      <strong>{t.title}</strong>
                      {t.notes && <div className="muted small">{t.notes}</div>}
                      {t.link && <div className="small"><Link href={`${c.path}/${t.link}`}>{tl("Open {link}", { link: t.link })}</Link></div>}
                      {t.cancelReason && <div className="muted small">{tl("Cancelled: {cancelReason}", { cancelReason: t.cancelReason })}</div>}
                    </td>
                    <td>{view === "mine" ? (t.createdBy === t.assignedToUserId ? tl("Me") : (t.createdByName ?? "—")) : t.assignedToName}</td>
                    <td>{t.dueDate ? date(t.dueDate) : "—"} {t.overdue && <Badge tone="bad">{tl("Overdue")}</Badge>}</td>
                    <td><Badge tone={PRIORITY_TONE[t.priority]}>{t.priority}</Badge></td>
                    <td>{tl(t.status)}</td>
                    <td className="row-actions">
                      {t.status === "Open" && t.canComplete && <Button busy={act.busy} onClick={() => post(t, "complete")} aria-label={tl("Mark done: {title}", { title: t.title })}>{tl("Done")}</Button>}
                      {t.status === "Done" && <Button busy={act.busy} onClick={() => post(t, "reopen")} aria-label={tl("Reopen: {title}", { title: t.title })}>{tl("Reopen")}</Button>}
                      {t.canEdit && <Button variant="ghost" onClick={() => setEditing(t)} aria-label={tl("Edit: {title}", { title: t.title })}>{tl("Edit")}</Button>}
                      {t.canCancel && <Button variant="ghost" onClick={() => setCancelling(t)} aria-label={tl("Cancel: {title}", { title: t.title })}>{tl("Cancel")}</Button>}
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
          <div className="card-head"><h2>{tl("Service tickets assigned to me")}</h2><Link href={`${c.path}/service-tickets`}>{tl("Service tickets →")}</Link></div>
          {data.tickets.length === 0 ? <Empty title="No open service tickets are assigned to you." /> : (
            <table className="table">
              <thead><tr><th>{tl("Ticket")}</th><th>{tl("Subject")}</th><th>{tl("Opened")}</th><th>{tl("Due")}</th><th>{tl("Priority")}</th><th>{tl("Status")}</th></tr></thead>
              <tbody>{data.tickets.map((t) => (
                <tr key={t.id}><td>{t.number}</td><td>{t.subject}</td><td>{date(t.openedOn)}</td>
                  <td>{t.dueOn ? date(t.dueOn) : "—"} {t.overdue && <Badge tone="bad">{tl("Overdue")}</Badge>}</td><td>{tl(t.priority)}</td><td>{tl(words(t.status))}</td></tr>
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
  const tl = useT();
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
    <Modal open title={task ? tl("Edit task") : tl("New task")} onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Close")}</Button><Button variant="primary" busy={act.busy} disabled={!title.trim()} onClick={save}>{tl("Save task")}</Button></>}>
      <div className="form-grid">
        <Alert>{act.error ?? people.error}</Alert>
        <Field label="Title" required wide><input value={title} maxLength={200} onChange={(e) => setTitle(e.target.value)} /></Field>
        <Field label="Assign to" hint="Leave as Me for your own reminder.">
          <select value={assignee} onChange={(e) => setAssignee(e.target.value)}>
            <option value="">{tl("Me")}</option>
            {(people.data ?? []).map((p) => <option key={p.userId} value={p.userId}>{p.name}</option>)}
          </select>
        </Field>
        <Field label="Due date"><input type="date" value={due} onChange={(e) => setDue(e.target.value)} /></Field>
        <Field label="Priority">
          <select value={priority} onChange={(e) => setPriority(e.target.value as UserTaskPriority)}>
            <option value="Low">{tl("Low")}</option><option value="Normal">{tl("Normal")}</option><option value="High">{tl("High")}</option>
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
  const tl = useT();
  const c = useCompany();
  const [reason, setReason] = useState("");
  const act = useAction();
  return (
    <Modal open title={tl("Cancel task: {title}", { title: task.title })} onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Keep task")}</Button>
        <Button variant="danger" busy={act.busy} disabled={!reason.trim()}
          onClick={() => void act.run(async () => { await api(`${c.base}/my-tasks/${task.id}/cancel`, { method: "POST", body: { reason } }); onDone(); })}>{tl("Cancel task")}</Button></>}>
      <Alert>{act.error}</Alert>
      <Field label="Reason" required><input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} /></Field>
    </Modal>
  );
}
