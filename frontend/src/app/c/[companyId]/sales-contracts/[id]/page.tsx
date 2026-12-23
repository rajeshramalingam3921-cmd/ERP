"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, qtyFmt } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { asSalesDoc, CONTRACT_STATUS, type SalesContract } from "@/lib/enterpriseP3Types";
import { Alert, Badge, Button, Empty, Loading, Modal, PageHeader } from "@/components/ui";
import { docAction, ReasonModal } from "@/components/purchasing";
import { SalesDocForm } from "@/components/SalesDocForm";

export default function SalesContractDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: sc, error, loading, setData, reload } = useApi<SalesContract>(`${c.base}/sales-contracts/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "close" | "cancel">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !sc) return <Loading />;
  if (error || !sc) return <Alert>{error ?? "Contract not found."}</Alert>;
  const call = (action: string, msg: string, body?: unknown) => act.run(async () => {
    setData(await docAction<SalesContract>(`${c.base}/sales-contracts/${sc.id}/${action}`, body)); setDialog(null); setNotice(msg);
  });
  if (editing) return <>
    <PageHeader title={`Edit ${sc.number}`} actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
    <SalesDocForm kind="contract" existing={asSalesDoc(sc)} onSaved={() => { setEditing(false); setNotice("Saved."); void reload(); }} />
  </>;
  const isMaker = sc.createdBy === me?.user.id;
  const st = CONTRACT_STATUS[sc.status];
  return (
    <>
      <PageHeader title={sc.number ?? "Sales contract"} subtitle={<><Badge tone={st.tone}>{st.label}</Badge> &nbsp;{sc.customerName} · valid {date(sc.validFrom)} – {date(sc.validTo)}</>}
        actions={<>
          {sc.status === "Draft" && c.has("sales.create") && <>
            <Button onClick={() => setEditing(true)}>Edit</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", "Submitted.")}>Submit</Button>
          </>}
          {sc.status === "PendingApproval" && c.has("sales.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", "Approved — the contract is active.")}>Approve</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {sc.status === "Active" && c.has("sales.create") && <Link className="btn btn-primary" href={`${c.path}/sales-orders/new?contract=${sc.id}`}>Create order from contract</Link>}
          {sc.status === "Active" && c.has("sales.approve") && <Button onClick={() => setDialog("close")}>Close</Button>}
          {(sc.status === "Draft" || sc.status === "PendingApproval" || sc.status === "Active") && c.has(sc.status === "Active" ? "sales.approve" : "sales.create") &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel contract</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {sc.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user.</Alert>}
      {sc.status === "Draft" && sc.rejectionReason && <Alert kind="info">Returned: {sc.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card"><div className="table-wrap"><table>
          <thead><tr><th>#</th><th>Description</th><th className="num">Agreed</th><th className="num">Released</th><th className="num">Remaining</th><th className="num">Rate</th><th className="num">Disc %</th><th className="num">GST %</th></tr></thead>
          <tbody>{sc.lines.map(({ line: l, releasedQuantity, remainingQuantity }) => (
            <tr key={l.id}><td className="muted">{l.lineNo}</td><td>{l.description}</td><td className="num">{qtyFmt(l.quantity)} {l.uom}</td>
              <td className="num">{qtyFmt(releasedQuantity)}</td><td className="num">{qtyFmt(remainingQuantity)}</td><td className="num">{money(l.rate)}</td>
              <td className="num">{l.discountPercent || ""}</td><td className="num">{l.gstRate}</td></tr>
          ))}</tbody>
          <tfoot>
            <tr><td colSpan={7}>Taxable value</td><td className="num"><strong>{money(sc.taxableAmount)}</strong></td></tr>
            <tr><td colSpan={7}>Released (taxable)</td><td className="num">{money(sc.releasedValue)}</td></tr>
          </tfoot>
        </table></div></div>
        <div className="card"><div className="card-body">
          <dl className="meta-list">
            <dt>Contract date</dt><dd>{date(sc.contractDate)}</dd>
            {sc.customerReference && <><dt>Customer ref.</dt><dd>{sc.customerReference}</dd></>}
            <dt>GST</dt><dd>{sc.isInterState ? "Inter-state (IGST)" : "Intra-state (CGST + SGST)"}</dd>
            {sc.terms && <><dt>Terms</dt><dd>{sc.terms}</dd></>}
            <dt>Created</dt><dd className="small">{dateTime(sc.createdAt)}</dd>
            {sc.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(sc.approvedAt)}</dd></>}
          </dl>
        </div></div>
      </div>
      <div className="card">
        <div className="card-head"><h2>Releases</h2></div>
        {sc.releases.length === 0 ? <Empty title="No sales orders against this contract yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>Order date</th><th>Sales order</th><th>Status</th><th>Contract line</th><th className="num">Quantity</th></tr></thead>
          <tbody>{sc.releases.map((r, i) => (
            <tr key={`${r.salesOrderId}-${i}`}><td>{date(r.orderDate)}</td><td className="mono"><Link href={`${c.path}/sales-orders/${r.salesOrderId}`}>{r.orderNumber ?? "draft"}</Link></td>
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
          ? "No further sales orders can be released against it. Orders already approved are not affected."
          : "Only possible while nothing has been released against the contract."}</p>
      </Modal>
    </>
  );
}
