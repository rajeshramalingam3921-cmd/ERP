"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { DISPOSITION_LABEL, NCR_DISPOSITIONS, SEVERITY_TONE, type Ncr } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";

export default function NcrPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: n, error, loading, reload } = useApi<Ncr>(`${c.base}/quality/ncrs/${id}`);
  const [edit, setEdit] = useState({ description: "", severity: "Major", disposition: "None", rootCause: "" });
  const [action, setAction] = useState({ kind: "Corrective", description: "", owner: "", dueDate: "" });
  const [doneFor, setDoneFor] = useState<string | null>(null);
  const [outcome, setOutcome] = useState("");
  const [closeNote, setCloseNote] = useState("");
  const act = useAction();
  useEffect(() => { if (n) setEdit({ description: n.description ?? "", severity: n.severity, disposition: n.disposition, rootCause: n.rootCause ?? "" }); }, [n]);
  if (loading && !n) return <Loading />;
  if (error || !n) return <Alert>{error ?? "Non-conformance not found."}</Alert>;
  const can = c.has("quality.manage") && n.status === "Open";
  const base = `${c.base}/quality/ncrs/${id}`;
  const save = () => act.run(async () => { await api(base, { method: "PUT", body: { ...edit, description: edit.description || null, rootCause: edit.rootCause || null } }); await reload(); }, "Saved.");
  const addAction = () => act.run(async () => {
    await api(`${base}/actions`, { method: "POST", body: { kind: action.kind, description: action.description, owner: action.owner || null, dueDate: action.dueDate || null } });
    setAction({ kind: "Corrective", description: "", owner: "", dueDate: "" }); await reload();
  }, "Action added.");
  const complete = () => act.run(async () => { await api(`${base}/actions/${doneFor}/complete`, { method: "POST", body: { outcome } }); setDoneFor(null); setOutcome(""); await reload(); }, "Action completed.");
  const close = () => act.run(async () => { await api(`${base}/close`, { method: "POST", body: { note: closeNote || null } }); await reload(); }, "Non-conformance closed.");
  return (
    <>
      <PageHeader title={`${n.number} · ${n.title}`}
        subtitle={<><Badge tone={SEVERITY_TONE[n.severity]}>{n.severity}</Badge> &nbsp;{n.status} · reported {date(n.reportedDate)}
          {n.itemCode && <> · {n.itemCode}</>}{n.quantity !== null && <> · qty {qtyFmt(n.quantity)}</>}{n.supplierName && <> · supplier {n.supplierName}</>}
          {n.lotNumber && <> · lot <Link href={`${c.path}/inspection-lots/${n.inspectionLotId}`}>{n.lotNumber}</Link></>}</>} />
      <Alert kind="success">{act.notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="card">
        <div className="card-head"><h2>Investigation</h2>{can && <Button busy={act.busy} onClick={() => void save()}>Save</Button>}</div>
        <div className="form-grid">
          <Field label="Severity"><select aria-label="Severity" value={edit.severity} disabled={!can} onChange={(e) => setEdit({ ...edit, severity: e.target.value })}>
            <option>Minor</option><option>Major</option><option>Critical</option></select></Field>
          <Field label="Disposition"><select aria-label="Disposition" value={edit.disposition} disabled={!can} onChange={(e) => setEdit({ ...edit, disposition: e.target.value })}>
            {NCR_DISPOSITIONS.map((d) => <option key={d} value={d}>{DISPOSITION_LABEL[d]}</option>)}</select></Field>
          <Field label="Description" wide><textarea value={edit.description} disabled={!can} maxLength={2000} onChange={(e) => setEdit({ ...edit, description: e.target.value })} /></Field>
          <Field label="Root cause" wide><textarea value={edit.rootCause} disabled={!can} maxLength={2000} onChange={(e) => setEdit({ ...edit, rootCause: e.target.value })} /></Field>
        </div>
      </div>
      <div className="card">
        <div className="card-head"><h2>CAPA actions</h2></div>
        {n.actions.length === 0 ? <p className="muted">No actions yet. At least one corrective action is needed to close.</p> : <div className="table-wrap"><table>
          <thead><tr><th>#</th><th>Kind</th><th>Action</th><th>Owner</th><th>Due</th><th>Status</th><th>Outcome</th><th /></tr></thead>
          <tbody>{n.actions.map((a) => (
            <tr key={a.id}><td>{a.lineNo}</td><td>{a.kind}</td><td>{a.description}</td><td>{a.owner ?? ""}</td>
              <td>{a.dueDate ? date(a.dueDate) : ""}{a.overdue && <> <Badge tone="bad">overdue</Badge></>}</td>
              <td><Badge tone={a.status === "Done" ? "good" : "warn"}>{a.status}</Badge></td><td>{a.outcome ?? ""}</td>
              <td>{can && a.status === "Open" && <Button variant="ghost" onClick={() => setDoneFor(a.id)}>Mark done</Button>}</td></tr>))}</tbody>
        </table></div>}
        {can && <div className="form-grid">
          <Field label="Kind"><select aria-label="Action kind" value={action.kind} onChange={(e) => setAction({ ...action, kind: e.target.value })}><option>Corrective</option><option>Preventive</option></select></Field>
          <Field label="Action" wide><input aria-label="Action description" value={action.description} maxLength={1000} onChange={(e) => setAction({ ...action, description: e.target.value })} /></Field>
          <Field label="Owner"><input aria-label="Action owner" value={action.owner} maxLength={100} onChange={(e) => setAction({ ...action, owner: e.target.value })} /></Field>
          <Field label="Due date"><input aria-label="Action due date" type="date" value={action.dueDate} onChange={(e) => setAction({ ...action, dueDate: e.target.value })} /></Field>
          <div><Button busy={act.busy} disabled={!action.description.trim()} onClick={() => void addAction()}>Add action</Button></div>
        </div>}
      </div>
      {can && <div className="card">
        <div className="card-head"><h2>Close</h2></div>
        <p className="small muted">Needs a root cause, a disposition, at least one corrective action, and every action done.</p>
        <div className="form-grid"><Field label="Closure note" wide><input value={closeNote} maxLength={1000} onChange={(e) => setCloseNote(e.target.value)} /></Field>
          <div><Button variant="primary" busy={act.busy} onClick={() => void close()}>Close non-conformance</Button></div></div>
      </div>}
      {n.status !== "Open" && n.closureNote && <p className="muted">Closure: {n.closureNote}</p>}
      <Modal title="Complete action" open={doneFor !== null} onClose={() => setDoneFor(null)}
        footer={<><Button onClick={() => setDoneFor(null)}>Back</Button><Button variant="primary" busy={act.busy} disabled={!outcome.trim()} onClick={() => void complete()}>Mark done</Button></>}>
        <Field label="What was done" required><textarea value={outcome} maxLength={1000} onChange={(e) => setOutcome(e.target.value)} /></Field>
      </Modal>
    </>
  );
}
