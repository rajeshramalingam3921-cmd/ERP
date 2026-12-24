"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { EhsAction, Permit } from "@/lib/ehsTypes";
import { Alert, Badge, Button, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Table of EHS actions with Done / Cancel for people who may manage them. */
export function EhsActionTable({ actions, onChanged, showSource }: { actions: EhsAction[]; onChanged: () => Promise<void> | void; showSource?: boolean }) {
  const tl = useT();
  const c = useCompany();
  const act = useAction();
  const [editing, setEditing] = useState<{ id: string; mode: "done" | "cancel"; text: string } | null>(null);
  const canManage = c.has("ehs.manage");
  const finish = () => editing && void act.run(async () => {
    await api(`${c.base}/ehs/actions/${editing.id}/${editing.mode}`, { method: "POST", body: editing.mode === "done" ? { outcome: editing.text } : { reason: editing.text } });
    setEditing(null);
    await onChanged();
  }, editing?.mode === "done" ? tl("Action completed.") : tl("Action cancelled."));
  const sourceHref = (a: EhsAction) => a.source === "Incident" ? `ehs/incidents/${a.sourceId}` : a.source === "Inspection" ? `ehs/inspections/${a.sourceId}` : "ehs/environment";

  return (
    <>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="table-wrap"><table data-testid="ehs-actions">
        <thead><tr>{showSource && <th>{tl("From")}</th>}<th>{tl("Action")}</th><th>{tl("Owner")}</th><th>{tl("Due")}</th><th>{tl("Status")}</th><th>{tl("Outcome")}</th><th></th></tr></thead>
        <tbody>{actions.length === 0 ? <tr><td colSpan={showSource ? 7 : 6} className="muted">{tl("No actions.")}</td></tr> : actions.map((a) => (
          <tr key={a.id}>
            {showSource && <td><a href={`${c.path}/${sourceHref(a)}`}>{tl(a.source)}{a.sourceNumber ? ` ${a.sourceNumber}` : ""}</a></td>}
            <td>{a.description}</td><td>{a.owner ?? ""}</td>
            <td>{a.dueDate ? date(a.dueDate) : ""}{a.overdue && <> <Badge tone="bad">{tl("Overdue")}</Badge></>}</td>
            <td><StatusBadge status={a.status} /></td><td>{a.outcome ?? ""}</td>
            <td className="actions">{canManage && a.status === "Open" && (editing?.id === a.id ? (
              <>
                <input aria-label={editing.mode === "done" ? tl("What was done") : tl("Reason to cancel")} placeholder={editing.mode === "done" ? tl("What was done") : tl("Reason")}
                  value={editing.text} maxLength={editing.mode === "done" ? 1000 : 500} onChange={(e) => setEditing({ ...editing, text: e.target.value })} />
                <Button variant="primary" busy={act.busy} disabled={!editing.text.trim()} onClick={finish}>{editing.mode === "done" ? tl("Mark done") : tl("Cancel action")}</Button>
                <Button variant="ghost" onClick={() => setEditing(null)}>{tl("Back")}</Button>
              </>) : (
              <>
                <Button variant="secondary" onClick={() => setEditing({ id: a.id, mode: "done", text: "" })}>{tl("Done…")}</Button>
                <Button variant="ghost" onClick={() => setEditing({ id: a.id, mode: "cancel", text: "" })}>{tl("Cancel…")}</Button>
              </>))}</td>
          </tr>))}</tbody>
      </table></div>
    </>
  );
}

/** Small form to raise an action (description, owner, due date). */
export function NewActionForm({ onSubmit, busy, label = "Add action" }: { onSubmit: (b: { description: string; owner: string | null; dueDate: string | null }) => void; busy?: boolean; label?: string }) {
  const tl = useT();
  const [description, setDescription] = useState("");
  const [owner, setOwner] = useState("");
  const [due, setDue] = useState("");
  return (
    <div className="toolbar">
      <input aria-label={tl("Action")} placeholder={tl("Corrective action")} value={description} maxLength={1000} onChange={(e) => setDescription(e.target.value)} />
      <input aria-label={tl("Owner")} placeholder={tl("Owner")} value={owner} maxLength={100} onChange={(e) => setOwner(e.target.value)} />
      <input aria-label={tl("Due date")} type="date" value={due} onChange={(e) => setDue(e.target.value)} />
      <Button busy={busy} disabled={!description.trim()} onClick={() => { onSubmit({ description, owner: owner || null, dueDate: due || null }); setDescription(""); setOwner(""); setDue(""); }}>{label}</Button>
    </div>
  );
}

const PHASE_TONE: Record<string, "good" | "warn" | "bad" | "info" | "neutral"> = { Active: "good", Pending: "info", Expired: "bad" };

/** An approved permit shows whether it is pending, active or expired; others show their status. */
export function PermitPhase({ p }: { p: Pick<Permit, "status" | "phase"> }) {
  return p.status === "Approved" ? <Badge tone={PHASE_TONE[p.phase] ?? "neutral"}>{p.phase}</Badge> : <StatusBadge status={p.status} />;
}
