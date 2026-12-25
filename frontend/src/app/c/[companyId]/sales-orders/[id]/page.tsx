"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Delivery, Paged, SalesInvoice, SalesOrder } from "@/lib/types";
import { Alert, Badge, Button, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { SalesLinesTable } from "@/components/sales";
import { SalesDocForm } from "@/components/SalesDocForm";
import { PdfButton } from "@/components/ExportButtons";
import { Attachments } from "@/components/Attachments";
import { ApprovalChainCard, useApprovalChain } from "@/components/ApprovalChain";
import { rich, usePrintInEnglish, useT } from "@/lib/i18n";

export default function SalesOrderDetail() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const { data: o, error, loading, setData, reload } = useApi<SalesOrder>(`${c.base}/sales-orders/${id}`, { written: true });
  const { data: deliveries } = useApi<Paged<Delivery>>(`${c.base}/deliveries${qs({ salesOrderId: id, pageSize: 100 })}`);
  const { data: invoices } = useApi<Paged<SalesInvoice>>(o ? `${c.base}/sales-invoices${qs({ customerId: o.customerId, pageSize: 100 })}` : null);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const chain = useApprovalChain("SalesOrder", o);
  if (loading && !o) return <Loading />;
  if (error || !o) return <Alert>{error ?? tl("Sales order not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SalesOrder) => string) => act.run(async () => {
    const x = await docAction<SalesOrder>(`${c.base}/sales-orders/${o.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: o.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <SalesDocForm kind="order" existing={o} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />
  </>;

  const isMaker = o.createdBy === me?.user.id;
  const progressed = o.lines.some((l) => (l.deliveredQuantity ?? 0) > 0 || (l.invoicedQuantity ?? 0) > 0);
  const orderLineIds = new Set(o.lines.map((l) => l.id));
  const linkedInvoices = (invoices?.items ?? []).filter((i) => i.lines.some((l) => l.sourceLineId && orderLineIds.has(l.sourceLineId)));
  const canCancel = (["Draft", "PendingApproval"].includes(o.status) && c.has("sales.create")) || (o.status === "Approved" && c.has("sales.approve"));
  return (
    <>
      <PageHeader title={o.number ?? tl("Sales order")} subtitle={<><StatusBadge status={o.status} /> &nbsp;{o.customerName} · {date(o.orderDate)}{o.customerPoNumber && <>{" "}{tl("· PO {number}", { number: o.customerPoNumber })}</>}</>}
        actions={<>
          <PdfButton path={`${c.base}/sales-orders/${o.id}/pdf`} name={`sales-order_${(o.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {o.status === "Draft" && c.has("sales.create") && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (x) => (x.status === "Approved" ? tl("Order approved.") : tl("Submitted for approval.")))}>{tl("Submit")}</Button>
          </>}
          {chain.decides(c.has("sales.approve") && !isMaker) && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (x) => chain.approved(x.status, tl("Order approved.")))}>{chain.approveLabel(tl("Approve"))}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {o.status === "Approved" && !o.fullyDelivered && c.has("sales.deliver") && <Button variant="primary" onClick={() => router.push(`${c.path}/deliveries/new?order=${o.id}`)}>{tl("Create delivery")}</Button>}
          {o.status === "Approved" && !o.fullyInvoiced && c.has("sales.invoice") && <Button onClick={() => router.push(`${c.path}/sales-invoices/new?customer=${o.customerId}&order=${o.id}`)}>{tl("Create invoice")}</Button>}
          {o.status === "Approved" && !o.fullyDelivered && c.company.hardStockReservations && c.has("sales.approve") &&
            <Button busy={act.busy} onClick={() => void call("reserve-stock", undefined, () => tl("Free stock reserved for this order."))}>{tl("Reserve stock")}</Button>}
          {canCancel && <Button variant="ghost" onClick={() => setDialog("cancel")}>{progressed ? tl("Short-close") : tl("Cancel order")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <div className="print-only"><h2>{c.company.name}</h2><p>{tl("Sales order")}{" "}{o.number} · {date(o.orderDate)} · {o.customerName}</p></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {o.creditHoldNote && o.status === "PendingApproval" && <Alert kind="warning"><strong>{tl("Credit hold:")}</strong> {o.creditHoldNote}</Alert>}
      {o.rejectionReason && o.status === "Draft" && <Alert kind="warning">{tl("Returned by approver:")}{" "}{o.rejectionReason}</Alert>}
      {o.status === "PendingApproval" && isMaker && !chain.step && <Alert kind="info">{tl("Awaiting approval by another user with sales approval rights.")}</Alert>}
      <ApprovalChainCard of={chain} status={o.status} />
      <div className="card">
        <SalesLinesTable lines={o.lines} doc={o} progress="order" />
        {o.lines.some((l) => (l.reservedQuantity ?? 0) > 0 || (l.unitFactor ?? 1) !== 1) && <div className="card-body small">
          {o.lines.filter((l) => (l.reservedQuantity ?? 0) > 0 || (l.unitFactor ?? 1) !== 1).map((l) => (
            <div key={l.id}>{tl("Line {n}:", { n: l.lineNo })} {(l.unitFactor ?? 1) !== 1 && <>{tl("1 {uom} = {factor} stock units.", { uom: l.uom, factor: qtyFmt(l.unitFactor ?? 1) })}{" "}</>}
              {(l.reservedQuantity ?? 0) > 0 && <><Badge tone="info">{tl("Reserved")}</Badge> {tl("{quantity} in stock units", { quantity: qtyFmt(l.reservedQuantity ?? 0) })}</>}</div>
          ))}</div>}
        {(o.terms || o.notes) && <div className="card-body">{o.terms && <p><strong>{tl("Terms:")}</strong> {o.terms}</p>}{o.notes && <p><strong>{tl("Notes:")}</strong> {o.notes}</p>}</div>}
        <div className="card-body muted small">
          {tl("Place of supply {code}", { code: o.placeOfSupply ?? "—" })}{o.quotationId && <>{" "}{rich(tl("· from quotation {number}"), { number: <Link href={`${c.path}/quotations/${o.quotationId}`}>{o.quotationNumber}</Link> })}</>}
          {" "}{tl("· created {date}", { date: dateTime(o.createdAt) })}{o.approvedAt && <>{" "}{tl("· approved {date}", { date: dateTime(o.approvedAt) })}</>}{o.expectedDeliveryDate && <>{" "}{tl("· expected {date}", { date: date(o.expectedDeliveryDate) })}</>}
        </div>
      </div>
      {deliveries && deliveries.items.length > 0 && <div className="card">
        <div className="card-head"><h2>{tl("Deliveries")}</h2></div>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Status")}</th><th>{tl("Transporter")}</th></tr></thead>
          <tbody>{deliveries.items.map((d) => <tr key={d.id}><td>{date(d.deliveryDate)}</td><td className="mono"><Link href={`${c.path}/deliveries/${d.id}`}>{d.number}</Link></td><td><StatusBadge status={d.status} /></td><td>{d.transporter}</td></tr>)}</tbody>
        </table></div>
      </div>}
      {linkedInvoices.length > 0 && <div className="card">
        <div className="card-head"><h2>{tl("Invoices")}</h2></div>
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Date")}</th><th>{tl("Number")}</th><th>{tl("Status")}</th><th className="num">{tl("Total")}</th><th className="num">{tl("Outstanding")}</th></tr></thead>
          <tbody>{linkedInvoices.map((i) => <tr key={i.id}><td>{date(i.invoiceDate)}</td><td className="mono"><Link href={`${c.path}/sales-invoices/${i.id}`}>{i.number ?? tl("Draft")}</Link></td>
            <td><StatusBadge status={i.status} /></td><td className="num">{money(i.totalAmount)}</td><td className="num">{i.status === "Posted" ? money(i.outstanding) : ""}</td></tr>)}</tbody>
        </table></div>
      </div>}
      <ReasonModal title={tl("Reject sales order")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => tl("Returned to the maker as a draft."))} />
      <Modal title={progressed ? tl("Short-close sales order") : tl("Cancel sales order")} open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, (x) => (x.status === "Closed" ? tl("Order closed.") : tl("Order cancelled.")))}>{progressed ? tl("Short-close") : tl("Cancel order")}</Button></>}>
        <p>{progressed ? tl("Nothing further can be delivered against this order. Deliveries already made can still be invoiced.") : tl("The order will be cancelled and stay visible for audit.")}</p>
      </Modal>
      <div className="no-print"><Attachments entityType="SalesOrder" entityId={id} /></div>
    </>
  );
}
