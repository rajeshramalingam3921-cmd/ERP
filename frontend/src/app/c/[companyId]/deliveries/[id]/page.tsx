"use client";
import Link from "@/components/Link";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Delivery, SalesOrder } from "@/lib/types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { DeliveryForm } from "@/components/DeliveryForm";
import { PdfButton } from "@/components/ExportButtons";
import { DeliveryPacking } from "@/components/DeliveryPacking";
import { usePrintInEnglish, useT } from "@/lib/i18n";

export default function DeliveryDetail() {
  const tl = useT();
  usePrintInEnglish();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { data: d, error, loading, setData, reload } = useApi<Delivery>(`${c.base}/deliveries/${id}`);
  const [editing, setEditing] = useState(false);
  const { data: order } = useApi<SalesOrder>(editing && d ? `${c.base}/sales-orders/${d.salesOrderId}` : null);
  const [dialog, setDialog] = useState<null | "confirm" | "cancel">(null);
  const [deliveredOn, setDeliveredOn] = useState(todayIso());
  const [receivedBy, setReceivedBy] = useState("");
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !d) return <Loading />;
  if (error || !d) return <Alert>{error ?? tl("Delivery not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<Delivery>(`${c.base}/deliveries/${d.id}/${action}`, body)); setDialog(null); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: d.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    {!order ? <Loading /> : <DeliveryForm order={order} existing={d} onSaved={() => { setEditing(false); setNotice(tl("Saved.")); void reload(); }} />}
  </>;
  const shipped = d.status === "Dispatched" || d.status === "Delivered";
  const canDeliver = c.has("sales.deliver");
  const batched = d.lines.some((l) => l.batchNo);
  const costed = c.has("inventory.view") && d.status !== "Draft" && d.lines.some((l) => l.itemId);
  return (
    <>
      <PageHeader title={d.number ?? tl("Delivery")}
        subtitle={<><StatusBadge status={d.status} /> {shipped && (d.fullyInvoiced ? <Badge tone="good">{tl("Invoiced")}</Badge> : <Badge tone="warn">{tl("To invoice")}</Badge>)} &nbsp;{d.customerName} · {date(d.deliveryDate)}</>}
        actions={<>
          <PdfButton path={`${c.base}/deliveries/${d.id}/pdf`} name={`delivery-challan_${(d.number ?? "draft").replace(/\//g, "-")}.pdf`} />
          {d.status === "Draft" && canDeliver && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("dispatch", undefined, "Dispatched.")}>{tl("Dispatch")}</Button>
          </>}
          {d.status === "Dispatched" && canDeliver && <Button variant="primary" onClick={() => setDialog("confirm")}>{tl("Confirm delivery")}</Button>}
          {shipped && !d.fullyInvoiced && c.has("sales.invoice") && <Button onClick={() => router.push(`${c.path}/sales-invoices/new?customer=${d.customerId}&delivery=${d.id}`)}>{tl("Create invoice")}</Button>}
          {((d.status === "Draft" && canDeliver) || (shipped && c.has("sales.approve"))) && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel challan")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print challan")}</Button>
        </>} />
      <div className="print-only">
        <h2>{c.company.name}</h2>
        {c.company.gstin && <p>{tl("GSTIN")}{" "}{c.company.gstin}</p>}
        <h3>{tl("Delivery challan")}{" "}{d.number}</h3>
        <p>{tl("Date {date} · Order {number} · {customer}", { date: date(d.deliveryDate), number: d.salesOrderNumber, customer: d.customerName })}</p>
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="grid grid-3">
        <div className="card"><div className="table-wrap"><table>
          <thead><tr><th>#</th><th>{tl("Description")}</th><th>{tl("HSN/SAC")}</th><th className="num">{tl("Quantity")}</th><th className="num">{tl("Invoiced")}</th>{batched && <th>{tl("Batch")}</th>}{costed && <th className="num no-print">{tl("Cost")}</th>}</tr></thead>
          <tbody>{d.lines.map((l) => <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}
            {(l.serialNos ?? []).length > 0 && <div className="mono small">{tl("Serials:")}{" "}{(l.serialNos ?? []).join(", ")}</div>}</td><td className="mono">{l.hsnCode}</td>
            <td className="num">{qtyFmt(l.quantity)} {l.uom}</td><td className="num">{qtyFmt(l.invoicedQuantity)}</td>{batched && <td className="mono">{l.batchNo}</td>}{costed && <td className="num no-print">{money(l.costValue)}</td>}</tr>)}</tbody>
        </table></div>
          {d.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {d.notes}</div>}
          <div className="card-body print-only"><p>{tl("Received the above goods in good condition.")}</p><p style={{ marginTop: 40 }}>{tl("Receiver's signature & seal")}</p></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Dispatch")}</h2>
          <dl className="meta-list">
            <dt>{tl("Sales order")}</dt><dd><Link href={`${c.path}/sales-orders/${d.salesOrderId}`}>{d.salesOrderNumber}</Link></dd>
            {d.warehouseCode && <><dt>{tl("Warehouse")}</dt><dd className="mono">{d.warehouseCode}</dd></>}
            {d.journalId && <><dt>{tl("Cost of goods sold")}</dt><dd><JournalLink id={d.journalId} /></dd></>}
            <dt>{tl("Ship to")}</dt><dd style={{ whiteSpace: "pre-line" }}>{d.shippingAddress ?? "—"}</dd>
            <dt>{tl("Transporter")}</dt><dd>{d.transporter ?? "—"}</dd>
            <dt>{tl("Vehicle")}</dt><dd>{d.vehicleNumber ?? "—"}</dd>
            <dt>{tl("Tracking / LR")}</dt><dd>{d.trackingNumber ?? "—"}</dd>
            {d.dispatchedAt && <><dt>{tl("Dispatched")}</dt><dd className="small">{dateTime(d.dispatchedAt)}</dd></>}
            {d.deliveredOn && <><dt>{tl("Delivered on")}</dt><dd>{date(d.deliveredOn)}{d.receivedBy && <>{" "}{tl("· received by {name}", { name: d.receivedBy })}</>}</dd></>}
            <dt>{tl("Created")}</dt><dd className="small">{dateTime(d.createdAt)}</dd>
          </dl>
        </div></div>
      </div>
      <DeliveryPacking key={d.status} deliveryId={d.id} warehouseId={d.warehouseId} onChanged={() => void reload()} />
      <div className="no-print"><DocumentMovements sourceType="Delivery" sourceId={d.id} refreshKey={d.status} /></div>
      <Modal title="Confirm delivery" open={dialog === "confirm"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="primary" busy={act.busy} onClick={() => void call("confirm", { deliveredOn, receivedBy: receivedBy || null }, tl("Delivery confirmed."))}>{tl("Confirm")}</Button></>}>
        <div className="form-grid">
          <Field label="Delivered on"><input type="date" value={deliveredOn} min={d.deliveryDate} onChange={(e) => setDeliveredOn(e.target.value)} /></Field>
          <Field label="Received by"><input value={receivedBy} onChange={(e) => setReceivedBy(e.target.value)} maxLength={100} /></Field>
        </div>
      </Modal>
      {d.status === "Draft"
        ? <Modal title="Cancel challan" open={dialog === "cancel"} onClose={() => setDialog(null)}
            footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", {}, tl("Challan cancelled."))}>{tl("Cancel challan")}</Button></>}>
            <p>{tl("This draft has not reserved any quantity. It will be marked cancelled and stay visible for audit.")}</p>
          </Modal>
        : <ReasonModal title={tl("Cancel dispatched challan")} action="Cancel challan" open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy}
            note={tl("The quantities return to the sales order as undelivered. A challan that has been invoiced cannot be cancelled.")}
            onConfirm={(reason) => void call("cancel", { reason }, tl("Challan cancelled."))} />}
    </>
  );
}
