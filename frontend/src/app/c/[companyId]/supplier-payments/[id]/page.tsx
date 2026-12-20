"use client";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, MODE_LABEL, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { SupplierPayment } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { Attachments } from "@/components/Attachments";
import { PdfButton } from "@/components/ExportButtons";
import { AdvanceAdjustments } from "@/components/AdvanceAdjustments";

export default function PaymentDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: p, error, loading, setData, reload } = useApi<SupplierPayment>(`${c.base}/supplier-payments/${id}`);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !p) return <Loading />;
  if (error || !p) return <Alert>{error ?? "Payment not found."}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SupplierPayment) => string) => act.run(async () => {
    const x = await docAction<SupplierPayment>(`${c.base}/supplier-payments/${p.id}/${action}`, body);
    setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  const isMaker = p.createdBy === me?.user.id;
  const posted = p.status === "Posted";
  const from = c.accounts.find((a) => a.id === p.paidFromAccountId);
  return (
    <>
      <PageHeader title={p.number ?? "Payment"} subtitle={<><StatusBadge status={p.status} /> &nbsp;{p.supplierName} · {date(p.paymentDate)} · {money(p.amount)}</>}
        actions={<>
          <PdfButton path={`${c.base}/supplier-payments/${p.id}/pdf`} name={`payment_${(p.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          <PdfButton path={`${c.base}/supplier-payments/${p.id}/cheque-pdf`} name={`cheque_${(p.number ?? "draft").replace(/\//g, "-")}.pdf`} label="Print Cheque" />
          {p.status === "Draft" && c.has("payments.create") && <Button variant="primary" busy={act.busy}
            onClick={() => void call("submit", undefined, (x) => (x.status === "Posted" ? "Payment posted." : "Submitted for approval."))}>{c.company.requirePaymentApproval ? "Submit for approval" : "Post payment"}</Button>}
          {p.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => "Approved and posted.")}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {((!posted && p.status !== "Cancelled" && c.has("payments.create")) || (posted && c.has("payments.approve"))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel payment</Button>}
          <Button variant="ghost" onClick={() => window.print()}>Print</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {p.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user.</Alert>}
      {p.rejectionReason && p.status === "Draft" && <Alert kind="warning">Returned by approver: {p.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>Allocations</h2></div>
          {p.allocations.length === 0 ? <div className="card-body muted">Not allocated: recorded as an advance to the supplier.</div> : (
            <div className="table-wrap"><table>
              <thead><tr><th>Invoice</th><th>Bill no.</th><th className="num">Amount</th></tr></thead>
              <tbody>{p.allocations.map((a) => (
                <tr key={a.id}><td className="mono"><Link href={`${c.path}/supplier-invoices/${a.supplierInvoiceId}`}>{a.invoiceNumber}</Link></td><td className="mono">{a.supplierInvoiceNumber}</td><td className="num">{money(a.amount)}</td></tr>
              ))}</tbody>
              <tfoot><tr><td colSpan={2}>Allocated</td><td className="num">{money(p.allocatedAmount)}</td></tr>
                {p.amount > p.allocatedAmount && <tr><td colSpan={2}>Advance (unallocated)</td><td className="num">{money(p.amount - p.allocatedAmount)}</td></tr>}</tfoot>
            </table></div>
          )}
        </div>
        <div className="card"><div className="card-body">
          <h2>Details</h2>
          <dl className="meta-list">
            <dt>Paid from</dt><dd>{from ? `${from.code} · ${from.name}` : ""}</dd>
            <dt>Mode</dt><dd>{MODE_LABEL[p.mode]}</dd>
            {p.reference && <><dt>Reference</dt><dd className="mono">{p.reference}</dd></>}
            <dt>Created</dt><dd className="small">{dateTime(p.createdAt)}</dd>
            {p.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(p.approvedAt)}</dd></>}
          </dl>
          {p.notes && <p>{p.notes}</p>}
          <p><JournalLink id={p.journalId} /></p>
        </div></div>
      </div>
      <AdvanceAdjustments payment={p} onChanged={reload} />
      <ReasonModal title="Reject payment" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => "Returned to the maker as a draft.")} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={p.paymentDate} what="payment"
        onConfirm={(body) => void call("cancel", body, () => "Payment cancelled.")} />
      <div className="no-print"><Attachments entityType="SupplierPayment" entityId={id} /></div>
    </>
  );
}
