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

export default function RequisitionDetail() {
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
  if (error || !r) return <Alert>{error ?? "Requisition not found."}</Alert>;

  const call = (action: string, body?: unknown, msg?: string) => act.run(async () => {
    setData(await docAction<Requisition>(`${c.base}/purchase-requisitions/${r.id}/${action}`, body)); setDialog(null); setNotice(msg ?? null);
  });
  if (editing) return <>
    <PageHeader title={`Edit ${r.number}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    <RequisitionForm existing={r} onSaved={(x) => { setData(x); setEditing(false); setNotice("Saved."); }} />
  </>;

  const isMaker = r.createdBy === me?.user.id;
  const editable = r.status === "Draft" || r.status === "Rejected";
  const ordered = r.lines.some((l) => l.orderedQuantity > 0);
  return (
    <>
      <PageHeader title={r.number ?? "Requisition"} subtitle={<><StatusBadge status={r.status} /> &nbsp;{date(r.requisitionDate)}{r.requiredBy && <> · required by {date(r.requiredBy)}</>}</>}
        actions={<>
          {editable && c.has("purchase.create") && <Button onClick={() => setEditing(true)}>Edit</Button>}
          {editable && c.has("purchase.create") && <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, c.company.requirePurchaseApproval ? "Submitted for approval." : "Approved.")}>Submit</Button>}
          {r.status === "PendingApproval" && c.has("purchase.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, "Approved.")}>Approve</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {r.status === "Approved" && c.has("purchase.create") && <Button variant="primary" onClick={() => router.push(`${c.path}/purchase-orders/new?requisition=${r.id}`)}>Create purchase order</Button>}
          {["Approved", "Closed"].includes(r.status) && <Button onClick={() => router.push(`${c.path}/supplier-quotations/compare/${r.id}`)}>Supplier quotations</Button>}
          {!["Cancelled", "Closed"].includes(r.status) && c.has("purchase.create") && <Button variant="ghost" onClick={() => setDialog("cancel")}>{ordered ? "Close" : "Cancel"}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.rejectionReason && r.status === "Rejected" && <Alert kind="warning">Rejected: {r.rejectionReason}</Alert>}
      {r.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user.</Alert>}
      <div className="card"><div className="table-wrap"><table>
        <thead><tr><th>#</th><th>Item</th><th className="num">Qty</th><th>UoM</th><th className="num">Est. rate</th><th className="num">Ordered</th><th className="num">Est. value</th></tr></thead>
        <tbody>{r.lines.map((l) => (
          <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)}</td><td>{l.uom}</td>
            <td className="num">{money(l.estimatedRate)}</td><td className="num">{qtyFmt(l.orderedQuantity)}</td><td className="num">{money(l.quantity * l.estimatedRate)}</td></tr>
        ))}</tbody>
        <tfoot><tr><td colSpan={6}>Estimated total</td><td className="num">{money(r.estimatedTotal)}</td></tr></tfoot>
      </table></div>
        {r.notes && <div className="card-body"><strong>Notes:</strong> {r.notes}</div>}
        <div className="card-body muted small">Created {dateTime(r.createdAt)}{r.approvedAt && <> · approved {dateTime(r.approvedAt)}</>}</div>
      </div>
      <ReasonModal title="Reject requisition" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, "Rejected.")} />
      <Modal title={ordered ? "Close requisition" : "Cancel requisition"} open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>Back</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, ordered ? "Closed." : "Cancelled.")}>{ordered ? "Close" : "Cancel requisition"}</Button></>}>
        <p>{ordered ? "The remaining quantity will no longer be available for ordering." : "The requisition will be marked cancelled."}</p>
      </Modal>
      <div className="no-print"><Attachments entityType="PurchaseRequisition" entityId={id} /></div>
    </>
  );
}
