"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { SupplierInvoice } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, MatchBadge, ReasonModal } from "@/components/purchasing";
import { Attachments } from "@/components/Attachments";
import { ApprovalChainCard, useApprovalChain } from "@/components/ApprovalChain";
import { useT } from "@/lib/i18n";

export default function SupplierInvoiceDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const { data: inv, error, loading, setData } = useApi<SupplierInvoice>(`${c.base}/supplier-invoices/${id}`, { written: true });
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const chain = useApprovalChain("SupplierInvoice", inv);
  if (loading && !inv) return <Loading />;
  if (error || !inv) return <Alert>{error ?? tl("Invoice not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SupplierInvoice) => string) => act.run(async () => {
    const x = await docAction<SupplierInvoice>(`${c.base}/supplier-invoices/${inv.id}/${action}`, body);
    setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  const isMaker = inv.createdBy === me?.user.id;
  const posted = inv.status === "Posted";
  const exception = inv.matchStatus === "Exception";      // otherwise it waits because an approval chain covers it
  const accName = (aid: string) => { const a = c.accounts.find((x) => x.id === aid); return a ? `${a.code} · ${a.name}` : ""; };
  return (
    <>
      <PageHeader title={inv.number ?? tl("Supplier invoice")}
        subtitle={<><StatusBadge status={inv.status} /> <MatchBadge status={inv.matchStatus} /> &nbsp;{tl("{supplier} · bill {number} dated {date}", { supplier: inv.supplierName, number: inv.supplierInvoiceNumber, date: date(inv.invoiceDate) })}</>}
        actions={<>
          {inv.status === "Draft" && c.has("purchase.invoice") && <Button variant="primary" busy={act.busy}
            onClick={() => void call("post", undefined, (x) => (x.status === "Posted" ? tl("Invoice posted.") : x.matchStatus === "Exception" ? tl("Match exception: sent for approval.") : tl("Submitted for approval.")))}>
            {chain.applies ? tl("Submit for approval") : tl("Post invoice")}</Button>}
          {chain.decides(c.has("purchase.approve") && !isMaker) && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => chain.approved(x.status, exception ? tl("Exception approved; invoice posted.") : tl("Approved and posted.")))}>{chain.approveLabel(tl("Approve & post"))}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {posted && inv.outstanding > 0 && c.has("payments.create") && <Button onClick={() => router.push(`${c.path}/supplier-payments/new?supplier=${inv.supplierId}&invoice=${inv.id}`)}>{tl("Pay")}</Button>}
          {posted && c.has("purchase.invoice") && <Button onClick={() => router.push(`${c.path}/supplier-debit-notes/new?invoice=${inv.id}`)}>{tl("Debit note / return")}</Button>}
          {((inv.status !== "Posted" && inv.status !== "Cancelled" && c.has("purchase.invoice")) || (posted && c.has("purchase.approve"))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel invoice")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {exception && inv.matchNotes && <Alert kind="warning"><strong>{tl("Three-way match exceptions")}</strong><ul style={{ margin: "4px 0 0", paddingLeft: 18 }}>{inv.matchNotes.split("\n").map((n) => <li key={n}>{n}</li>)}</ul></Alert>}
      {inv.status === "PendingApproval" && isMaker && !chain.step && <Alert kind="info">{tl("Awaiting approval by another user with purchase approval rights.")}</Alert>}
      {inv.rejectionReason && inv.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{inv.rejectionReason}</Alert>}
      <ApprovalChainCard of={chain} status={inv.status} />
      <div className="grid grid-3">
        <div className="card">
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>{tl("Description")}</th><th>{tl("Account")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("PO rate")}</th><th className="num">{tl("GST %")}</th><th className="num">{tl("Taxable")}</th></tr></thead>
            <tbody>{inv.lines.map((l) => (
              <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}{l.goodsReceiptLineId && <div className="muted small">{tl("Matched to receipt")}</div>}</td>
                <td className="small">{accName(l.accountId)}</td><td className="num">{qtyFmt(l.quantity)}</td><td className="num">{money(l.rate)}</td>
                <td className={`num ${l.poRate !== null && l.poRate !== l.rate ? "neg" : ""}`}>{l.poRate !== null ? money(l.poRate) : "—"}</td>
                <td className="num">{l.gstRate}</td><td className="num">{money(l.taxableAmount)}</td></tr>
            ))}</tbody>
            <tfoot>
              <tr><td colSpan={7}>{tl("Taxable value")}</td><td className="num">{money(inv.taxableAmount)}</td></tr>
              {inv.isInterState ? <tr><td colSpan={7}>{tl("IGST")}</td><td className="num">{money(inv.igst)}</td></tr> : <>
                <tr><td colSpan={7}>{tl("CGST")}</td><td className="num">{money(inv.cgst)}</td></tr>
                <tr><td colSpan={7}>{tl("SGST")}</td><td className="num">{money(inv.sgst)}</td></tr></>}
              <tr><td colSpan={7}>{tl("Invoice total")}</td><td className="num"><strong>{money(inv.totalAmount)}</strong></td></tr>
              {inv.tdsAmount > 0 && <>
                <tr><td colSpan={7}>{tl("Less TDS {section} @ {rate}% on {base}", { section: inv.tdsSectionCode, rate: inv.tdsRate, base: money(inv.tdsBase) })}</td><td className="num">−{money(inv.tdsAmount)}</td></tr>
                <tr><td colSpan={7}>{tl("Payable to supplier")}</td><td className="num"><strong>{money(inv.payableAmount)}</strong></td></tr>
              </>}
            </tfoot>
          </table></div>
          {inv.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {inv.notes}</div>}
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Summary")}</h2>
          <dl className="meta-list">
            <dt>{tl("Posting date")}</dt><dd>{date(inv.postingDate)}</dd>
            <dt>{tl("Due date")}</dt><dd>{date(inv.dueDate)}</dd>
            {(inv.tdsSectionCode || inv.tdsNote || inv.tdsWaiverReason) && <><dt>{tl("TDS")}</dt><dd className="small">
              {inv.tdsSectionCode && <>{inv.tdsSectionCode}{inv.tdsAmount > 0 ? ` · ${money(inv.tdsAmount)}` : tl(" · nothing to deduct")}</>}
              {inv.tdsNote && <div className="muted">{inv.tdsNote}</div>}
              {inv.tdsWaiverReason && <div>{tl("Not deducted:")}{" "}{inv.tdsWaiverReason}</div>}
            </dd></>}
            {posted && <><dt>{tl("Paid")}</dt><dd>{money(inv.paidAmount)}</dd>
              {inv.debitNoteAmount > 0 && <><dt>{tl("Debit notes")}</dt><dd><Link href={`${c.path}/supplier-debit-notes?invoiceId=${inv.id}`}>{money(inv.debitNoteAmount)}</Link></dd></>}
              <dt>{tl("Outstanding")}</dt><dd><strong>{money(inv.outstanding)}</strong></dd></>}
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(inv.createdAt)}</dd>
            {inv.approvedAt && <><dt>{exception ? tl("Exception approved") : tl("Approved")}</dt><dd className="small">{dateTime(inv.approvedAt)}</dd></>}
          </dl>
          <p><JournalLink id={inv.journalId} /></p>
          <p><Link href={`${c.path}/reports/supplier-ledger?supplier=${inv.supplierId}`}>{tl("Supplier ledger")}</Link></p>
        </div></div>
      </div>
      <ReasonModal title={tl("Reject invoice")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={inv.postingDate} what="invoice"
        onConfirm={(body) => void call("cancel", body, () => tl("Invoice cancelled."))} />
      <div className="no-print"><Attachments entityType="SupplierInvoice" entityId={id} /></div>
    </>
  );
}
