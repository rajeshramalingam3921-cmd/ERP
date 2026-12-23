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
import { PdfButton } from "@/components/ExportButtons";
import { PoAmendments } from "@/components/PoAmendments";

export default function PurchaseOrderDetail() {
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
  if (loading && !po) return <Loading />;
  if (error || !po) return <Alert>{error ?? "Purchase order not found."}</Alert>;

  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<PurchaseOrder>(`${c.base}/purchase-orders/${po.id}/${action}`, body)); setDialog(null); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={`Edit ${po.number}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    <PurchaseOrderForm existing={po} onSaved={(x) => { setData(x); setEditing(false); setNotice("Saved."); }} />
  </>;

  const isMaker = po.createdBy === me?.user.id;
  const received = po.lines.some((l) => l.receivedQuantity > 0);
  const openToReceive = po.status === "Approved" && po.lines.some((l) => l.receivedQuantity < l.quantity);
  return (
    <>
      <PageHeader title={po.number ?? "Purchase order"} subtitle={<><StatusBadge status={po.status} /> &nbsp;{po.supplierName} · {date(po.orderDate)}{po.amendmentNo ? ` · amendment ${po.amendmentNo}` : ""}</>}
        actions={<>
          <PdfButton path={`${c.base}/purchase-orders/${po.id}/pdf`} name={`purchase-order_${(po.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {po.status === "Draft" && c.has("purchase.create") && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, c.company.requirePurchaseApproval ? "Submitted for approval." : "Approved.")}>Submit</Button>
          </>}
          {po.status === "PendingApproval" && c.has("purchase.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, "Approved.")}>Approve</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {openToReceive && c.has("purchase.receive") && <Button variant="primary" onClick={() => router.push(`${c.path}/goods-receipts/new?po=${po.id}`)}>Receive goods</Button>}
          {received && c.has("purchase.invoice") && <Button onClick={() => router.push(`${c.path}/supplier-invoices/new?supplier=${po.supplierId}`)}>Record supplier invoice</Button>}
          {["Draft", "PendingApproval", "Approved"].includes(po.status) && c.has(po.status === "Approved" ? "purchase.approve" : "purchase.create") &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{received ? "Short-close" : "Cancel order"}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>Print</Button>
        </>} />
      <div className="print-only"><h2>{c.company.name}</h2><p>Purchase order {po.number} · {date(po.orderDate)} · {po.supplierName}</p></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {po.rejectionReason && po.status === "Draft" && <Alert kind="warning">Returned by approver: {po.rejectionReason}</Alert>}
      {po.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user.</Alert>}
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>#</th><th>Description</th><th className="num">Qty</th><th>UoM</th><th className="num">Rate</th><th className="num">GST %</th><th className="num">Taxable</th><th className="num">GST</th><th className="num">Received</th><th className="num">Invoiced</th></tr></thead>
        <tbody>{po.lines.map((l) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)}</td><td>{l.uom}</td>
            <td className="num">{money(l.rate)}</td><td className="num">{l.gstRate}</td><td className="num">{money(l.taxableAmount)}</td><td className="num">{money(l.taxAmount)}</td>
            <td className="num">{qtyFmt(l.receivedQuantity)}</td><td className="num">{qtyFmt(l.invoicedQuantity)}</td></tr>
        ))}</tbody>
        <tfoot>
          <tr><td colSpan={6}>Totals ({po.isInterState ? "IGST" : "CGST + SGST"})</td><td className="num">{money(po.taxableAmount)}</td><td className="num">{money(po.taxAmount)}</td><td colSpan={2} /></tr>
          <tr><td colSpan={6}>Order total</td><td className="num" colSpan={2}><strong>{money(po.totalAmount)}</strong></td><td colSpan={2} /></tr>
        </tfoot>
      </table></div>
        {(po.terms || po.notes) && <div className="card-body">{po.terms && <p><strong>Terms:</strong> {po.terms}</p>}{po.notes && <p><strong>Notes:</strong> {po.notes}</p>}</div>}
        <div className="card-body muted small">Created {dateTime(po.createdAt)}{po.approvedAt && <> · approved {dateTime(po.approvedAt)}</>}{po.expectedDate && <> · expected {date(po.expectedDate)}</>}</div>
      </div>
      {po.amendmentPending && <Alert kind="info">An amendment is awaiting approval; the order below is as currently approved.</Alert>}
      {(po.status !== "Draft" && po.status !== "PendingApproval") && <div className="no-print"><PoAmendments po={po} onChanged={reload} /></div>}
      {grns && grns.items.length > 0 && <div className="card">
        <div className="card-head"><h2>Goods receipts</h2></div>
        <div className="table-wrap"><table>
          <thead><tr><th>Date</th><th>Number</th><th>Status</th><th className="num">Value</th></tr></thead>
          <tbody>{grns.items.map((g) => <tr key={g.id}><td>{date(g.receiptDate)}</td><td className="mono"><Link href={`${c.path}/goods-receipts/${g.id}`}>{g.number}</Link></td><td><StatusBadge status={g.status} /></td><td className="num">{money(g.totalAmount)}</td></tr>)}</tbody>
        </table></div>
      </div>}
      <ReasonModal title="Reject purchase order" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, "Returned to the maker as a draft.")} />
      <Modal title={received ? "Short-close purchase order" : "Cancel purchase order"} open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>Back</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, received ? "Order closed." : "Order cancelled.")}>{received ? "Short-close" : "Cancel order"}</Button></>}>
        <p>{received ? "No further goods can be received. Goods already received can still be invoiced." : "The order will be cancelled and any requisition quantity released."}</p>
      </Modal>
      <div className="no-print"><Attachments entityType="PurchaseOrder" entityId={id} /></div>
    </>
  );
}
