"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { TdsChallan } from "@/lib/types";
import { Alert, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { CancelModal, docAction, JournalLink, ReasonModal } from "@/components/purchasing";
import { TdsChallanForm } from "@/components/TdsChallanForm";
import { Attachments } from "@/components/Attachments";

export default function TdsChallanDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: x, error, loading, setData, reload } = useApi<TdsChallan>(`${c.base}/tds-challans/${id}`);
  const [dialog, setDialog] = useState<null | "reject" | "cancel">(null);
  const [editing, setEditing] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !x) return <Loading />;
  if (error || !x) return <Alert>{error ?? "Challan not found."}</Alert>;
  const call = (action: string, body?: unknown, msg?: (r: TdsChallan) => string) => act.run(async () => {
    const r = await docAction<TdsChallan>(`${c.base}/tds-challans/${x.id}/${action}`, body);
    setData(r); setDialog(null); setNotice(msg?.(r) ?? null);
  });
  if (editing) return (
    <>
      <PageHeader title={`Edit ${x.number}`} />
      <TdsChallanForm existing={x} onSaved={() => { setEditing(false); void reload(); }} />
    </>
  );
  const isMaker = x.createdBy === me?.user.id;
  const posted = x.status === "Posted";
  const from = c.accounts.find((a) => a.id === x.paidFromAccountId);
  return (
    <>
      <PageHeader title={x.number ?? "TDS challan"} subtitle={<><StatusBadge status={x.status} /> &nbsp;For {x.periodMonth.slice(0, 7)} · {date(x.challanDate)} · {money(x.amount)}</>}
        actions={<>
          {x.status === "Draft" && c.has("tds.deposit") && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, (r) => (r.status === "Posted" ? "Challan posted." : "Submitted for approval."))}>
              {c.company.requirePaymentApproval ? "Submit for approval" : "Post challan"}</Button>
            <Button onClick={() => setEditing(true)}>Edit</Button>
          </>}
          {x.status === "PendingApproval" && c.has("payments.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, () => "Approved and posted.")}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {((!posted && x.status !== "Cancelled" && c.has("tds.deposit")) || (posted && c.has("payments.approve"))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel challan</Button>}
          <Button variant="ghost" onClick={() => window.print()}>Print</Button>
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {x.status === "PendingApproval" && isMaker && <Alert kind="info">Awaiting approval by another user.</Alert>}
      {x.rejectionReason && x.status === "Draft" && <Alert kind="warning">Returned by approver: {x.rejectionReason}</Alert>}
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>Sections</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>Section</th><th className="num">Amount</th></tr></thead>
            <tbody>{x.lines.map((l) => <tr key={l.id}><td className="mono">{l.sectionCode}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td>Total</td><td className="num"><strong>{money(x.amount)}</strong></td></tr></tfoot>
          </table></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>Details</h2>
          <dl className="meta-list">
            <dt>Paid from</dt><dd>{from ? `${from.code} · ${from.name}` : ""}</dd>
            <dt>BSR code</dt><dd className="mono">{x.bsrCode ?? "—"}</dd>
            <dt>Challan serial</dt><dd className="mono">{x.challanSerial ?? "—"}</dd>
            <dt>Created</dt><dd className="small">{dateTime(x.createdAt)}</dd>
            {x.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(x.approvedAt)}</dd></>}
          </dl>
          {x.notes && <p>{x.notes}</p>}
          <p><JournalLink id={x.journalId} /></p>
        </div></div>
      </div>
      <ReasonModal title="Reject challan" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy} onConfirm={(reason) => void call("reject", { reason }, () => "Returned to the maker as a draft.")} />
      <CancelModal open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy} posted={posted} minDate={x.challanDate} what="challan"
        onConfirm={(body) => void call("cancel", body, () => "Challan cancelled.")} />
      <div className="no-print"><Attachments entityType="TdsChallan" entityId={id} /></div>
    </>
  );
}
