"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, JOURNAL_SOURCE_LABEL, money, moneyOrBlank, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Journal } from "@/lib/types";
import { Alert, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { JournalForm } from "@/components/JournalForm";
import { Attachments } from "@/components/Attachments";
import { ApprovalChainCard, useApprovalChain } from "@/components/ApprovalChain";
import { rich, useT } from "@/lib/i18n";

export default function JournalDetail() {
  const tl = useT();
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
  const chain = useApprovalChain("Journal", j);

  if (loading && !j) return <Loading />;
  if (error || !j) return <Alert>{error ?? tl("Journal not found.")}</Alert>;

  const isMaker = j.createdBy === me?.user.id || j.submittedBy === me?.user.id;
  const call = (action: string, body?: unknown, message?: string | ((r: Journal) => string)) => act.run(async () => {
    const r = await api<Journal>(`${c.base}/journals/${j.id}/${action}`, { method: "POST", body: body ?? {} });
    setDialog(null); setReason("");
    if (action === "reverse") { setNotice(tl("Reversal {number} posted.", { number: r.number })); setData(await api<Journal>(`${c.base}/journals/${j.id}`)); }
    else { setData(r); setNotice(typeof message === "function" ? message(r) : message ?? null); }
  });

  if (editing) return (
    <>
      <PageHeader title="Edit draft journal" actions={<Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>} />
      <JournalForm existing={j} onSaved={(saved) => { setData(saved); setEditing(false); setNotice(tl("Draft saved.")); }} />
    </>
  );

  const draft = j.status === "Draft", pending = j.status === "PendingApproval", posted = j.status === "Posted";
  const needsApproval = c.company.requireJournalApproval || chain.applies;

  return (
    <>
      <PageHeader
        title={j.number ?? tl("Draft journal")}
        subtitle={<><StatusBadge status={j.status} /> &nbsp;{tl(j.type)} · {date(j.journalDate)}{" "}{tl("· Branch")}{" "}{j.branchCode}</>}
        actions={<>
          {draft && c.has("journal.create") && <Button onClick={() => setEditing(true)}>{tl("Edit")}</Button>}
          {draft && needsApproval && c.has("journal.create") && <Button variant="primary" busy={act.busy} onClick={() => void call("submit", undefined, tl("Submitted for approval."))}>{tl("Submit for approval")}</Button>}
          {draft && !needsApproval && chain.known && c.has("journal.post") && <Button variant="primary" busy={act.busy} onClick={() => void call("post", undefined, tl("Journal posted to the ledger."))}>{tl("Post")}</Button>}
          {chain.decides(c.has("journal.approve") && !isMaker) && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", undefined, (r) => chain.approved(r.status, tl("Approved and posted.")))}>{chain.approveLabel(tl("Approve & post"))}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Reject")}</Button>
          </>}
          {(draft || pending) && c.has("journal.create") && <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel journal")}</Button>}
          {posted && j.type !== "Reversal" && c.has("journal.reverse") && <Button variant="danger" onClick={() => setDialog("reverse")}>{tl("Reverse")}</Button>}
          <Button variant="ghost" onClick={() => window.print()}>{tl("Print")}</Button>
        </>}
      />
      <div className="print-only"><h2>{c.company.name}</h2><p>{tl("Journal voucher")}{" "}{j.number ?? tl("(draft)")} · {date(j.journalDate)}</p></div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {pending && isMaker && <Alert kind="info">{tl("Awaiting approval by another user. You cannot approve a journal you created or submitted.")}</Alert>}
      {j.rejectionReason && draft && <Alert kind="warning">{tl("Returned by approver:")}{" "}{j.rejectionReason}</Alert>}
      {j.reversedById && <Alert kind="info">{rich(tl("This journal was reversed by {entry}. Both remain in the ledger."), { entry: <Link href={`${c.path}/journals/${j.reversedById}`}>{tl("the reversing entry")}</Link> })}</Alert>}
      {j.autoReverseOn && !j.reversedById && <Alert kind="info">{tl("Accrual: set to reverse on {date}.", { date: date(j.autoReverseOn) })}{j.status === "Posted" && <>{" "}<Link href={`${c.path}/accruals`}>{tl("Accruals")}</Link></>}</Alert>}
      {j.reversalOfId && <Alert kind="info">{rich(tl("This entry reverses {entry}."), { entry: <Link href={`${c.path}/journals/${j.reversalOfId}`}>{j.reference ?? tl("the original journal")}</Link> })}</Alert>}
      <ApprovalChainCard of={chain} status={j.status} />

      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{tl("Entries")}</h2></div>
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>{tl("Account")}</th><th>{tl("Note")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th></tr></thead>
            <tbody>{j.lines.map((l) => (
              <tr key={l.id}>
                <td className="muted">{l.lineNo}</td>
                <td><Link href={`${c.path}/reports/ledger?account=${l.accountId}`}><span className="mono">{l.accountCode}</span> {l.accountName}</Link></td>
                <td className="muted">{l.partyName && <div><span className="badge">{tl("Supplier")}</span> {l.partyName}</div>}{l.description}</td>
                <td className="num">{moneyOrBlank(l.debit)}</td><td className="num">{moneyOrBlank(l.credit)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={3}>{tl("Total")}</td><td className="num">{money(j.totalDebit)}</td><td className="num">{money(j.totalCredit)}</td></tr></tfoot>
          </table></div>
          <div className="card-body"><strong>{tl("Narration:")}</strong> {j.narration}{j.reference && <> · <strong>{tl("Ref:")}</strong> {j.reference}</>}</div>
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("History")}</h2>
          <dl className="meta-list">
            <dt>{tl("Created")}</dt><dd>{j.createdByName ?? "—"}<div className="muted small">{dateTime(j.createdAt)}</div></dd>
            {j.submittedAt && <><dt>{tl("Submitted")}</dt><dd className="small">{dateTime(j.submittedAt)}</dd></>}
            {j.approvedAt && <><dt>{tl("Approved")}</dt><dd>{j.approvedByName}<div className="muted small">{dateTime(j.approvedAt)}</div></dd></>}
            {j.postedAt && <><dt>{tl("Posted")}</dt><dd>{j.postedByName}<div className="muted small">{dateTime(j.postedAt)}</div></dd></>}
            <dt>{tl("Source")}</dt><dd>{tl(JOURNAL_SOURCE_LABEL[j.sourceType] ?? j.sourceType)}</dd>
          </dl>
          {c.has("audit.view") && <p><Link href={`${c.path}/audit?entityType=Journal&entityId=${j.id}`}>{tl("View audit trail")}</Link></p>}
        </div></div>
      </div>

      <Modal title="Reject journal" open={dialog === "reject"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => void call("reject", { reason }, tl("Returned to the maker as a draft."))}>{tl("Reject")}</Button></>}>
        <Field label="Reason (shown to the maker)"><textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} autoFocus /></Field>
      </Modal>
      <Modal title="Reverse journal" open={dialog === "reverse"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} disabled={!reason.trim()} onClick={() => void call("reverse", { reversalDate: revDate, reason })}>{tl("Post reversal")}</Button></>}>
        <p className="muted" style={{ marginTop: 0 }}>{tl("A new journal with debits and credits swapped will be posted. The original stays in the ledger, marked as reversed. This cannot be undone.")}</p>
        <div className="form-grid">
          <Field label="Reversal date"><input type="date" value={revDate} min={j.journalDate} onChange={(e) => setRevDate(e.target.value)} /></Field>
          <Field label="Reason" wide><textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} /></Field>
        </div>
      </Modal>
      <Modal title="Cancel journal" open={dialog === "cancel"} onClose={() => setDialog(null)}
        footer={<><Button onClick={() => setDialog(null)}>{tl("Keep it")}</Button><Button variant="danger" busy={act.busy} onClick={() => void call("cancel", undefined, tl("Journal cancelled."))}>{tl("Cancel journal")}</Button></>}>
        <p>{tl("This unposted journal will be marked as cancelled. It never affected the ledger and will remain visible for audit.")}</p>
      </Modal>
      <div className="no-print"><Attachments entityType="Journal" entityId={id} /></div>
    </>
  );
}
