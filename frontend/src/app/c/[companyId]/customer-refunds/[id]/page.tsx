"use client";
import Link from "next/link";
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

export default function CustomerRefundDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: r, error, loading, setData, reload } = useApi<CustomerRefund>(`${c.base}/customer-refunds/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? "Refund not found."}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: CustomerRefund) => string) => act.run(async () => {
    const x = await docAction<CustomerRefund>(`${c.base}/customer-refunds/${r.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title={`Edit ${r.number}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    <CustomerRefundForm customerId={r.customerId} existing={r} onSaved={() => { setEditing(false); setNotice("Saved."); void reload(); }} />
  </>;
  const isMaker = r.createdBy === me?.user.id || r.submittedBy === me?.user.id;
  const posted = r.status === "Posted";
  const canCreate = c.has("receipts.create");
  const sourcePath = r.source === "Receipt" ? `customer-receipts/${r.customerReceiptId}` : `customer-notes/${r.customerNoteId}`;
  const paidFrom = c.accounts.find((a) => a.id === r.paidFromAccountId);
  return (
    <>
      <PageHeader title={r.number ?? "Refund"} subtitle={<><StatusBadge status={r.status} /> &nbsp;Refund to {r.customerName} · {money(r.amount)}</>}
        actions={<>
          {r.status === "Draft" && canCreate && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? "Refund posted." : "Submitted for approval."))}>
              {c.company.requirePaymentApproval ? "Submit for approval" : "Post refund"}</Button>
          </>}
          {r.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => "Approved; refund posted.")}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(r.status) && canCreate) || (posted && c.has("payments.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel refund</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user with payment approval rights.</Alert>}
      {r.rejectionReason && r.status === "Draft" && <Alert kind="warning">Returned by approver: {r.rejectionReason}</Alert>}
      <div className="card"><div className="card-body">
        <dl className="meta-list">
          <dt>Date</dt><dd>{date(r.refundDate)}</dd>
          <dt>Customer</dt><dd>{r.customerName}</dd>
          <dt>Refund of</dt><dd>{r.source === "Receipt" ? "Receipt" : "Credit note"} <Link href={`${c.path}/${sourcePath}`}>{r.sourceNumber}</Link></dd>
          <dt>Paid from</dt><dd>{paidFrom ? `${paidFrom.code} · ${paidFrom.name}` : ""}</dd>
          <dt>Mode</dt><dd>{MODE_LABEL[r.mode] ?? r.mode}{r.reference && ` · ${r.reference}`}</dd>
          <dt>Amount</dt><dd><strong>{money(r.amount)}</strong></dd>
          {r.notes && <><dt>Notes</dt><dd>{r.notes}</dd></>}
          <dt>Created</dt><dd className="small">{dateTime(r.createdAt)}</dd>
          {r.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(r.approvedAt)}</dd></>}
        </dl>
        <p><JournalLink id={r.journalId} /> &nbsp; <Link href={`${c.path}/reports/customer-ledger?customer=${r.customerId}`}>Customer ledger</Link></p>
      </div></div>
      <div className="no-print"><Attachments entityType="CustomerRefund" entityId={id} /></div>
      <ReasonModal title="Reject refund" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => "Returned to the maker as a draft.")} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={r.refundDate} what="refund"
        onConfirm={(body) => void call("cancel", body, () => "Refund cancelled.")} />
    </>
  );
}
