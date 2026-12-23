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

export default function SupplierDebitNoteDetail() {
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
  if (error || !n) return <Alert>{error ?? "Debit note not found."}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SupplierDebitNote) => string) => act.run(async () => {
    const x = await docAction<SupplierDebitNote>(`${c.base}/supplier-debit-notes/${n.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title="Edit draft debit note" actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    {!invoice ? <Loading /> : <SupplierDebitNoteForm invoice={invoice} existing={n} onSaved={() => { setEditing(false); setNotice("Saved."); void reload(); }} />}
  </>;
  const isMaker = n.createdBy === me?.user.id;
  const posted = n.status === "Posted";
  const canCreate = c.has("purchase.invoice");
  const accName = (aid: string) => { const a = c.accounts.find((x) => x.id === aid); return a ? `${a.code} · ${a.name}` : ""; };
  return (
    <>
      <PageHeader title={n.number ?? "Draft debit note"}
        subtitle={<><StatusBadge status={n.status} /> &nbsp;{DEBIT_NOTE_REASON_LABEL[n.reason]} · {n.supplierName} · against <Link href={`${c.path}/supplier-invoices/${n.supplierInvoiceId}`}>{n.invoiceNumber}</Link> (bill {n.supplierInvoiceNumber}){n.reasonText && ` — ${n.reasonText}`}</>}
        actions={<>
          {n.status === "Draft" && canCreate && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? `Debit note ${x.number} posted.` : "Submitted for approval."))}>
              {c.company.requirePurchaseApproval ? "Submit for approval" : "Post debit note"}</Button>
          </>}
          {n.status === "PendingApproval" && c.has("purchase.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => `Approved; debit note ${x.number} posted.`)}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {((["Draft", "PendingApproval"].includes(n.status) && canCreate) || (posted && c.has("purchase.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel note</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {n.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user with purchase approval rights.</Alert>}
      {n.rejectionReason && n.status === "Draft" && <Alert kind="warning">Returned by approver: {n.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>Description</th><th>Ledger</th><th className="num">Qty</th><th className="num">Rate</th><th className="num">GST %</th><th className="num">Taxable</th>{posted && n.reason === "PurchaseReturn" && <th className="num">Stock cost</th>}</tr></thead>
            <tbody>{n.lines.map((l) => (
              <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}{l.serialNos && l.serialNos.length > 0 && <div className="muted small">Serials: {l.serialNos.join(", ")}</div>}</td><td className="small">{accName(l.accountId)}</td><td className="num">{qtyFmt(l.quantity)}</td>
                <td className="num">{money(l.rate)}</td><td className="num">{l.gstRate}</td><td className="num">{money(l.taxableAmount)}</td>
                {posted && n.reason === "PurchaseReturn" && <td className="num">{l.costValue ? money(l.costValue) : "—"}</td>}</tr>
            ))}</tbody>
            <tfoot>
              <tr><td colSpan={6}>Taxable value</td><td className="num">{money(n.taxableAmount)}</td></tr>
              {n.isInterState ? <tr><td colSpan={6}>IGST reversed</td><td className="num">{money(n.igst)}</td></tr> : <>
                <tr><td colSpan={6}>CGST reversed</td><td className="num">{money(n.cgst)}</td></tr>
                <tr><td colSpan={6}>SGST reversed</td><td className="num">{money(n.sgst)}</td></tr></>}
              <tr><td colSpan={6}>Note total</td><td className="num"><strong>{money(n.totalAmount)}</strong></td></tr>
              {n.tdsAmount > 0 && <>
                <tr><td colSpan={6}>Less TDS reversed</td><td className="num">−{money(n.tdsAmount)}</td></tr>
                <tr><td colSpan={6}>Payable reduced by</td><td className="num"><strong>{money(n.payableAmount)}</strong></td></tr>
              </>}
            </tfoot>
          </table></div>
          {n.notes && <div className="card-body"><strong>Notes:</strong> {n.notes}</div>}
        </div>
        <div className="card"><div className="card-body">
          <h2>Details</h2>
          <dl className="meta-list">
            <dt>Note date</dt><dd>{date(n.noteDate)}</dd>
            {n.warehouseCode && <><dt>Returned from</dt><dd className="mono">{n.warehouseCode}</dd></>}
            {invoice && <><dt>Bill outstanding</dt><dd>{money(invoice.outstanding)}</dd></>}
            <dt>Created</dt><dd className="small">{dateTime(n.createdAt)}</dd>
            {n.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(n.approvedAt)}</dd></>}
          </dl>
          <p><JournalLink id={n.journalId} /></p>
        </div></div>
      </div>
      {n.reason === "PurchaseReturn" && <DocumentMovements sourceType="SupplierDebitNote" sourceId={n.id} refreshKey={n.status} />}
      <div className="no-print"><Attachments entityType="SupplierDebitNote" entityId={id} /></div>
      <ReasonModal title="Reject debit note" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => "Returned to the maker as a draft.")} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={n.noteDate} what="debit note"
        onConfirm={(body) => void call("cancel", body, () => "Debit note cancelled.")} />
    </>
  );
}
