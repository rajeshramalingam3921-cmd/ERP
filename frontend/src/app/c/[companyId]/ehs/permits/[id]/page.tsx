"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { PERMIT_KIND_LABEL, type Permit } from "@/lib/ehsTypes";
import { PermitPhase } from "@/components/EhsActions";
import { Alert, Button, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function PermitPage() {
  const tl = useT();
  const c = useCompany();
  const { id } = useParams<{ id: string }>();
  const permit = useApi<Permit>(`${c.base}/ehs/permits/${id}`);
  const canManage = c.has("ehs.manage");
  const canApprove = c.has("ehs.approve");
  const me = useAuth().me?.user.id;
  const act = useAction();
  const [note, setNote] = useState("");
  const [reason, setReason] = useState("");
  const [closure, setClosure] = useState("");
  const p = permit.data;
  const post = (path: string, body: unknown, msg: string) => void act.run(async () => { await api(`${c.base}/ehs/permits/${id}/${path}`, { method: "POST", body }); await permit.reload(); }, msg);

  if (permit.loading && !p) return <Loading />;
  if (!p) return <Alert>{permit.error}</Alert>;
  const ownRequest = !!me && p.requestedBy === me;
  return (
    <>
      <PageHeader title={p.number ? tl("Permit {number}", { number: p.number }) : tl("Permit (draft)")} subtitle={`${tl(PERMIT_KIND_LABEL[p.kind])} · ${p.location} · ${dateTime(p.validFrom)} – ${dateTime(p.validTo)}`} />
      <div className="toolbar"><PermitPhase p={p} /></div>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {p.phase === "Expired" && <Alert kind="warning">{tl("The permit window has ended. Stop the work and close the permit once the area is safe.")}</Alert>}
      {p.rejectReason && <Alert kind="info">{tl("Rejected: {rejectReason}", { rejectReason: p.rejectReason })}</Alert>}
      {p.cancelReason && <Alert kind="info">{tl("Cancelled: {cancelReason}", { cancelReason: p.cancelReason })}</Alert>}

      <div className="card"><div className="card-body">
        <dl className="meta-list" data-testid="permit-details">
          <dt>{tl("Work")}</dt><dd>{p.description}</dd>
          {p.equipmentName && <><dt>{tl("Equipment")}</dt><dd>{p.equipmentName}</dd></>}
          {p.workOrderNumber && <><dt>{tl("Work order")}</dt><dd>{p.workOrderNumber}</dd></>}
          <dt>{tl("Hazards")}</dt><dd>{p.hazards ?? "—"}</dd>
          <dt>{tl("Precautions")}</dt><dd>{p.precautions ?? "—"}</dd>
          {p.workers && <><dt>{tl("Workers")}</dt><dd>{p.workers}</dd></>}
          {p.requestedAt && <><dt>{tl("Requested")}</dt><dd>{dateTime(p.requestedAt)}</dd></>}
          {p.approvedAt && <><dt>{tl("Approved")}</dt><dd>{dateTime(p.approvedAt)}{p.approvalNote ? ` · ${p.approvalNote}` : ""}</dd></>}
          {p.closedAt && <><dt>{tl("Closed")}</dt><dd>{dateTime(p.closedAt)} · {p.closureNote}</dd></>}
        </dl>
      </div></div>

      <div className="card"><div className="card-body">
        {canManage && p.status === "Draft" && <Button variant="primary" busy={act.busy} onClick={() => post("request", undefined, tl("Permit requested."))}>{tl("Request approval")}</Button>}
        {canApprove && p.status === "Requested" && (ownRequest
          ? <Alert kind="info">{tl("You requested this permit, so someone else must approve it.")}</Alert>
          : (
            <div className="toolbar">
              <input aria-label={tl("Approval note")} placeholder={tl("Note (gas test result, checks done…)")} value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
              <Button variant="primary" busy={act.busy} onClick={() => post("approve", { note: note || null }, tl("Permit approved."))}>{tl("Approve")}</Button>
              <input aria-label={tl("Reject reason")} placeholder={tl("Reason to reject")} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
              <Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => post("reject", { reason }, tl("Permit rejected."))}>{tl("Reject")}</Button>
            </div>))}
        {canManage && p.status === "Approved" && (
          <div className="toolbar">
            <input aria-label={tl("Closure note")} placeholder={tl("Work finished, area checked and safe")} value={closure} maxLength={1000} onChange={(e) => setClosure(e.target.value)} />
            <Button variant="primary" busy={act.busy} disabled={!closure.trim()} onClick={() => post("close", { note: closure }, tl("Permit closed."))}>{tl("Close permit")}</Button>
          </div>
        )}
        {canManage && (p.status === "Draft" || p.status === "Requested" || (p.status === "Approved" && p.phase === "Pending")) && (
          <div className="toolbar">
            <input aria-label={tl("Cancel reason")} placeholder={tl("Reason to cancel")} value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
            <Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => post("cancel", { reason }, tl("Permit cancelled."))}>{tl("Cancel permit")}</Button>
          </div>
        )}
      </div></div>
    </>
  );
}
