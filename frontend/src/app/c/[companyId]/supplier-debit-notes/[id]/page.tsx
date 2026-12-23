"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { SupplierInvoice } from "@/lib/types";
import { DEBIT_NOTE_REASON_LABEL, type SupplierDebitNote } from "@/lib/p9AccountingTypes";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { SupplierDebitNoteForm } from "@/components/AccountingDocForms";
import { Attachments } from "@/components/Attachments";
import { rich, useT } from "@/lib/i18n";

export default function SupplierDebitNoteDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: n, error, loading, setData, reload } = useApi<SupplierDebitNote>(`${c.base}/supplier-debit-notes/${id}`);
  const { data: invoice } = useApi<SupplierInvoice>(n ? `${c.base}/supplier-invoices/${n.supplierInvoiceId}` : null);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !n) return <Loading />;
  if (error || !n) return <Alert>{error ?? tl("Debit note not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SupplierDebitNote) => string) => act.run(async () => {
    const x = await docAction<SupplierDebitNote>(`${c.base}/supplier-debit-notes/${n.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title="Edit draft debit note" actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    {!invoice ? <Loading /> : <SupplierDebitNoteForm invoice={invoice} existing={n} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />}
  </>;
  const isMaker = n.createdBy === me?.user.id;
  const posted = n.status === "Posted";
  const canCreate = c.has("purchase.invoice");
  const accName = (aid: string) => { const a = c.accounts.find((x) => x.id === aid); return a ? `${a.code} · ${a.name}` : ""; };
  return (
    <>
      <PageHeader title={n.number ?? tl("Draft debit note")}
        subtitle={<><StatusBadge status={n.status} /> &nbsp;{tl(DEBIT_NOTE_REASON_LABEL[n.reason])} · {n.supplierName}{" "}{rich(tl("· against {invoice} (bill {bill})", { bill: n.supplierInvoiceNumber }), { invoice: <Link href={`${c.path}/supplier-invoices/${n.supplierInvoiceId}`}>{n.invoiceNumber}</Link> })}{n.reasonText && ` — ${n.reasonText}`}</>}
        actions={<>
          {n.status === "Draft" && canCreate && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? tl("Debit note {number} posted.", { number: x.number }) : tl("Submitted for approval.")))}>
              {c.company.requirePurchaseApproval ? tl("Submit for approval") : tl("Post debit note")}</Button>
          </>}
          {n.status === "PendingApproval" && c.has("purchase.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => tl("Approved; debit note {number} posted.", { number: x.number }))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(n.status) && canCreate) || (posted && c.has("purchase.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel note")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {n.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user with purchase approval rights.")}</Alert>}
      {n.rejectionReason && n.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{n.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>{tl("Description")}</th><th>{tl("Ledger")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("GST %")}</th><th className="num">{tl("Taxable")}</th>{posted && n.reason === "PurchaseReturn" && <th className="num">{tl("Stock cost")}</th>}</tr></thead>
            <tbody>{n.lines.map((l) => (
              <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}{l.serialNos && l.serialNos.length > 0 && <div className="muted small">{tl("Serials:")}{" "}{l.serialNos.join(", ")}</div>}</td><td className="small">{accName(l.accountId)}</td><td className="num">{qtyFmt(l.quantity)}</td>
                <td className="num">{money(l.rate)}</td><td className="num">{l.gstRate}</td><td className="num">{money(l.taxableAmount)}</td>
                {posted && n.reason === "PurchaseReturn" && <td className="num">{l.costValue ? money(l.costValue) : "—"}</td>}</tr>
            ))}</tbody>
            <tfoot>
              <tr><td colSpan={6}>{tl("Taxable value")}</td><td className="num">{money(n.taxableAmount)}</td></tr>
              {n.isInterState ? <tr><td colSpan={6}>{tl("IGST reversed")}</td><td className="num">{money(n.igst)}</td></tr> : <>
                <tr><td colSpan={6}>{tl("CGST reversed")}</td><td className="num">{money(n.cgst)}</td></tr>
                <tr><td colSpan={6}>{tl("SGST reversed")}</td><td className="num">{money(n.sgst)}</td></tr></>}
              <tr><td colSpan={6}>{tl("Note total")}</td><td className="num"><strong>{money(n.totalAmount)}</strong></td></tr>
              {n.tdsAmount > 0 && <>
                <tr><td colSpan={6}>{tl("Less TDS reversed")}</td><td className="num">−{money(n.tdsAmount)}</td></tr>
                <tr><td colSpan={6}>{tl("Payable reduced by")}</td><td className="num"><strong>{money(n.payableAmount)}</strong></td></tr>
              </>}
            </tfoot>
          </table></div>
          {n.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {n.notes}</div>}
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Details")}</h2>
          <dl className="meta-list">
            <dt>{tl("Note date")}</dt><dd>{date(n.noteDate)}</dd>
            {n.warehouseCode && <><dt>{tl("Returned from")}</dt><dd className="mono">{n.warehouseCode}</dd></>}
            {invoice && <><dt>{tl("Bill outstanding")}</dt><dd>{money(invoice.outstanding)}</dd></>}
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(n.createdAt)}</dd>
            {n.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(n.approvedAt)}</dd></>}
          </dl>
          <p><JournalLink id={n.journalId} /></p>
        </div></div>
      </div>
      {n.reason === "PurchaseReturn" && <DocumentMovements sourceType="SupplierDebitNote" sourceId={n.id} refreshKey={n.status} />}
      <div className="no-print"><Attachments entityType="SupplierDebitNote" entityId={id} /></div>
      <ReasonModal title={tl("Reject debit note")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={n.noteDate} what="debit note"
        onConfirm={(body) => void call("cancel", body, () => tl("Debit note cancelled."))} />
    </>
  );
}
