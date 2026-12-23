"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, MODE_LABEL } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { CustomerRefund } from "@/lib/p9AccountingTypes";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { CustomerRefundForm } from "@/components/AccountingDocForms";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

export default function CustomerRefundDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: r, error, loading, setData, reload } = useApi<CustomerRefund>(`${c.base}/customer-refunds/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? tl("Refund not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: CustomerRefund) => string) => act.run(async () => {
    const x = await docAction<CustomerRefund>(`${c.base}/customer-refunds/${r.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: r.number ?? "" })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <CustomerRefundForm customerId={r.customerId} existing={r} onSaved={() => { setEditing(false); setNotice("Saved."); void reload(); }} />
  </>;
  const isMaker = r.createdBy === me?.user.id || r.submittedBy === me?.user.id;
  const posted = r.status === "Posted";
  const canCreate = c.has("receipts.create");
  const sourcePath = r.source === "Receipt" ? `customer-receipts/${r.customerReceiptId}` : `customer-notes/${r.customerNoteId}`;
  const paidFrom = c.accounts.find((a) => a.id === r.paidFromAccountId);
  return (
    <>
      <PageHeader title={r.number ?? tl("Refund")} subtitle={<><StatusBadge status={r.status} />{" "}{tl("Refund to {customer} · {amount}", { customer: r.customerName, amount: money(r.amount) })}</>}
        actions={<>
          {r.status === "Draft" && canCreate && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? tl("Refund posted.") : tl("Submitted for approval.")))}>
              {c.company.requirePaymentApproval ? tl("Submit for approval") : tl("Post refund")}</Button>
          </>}
          {r.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => tl("Approved; refund posted."))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(r.status) && canCreate) || (posted && c.has("payments.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel refund")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user with payment approval rights.")}</Alert>}
      {r.rejectionReason && r.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{r.rejectionReason}</Alert>}
      <div className="card"><div className="card-body">
        <dl className="meta-list">
          <dt>{tl("Date")}</dt><dd>{date(r.refundDate)}</dd>
          <dt>{tl("Customer")}</dt><dd>{r.customerName}</dd>
          <dt>{tl("Refund of")}</dt><dd>{r.source === "Receipt" ? tl("Receipt") : tl("Credit note")} <Link href={`${c.path}/${sourcePath}`}>{r.sourceNumber}</Link></dd>
          <dt>{tl("Paid from")}</dt><dd>{paidFrom ? `${paidFrom.code} · ${paidFrom.name}` : ""}</dd>
          <dt>{tl("Mode")}</dt><dd>{tl(MODE_LABEL[r.mode] ?? r.mode)}{r.reference && ` · ${r.reference}`}</dd>
          <dt>{tl("Amount")}</dt><dd><strong>{money(r.amount)}</strong></dd>
          {r.notes && <><dt>{tl("Notes")}</dt><dd>{r.notes}</dd></>}
          <dt>{tl("Created")}</dt><dd className="small">{dateTime(r.createdAt)}</dd>
          {r.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(r.approvedAt)}</dd></>}
        </dl>
        <p><JournalLink id={r.journalId} /> &nbsp; <Link href={`${c.path}/reports/customer-ledger?customer=${r.customerId}`}>{tl("Customer ledger")}</Link></p>
      </div></div>
      <div className="no-print"><Attachments entityType="CustomerRefund" entityId={id} /></div>
      <ReasonModal title={tl("Reject refund")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={r.refundDate} what="refund"
        onConfirm={(body) => void call("cancel", body, () => tl("Refund cancelled."))} />
    </>
  );
}
