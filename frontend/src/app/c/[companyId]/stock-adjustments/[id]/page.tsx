"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { ADJUSTMENT_KIND_LABEL, date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { StockAdjustment } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { DocumentMovements } from "@/components/inventory";
import { StockAdjustmentForm } from "@/components/StockAdjustmentForm";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

export default function StockAdjustmentDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: a, error, loading, setData } = useApi<StockAdjustment>(`${c.base}/stock-adjustments/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !a) return <Loading />;
  if (error || !a) return <Alert>{error ?? tl("Stock adjustment not found.")}</Alert>;
  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    const r = await docAction<StockAdjustment>(`${c.base}/stock-adjustments/${a.id}/${action}`, body);
    setData(r); setDialog(null); setNotice(msg ?? (r.status === "Posted" ? tl("Posted.") : r.status === "PendingApproval" ? tl("Submitted for approval.") : null));
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: a.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <StockAdjustmentForm existing={a} onSaved={(x) => { setData(x); setEditing(false); setNotice(tl("Saved.")); }} />
  </>;
  const canAdjust = c.has("inventory.adjust");
  const posted = a.status === "Posted";
  const done = posted || a.status === "Cancelled";
  return (
    <>
      <PageHeader title={a.number ?? tl("Stock adjustment")} subtitle={<><StatusBadge status={a.status} /> &nbsp;{tl(ADJUSTMENT_KIND_LABEL[a.kind])} · {a.warehouseCode} · {date(a.adjustmentDate)}</>}
        actions={<>
          {a.status === "Draft" && canAdjust && <>
            <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit")}>{c.company.requireStockAdjustmentApproval ? tl("Submit for approval") : tl("Post")}</Button>
          </>}
          {a.status === "PendingApproval" && c.has("inventory.approve") && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, tl("Approved and posted."))}>{tl("Approve & post")}</Button>
            <Button onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {((a.status === "Draft" || a.status === "PendingApproval") && canAdjust || (posted && c.has("inventory.approve"))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{posted ? tl("Reverse") : tl("Cancel")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {a.rejectionReason && a.status === "Draft" && <Alert kind="warning">{tl("Returned by the approver:")}{" "}{a.rejectionReason}</Alert>}
      <div className="card">
        <div className="card-body row wrap gap"><span><strong>{tl("Reason:")}</strong> {a.reason}</span>
          {a.maintenanceWorkOrderId && <span><strong>{tl("Work order:")}</strong> <Link href={`${c.path}/maintenance-orders/${a.maintenanceWorkOrderId}`}>{a.maintenanceWorkOrderNumber}</Link></span>}
          <JournalLink id={a.journalId} /></div>
        <div className="table-wrap"><table>
          <thead><tr><th>#</th><th>{tl("Item")}</th><th className="num">{a.kind === "Count" ? tl("Counted") : tl("Quantity")}</th>{a.kind === "Count" && <th className="num">{tl("Book")}</th>}
            <th className="num">{tl("Unit cost")}</th><th>{tl("Batch")}</th><th>{tl("Expiry")}</th>{done && <><th className="num">{tl("Moved")}</th><th className="num">{tl("Value")}</th></>}</tr></thead>
          <tbody>{a.lines.map((l) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td><span className="mono">{l.itemCode}</span> {l.itemName}</td>
              <td className="num">{qtyFmt(l.quantity)} {l.unit}</td>{a.kind === "Count" && <td className="num">{l.bookQuantity === null ? "—" : qtyFmt(l.bookQuantity)}</td>}
              <td className="num">{l.unitCost === null ? "" : money(l.unitCost)}</td><td className="mono">{l.batchNo}{l.fromBlocked && <span className="muted small">{" "}{tl("(blocked stock)")}</span>}</td><td>{date(l.expiryDate)}</td>
              {done && <><td className="num">{qtyFmt(l.postedQuantity)}</td><td className="num">{money(l.postedValue)}</td></>}</tr>
          ))}</tbody>
          {done && <tfoot><tr><td colSpan={a.kind === "Count" ? 8 : 7}>{tl("Net value posted")}</td><td className="num"><strong>{money(a.totalValue)}</strong></td></tr></tfoot>}
        </table></div>
        {a.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {a.notes}</div>}
        <div className="card-body muted small">{tl("Created {date}", { date: dateTime(a.createdAt) })}{a.approvedAt && <>{" "}{tl("· approved {date}", { date: dateTime(a.approvedAt) })}</>}</div>
      </div>
      <DocumentMovements sourceType="StockAdjustment" sourceId={a.id} refreshKey={a.status} />
      <ReasonModal title={tl("Reject adjustment")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy}
        note={tl("The adjustment returns to draft with your reason.")} onConfirm={(reason) => void call("reject", { reason }, tl("Rejected; returned to draft."))} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={a.adjustmentDate} what="adjustment"
        onConfirm={(body) => void call("cancel", body, posted ? tl("Reversed: stock and journal restored.") : "Cancelled.")} />
      <div className="no-print"><Attachments entityType="StockAdjustment" entityId={id} /></div>
    </>
  );
}
