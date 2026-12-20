"use client";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, moneyOrBlank, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Journal } from "@/lib/types";
import { Alert, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { JournalForm } from "@/components/JournalForm";
import { Attachments } from "@/components/Attachments";

export default function JournalDetail() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const { data: j, error, loading, setData } = useApi<Journal>(`${c.base}/journals/${id}`);
  const [editing, setEditing] = useState(false);
  const [dialog, setDialog] = useState<null | "reject" | "reverse" | "cancel">(null);
  const [reason, setReason] = useState("");
  const [revDate, setRevDate] = useState(todayIso());
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();

  if (loading && !j) return <Loading />;
  if (error || !j) return <Alert>{error ?? "Journal not found."}</Alert>;

  const isMaker = j.createdBy === me?.user.id || j.submittedBy === me?.user.id;
  const call = (action: string, body?: unknown, message?: string) => act.run(async () => {
    const r = await api<Journal>(`${c.base}/journals/${j.id}/${action}`, { method: "POST", body: body ?? {} });
    setDialog(null); setReason("");
    if (action === "reverse") { setNotice(`Reversal ${r.number} posted.`); setData(await api<Journal>(`${c.base}/journals/${j.id}`)); }
    else { setData(r); setNotice(message ?? null); }
  });

  if (editing) return (
    <>
      <PageHeader title="Edit draft journal" actions={<Button onClick={() => setEditing(false)}>Cancel</Button>} />
      <JournalForm existing={j} onSaved={(saved) => { setData(saved); setEditing(false); setNotice("Draft saved."); }} />
    </>
  );

  const draft = j.status === "Draft", pending = j.status === "PendingApproval", posted = j.status === "Posted";
  const needsApproval = c.company.requireJournalApproval;

  return (
    <>
      <PageHeader
        title={j.number ?? "Draft journal"}
        subtitle={<><StatusBadge status={j.status} /> &nbsp;{j.type} · {date(j.journalDate)} · Branch {j.branchCode}</>}
        actions={<>
          {draft && c.has("journal.create") && <Button onClick={() => setEditing(true)}>Edit</Button>}
          {draft && needsApproval && c.has("journal.create") && <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, "Submitted for approval.")}>Submit for approval</Button>}
          {draft && !needsApproval && c.has("journal.post") && <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, "Journal posted to the ledger.")}>Post</Button>}
          {pending && c.has("journal.approve") && !isMaker && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, "Approved and posted.")}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Reject</Button>
          </>}
          {(draft || pending) && c.has("journal.create") && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel journal</Button>}
          {posted && j.type !== "Reversal" && c.has("journal.reverse") && <Button variant="danger" onClick={() => setDialog("reverse")}>Reverse</Button>}
          <Button variant="ghost" onClick={() => window.print()}>Print</Button>
        </>}
      />
      <div className="print-only"><h2>{c.company.name}</h2><p>Journal voucher {j.number ?? "(draft)"} · {date(j.journalDate)}</p></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {pending && isMaker && <Alert kind="info">Awaiting approval by another user. You cannot approve a journal you created or submitted.</Alert>}
      {j.rejectionReason && draft && <Alert kind="warning">Returned by approver: {j.rejectionReason}</Alert>}
      {j.reversedById && <Alert kind="info">This journal was reversed by <Link href={`${c.path}/journals/${j.reversedById}`}>the reversing entry</Link>. Both remain in the ledger.</Alert>}
      {j.autoReverseOn && !j.reversedById && <Alert kind="info">Accrual: set to reverse on {date(j.autoReverseOn)}{j.status === "Posted" && <> — see <Link href={`${c.path}/accruals`}>Accruals</Link></>}.</Alert>}
      {j.reversalOfId && <Alert kind="info">This entry reverses <Link href={`${c.path}/journals/${j.reversalOfId}`}>{j.reference ?? "the original journal"}</Link>.</Alert>}

      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>Entries</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>Account</th><th>Note</th><th className="num">Debit</th><th className="num">Credit</th></tr></thead>
            <tbody>{j.lines.map((l) => (
              <tr key={l.id}>
                <td className="muted">{l.lineNo}</td>
                <td><Link href={`${c.path}/reports/ledger?account=${l.accountId}`}><span className="mono">{l.accountCode}</span> {l.accountName}</Link></td>
                <td className="muted">{l.partyName && <div><span className="badge">Supplier</span> {l.partyName}</div>}{l.description}</td>
                <td className="num">{moneyOrBlank(l.debit)}</td><td className="num">{moneyOrBlank(l.credit)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={3}>Total</td><td className="num">{money(j.totalDebit)}</td><td className="num">{money(j.totalCredit)}</td></tr></tfoot>
          </table></div>
          <div className="card-body"><strong>Narration:</strong> {j.narration}{j.reference && <> · <strong>Ref:</strong> {j.reference}</>}</div>
        </div>
        <div className="card"><div className="card-body">
          <h2>History</h2>
          <dl className="meta-list">
            <dt>Created</dt><dd>{j.createdByName ?? "—"}<div className="muted small">{dateTime(j.createdAt)}</div></dd>
            {j.submittedAt && <><dt>Submitted</dt><dd className="small">{dateTime(j.submittedAt)}</dd></>}
            {j.approvedAt && <><dt>Approved</dt><dd>{j.approvedByName}<div className="muted small">{dateTime(j.approvedAt)}</div></dd></>}
            {j.postedAt && <><dt>Posted</dt><dd>{j.postedByName}<div className="muted small">{dateTime(j.postedAt)}</div></dd></>}
            <dt>Source</dt><dd>{j.sourceType}</dd>
          </dl>
          {c.has("audit.view") && <p><Link href={`${c.path}/audit?entityType=Journal&entityId=${j.id}`}>View audit trail</Link></p>}
        </div></div>
      </div>

      <Modal title="Reject journal" open={dialog === "reject"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>Back</Button><Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => void call("reject", { reason }, "Returned to the maker as a draft.")}>Reject</Button></>}>
        <Field label="Reason (shown to the maker)"><textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} autoFocus /></Field>
      </Modal>
      <Modal title="Reverse journal" open={dialog === "reverse"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>Back</Button><Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => void call("reverse", { reversalDate: revDate, reason })}>Post reversal</Button></>}>
        <p className="muted" style={{ marginTop: 0 }}>A new journal with debits and credits swapped will be posted. The original stays in the ledger, marked as reversed. This cannot be undone.</p>
        <div className="form-grid">
          <Field label="Reversal date"><input type="date" value={revDate} min={j.journalDate} onChange={(e) => setRevDate(e.target.value)} /></Field>
          <Field label="Reason" wide><textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
        </div>
      </Modal>
      <Modal title="Cancel journal" open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>Keep it</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, "Journal cancelled.")}>Cancel journal</Button></>}>
        <p>This unposted journal will be marked as cancelled. It never affected the ledger and will remain visible for audit.</p>
      </Modal>
      <div className="no-print"><Attachments entityType="Journal" entityId={id} /></div>
    </>
  );
}
