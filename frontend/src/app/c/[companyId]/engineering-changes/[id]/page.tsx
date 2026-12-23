"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { ECO_STATUS, type Eco } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";

const CHANGE_TONE = { Added: "good", Removed: "bad", Changed: "warn", Same: "neutral" } as const;

export default function EngineeringChangePage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const url = `${c.base}/engineering-changes/${id}`;
  const { data: e, error, loading, setData } = useApi<Eco>(url);
  const act = useAction();
  const [ask, setAsk] = useState<{ kind: "approve" | "reject" | "cancel"; text: string } | null>(null);
  const post = (path: string, body: object | undefined, msg: string) =>
    act.run(async () => { setData(await api<Eco>(`${url}/${path}`, { method: "POST", body })); setAsk(null); }, msg);
  if (loading && !e) return <Loading />;
  if (!e) return <Alert>{error}</Alert>;
  const manage = c.has("plm.manage"), approve = c.has("plm.approve");
  const decide = () => {
    if (!ask) return;
    if (ask.kind === "approve") void post("approve", { note: ask.text || null }, "Change approved.");
    else if (ask.kind === "reject") void post("reject", { reason: ask.text }, "Change rejected.");
    else void post("cancel", { reason: ask.text }, "Change cancelled.");
  };
  return (
    <>
      <PageHeader title={`Engineering change ${e.number ?? ""}`} subtitle={e.title}
        actions={<div className="row gap-sm">
          {manage && e.status === "Draft" && <Button variant="primary" busy={act.busy} onClick={() => void post("submit", undefined, "Submitted for approval.")}>Submit for approval</Button>}
          {approve && e.status === "Submitted" && <>
            <Button variant="primary" onClick={() => setAsk({ kind: "approve", text: "" })}>Approve</Button>
            <Button variant="danger" onClick={() => setAsk({ kind: "reject", text: "" })}>Reject</Button></>}
          {manage && e.status === "Approved" && !e.stale && <Button variant="primary" busy={act.busy}
            onClick={() => void post("implement", undefined, "Implemented: the BOM has a new revision.")}>Implement</Button>}
          {manage && ["Draft", "Submitted", "Approved"].includes(e.status) && <Button variant="danger" onClick={() => setAsk({ kind: "cancel", text: "" })}>Cancel change</Button>}
        </div>} />
      <Alert>{ask ? null : act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {e.stale && ["Draft", "Submitted", "Approved"].includes(e.status) &&
        <Alert kind="warning">The BOM moved to revision {e.currentBomRevision} after this change was raised against revision {e.baseRevision}. It cannot be implemented; cancel it and raise a new one.</Alert>}
      <div className="card">
        <dl className="form-grid">
          <div><dt>Status</dt><dd><Badge tone={ECO_STATUS[e.status].tone}>{ECO_STATUS[e.status].label}</Badge></dd></div>
          <div><dt>BOM</dt><dd><Link href={`${c.path}/boms/${e.bomId}/versions`}>{e.bomCode}</Link> · {e.finishedCode}</dd></div>
          <div><dt>Against revision</dt><dd>{e.baseRevision}{e.resultingRevision && <> → {e.resultingRevision}</>}</dd></div>
          <div><dt>Priority</dt><dd>{e.priority === "Urgent" ? <Badge tone="bad">Urgent</Badge> : "Normal"}</dd></div>
          <div><dt>Effective from</dt><dd>{date(e.effectiveDate)}</dd></div>
          <div><dt>Output quantity</dt><dd>{qtyFmt(e.currentOutputQuantity)}{e.proposedOutputQuantity !== e.currentOutputQuantity && <> → <strong>{qtyFmt(e.proposedOutputQuantity)}</strong></>}</dd></div>
          {e.submittedAt && <div><dt>Submitted</dt><dd>{dateTime(e.submittedAt)}</dd></div>}
          {e.decidedAt && <div><dt>Decided</dt><dd>{dateTime(e.decidedAt)}</dd></div>}
          {e.implementedAt && <div><dt>Implemented</dt><dd>{dateTime(e.implementedAt)}</dd></div>}
        </dl>
        <p><strong>Reason:</strong> {e.reason}</p>
        {e.decisionNote && <p><strong>Note:</strong> {e.decisionNote}</p>}
        {e.status === "Submitted" && <p className="small muted">Someone other than the person who submitted it must approve.</p>}
      </div>
      <div className="card">
        <h3>Changes against {e.status === "Implemented" ? `revision ${e.baseRevision}` : "the current BOM"}</h3>
        <div className="table-wrap"><table className="table">
          <thead><tr><th>Component</th><th>Change</th><th className="num">Current qty</th><th className="num">Proposed qty</th><th className="num">Current scrap %</th><th className="num">Proposed scrap %</th></tr></thead>
          <tbody>{e.diff.map((d) => (
            <tr key={d.componentItemId}>
              <td><strong>{d.componentCode}</strong> · {d.componentName}</td>
              <td><Badge tone={CHANGE_TONE[d.change]}>{d.change}</Badge></td>
              <td className="num">{d.currentQuantity === null ? "—" : qtyFmt(d.currentQuantity)}</td>
              <td className="num">{d.proposedQuantity === null ? "—" : qtyFmt(d.proposedQuantity)}</td>
              <td className="num">{d.currentScrap ?? "—"}</td>
              <td className="num">{d.proposedScrap ?? "—"}</td>
            </tr>))}</tbody>
        </table></div>
      </div>
      <Modal title={ask?.kind === "approve" ? "Approve change" : ask?.kind === "reject" ? "Reject change" : "Cancel change"} open={ask !== null} onClose={() => setAsk(null)}
        footer={<><Button onClick={() => setAsk(null)}>Back</Button>
          <Button variant={ask?.kind === "approve" ? "primary" : "danger"} busy={act.busy} onClick={decide}>{ask?.kind === "approve" ? "Approve" : ask?.kind === "reject" ? "Reject" : "Cancel change"}</Button></>}>
        {ask && <div className="stack"><Alert>{act.error}</Alert>
          <Field label={ask.kind === "approve" ? "Note" : "Reason"} required={ask.kind !== "approve"}>
            <input value={ask.text} maxLength={500} onChange={(ev) => setAsk({ ...ask, text: ev.target.value })} /></Field></div>}
      </Modal>
    </>
  );
}
