"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { TdsChallan } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { TdsChallanForm } from "@/components/TdsChallanForm";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

export default function TdsChallanDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: x, error, loading, setData, reload } = useApi<TdsChallan>(`${c.base}/tds-challans/${id}`);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [editing, setEditing] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !x) return <Loading />;
  if (error || !x) return <Alert>{error ?? tl("Challan not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (r: TdsChallan) => string) => act.run(async () => {
    const r = await docAction<TdsChallan>(`${c.base}/tds-challans/${x.id}/${action}`, body);
    setData(r); setDialog(null); setNotice(msg?.(r) ?? null);
  });
  if (editing) return (
    <>
      <PageHeader title={tl("Edit {number}", { number: x.number ?? "" })} />
      <TdsChallanForm existing={x} onSaved={() => { setEditing(false); void reload(); }} />
    </>
  );
  const isMaker = x.createdBy === me?.user.id;
  const posted = x.status === "Posted";
  const from = c.accounts.find((a) => a.id === x.paidFromAccountId);
  return (
    <>
      <PageHeader title={x.number ?? tl("TDS challan")} subtitle={<><StatusBadge status={x.status} />{" "}{tl(" For")}{" "}{x.periodMonth.slice(0, 7)} · {date(x.challanDate)} · {money(x.amount)}</>}
        actions={<>
          {x.status === "Draft" && c.has("tds.deposit") && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (r) => (r.status === "Posted" ? tl("Challan posted.") : tl("Submitted for approval.")))}>
              {c.company.requirePaymentApproval ? tl("Submit for approval") : tl("Post challan")}</Button>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
          </>}
          {x.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => tl("Approved and posted."))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {((!posted && x.status !== "Cancelled" && c.has("tds.deposit")) || (posted && c.has("payments.approve"))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel challan")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {x.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user.")}</Alert>}
      {x.rejectionReason && x.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{x.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{tl("Sections")}</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Section")}</th><th className="num">{tl("Amount")}</th></tr></thead>
            <tbody>{x.lines.map((l) => <tr key={l.id}><td className="mono">{l.sectionCode}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td>{tl("Total")}</td><td className="num"><strong>{money(x.amount)}</strong></td></tr></tfoot>
          </table></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Details")}</h2>
          <dl className="meta-list">
            <dt>{tl("Paid from")}</dt><dd>{from ? `${from.code} · ${from.name}` : ""}</dd>
            <dt>{tl("BSR code")}</dt><dd className="mono">{x.bsrCode ?? "—"}</dd>
            <dt>{tl("Challan serial")}</dt><dd className="mono">{x.challanSerial ?? "—"}</dd>
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(x.createdAt)}</dd>
            {x.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(x.approvedAt)}</dd></>}
          </dl>
          {x.notes && <p>{x.notes}</p>}
          <p><JournalLink id={x.journalId} /></p>
        </div></div>
      </div>
      <ReasonModal title={tl("Reject challan")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={x.challanDate} what="challan"
        onConfirm={(body) => void call("cancel", body, () => tl("Challan cancelled."))} />
      <div className="no-print"><Attachments entityType="TdsChallan" entityId={id} /></div>
    </>
  );
}
