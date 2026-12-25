"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GoodsReceipt, Paged, PurchaseOrder } from "@/lib/types";
import { Alert, Button, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { PurchaseOrderForm } from "@/components/PurchaseOrderForm";
import { Attachments } from "@/components/Attachments";
import { ApprovalChainCard, useApprovalChain } from "@/components/ApprovalChain";
import { PdfButton } from "@/components/ExportButtons";
import { PoAmendments } from "@/components/PoAmendments";
import { usePrintInEnglish, useT } from "@/lib/i18n";

export default function PurchaseOrderDetail() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const { data: po, error, loading, setData, reload } = useApi<PurchaseOrder>(`${c.base}/purchase-orders/${id}`);
  const { data: grns } = useApi<Paged<GoodsReceipt>>(`${c.base}/goods-receipts${qs({ purchaseOrderId: id, pageSize: 100 })}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const chain = useApprovalChain("PurchaseOrder", po);
  if (loading && !po) return <Loading />;
  if (error || !po) return <Alert>{error ?? tl("Purchase order not found.")}</Alert>;

  const call = (action: string, body?: unknown, msg?: string | ((x: PurchaseOrder) => string)) => act.run(async () => {
    const x = await docAction<PurchaseOrder>(`${c.base}/purchase-orders/${po.id}/${action}`, body);
    setData(x); setDialog(null); setNotice(typeof msg === "function" ? msg(x) : msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: po.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <PurchaseOrderForm existing={po} onSaved={(x) => { setData(x); setEditing(false); setNotice(tl("Saved.")); }} />
  </>;

  const isMaker = po.createdBy === me?.user.id;
  const received = po.lines.some((l) => l.receivedQuantity > 0);
  const openToReceive = po.status === "Approved" && po.lines.some((l) => l.receivedQuantity < l.quantity);
  return (
    <>
      <PageHeader title={po.number ?? tl("Purchase order")} subtitle={<><StatusBadge status={po.status} /> &nbsp;{po.supplierName} · {date(po.orderDate)}{po.amendmentNo ? tl(" · amendment {amendmentNo}", { amendmentNo: po.amendmentNo }) : ""}</>}
        actions={<>
          <PdfButton path={`${c.base}/purchase-orders/${po.id}/pdf`} name={`purchase-order_${(po.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {po.status === "Draft" && c.has("purchase.create") && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Approved" ? tl("Approved.") : tl("Submitted for approval.")))}>{tl("Submit")}</Button>
          </>}
          {chain.decides(c.has("purchase.approve") && !isMaker) && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => chain.approved(x.status, tl("Approved.")))}>{chain.approveLabel(tl("Approve"))}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {openToReceive && c.has("purchase.receive") && <Button variant="primary" onClick={() => router.push(`${c.path}/goods-receipts/new?po=${po.id}`)}>{tl("Receive goods")}</Button>}
          {received && c.has("purchase.invoice") && <Button onClick={() => router.push(`${c.path}/supplier-invoices/new?supplier=${po.supplierId}`)}>{tl("Record supplier invoice")}</Button>}
          {["Draft", "PendingApproval", "Approved"].includes(po.status) && c.has(po.status === "Approved" ? "purchase.approve" : "purchase.create") &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{received ? tl("Short-close") : tl("Cancel order")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <div className="print-only"><h2>{c.company.name}</h2><p>{tl("Purchase order")}{" "}{po.number} · {date(po.orderDate)} · {po.supplierName}</p></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {po.rejectionReason && po.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{po.rejectionReason}</Alert>}
      {po.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user.")}</Alert>}
      <ApprovalChainCard of={chain} status={po.status} />
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("GST %")}</th><th className="num">{tl("Taxable")}</th><th className="num">{tl("GST")}</th><th className="num">{tl("Received")}</th><th className="num">{tl("Invoiced")}</th></tr></thead>
        <tbody>{po.lines.map((l) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)}</td><td>{l.uom}</td>
            <td className="num">{money(l.rate)}</td><td className="num">{l.gstRate}</td><td className="num">{money(l.taxableAmount)}</td><td className="num">{money(l.taxAmount)}</td>
            <td className="num">{qtyFmt(l.receivedQuantity)}</td><td className="num">{qtyFmt(l.invoicedQuantity)}</td></tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={6}>{po.isInterState ? tl("Totals (IGST)") : tl("Totals (CGST + SGST)")}</td><td className="num">{money(po.taxableAmount)}</td><td className="num">{money(po.taxAmount)}</td><td colSpan={2} /></tr>
          <tr><td colSpan={6}>{tl("Order total")}</td><td className="num" colSpan={2}><strong>{money(po.totalAmount)}</strong></td><td colSpan={2} /></tr>
        </tfoot>
      </table></div>
        {(po.terms || po.notes) && <div className="card-body">{po.terms && <p><strong>{tl("Terms:")}</strong> {po.terms}</p>}{po.notes && <p><strong>{tl("Notes:")}</strong> {po.notes}</p>}</div>}
        <div className="card-body muted small">{tl("Created {date}", { date: dateTime(po.createdAt) })}{po.approvedAt && <>{" "}{tl("· approved {date}", { date: dateTime(po.approvedAt) })}</>}{po.expectedDate && <>{" "}{tl("· expected {date}", { date: date(po.expectedDate) })}</>}</div>
      </div>
      {po.amendmentPending && <Alert kind="info">{tl("An amendment is awaiting approval; the order below is as currently approved.")}</Alert>}
      {(po.status !== "Draft" && po.status !== "PendingApproval") && <div className="no-print"><PoAmendments po={po} onChanged={reload} /></div>}
      {grns && grns.items.length > 0 && <div className="card">
        <div className="card-head"><h2>{tl("Goods receipts")}</h2></div>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Status")}</th><th className="num">{tl("Value")}</th></tr></thead>
          <tbody>{grns.items.map((g) => <tr key={g.id}><td>{date(g.receiptDate)}</td><td className="mono"><Link href={`${c.path}/goods-receipts/${g.id}`}>{g.number}</Link></td><td><StatusBadge status={g.status} /></td><td className="num">{money(g.totalAmount)}</td></tr>)}</tbody>
        </table></div>
      </div>}
      <ReasonModal title={tl("Reject purchase order")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, tl("Returned to the maker as a draft."))} />
      <Modal title={received ? tl("Short-close purchase order") : tl("Cancel purchase order")} open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, received ? tl("Order closed.") : tl("Order cancelled."))}>{received ? tl("Short-close") : tl("Cancel order")}</Button></>}>
        <p>{received ? tl("No further goods can be received. Goods already received can still be invoiced.") : tl("The order will be cancelled and any requisition quantity released.")}</p>
      </Modal>
      <div className="no-print"><Attachments entityType="PurchaseOrder" entityId={id} /></div>
    </>
  );
}
