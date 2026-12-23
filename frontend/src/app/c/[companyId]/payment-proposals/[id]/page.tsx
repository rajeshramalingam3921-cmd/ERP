"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, MODE_LABEL, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { PaymentProposal } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { useT } from "@/lib/i18n";

export default function ProposalDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: p, error, loading, setData } = useApi<PaymentProposal>(`${c.base}/payment-proposals/${id}`);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !p) return <Loading />;
  if (error || !p) return <Alert>{error ?? tl("Payment proposal not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: PaymentProposal) => string) => act.run(async () => {
    const x = await docAction<PaymentProposal>(`${c.base}/payment-proposals/${p.id}/${action}`, body);
    setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  const isMaker = p.createdBy === me?.user.id || p.submittedBy === me?.user.id;
  const live = p.status === "Draft" || p.status === "PendingApproval" || p.status === "Approved";
  const canCancel = live && c.has("payments.create") && (p.status !== "Approved" || c.has("payments.approve"));
  return (
    <>
      <PageHeader title={p.number ?? tl("Payment proposal")} subtitle={<><StatusBadge status={p.status} /> &nbsp;{tl("{bills} bill(s) · {total} · pay on {date}", { bills: p.bills, total: money(p.total), date: date(p.paymentDate) })}</>}
        actions={<>
          {p.status === "Draft" && c.has("payments.create") && <Button variant="primary" busy={act.busy}
            onClick={() => void call("submit", undefined, (x) => (x.status === "Approved" ? tl("Approved; ready to pay.") : tl("Submitted for approval.")))}>{c.company.requirePaymentApproval ? tl("Submit for approval") : tl("Approve")}</Button>}
          {p.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => tl("Approved; ready to pay."))}>{tl("Approve")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {p.status === "Approved" && c.has("payments.create") && <Button variant="primary" busy={act.busy}
            onClick={() => void call("execute", undefined, (x) => tl("Paid: {length} supplier payment(s) posted.", { length: x.suppliers.length }))}>{tl("Execute payments")}</Button>}
          {canCancel && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel proposal")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {p.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user.")}</Alert>}
      {p.rejectionReason && p.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{p.rejectionReason}</Alert>}
      {p.status === "Cancelled" && p.cancelReason && <Alert kind="info">{tl("Cancelled:")}{" "}{p.cancelReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{tl("By supplier")}</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Supplier")}</th><th className="num">{tl("Bills")}</th><th className="num">{tl("Amount")}</th></tr></thead>
            <tbody>{p.suppliers.map((s) => <tr key={s.supplierId}><td>{s.supplierName}</td><td className="num">{s.bills}</td><td className="num">{money(s.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td>{tl("Total")}</td><td className="num">{p.bills}</td><td className="num">{money(p.total)}</td></tr></tfoot>
          </table></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Details")}</h2>
          <dl className="meta-list">
            <dt>{tl("Paid from")}</dt><dd>{p.paidFromName}</dd>
            <dt>{tl("Mode")}</dt><dd>{tl(MODE_LABEL[p.mode])}</dd>
            <dt>{tl("Bills due by")}</dt><dd>{date(p.dueOnOrBefore)}</dd>
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(p.createdAt)}</dd>
            {p.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(p.approvedAt)}</dd></>}
            {p.executedAt && <><dt>{tl("Executed")}</dt><dd className="small">{dateTime(p.executedAt)}</dd></>}
          </dl>
          {p.notes && <p>{p.notes}</p>}
        </div></div>
      </div>
      <div className="card">
        <div className="card-head"><h2>{tl("Bills")}</h2></div>
        <div className="table-wrap"><table data-testid="proposal-lines">
          <thead><tr><th>{tl("Supplier")}</th><th>{tl("Invoice")}</th><th>{tl("Bill no.")}</th><th>{tl("Due")}</th><th className="num">{tl("Outstanding now")}</th><th className="num">{tl("Amount")}</th><th>{tl("Payment")}</th></tr></thead>
          <tbody>{p.lines.map((l) => (
            <tr key={l.id}>
              <td>{l.supplierName}</td>
              <td className="mono"><Link href={`${c.path}/supplier-invoices/${l.supplierInvoiceId}`}>{l.invoiceNumber}</Link></td>
              <td className="mono">{l.supplierInvoiceNumber}</td><td>{date(l.dueDate)}</td>
              <td className="num">{money(l.outstanding)}</td><td className="num">{money(l.amount)}</td>
              <td className="mono">{l.paymentId ? <Link href={`${c.path}/supplier-payments/${l.paymentId}`}>{l.paymentNumber}</Link> : "—"}</td>
            </tr>
          ))}</tbody>
        </table></div>
      </div>
      <ReasonModal title={tl("Reject proposal")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy}
        onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <ReasonModal title={tl("Cancel proposal")} action="Cancel proposal" open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy}
        note={tl("The bills become free for another proposal. Nothing has been paid yet.")}
        onConfirm={(reason) => void call("cancel", { reason }, () => tl("Proposal cancelled."))} />
    </>
  );
}
