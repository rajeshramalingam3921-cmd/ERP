"use client";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { INCIDENT_KIND_LABEL, isoToLocal, type EhsLookups, type Incident } from "@/lib/ehsTypes";
import { IncidentFields, incidentBody, type IncidentForm } from "@/components/EhsIncidentForm";
import { EhsActionTable, NewActionForm } from "@/components/EhsActions";
import { Alert, Badge, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const toForm = (i: Incident): IncidentForm => ({
  branchId: i.branchId, kind: i.kind, severity: i.severity, occurredAt: isoToLocal(i.occurredAt), title: i.title, description: i.description ?? "",
  location: i.location ?? "", immediateAction: i.immediateAction ?? "", employeeId: i.employeeId ?? "", equipmentId: i.equipmentId ?? "",
  injuryNature: i.injuryNature ?? "", bodyPart: i.bodyPart ?? "", lostTime: i.lostTime, lostDays: String(i.lostDays), reportable: i.reportable,
  authorityReference: i.authorityReference ?? "",
});

export default function IncidentPage() {
  const tl = useT();
  const c = useCompany();
  const { id } = useParams<{ id: string }>();
  const inc = useApi<Incident>(`${c.base}/ehs/incidents/${id}`);
  const canManage = c.has("ehs.manage");
  const canApprove = c.has("ehs.approve");
  const lookups = useApi<EhsLookups>(canManage ? `${c.base}/ehs/lookups` : null);
  const act = useAction();
  const [edit, setEdit] = useState<IncidentForm | null>(null);
  const [rootCause, setRootCause] = useState("");
  const [closeNote, setCloseNote] = useState("");
  const [cancelReason, setCancelReason] = useState("");
  const i = inc.data;
  useEffect(() => { if (i) setRootCause(i.rootCause ?? ""); }, [i]);

  const call = (method: "POST" | "PUT", path: string, body: unknown, msg: string, after?: () => void) => void act.run(async () => {
    await api(`${c.base}/ehs/incidents/${id}${path}`, { method, body });
    after?.();
    await inc.reload();
  }, msg);

  if (inc.loading && !i) return <Loading />;
  if (!i) return <Alert>{inc.error}</Alert>;
  const open = i.status === "Reported" || i.status === "UnderInvestigation";
  return (
    <>
      <PageHeader title={tl("Incident {number}", { number: i.number })} subtitle={`${tl(INCIDENT_KIND_LABEL[i.kind])} · ${tl(i.severity)} · ${dateTime(i.occurredAt)}`} />
      <div className="toolbar">
        <StatusBadge status={i.status} />
        {i.reportable && <Badge tone="info">{tl("Reportable")}{i.authorityReference ? ` · ${i.authorityReference}` : tl(" · reference pending")}</Badge>}
        {canManage && open && !edit && <Button onClick={() => setEdit(toForm(i))}>{tl("Edit details")}</Button>}
      </div>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {i.cancelReason && <Alert kind="info">{tl("Cancelled: {cancelReason}", { cancelReason: i.cancelReason })}</Alert>}

      {edit ? (
        <div className="card"><div className="card-body">
          <IncidentFields f={edit} set={(p) => setEdit((x) => x && { ...x, ...p })} lookups={lookups.data} branches={c.branches} fixedBranch />
          <Button variant="primary" busy={act.busy} disabled={!edit.title.trim()} onClick={() => call("PUT", "", incidentBody(edit), tl("Incident updated."), () => setEdit(null))}>{tl("Save")}</Button>
          <Button variant="ghost" onClick={() => setEdit(null)}>{tl("Back")}</Button>
        </div></div>
      ) : (
        <div className="card"><div className="card-body">
          <h3>{i.title}</h3>
          <dl className="meta-list" data-testid="incident-details">
            <dt>{tl("Reported")}</dt><dd>{date(i.reportedDate)}</dd>
            {i.location && <><dt>{tl("Location")}</dt><dd>{i.location}</dd></>}
            {i.description && <><dt>{tl("What happened")}</dt><dd>{i.description}</dd></>}
            {i.immediateAction && <><dt>{tl("Immediate action")}</dt><dd>{i.immediateAction}</dd></>}
            {i.employeeName && <><dt>{tl("Employee")}</dt><dd>{i.employeeName}</dd></>}
            {i.equipmentName && <><dt>{tl("Equipment")}</dt><dd>{i.equipmentName}</dd></>}
            {i.kind === "Injury" && <><dt>{tl("Injury")}</dt><dd>{[i.injuryNature, i.bodyPart].filter(Boolean).join(" · ") || "—"}{i.lostTime ? tl(" · lost time, {lostDays} day(s)", { lostDays: i.lostDays }) : tl(" · no lost time")}</dd></>}
            {i.closureNote && <><dt>{tl("Closing note")}</dt><dd>{i.closureNote}</dd></>}
          </dl>
        </div></div>
      )}

      <div className="card"><div className="card-body">
        <h3>{tl("Investigation")}</h3>
        {canManage && open ? (
          <>
            <Field label="Root cause" wide><textarea aria-label={tl("Root cause")} rows={3} value={rootCause} maxLength={4000} onChange={(e) => setRootCause(e.target.value)} /></Field>
            <Button busy={act.busy} disabled={!rootCause.trim()} onClick={() => call("PUT", "/investigation", { rootCause }, tl("Root cause recorded."))}>
              {i.status === "Reported" ? tl("Start investigation") : tl("Update root cause")}</Button>
          </>
        ) : <p>{i.rootCause ?? <span className="muted">{tl("Not investigated.")}</span>}</p>}
      </div></div>

      <div className="card"><div className="card-body">
        <h3>{tl("Corrective actions")}</h3>
        <EhsActionTable actions={i.actions} onChanged={inc.reload} />
        {canManage && open && <NewActionForm busy={act.busy} onSubmit={(b) => call("POST", "/actions", b, tl("Action added."))} />}
      </div></div>

      {canApprove && open && (
        <div className="card"><div className="card-body">
          <h3>{tl("Close or cancel")}</h3>
          <p className="muted small">{tl("Closing needs the root cause and every action done or cancelled; reportable incidents need the authority reference. If no action was needed, say why in the note.")}</p>
          <div className="toolbar">
            <input aria-label={tl("Closing note")} placeholder={tl("Closing note")} value={closeNote} maxLength={2000} onChange={(e) => setCloseNote(e.target.value)} />
            <Button variant="primary" busy={act.busy} disabled={i.status !== "UnderInvestigation"} onClick={() => call("POST", "/close", { note: closeNote || null }, tl("Incident closed."))}>{tl("Close incident")}</Button>
          </div>
          <div className="toolbar">
            <input aria-label={tl("Cancel reason")} placeholder={tl("Reason (logged in error, duplicate…)")} value={cancelReason} maxLength={500} onChange={(e) => setCancelReason(e.target.value)} />
            <Button variant="danger" busy={act.busy} disabled={!cancelReason.trim()} onClick={() => call("POST", "/cancel", { reason: cancelReason }, tl("Incident cancelled."))}>{tl("Cancel incident")}</Button>
          </div>
        </div></div>
      )}
    </>
  );
}
