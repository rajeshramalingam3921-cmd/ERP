"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import { QUOTATION_STATUS, type SupplierQuotation } from "@/lib/p9AccountingTypes";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { docAction } from "@/components/purchasing";
import { SupplierQuotationForm } from "@/components/AccountingDocForms";
import { Attachments } from "@/components/Attachments";
import { rich, useT } from "@/lib/i18n";

export default function SupplierQuotationDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: q, error, loading, setData, reload } = useApi<SupplierQuotation>(`${c.base}/supplier-quotations/${id}`);
  const { data: req } = useApi<Requisition>(q ? `${c.base}/purchase-requisitions/${q.requisitionId}` : null);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "select" | "cancel">(null);
  const [orderDate, setOrderDate] = useState(todayIso());
  const [notice, setNotice] = useState<React.ReactNode>(null);
  const act = useAction();
  if (loading && !q) return <Loading />;
  if (error || !q) return <Alert>{error ?? tl("Quotation not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: (x: SupplierQuotation) => React.ReactNode) => act.run(async () => {
    const x = await docAction<SupplierQuotation>(`${c.base}/supplier-quotations/${q.id}/${action}`, body); setData(x); setDialog(null); setNotice(msg?.(x) ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: q.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    {!req ? <Loading /> : <SupplierQuotationForm requisition={req} existing={q} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />}
  </>;
  const can = c.has("purchase.create");
  const st = QUOTATION_STATUS[q.status];
  return (
    <>
      <PageHeader title={q.number ?? tl("Quotation")}
        subtitle={<><Badge tone={st.tone}>{st.label}</Badge>{q.isExpired && q.status === "Received" && <> <Badge tone="warn">{tl("Expired")}</Badge></>} &nbsp;{q.supplierName}{" "}{rich(tl("· requisition {number}"), { number: <Link href={`${c.path}/supplier-quotations/compare/${q.requisitionId}`}>{q.requisitionNumber}</Link> })}</>}
        actions={<>
          {q.status === "Received" && can && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" onClick={() => setDialog("select")}>{tl("Select & create PO")}</Button>
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel quotation")}</Button>
          </>}
          <Button onClick={() => window.location.assign(`${c.path}/supplier-quotations/compare/${q.requisitionId}`)}>{tl("Compare")}</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {q.purchaseOrderId && <Alert kind="info">{rich(tl("Purchase order {number} was created from this quotation."), { number: <Link href={`${c.path}/purchase-orders/${q.purchaseOrderId}`}>{q.purchaseOrderNumber ?? tl("draft")}</Link> })}</Alert>}
      <div className="grid grid-3">
        <div className="card"><div className="table-wrap"><table>
          <thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Qty")}</th><th className="num">{tl("Rate")}</th><th className="num">{tl("GST %")}</th><th className="num">{tl("Delivery days")}</th><th className="num">{tl("Taxable")}</th></tr></thead>
          <tbody>{q.lines.map((l) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)} {l.uom}</td><td className="num">{money(l.rate)}</td>
              <td className="num">{l.gstRate}</td><td className="num">{l.deliveryDays}</td><td className="num">{money(l.taxableAmount)}</td></tr>
          ))}</tbody>
          <tfoot>
            <tr><td colSpan={6}>{tl("Taxable value")}</td><td className="num">{money(q.taxableAmount)}</td></tr>
            <tr><td colSpan={6}>{q.isInterState ? tl("GST (IGST)") : tl("GST (CGST + SGST)")}</td><td className="num">{money(q.taxAmount)}</td></tr>
            <tr><td colSpan={6}>{tl("Total")}</td><td className="num"><strong>{money(q.totalAmount)}</strong></td></tr>
          </tfoot>
        </table></div></div>
        <div className="card"><div className="card-body">
          <dl className="meta-list">
            <dt>{tl("Quotation date")}</dt><dd>{date(q.quotationDate)}</dd>
            <dt>{tl("Valid until")}</dt><dd>{date(q.validUntil)}</dd>
            {q.supplierReference && <><dt>{tl("Supplier ref.")}</dt><dd>{q.supplierReference}</dd></>}
            {q.terms && <><dt>{tl("Terms")}</dt><dd>{q.terms}</dd></>}
            <dt>{tl("Recorded")}</dt><dd className="small">{dateTime(q.createdAt)}</dd>
          </dl>
        </div></div>
      </div>
      <div className="no-print"><Attachments entityType="SupplierQuotation" entityId={id} /></div>
      <Modal title="Select this quotation" open={dialog === "select"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy}
          onClick={() => void call("select", { orderDate }, (x) => rich(tl("Selected. Draft purchase order {number} — submit it for approval."), { number: <Link href={`${c.path}/purchase-orders/${x.purchaseOrderId}`}>{x.purchaseOrderNumber ?? tl("created")}</Link> }))}>{tl("Create draft PO")}</Button></>}>
        <p className="muted" style={{ marginTop: 0 }}>{tl("A draft purchase order is created with this supplier's rates; the other quotations for the requisition are marked not selected. The order then goes through normal approval.")}</p>
        <Field label="Order date"><input type="date" value={orderDate} onChange={(e) => setOrderDate(e.target.value)} /></Field>
      </Modal>
      <Modal title="Cancel quotation" open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Keep it")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, () => tl("Quotation cancelled."))}>{tl("Cancel quotation")}</Button></>}>
        <p>{tl("The quotation stays visible for audit but drops out of the comparison.")}</p>
      </Modal>
    </>
  );
}
