"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { dateTime, NOTE_REASON_LABEL } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Customer, CustomerNote, SalesInvoice } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { CustomerNoteForm } from "@/components/CustomerNoteForm";
import { PdfButton } from "@/components/ExportButtons";
import { TaxDocument } from "@/components/TaxDocument";
import { Attachments } from "@/components/Attachments";

export default function CustomerNoteDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: n, error, loading, setData, reload } = useApi<CustomerNote>(`${c.base}/customer-notes/${id}`);
  const { data: customer } = useApi<Customer>(n && c.has("customers.view") ? `${c.base}/customers/${n.customerId}` : null);
  const [editing, setEditing] = useState(false);
  const { data: invoice } = useApi<SalesInvoice>(n ? `${c.base}/sales-invoices/${n.salesInvoiceId}` : null);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !n) return <Loading />;
  if (error || !n) return <Alert>{error ?? "Note not found."}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: CustomerNote) => string) => act.run(async () => {
    const x = await docAction<CustomerNote>(`${c.base}/customer-notes/${n.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  const label = n.kind === "CreditNote" ? "Credit note" : "Debit note";
  if (editing) return <>
    <PageHeader title={`Edit draft ${label.toLowerCase()}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    {!invoice ? <Loading /> : <CustomerNoteForm invoice={invoice} existing={n} onSaved={() => { setEditing(false); setNotice("Saved."); void reload(); }} />}
  </>;
  const isMaker = n.createdBy === me?.user.id;
  const posted = n.status === "Posted";
  const canInvoice = c.has("sales.invoice");
  const billed = new Map((invoice?.lines ?? []).map((l) => [l.id, l]));
  return (
    <>
      <PageHeader title={n.number ?? `Draft ${label.toLowerCase()}`}
        subtitle={<><StatusBadge status={n.status} /> &nbsp;{label} · {n.customerName} · against <Link href={`${c.path}/sales-invoices/${n.salesInvoiceId}`}>{n.invoiceNumber}</Link> · {NOTE_REASON_LABEL[n.reason]}{n.reasonText && ` — ${n.reasonText}`}</>}
        actions={<>
          <PdfButton path={`${c.base}/customer-notes/${n.id}/pdf`} name={`customer-note_${(n.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {n.status === "Draft" && canInvoice && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? `${label} ${x.number} posted.` : "Submitted for approval."))}>
              {n.kind === "CreditNote" ? "Submit for approval" : "Post debit note"}</Button>
          </>}
          {n.status === "PendingApproval" && c.has("sales.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => `Approved; ${label.toLowerCase()} ${x.number} posted.`)}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(n.status) && canInvoice) || (posted && c.has("sales.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel note</Button>}
          <Button variant="ghost" onClick={() => window.print()}>Print / PDF</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {n.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user with sales approval rights.</Alert>}
      {n.rejectionReason && n.status === "Draft" && <Alert kind="warning">Returned by approver: {n.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <TaxDocument title={posted || n.status === "Cancelled" ? label : `Draft — not a ${label.toLowerCase()}`} number={n.number} docDate={n.noteDate} branchId={n.branchId}
            customer={customer} customerName={n.customerName} placeOfSupply={invoice?.placeOfSupply ?? null} doc={n} amountInWords={n.amountInWords}
            extra={<>Against invoice {n.invoiceNumber}{invoice && <> dated {invoice.invoiceDate}</>}</>}
            lines={n.lines.map((l) => ({ id: l.id, lineNo: l.lineNo, description: l.description, hsnCode: billed.get(l.salesInvoiceLineId)?.hsnCode ?? null, quantity: l.quantity,
              uom: billed.get(l.salesInvoiceLineId)?.uom ?? "", rate: l.rate, taxableAmount: l.taxableAmount, gstRate: l.gstRate, cgst: l.cgst, sgst: l.sgst, igst: l.igst }))}
            notes={n.notes} />
        </div>
        <div className="card no-print"><div className="card-body">
          <h2>Details</h2>
          <dl className="meta-list">
            <dt>Reason</dt><dd>{NOTE_REASON_LABEL[n.reason]}</dd>
            {n.warehouseCode && <><dt>Returned to</dt><dd className="mono">{n.warehouseCode}</dd></>}
            <dt>Created</dt><dd className="small">{dateTime(n.createdAt)}</dd>
            {n.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(n.approvedAt)}</dd></>}
          </dl>
          <p><JournalLink id={n.journalId} /></p>
        </div></div>
      </div>
      {n.kind === "CreditNote" && n.reason === "SalesReturn" && <div className="no-print"><DocumentMovements sourceType="CustomerNote" sourceId={n.id} refreshKey={n.status} /></div>}
      <ReasonModal title={`Reject ${label.toLowerCase()}`} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => "Returned to the maker as a draft.")} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={n.noteDate} what="note"
        onConfirm={(body) => void call("cancel", body, () => "Note cancelled.")} />
      <div className="no-print"><Attachments entityType="CustomerNote" entityId={id} /></div>
    </>
  );
}
