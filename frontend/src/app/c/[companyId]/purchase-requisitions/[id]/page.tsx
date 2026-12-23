"use client";
import { useParams, useRouter } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Requisition } from "@/lib/types";
import { Alert, Button, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { RequisitionForm } from "@/components/RequisitionForm";
import { Attachments } from "@/components/Attachments";
import { useT } from "@/lib/i18n";

export default function RequisitionDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const router = useRouter();
  const { me } = useAuth();
  const { data: r, error, loading, setData } = useApi<Requisition>(`${c.base}/purchase-requisitions/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? tl("Requisition not found.")}</Alert>;

  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<Requisition>(`${c.base}/purchase-requisitions/${r.id}/${action}`, body)); setDialog(null); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={tl("Edit {number}", { number: r.number })} actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
    <RequisitionForm existing={r} onSaved={(x) => { setData(x); setEditing(false); setNotice(tl("Saved.")); }} />
  </>;

  const isMaker = r.createdBy === me?.user.id;
  const editable = r.status === "Draft" || r.status === "Rejected";
  const ordered = r.lines.some((l) => l.orderedQuantity > 0);
  return (
    <>
      <PageHeader title={r.number ?? tl("Requisition")} subtitle={<><StatusBadge status={r.status} /> &nbsp;{date(r.requisitionDate)}{r.requiredBy && <>{" "}{tl("· required by {date}", { date: date(r.requiredBy) })}</>}</>}
        actions={<>
          {editable && c.has("purchase.create") && <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>}
          {editable && c.has("purchase.create") && <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, c.company.requirePurchaseApproval ? tl("Submitted for approval.") : "Approved.")}>{tl("Submit")}</Button>}
          {r.status === "PendingApproval" && c.has("purchase.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, "Approved.")}>{tl("Approve")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {r.status === "Approved" && c.has("purchase.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/purchase-orders/new?requisition=${r.id}`)}>{tl("Create purchase order")}</Button>}
          {["Approved", "Closed"].includes(r.status) && <Button onClick={() => router.push(`${c.path}/supplier-quotations/compare/${r.id}`)}>{tl("Supplier quotations")}</Button>}
          {!["Cancelled", "Closed"].includes(r.status) && c.has("purchase.create") && <Button variant="ghost" onClick={() => setDialog("cancel")}>{ordered ? tl("Close") : tl("Cancel")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.rejectionReason && r.status === "Rejected" && <Alert kind="warning">{tl("Rejected:")}{" "}{r.rejectionReason}</Alert>}
      {r.status === "PendingApproval" && isMaker && <Alert kind="info">{tl("Awaiting approval by another user.")}</Alert>}
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>#</th><th>{tl("Item")}</th><th className="num">{tl("Qty")}</th><th>{tl("UoM")}</th><th className="num">{tl("Est. rate")}</th><th className="num">{tl("Ordered")}</th><th className="num">{tl("Est. value")}</th></tr></thead>
        <tbody>{r.lines.map((l) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)}</td><td>{l.uom}</td>
            <td className="num">{money(l.estimatedRate)}</td><td className="num">{qtyFmt(l.orderedQuantity)}</td><td className="num">{money(l.quantity * l.estimatedRate)}</td></tr>
        ))}</tbody>
        <tfoot><tr><td colSpan={6}>{tl("Estimated total")}</td><td className="num">{money(r.estimatedTotal)}</td></tr></tfoot>
      </table></div>
        {r.notes && <div className="card-body"><strong>{tl("Notes:")}</strong> {r.notes}</div>}
        <div className="card-body muted small">{tl("Created {date}", { date: dateTime(r.createdAt) })}{r.approvedAt && <>{" "}{tl("· approved {date}", { date: dateTime(r.approvedAt) })}</>}</div>
      </div>
      <ReasonModal title={tl("Reject requisition")} open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, "Rejected.")} />
      <Modal title={ordered ? tl("Close requisition") : tl("Cancel requisition")} open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, ordered ? "Closed." : "Cancelled.")}>{ordered ? tl("Close") : tl("Cancel requisition")}</Button></>}>
        <p>{ordered ? tl("The remaining quantity will no longer be available for ordering.") : tl("The requisition will be marked cancelled.")}</p>
      </Modal>
      <div className="no-print"><Attachments entityType="PurchaseRequisition" entityId={id} /></div>
    </>
  );
}
