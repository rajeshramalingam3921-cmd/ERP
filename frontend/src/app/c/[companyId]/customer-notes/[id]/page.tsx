"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { dateTime, NOTE_REASON_LABEL, date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Customer, CustomerNote, SalesInvoice } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { CustomerNoteForm } from "@/components/CustomerNoteForm";
import { PdfButton } from "@/components/ExportButtons";
import { TaxDocument } from "@/components/TaxDocument";
import { Attachments } from "@/components/Attachments";
import { rich, usePrintInEnglish, useT } from "@/lib/i18n";

export default function CustomerNoteDetail() {
  const tl = useT();
  usePrintInEnglish();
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
  if (error || !n) return <Alert>{error ?? tl("Note not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: CustomerNote) => string) => act.run(async () => {
    const x = await docAction<CustomerNote>(`${c.base}/customer-notes/${n.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  const credit = n.kind === "CreditNote";
  const label = credit ? tl("Credit note") : tl("Debit note");
  if (editing) return <>
    <PageHeader title={credit ? tl("Edit draft credit note") : tl("Edit draft debit note")} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    {!invoice ? <Loading /> : <CustomerNoteForm invoice={invoice} existing={n} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />}
  </>;
  const isMaker = n.createdBy === me?.user.id;
  const posted = n.status === "Posted";
  const canInvoice = c.has("sales.invoice");
  const billed = new Map((invoice?.lines ?? []).map((l) => [l.id, l]));
  return (
    <>
      <PageHeader title={n.number ?? (credit ? tl("Draft credit note") : tl("Draft debit note"))}
        subtitle={<><StatusBadge status={n.status} /> &nbsp;{label} · {n.customerName}{" "}{rich(tl("· against {invoice}"), { invoice: <Link href={`${c.path}/sales-invoices/${n.salesInvoiceId}`}>{n.invoiceNumber}</Link> })} · {tl(NOTE_REASON_LABEL[n.reason])}{n.reasonText && ` — ${n.reasonText}`}</>}
        actions={<>
          <PdfButton path={`${c.base}/customer-notes/${n.id}/pdf`} name={`customer-note_${(n.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {n.status === "Draft" && canInvoice && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? credit ? tl("Credit note {number} posted.", { number: x.number }) : tl("Debit note {number} posted.", { number: x.number }) : tl("Submitted for approval.")))}>
              {n.kind === "CreditNote" ? tl("Submit for approval") : tl("Post debit note")}</Button>
          </>}
          {n.status === "PendingApproval" && c.has("sales.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => credit ? tl("Approved; credit note {number} posted.", { number: x.number }) : tl("Approved; debit note {number} posted.", { number: x.number }))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(n.status) && canInvoice) || (posted && c.has("sales.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel note")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print / PDF")}</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {n.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user with sales approval rights.")}</Alert>}
      {n.rejectionReason && n.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{n.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <TaxDocument title={posted || n.status === "Cancelled" ? label : credit ? tl("Draft — not a credit note") : tl("Draft — not a debit note")} number={n.number} docDate={n.noteDate} branchId={n.branchId}
            customer={customer} customerName={n.customerName} placeOfSupply={invoice?.placeOfSupplyState ?? null} doc={n} amountInWords={n.amountInWords}
            extra={invoice ? tl("Against invoice {number} dated {date}", { number: n.invoiceNumber, date: date(invoice.invoiceDate) }) : tl("Against invoice {number}", { number: n.invoiceNumber })}
            lines={n.lines.map((l) => ({ id: l.id, lineNo: l.lineNo, description: l.description, hsnCode: billed.get(l.salesInvoiceLineId)?.hsnCode ?? null, quantity: l.quantity,
              uom: billed.get(l.salesInvoiceLineId)?.uom ?? "", rate: l.rate, taxableAmount: l.taxableAmount, gstRate: l.gstRate, cgst: l.cgst, sgst: l.sgst, igst: l.igst }))}
            notes={n.notes} />
        </div>
        <div className="card no-print"><div className="card-body">
          <h2>{tl("Details")}</h2>
          <dl className="meta-list">
            <dt>{tl("Reason")}</dt><dd>{tl(NOTE_REASON_LABEL[n.reason])}</dd>
            {n.warehouseCode && <><dt>{tl("Returned to")}</dt><dd className="mono">{n.warehouseCode}</dd></>}
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(n.createdAt)}</dd>
            {n.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(n.approvedAt)}</dd></>}
          </dl>
          <p><JournalLink id={n.journalId} /></p>
        </div></div>
      </div>
      {n.kind === "CreditNote" && n.reason === "SalesReturn" && <div className="no-print"><DocumentMovements sourceType="CustomerNote" sourceId={n.id} refreshKey={n.status} /></div>}
      <ReasonModal title={credit ? tl("Reject credit note") : tl("Reject debit note")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={n.noteDate} what="note"
        onConfirm={(body) => void call("cancel", body, () => tl("Note cancelled."))} />
      <div className="no-print"><Attachments entityType="CustomerNote" entityId={id} /></div>
    </>
  );
}
