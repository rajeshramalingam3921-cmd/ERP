"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { CONTRA_KIND_LABEL, type ContraVoucher } from "@/lib/p9AccountingTypes";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { ContraVoucherForm } from "@/components/AccountingDocForms";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

export default function ContraVoucherDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: v, error, loading, setData, reload } = useApi<ContraVoucher>(`${c.base}/contra-vouchers/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !v) return <Loading />;
  if (error || !v) return <Alert>{error ?? tl("Contra voucher not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: ContraVoucher) => string) => act.run(async () => {
    const x = await docAction<ContraVoucher>(`${c.base}/contra-vouchers/${v.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: v.number ?? "" })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <ContraVoucherForm existing={v} onSaved={() => { setEditing(false); setNotice("Saved."); void reload(); }} />
  </>;
  const isMaker = v.createdBy === me?.user.id || v.submittedBy === me?.user.id;
  const posted = v.status === "Posted";
  const canCreate = c.has("payments.create");
  return (
    <>
      <PageHeader title={v.number ?? tl("Contra voucher")} subtitle={<><StatusBadge status={v.status} /> &nbsp;{tl(CONTRA_KIND_LABEL[v.kind])} · {money(v.amount)}</>}
        actions={<>
          {v.status === "Draft" && canCreate && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? "Posted." : tl("Submitted for approval.")))}>
              {c.company.requirePaymentApproval ? tl("Submit for approval") : tl("Post")}</Button>
          </>}
          {v.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => tl("Approved and posted."))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(v.status) && canCreate) || (posted && c.has("payments.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel voucher")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {v.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user with payment approval rights.")}</Alert>}
      {v.rejectionReason && v.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{v.rejectionReason}</Alert>}
      <div className="card"><div className="card-body">
        <dl className="meta-list">
          <dt>{tl("Date")}</dt><dd>{date(v.voucherDate)}</dd>
          <dt>{tl("From")}</dt><dd>{v.fromAccountName}</dd>
          <dt>{tl("To")}</dt><dd>{v.toAccountName}</dd>
          <dt>{tl("Amount")}</dt><dd><strong>{money(v.amount)}</strong></dd>
          {v.reference && <><dt>{tl("Reference")}</dt><dd>{v.reference}</dd></>}
          {v.notes && <><dt>{tl("Notes")}</dt><dd>{v.notes}</dd></>}
          <dt>{tl("Created")}</dt><dd className="small">{dateTime(v.createdAt)}</dd>
          {v.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(v.approvedAt)}</dd></>}
        </dl>
        <p><JournalLink id={v.journalId} /></p>
      </div></div>
      <div className="no-print"><Attachments entityType="ContraVoucher" entityId={id} /></div>
      <ReasonModal title={tl("Reject contra voucher")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={v.voucherDate} what="voucher"
        onConfirm={(body) => void call("cancel", body, () => tl("Voucher cancelled."))} />
    </>
  );
}
