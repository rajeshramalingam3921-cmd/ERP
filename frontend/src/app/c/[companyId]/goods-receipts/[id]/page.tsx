"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GoodsReceipt } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { useT } from "@/lib/i18n";

export default function GoodsReceiptDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: g, error, loading, setData } = useApi<GoodsReceipt>(`${c.base}/goods-receipts/${id}`);
  const [cancel, setCancel] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !g) return <Loading />;
  if (error || !g) return <Alert>{error ?? tl("Goods receipt not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<GoodsReceipt>(`${c.base}/goods-receipts/${g.id}/${action}`, body)); setCancel(false); setNotice(msg ?? null);
  });
  const posted = g.status === "Posted";
  const invoiced = g.lines.some((l) => l.invoicedQuantity > 0);
  const batched = g.lines.some((l) => l.batchNo);
  return (
    <>
      <PageHeader title={g.number ?? tl("Goods receipt")} subtitle={<><StatusBadge status={g.status} /> &nbsp;{g.supplierName} · {date(g.receiptDate)}</>}
        actions={<>
          {g.status === "Draft" && c.has("purchase.receive") && <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, tl("Receipt posted."))}>{tl("Post receipt")}</Button>}
          {((g.status === "Draft" && c.has("purchase.receive")) || (posted && !invoiced && c.has("purchase.approve"))) &&
            <Button variant="ghost" onClick={() => setCancel(true)}>{tl("Cancel receipt")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {posted && invoiced && <Alert kind="info">{tl("This receipt has been invoiced; cancel the supplier invoice before cancelling the receipt.")}</Alert>}
      <div className="card">
        <div className="card-body row wrap gap">
          <span>{tl("PO")}{" "}<Link className="mono" href={`${c.path}/purchase-orders/${g.purchaseOrderId}`}>{g.purchaseOrderNumber}</Link></span>
          {g.warehouseCode && <span>{tl("Warehouse")}{" "}<strong className="mono">{g.warehouseCode}</strong></span>}
          {g.supplierDeliveryNote && <span>{tl("Delivery note")}{" "}<strong>{g.supplierDeliveryNote}</strong></span>}
          <JournalLink id={g.journalId} />
        </div>
        <div className="table-wrap"><table>
          <thead><tr><th>#</th><th>{tl("Description")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("PO rate")}</th><th className="num">{tl("Value")}</th><th className="num">{tl("Invoiced qty")}</th>{batched && <><th>{tl("Batch")}</th><th>{tl("Expiry")}</th></>}</tr></thead>
          <tbody>{g.lines.map((l) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}
              {(l.unitFactor ?? 1) !== 1 && l.stockQuantity !== undefined && <div className="muted small">{tl("= {quantity} in stock units (1 {uom} = {factor})", { quantity: qtyFmt(l.stockQuantity), uom: l.uom, factor: qtyFmt(l.unitFactor ?? 1) })}</div>}
              {(l.serialNos ?? []).length > 0 && <div className="mono small">{tl("Serials:")}{" "}{(l.serialNos ?? []).join(", ")}</div>}</td><td className="num">{qtyFmt(l.quantity)}</td><td>{l.uom}</td>
              <td className="num">{money(l.rate)}</td><td className="num">{money(l.amount)}</td><td className="num">{qtyFmt(l.invoicedQuantity)}</td>{batched && <><td className="mono">{l.batchNo}</td><td>{date(l.expiryDate)}</td></>}</tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={5}>{tl("Total")}</td><td className="num">{money(g.totalAmount)}</td><td />{batched && <><td /><td /></>}</tr></tfoot>
        </table></div>
        {g.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {g.notes}</div>}
        <div className="card-body muted small">{tl("Created {date}", { date: dateTime(g.createdAt) })}</div>
      </div>
      <DocumentMovements sourceType="GoodsReceipt" sourceId={g.id} refreshKey={g.status} />
      <CancelModal open={cancel} onClose={() => setCancel(false)} busy={act.busy} posted={posted} minDate={g.receiptDate} what="receipt"
        onConfirm={(body) => void call("cancel", body, tl("Receipt cancelled."))} />
    </>
  );
}
