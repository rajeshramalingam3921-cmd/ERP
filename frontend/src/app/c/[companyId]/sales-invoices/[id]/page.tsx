"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Customer, CustomerNote, Paged, SalesInvoice } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { SalesInvoiceForm } from "@/components/SalesInvoiceForm";
import { TaxDocument } from "@/components/TaxDocument";
import { EInvoicePanel } from "@/components/EInvoicePanel";
import { PdfButton } from "@/components/ExportButtons";
import { Attachments } from "@/components/Attachments";
import { usePrintInEnglish, useT } from "@/lib/i18n";

export default function SalesInvoiceDetail() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const { data: inv, error, loading, setData, reload } = useApi<SalesInvoice>(`${c.base}/sales-invoices/${id}`, { written: true });
  const { data: customer } = useApi<Customer>(inv && c.has("customers.view") ? `${c.base}/customers/${inv.customerId}` : null);
  const { data: notes } = useApi<Paged<CustomerNote>>(`${c.base}/customer-notes${qs({ invoiceId: id, pageSize: 100 })}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !inv) return <Loading />;
  if (error || !inv) return <Alert>{error ?? tl("Invoice not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SalesInvoice) => string) => act.run(async () => {
    const x = await docAction<SalesInvoice>(`${c.base}/sales-invoices/${inv.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title="Edit draft invoice" actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <SalesInvoiceForm existing={inv} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />
  </>;
  const isMaker = inv.createdBy === me?.user.id;
  const posted = inv.status === "Posted";
  const canInvoice = c.has("sales.invoice");
  return (
    <>
      <PageHeader title={inv.number ?? tl("Draft invoice")} subtitle={<><StatusBadge status={inv.status} /> &nbsp;{inv.customerName} · {date(inv.invoiceDate)}</>}
        actions={<>
          {inv.status === "Draft" && canInvoice && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, (x) => (x.status === "Posted" ? tl("Invoice {number} posted.", { number: x.number }) : tl("Over the credit limit: sent for approval.")))}>{tl("Post invoice")}</Button>
          </>}
          {inv.status === "PendingApproval" && c.has("sales.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => tl("Approved; invoice {number} posted.", { number: x.number }))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {posted && inv.outstanding > 0 && c.has("receipts.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/customer-receipts/new?customer=${inv.customerId}&invoice=${inv.id}`)}>{tl("Record receipt")}</Button>}
          {posted && canInvoice && <Button onClick={() => router.push(`${c.path}/customer-notes/new?invoice=${inv.id}`)}>{tl("Credit / debit note")}</Button>}
          {((["Draft", "PendingApproval"].includes(inv.status) && canInvoice) || (posted && c.has("sales.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel invoice")}</Button>}
          <PdfButton path={`${c.base}/sales-invoices/${inv.id}/pdf`} name={`invoice_${(inv.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {inv.creditHoldNote && inv.status === "PendingApproval" && <Alert kind="warning"><strong>{tl("Credit hold:")}</strong> {inv.creditHoldNote}</Alert>}
      {inv.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user with sales approval rights.")}</Alert>}
      {inv.rejectionReason && inv.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{inv.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <TaxDocument title={inv.status === "Posted" || inv.status === "Cancelled" ? tl("Tax invoice") : tl("Draft — not a tax invoice")} number={inv.number} docDate={inv.invoiceDate}
            branchId={inv.branchId} customer={customer} customerName={inv.customerName} billing={inv.billingAddress} shipping={inv.shippingAddress}
            placeOfSupply={inv.placeOfSupplyState} doc={inv} amountInWords={inv.amountInWords}
            extra={<>{tl("Due {date}", { date: date(inv.dueDate) })}{inv.customerPoNumber && <>{" "}{tl("· your PO {number}", { number: inv.customerPoNumber })}</>}</>}
            lines={inv.lines.map((l) => ({ id: l.id, lineNo: l.lineNo, description: l.description, hsnCode: l.hsnCode, quantity: l.quantity, uom: l.uom, rate: l.rate,
              discountPercent: l.discountPercent, taxableAmount: l.taxableAmount, gstRate: l.gstRate, cgst: l.cgst, sgst: l.sgst, igst: l.igst }))}
            notes={inv.notes} />
        </div>
        <div className="card no-print"><div className="card-body">
          <h2>{tl("Settlement")}</h2>
          <dl className="meta-list">
            <dt>{tl("Invoice total")}</dt><dd>{money(inv.totalAmount)}</dd>
            {posted && <>
              {inv.debitedAmount > 0 && <><dt>{tl("Debit notes")}</dt><dd>+ {money(inv.debitedAmount)}</dd></>}
              {inv.creditedAmount > 0 && <><dt>{tl("Credit notes")}</dt><dd>− {money(inv.creditedAmount)}</dd></>}
              <dt>{tl("Received")}</dt><dd>− {money(inv.receivedAmount)}</dd>
              <dt>{tl("Outstanding")}</dt><dd><strong>{money(inv.outstanding)}</strong></dd>
            </>}
            <dt>{tl("Due date")}</dt><dd>{date(inv.dueDate)}</dd>
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(inv.createdAt)}</dd>
            {inv.approvedAt && <><dt>{tl("Credit approved")}</dt><dd className="small">{dateTime(inv.approvedAt)}</dd></>}
          </dl>
          <p><JournalLink id={inv.journalId} /></p>
          <p><Link href={`${c.path}/reports/customer-ledger?customer=${inv.customerId}`}>{tl("Customer ledger")}</Link></p>
          {notes && notes.items.length > 0 && <>
            <h3>{tl("Notes against this invoice")}</h3>
            <ul style={{ paddingLeft: 18 }}>{notes.items.map((n) => <li key={n.id}><Link href={`${c.path}/customer-notes/${n.id}`}>{n.number ?? (n.kind === "CreditNote" ? tl("Draft credit note") : tl("Draft debit note"))}</Link>
              {" "}<StatusBadge status={n.status} /> {money(n.totalAmount)}</li>)}</ul>
          </>}
        </div></div>
      </div>
      {(posted || inv.status === "Cancelled") && <EInvoicePanel invoiceId={inv.id} posted={posted} onChanged={() => void reload()} />}
      <ReasonModal title={tl("Reject invoice")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={inv.invoiceDate} what="invoice"
        onConfirm={(body) => void call("cancel", body, () => tl("Invoice cancelled."))} />
      <div className="no-print"><Attachments entityType="SalesInvoice" entityId={id} /></div>
    </>
  );
}
