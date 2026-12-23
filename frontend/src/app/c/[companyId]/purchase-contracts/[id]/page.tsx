"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { CONTRACT_STATUS, type PurchaseContract } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Empty, Loading, Modal, PageHeader } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { PurchaseContractForm } from "@/components/PurchaseContractForm";

export default function PurchaseContractDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: pc, error, loading, setData } = useApi<PurchaseContract>(`${c.base}/purchase-contracts/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "close" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !pc) return <Loading />;
  if (error || !pc) return <Alert>{error ?? "Contract not found."}</Alert>;
  const call = (action: string, msg: string, body?: unknown) => act.run(async () => {
    setData(await docAction<PurchaseContract>(`${c.base}/purchase-contracts/${pc.id}/${action}`, body)); setDialog(null); setNotice(msg);
  });
  if (editing) return <>
    <PageHeader title={`Edit ${pc.number}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    <PurchaseContractForm existing={pc} onSaved={(x) => { setData(x); setEditing(false); setNotice("Saved."); }} />
  </>;
  const isMaker = pc.createdBy === me?.user.id;
  const st = CONTRACT_STATUS[pc.status];
  return (
    <>
      <PageHeader title={pc.number ?? "Purchase contract"} subtitle={<><Badge tone={st.tone}>{st.label}</Badge> &nbsp;{pc.supplierName} · valid {date(pc.validFrom)} – {date(pc.validTo)}</>}
        actions={<>
          {pc.status === "Draft" && c.has("purchase.create") && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", "Submitted.")}>Submit</Button>
          </>}
          {pc.status === "PendingApproval" && c.has("purchase.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", "Approved — the contract is active.")}>Approve</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {pc.status === "Active" && c.has("purchase.create") && <Link className="btn btn-primary" href={`${c.path}/purchase-orders/new?contract=${pc.id}`}>Create PO from contract</Link>}
          {pc.status === "Active" && c.has("purchase.approve") && <Button onClick={() => setDialog("close")}>Close</Button>}
          {(pc.status === "Draft" || pc.status === "PendingApproval" || pc.status === "Active") && c.has(pc.status === "Active" ? "purchase.approve" : "purchase.create") &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel contract</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {pc.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user.</Alert>}
      {pc.status === "Draft" && pc.rejectionReason && <Alert kind="info">Returned: {pc.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card"><div className="table-wrap"><table>
          <thead><tr><th>#</th><th>Description</th><th className="num">Agreed</th><th className="num">Released</th><th className="num">Remaining</th><th className="num">Rate</th><th className="num">GST %</th></tr></thead>
          <tbody>{pc.lines.map((l) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)} {l.uom}</td>
              <td className="num">{qtyFmt(l.releasedQuantity)}</td><td className="num">{qtyFmt(l.remainingQuantity)}</td><td className="num">{money(l.rate)}</td><td className="num">{l.gstRate}</td></tr>
          ))}</tbody>
          <tfoot>
            <tr><td colSpan={6}>Contract value</td><td className="num"><strong>{money(pc.totalValue)}</strong></td></tr>
            <tr><td colSpan={6}>Released value</td><td className="num">{money(pc.releasedValue)}</td></tr>
          </tfoot>
        </table></div></div>
        <div className="card"><div className="card-body">
          <dl className="meta-list">
            <dt>Contract date</dt><dd>{date(pc.contractDate)}</dd>
            {pc.supplierReference && <><dt>Supplier ref.</dt><dd>{pc.supplierReference}</dd></>}
            {pc.terms && <><dt>Terms</dt><dd>{pc.terms}</dd></>}
            {pc.notes && <><dt>Notes</dt><dd>{pc.notes}</dd></>}
            <dt>Created</dt><dd className="small">{dateTime(pc.createdAt)}</dd>
            {pc.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(pc.approvedAt)}</dd></>}
          </dl>
        </div></div>
      </div>
      <div className="card">
        <div className="card-head"><h2>Releases</h2></div>
        {pc.releases.length === 0 ? <Empty title="No purchase orders against this contract yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>Order date</th><th>Purchase order</th><th>Status</th><th>Contract line</th><th className="num">Quantity</th></tr></thead>
          <tbody>{pc.releases.map((r, i) => (
            <tr key={`${r.purchaseOrderId}-${i}`}><td>{date(r.orderDate)}</td><td className="mono"><Link href={`${c.path}/purchase-orders/${r.purchaseOrderId}`}>{r.poNumber ?? "draft"}</Link></td>
              <td>{r.status}</td><td>{r.contractLineNo}</td><td className="num">{qtyFmt(r.quantity)}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <ReasonModal title="Reject contract" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} note="The contract returns to draft with your reason."
        onConfirm={(reason) => void call("reject", "Returned to draft.", { reason })} />
      <Modal title={dialog === "close" ? "Close contract" : "Cancel contract"} open={dialog === "close" || dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>Back</Button><Button variant="danger" busy={act.busy}
          onClick={() => void (dialog === "close" ? call("close", "Closed.") : call("cancel", "Cancelled."))}>{dialog === "close" ? "Close contract" : "Cancel contract"}</Button></>}>
        <p className="muted" style={{ marginTop: 0 }}>{dialog === "close"
          ? "No further purchase orders can be released against it. Orders already approved are not affected."
          : "Only possible while nothing has been released against the contract."}</p>
      </Modal>
    </>
  );
}
