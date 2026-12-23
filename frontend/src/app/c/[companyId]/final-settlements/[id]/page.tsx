"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { EXIT_REASON_LABEL } from "@/components/hr";
import { isSettlementDeduction, SETTLEMENT_KIND_LABEL, type Settlement } from "@/lib/hrTypes";
import { PdfButton } from "@/components/ExportButtons";
import { SettlementForm } from "@/components/settlements";
import { AccountSelect, JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";

export default function SettlementPage() {
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { me } = useAuth();
  const path = `${c.base}/final-settlements/${id}`;
  const { data: s, error, loading, setData } = useApi<Settlement>(path);
  const [dialog, setDialog] = useState<null | "reject" | "cancel" | "pay" | "cancelPayment" | "edit">(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !s) return <Loading />;
  if (error || !s) return <Alert>{error ?? "Settlement not found."}</Alert>;
  const call = (action: string, body: unknown, msg: string) => act.run(async () => {
    setData(await api<Settlement>(`${path}/${action}`, { method: "POST", body })); setDialog(null); setNotice(msg);
  });
  const canManage = c.has("payroll.manage"), canApprove = c.has("payroll.approve");
  const isPreparer = s.createdBy === me?.user.id || s.submittedBy === me?.user.id;
  const shown = s.lines.filter((l) => l.kind !== "EmployerContribution");
  const employer = s.lines.filter((l) => l.kind === "EmployerContribution");
  const canCancel = (s.status === "Approved" && canApprove) || ((s.status === "Draft" || s.status === "PendingApproval") && canManage);

  if (dialog === "edit") return <SettlementForm existing={s} onCancel={() => setDialog(null)} onSaved={(x) => { setData(x); setDialog(null); setNotice("Draft recalculated and saved."); }} />;

  return (
    <>
      <PageHeader title={`Full & final — ${s.employeeName}`}
        subtitle={<><StatusBadge status={s.status} /> &nbsp;{s.employeeCode} · left {date(s.exitDate)} · net {money(s.net)}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/final-settlements`}>All settlements</Link>
          <PdfButton path={`${path}/pdf`} name={`settlement-${s.employeeCode}.pdf`} label="Statement PDF" />
          {s.status === "Draft" && canManage && <>
            <Button onClick={() => setDialog("edit")}>Edit / recalculate</Button>
            <Button variant="primary" busy={act.busy} onClick={() => void call("submit", {}, "Submitted for approval.")}>Submit for approval</Button>
          </>}
          {s.status === "PendingApproval" && canApprove && !isPreparer && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", {}, "Approved and posted to the ledger.")}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Return</Button>
          </>}
          {s.status === "Approved" && canManage && s.net > 0 && <Button variant="primary" onClick={() => { act.setError(null); setDialog("pay"); }}>Record payment</Button>}
          {s.status === "Paid" && canApprove && <Button variant="ghost" onClick={() => setDialog("cancelPayment")}>Cancel payment</Button>}
          {canCancel && <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel settlement</Button>}
        </>} />
      <Alert kind="warning"><strong>Needs professional review.</strong> {s.reviewNotice}</Alert>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {s.status === "PendingApproval" && isPreparer && <Alert kind="info">Awaiting approval by another user.</Alert>}
      {s.rejectionReason && s.status === "Draft" && <Alert kind="warning">Returned by approver: {s.rejectionReason}</Alert>}
      {s.cancelReason && <Alert kind="warning">Cancelled: {s.cancelReason}</Alert>}

      <div className="grid grid-2">
        <div className="card"><div className="card-body">
          <dl className="meta-list">
            <dt>Employee</dt><dd>{s.employeeCode} · {s.employeeName}</dd>
            <dt>Branch</dt><dd>{s.branchName}</dd>
            <dt>Joined / left</dt><dd>{date(s.dateOfJoining)} – {date(s.exitDate)}{s.exitReason && ` (${EXIT_REASON_LABEL[s.exitReason] ?? s.exitReason})`}</dd>
            <dt>Service</dt><dd>{s.serviceYears} year(s)</dd>
            <dt>Salary days</dt><dd>{s.salaryDays}</dd>
            <dt>Leave days encashed</dt><dd>{s.leaveDays}</dd>
            <dt>Settlement date</dt><dd>{date(s.settlementDate)}</dd>
            {s.overrideNote && <><dt>Override</dt><dd>{s.overrideNote}</dd></>}
            {s.notes && <><dt>Notes</dt><dd>{s.notes}</dd></>}
          </dl>
        </div></div>
        <div className="card"><div className="card-body">
          <h2>Workflow and ledger</h2>
          <dl className="meta-list">
            <dt>Prepared</dt><dd className="small">{dateTime(s.createdAt)}</dd>
            {s.submittedAt && <><dt>Submitted</dt><dd className="small">{dateTime(s.submittedAt)}</dd></>}
            {s.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(s.approvedAt)}</dd></>}
            {s.paymentDate && <><dt>Paid</dt><dd>{date(s.paymentDate)}{s.paymentReference && ` · ${s.paymentReference}`}</dd></>}
          </dl>
          <p className="row gap-sm"><JournalLink id={s.journalId}>Settlement journal</JournalLink><JournalLink id={s.paymentJournalId}>Payment journal</JournalLink></p>
        </div></div>
      </div>

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head"><h2>Statement</h2></div>
        <div className="table-wrap"><table>
          <thead><tr><th>Item</th><th>Type</th><th>Basis</th><th className="num">Provision used</th><th className="num">Earnings</th><th className="num">Deductions</th></tr></thead>
          <tbody>{shown.map((l) => (
            <tr key={l.lineNo}><td>{l.description}</td><td>{SETTLEMENT_KIND_LABEL[l.kind]}</td><td className="small muted">{l.basis}</td>
              <td className="num">{l.provisionUsed ? money(l.provisionUsed) : ""}</td>
              <td className="num">{isSettlementDeduction(l.kind) ? "" : money(l.amount)}</td><td className="num">{isSettlementDeduction(l.kind) ? money(l.amount) : ""}</td></tr>
          ))}</tbody>
          <tfoot>
            <tr><td colSpan={4}>Total</td><td className="num">{money(s.totalEarnings)}</td><td className="num">{money(s.totalDeductions)}</td></tr>
            <tr><td colSpan={5}><strong>Net payable</strong></td><td className="num" data-testid="settlement-net"><strong>{money(s.net)}</strong></td></tr>
          </tfoot>
        </table></div>
        {employer.length > 0 && <p className="muted small" style={{ padding: "0 16px" }}>Employer contributions (not paid to the employee):{" "}
          {employer.map((l) => `${l.description} ${money(l.amount)}`).join(", ")}</p>}
      </div>

      <ReasonModal title="Return settlement to the preparer" action="Return" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy}
        onConfirm={(reason) => void call("reject", { reason }, "Returned as a draft.")} />
      <ReasonModal title="Cancel settlement" action="Cancel settlement" open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy}
        note={s.status === "Approved" ? "The settlement journal is reversed, encashed leave is restored and advances become outstanding again." : undefined}
        onConfirm={(reason) => void call("cancel", { reason }, "Settlement cancelled.")} />
      <ReasonModal title="Cancel settlement payment" action="Cancel payment" open={dialog === "cancelPayment"} onClose={() => setDialog(null)} busy={act.busy}
        note="The payment journal is reversed and the settlement becomes approved and unpaid."
        onConfirm={(reason) => void call("payment/cancel", { reason }, "Payment cancelled.")} />
      {dialog === "pay" && <PayModal s={s} onClose={() => setDialog(null)} onPaid={(x) => { setData(x); setDialog(null); setNotice("Payment posted."); }} />}
    </>
  );
}

function PayModal({ s, onClose, onPaid }: { s: Settlement; onClose: () => void; onPaid: (s: Settlement) => void }) {
  const c = useCompany();
  const [f, setF] = useState({ paymentDate: todayIso() < s.settlementDate ? s.settlementDate : todayIso(), paidFromAccountId: "", reference: "" });
  const [key] = useState(newIdempotencyKey);
  const act = useAction();
  const pay = () => {
    if (!f.paidFromAccountId) { act.setError("Choose the bank or cash ledger."); return; }
    void act.run(async () => onPaid(await api<Settlement>(`${c.base}/final-settlements/${s.id}/payment`, {
      method: "POST", headers: { "Idempotency-Key": key }, body: { ...f, reference: f.reference.trim() || null } })));
  };
  return (
    <Modal title="Record settlement payment" open onClose={onClose}
      footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={pay}>Pay {money(s.net)}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Payment date"><input type="date" value={f.paymentDate} min={s.settlementDate} onChange={(e) => setF({ ...f, paymentDate: e.target.value })} /></Field>
        <AccountSelect label="Paid from" value={f.paidFromAccountId} onChange={(v) => setF({ ...f, paidFromAccountId: v })}
          accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && (a.subtype === "Bank" || a.subtype === "Cash"))} />
        <Field label="Reference"><input value={f.reference} maxLength={100} onChange={(e) => setF({ ...f, reference: e.target.value })} /></Field>
      </div>
    </Modal>
  );
}
