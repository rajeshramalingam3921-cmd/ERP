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

export default function PermitPage() {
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
      <PageHeader title={`Permit ${p.number ?? "(draft)"}`} subtitle={`${PERMIT_KIND_LABEL[p.kind]} · ${p.location} · ${dateTime(p.validFrom)} – ${dateTime(p.validTo)}`} />
      <div className="toolbar"><PermitPhase p={p} /></div>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {p.phase === "Expired" && <Alert kind="warning">The permit window has ended. Stop the work and close the permit once the area is safe.</Alert>}
      {p.rejectReason && <Alert kind="info">Rejected: {p.rejectReason}</Alert>}
      {p.cancelReason && <Alert kind="info">Cancelled: {p.cancelReason}</Alert>}

      <div className="card"><div className="card-body">
        <dl className="meta-list" data-testid="permit-details">
          <dt>Work</dt><dd>{p.description}</dd>
          {p.equipmentName && <><dt>Equipment</dt><dd>{p.equipmentName}</dd></>}
          {p.workOrderNumber && <><dt>Work order</dt><dd>{p.workOrderNumber}</dd></>}
          <dt>Hazards</dt><dd>{p.hazards ?? "—"}</dd>
          <dt>Precautions</dt><dd>{p.precautions ?? "—"}</dd>
          {p.workers && <><dt>Workers</dt><dd>{p.workers}</dd></>}
          {p.requestedAt && <><dt>Requested</dt><dd>{dateTime(p.requestedAt)}</dd></>}
          {p.approvedAt && <><dt>Approved</dt><dd>{dateTime(p.approvedAt)}{p.approvalNote ? ` · ${p.approvalNote}` : ""}</dd></>}
          {p.closedAt && <><dt>Closed</dt><dd>{dateTime(p.closedAt)} · {p.closureNote}</dd></>}
        </dl>
      </div></div>

      <div className="card"><div className="card-body">
        {canManage && p.status === "Draft" && <Button variant="primary" busy={act.busy} onClick={() => post("request", undefined, "Permit requested.")}>Request approval</Button>}
        {canApprove && p.status === "Requested" && (ownRequest
          ? <Alert kind="info">You requested this permit, so someone else must approve it.</Alert>
          : (
            <div className="toolbar">
              <input aria-label="Approval note" placeholder="Note (gas test result, checks done…)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
              <Button variant="primary" busy={act.busy} onClick={() => post("approve", { note: note || null }, "Permit approved.")}>Approve</Button>
              <input aria-label="Reject reason" placeholder="Reason to reject" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
              <Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => post("reject", { reason }, "Permit rejected.")}>Reject</Button>
            </div>))}
        {canManage && p.status === "Approved" && (
          <div className="toolbar">
            <input aria-label="Closure note" placeholder="Work finished, area checked and safe" value={closure} maxLength={1000} onChange={(e) => setClosure(e.target.value)} />
            <Button variant="primary" busy={act.busy} disabled={!closure.trim()} onClick={() => post("close", { note: closure }, "Permit closed.")}>Close permit</Button>
          </div>
        )}
        {canManage && (p.status === "Draft" || p.status === "Requested" || (p.status === "Approved" && p.phase === "Pending")) && (
          <div className="toolbar">
            <input aria-label="Cancel reason" placeholder="Reason to cancel" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
            <Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => post("cancel", { reason }, "Permit cancelled.")}>Cancel permit</Button>
          </div>
        )}
      </div></div>
    </>
  );
}
