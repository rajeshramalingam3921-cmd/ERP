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
import { useT } from "@/lib/i18n";

const CHANGE_TONE = { Added: "good", Removed: "bad", Changed: "warn", Same: "neutral" } as const;

export default function EngineeringChangePage() {
  const tl = useT();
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
    if (ask.kind === "approve") void post("approve", { note: ask.text || null }, tl("Change approved."));
    else if (ask.kind === "reject") void post("reject", { reason: ask.text }, tl("Change rejected."));
    else void post("cancel", { reason: ask.text }, tl("Change cancelled."));
  };
  return (
    <>
      <PageHeader title={tl("Engineering change {number}", { number: e.number ?? "" })} subtitle={e.title}
        actions={<div className="row gap-sm">
          {manage && e.status === "Draft" && <Button variant="primary" busy={act.busy} onClick={() => void post("submit", undefined, tl("Submitted for approval."))}>{tl("Submit for approval")}</Button>}
          {approve && e.status === "Submitted" && <>
            <Button variant="primary" onClick={() => setAsk({ kind: "approve", text: "" })}>{tl("Approve")}</Button>
            <Button variant="danger" onClick={() => setAsk({ kind: "reject", text: "" })}>{tl("Reject")}</Button></>}
          {manage && e.status === "Approved" && !e.stale && <Button variant="primary" busy={act.busy}
            onClick={() => void post("implement", undefined, tl("Implemented: the BOM has a new revision."))}>{tl("Implement")}</Button>}
          {manage && ["Draft", "Submitted", "Approved"].includes(e.status) && <Button variant="danger" onClick={() => setAsk({ kind: "cancel", text: "" })}>{tl("Cancel change")}</Button>}
        </div>} />
      <Alert>{ask ? null : act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {e.stale && ["Draft", "Submitted", "Approved"].includes(e.status) &&
        <Alert kind="warning">{tl("The BOM moved to revision {currentBomRevision} after this change was raised against revision {baseRevision}. It cannot be implemented; cancel it and raise a new one.", { currentBomRevision: e.currentBomRevision, baseRevision: e.baseRevision })}</Alert>}
      <div className="card">
        <dl className="form-grid">
          <div><dt>{tl("Status")}</dt><dd><Badge tone={ECO_STATUS[e.status].tone}>{ECO_STATUS[e.status].label}</Badge></dd></div>
          <div><dt>{tl("BOM")}</dt><dd><Link href={`${c.path}/boms/${e.bomId}/versions`}>{e.bomCode}</Link> · {e.finishedCode}</dd></div>
          <div><dt>{tl("Against revision")}</dt><dd>{e.baseRevision}{e.resultingRevision && <> → {e.resultingRevision}</>}</dd></div>
          <div><dt>{tl("Priority")}</dt><dd>{e.priority === "Urgent" ? <Badge tone="bad">{tl("Urgent")}</Badge> : tl("Normal")}</dd></div>
          <div><dt>{tl("Effective from")}</dt><dd>{date(e.effectiveDate)}</dd></div>
          <div><dt>{tl("Output quantity")}</dt><dd>{qtyFmt(e.currentOutputQuantity)}{e.proposedOutputQuantity !== e.currentOutputQuantity && <> → <strong>{qtyFmt(e.proposedOutputQuantity)}</strong></>}</dd></div>
          {e.submittedAt && <div><dt>{tl("Submitted")}</dt><dd>{dateTime(e.submittedAt)}</dd></div>}
          {e.decidedAt && <div><dt>{tl("Decided")}</dt><dd>{dateTime(e.decidedAt)}</dd></div>}
          {e.implementedAt && <div><dt>{tl("Implemented")}</dt><dd>{dateTime(e.implementedAt)}</dd></div>}
        </dl>
        <p><strong>{tl("Reason:")}</strong> {e.reason}</p>
        {e.decisionNote && <p><strong>{tl("Note:")}</strong> {e.decisionNote}</p>}
        {e.status === "Submitted" && <p className="small muted">{tl("Someone other than the person who submitted it must approve.")}</p>}
      </div>
      <div className="card">
        <h3>{e.status === "Implemented" ? tl("Changes against revision {baseRevision}", { baseRevision: e.baseRevision }) : tl("Changes against the current BOM")}</h3>
        <div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Component")}</th><th>{tl("Change")}</th><th className="num">{tl("Current qty")}</th><th className="num">{tl("Proposed qty")}</th><th className="num">{tl("Current scrap %")}</th><th className="num">{tl("Proposed scrap %")}</th></tr></thead>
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
      <Modal title={ask?.kind === "approve" ? tl("Approve change") : ask?.kind === "reject" ? tl("Reject change") : tl("Cancel change")} open={ask !== null} onClose={() => setAsk(null)}
        footer={<><Button onClick={() => setAsk(null)}>{tl("Back")}</Button>
          <Button variant={ask?.kind === "approve" ? "primary" : "danger"} busy={act.busy} onClick={decide}>{ask?.kind === "approve" ? tl("Approve") : ask?.kind === "reject" ? tl("Reject") : tl("Cancel change")}</Button></>}>
        {ask && <div className="stack"><Alert>{act.error}</Alert>
          <Field label={ask.kind === "approve" ? tl("Note") : tl("Reason")} required={ask.kind !== "approve"}>
            <input value={ask.text} maxLength={500} onChange={(ev) => setAsk({ ...ask, text: ev.target.value })} /></Field></div>}
      </Modal>
    </>
  );
}
