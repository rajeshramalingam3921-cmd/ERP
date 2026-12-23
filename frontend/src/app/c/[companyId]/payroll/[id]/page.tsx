"use client";
import Link from "@/components/Link";
import { useParams, useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { monthLabel, type PayrollRun, type Payslip, type SalaryPayment } from "@/lib/hrTypes";
import { KIND_LABEL } from "@/components/hr";
import { PdfButton } from "@/components/ExportButtons";
import { BankTransferPanel, PayslipEmailPanel } from "@/components/payrollDistribution";
import { AccountSelect, JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";

export default function PayrollRunPage() {
  return <Suspense fallback={<Loading />}><RunPage /></Suspense>;
}

function RunPage() {
  const { id } = useParams<{ id: string }>();
  const search = useSearchParams();
  const c = useCompany();
  const { me } = useAuth();
  const { data: r, error, loading, setData, reload } = useApi<PayrollRun>(`${c.base}/payroll-runs/${id}`);
  const [dialog, setDialog] = useState<null | "reject" | "cancel" | "pay">(null);
  const [cancelPayment, setCancelPayment] = useState<SalaryPayment | null>(null);
  const [slip, setSlip] = useState<string | null>(search.get("employee"));
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? "Payroll run not found."}</Alert>;
  const call = (action: string, body: unknown, msg: string) => act.run(async () => {
    setData(await api<PayrollRun>(`${c.base}/payroll-runs/${r.id}/${action}`, { method: "POST", body }));
    setDialog(null); setNotice(msg);
  });
  const canManage = c.has("payroll.manage"), canApprove = c.has("payroll.approve");
  const isPreparer = r.createdBy === me?.user.id || r.submittedBy === me?.user.id;
  const unpaid = r.payslips.filter((p) => !p.paid);
  const branch = (b: string) => c.branches.find((x) => x.id === b)?.name ?? "";

  return (
    <>
      <PageHeader title={`Payroll — ${monthLabel(r.month)}`}
        subtitle={<><StatusBadge status={r.status} /> &nbsp;{r.payslips.length} employee(s) · net {money(r.net)}{r.status === "Approved" && <> · paid {money(r.paid)}</>}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/payroll`}>All payroll</Link>
          {r.status === "Draft" && canManage && <>
            <Button busy={act.busy} onClick={() => void call("recalculate", {}, "Recalculated from current attendance and salaries.")}>Recalculate</Button>
            <Button variant="primary" busy={act.busy} disabled={!r.payslips.length} onClick={() => void call("submit", {}, "Submitted for approval.")}>Submit for approval</Button>
          </>}
          {r.status === "PendingApproval" && canApprove && !isPreparer && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", {}, "Approved and posted to the ledger.")}>Approve &amp; post</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>Return</Button>
          </>}
          {r.status === "Approved" && canManage && unpaid.length > 0 && <Button variant="primary" onClick={() => { act.setError(null); setDialog("pay"); }}>Record payment</Button>}
          {r.status !== "Cancelled" && ((r.status === "Approved" && canApprove) || (r.status !== "Approved" && (canManage || canApprove))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>Cancel payroll</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.status === "PendingApproval" && isPreparer && <Alert kind="info">Awaiting approval by another user.</Alert>}
      {r.rejectionReason && r.status === "Draft" && <Alert kind="warning">Returned by approver: {r.rejectionReason}</Alert>}
      {r.cancelReason && <Alert kind="warning">Cancelled: {r.cancelReason}</Alert>}
      {r.skipped.length > 0 && <Alert kind="warning">Not included: {r.skipped.map((s) => `${s.code} (${s.reason})`).join("; ")}</Alert>}

      <div className="grid grid-4">
        {([["Gross", r.gross], ["Deductions", r.deductions], ["Advance recovery", r.advanceRecovery], ["Net pay", r.net]] as const).map(([l, v]) => (
          <div key={l} className="card stat"><div className="stat-label">{l}</div><div className="stat-value">{money(v)}</div></div>
        ))}
      </div>

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head"><h2>Payslips</h2></div>
        {r.payslips.length === 0 ? <Empty title="No payslips." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Employee</th><th>Branch</th><th className="num">Payable days</th><th className="num">Gross</th><th className="num">Deductions</th>
              <th className="num">Advance</th><th className="num">Claims</th><th className="num">Net</th><th>Paid</th><th /></tr></thead>
            <tbody>{r.payslips.map((p) => (
              <tr key={p.id}><td>{p.employeeCode} · {p.employeeName}</td><td>{branch(p.branchId)}</td>
                <td className="num">{p.payableDays}{p.lopDays > 0 && <div className="muted small">{p.lopDays} LOP</div>}</td>
                <td className="num">{money(p.gross)}</td><td className="num">{money(p.deductions)}</td><td className="num">{money(p.advanceRecovery)}</td>
                <td className="num">{money(p.reimbursements)}</td><td className="num"><strong>{money(p.net)}</strong></td><td>{p.paid ? "Yes" : "No"}</td>
                <td><Button variant="ghost" onClick={() => setSlip(p.employeeId)}>Payslip</Button></td></tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={3}>Total</td><td className="num">{money(r.gross)}</td><td className="num">{money(r.deductions)}</td><td className="num">{money(r.advanceRecovery)}</td>
              <td className="num">{money(r.reimbursements)}</td><td className="num"><strong>{money(r.net)}</strong></td><td colSpan={2} /></tr></tfoot>
          </table></div>
        )}
      </div>

      <div className="grid grid-2" style={{ marginTop: 16 }}>
        <div className="card">
          <div className="card-head"><h2>By component</h2></div>
          <div className="table-wrap"><table>
            <tbody>{r.componentTotals.map((t) => <tr key={`${t.kind}-${t.code}`}><td>{t.code} · {t.name}</td><td>{KIND_LABEL[t.kind] ?? t.kind}</td><td className="num">{money(t.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td colSpan={2}>Employer contributions</td><td className="num">{money(r.employerContributions)}</td></tr></tfoot>
          </table></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>Workflow and ledger</h2>
          <dl className="meta-list">
            <dt>Prepared</dt><dd className="small">{dateTime(r.createdAt)}</dd>
            {r.submittedAt && <><dt>Submitted</dt><dd className="small">{dateTime(r.submittedAt)}</dd></>}
            {r.approvedAt && <><dt>Approved</dt><dd className="small">{dateTime(r.approvedAt)}</dd></>}
          </dl>
          {r.journalIds.length > 0 && <p>Accrual journals: {r.journalIds.map((j, i) => <span key={j}>{i > 0 && " · "}<JournalLink id={j}>{`Journal ${i + 1}`}</JournalLink></span>)}</p>}
          <h3>Payments</h3>
          {r.payments.length === 0 ? <p className="muted">None yet.</p> : (
            <div className="table-wrap"><table>
              <thead><tr><th>Date</th><th className="num">Amount</th><th className="num">Employees</th><th>Status</th><th /></tr></thead>
              <tbody>{r.payments.map((p) => (
                <tr key={p.id}><td>{date(p.paymentDate)}{p.reference && <div className="muted small">{p.reference}</div>}</td><td className="num">{money(p.amount)}</td>
                  <td className="num">{p.employees}</td><td><StatusBadge status={p.status} /></td>
                  <td className="row gap-sm">{p.journalIds.map((j) => <JournalLink key={j} id={j}>Journal</JournalLink>)}
                    {p.status === "Posted" && (canManage || canApprove) && <Button variant="ghost" onClick={() => setCancelPayment(p)}>Cancel</Button>}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div></div>
      </div>

      {r.status === "Approved" && c.has("hr.personal") && <BankTransferPanel runId={r.id} month={r.month} />}
      {r.status === "Approved" && <PayslipEmailPanel runId={r.id} />}

      <ReasonModal title="Return payroll to the preparer" action="Return" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy}
        onConfirm={(reason) => void call("reject", { reason }, "Returned as a draft.")} />
      <ReasonModal title="Cancel payroll" action="Cancel payroll" open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy}
        note={r.status === "Approved" ? "The accrual journals are reversed. Cancel any salary payments first." : undefined}
        onConfirm={(reason) => void call("cancel", { reason }, "Payroll cancelled.")} />
      <ReasonModal title="Cancel salary payment" action="Cancel payment" open={!!cancelPayment} onClose={() => setCancelPayment(null)} busy={act.busy}
        note="The payment journals are reversed and the payslips become unpaid."
        onConfirm={(reason) => void act.run(async () => {
          await api(`${c.base}/salary-payments/${cancelPayment!.id}/cancel`, { method: "POST", body: { reason } });
          setCancelPayment(null); setNotice("Payment cancelled."); await reload();
        })} />
      {dialog === "pay" && <PayModal run={r} onClose={() => setDialog(null)} onPaid={() => { setDialog(null); setNotice("Salary payment posted."); void reload(); }} />}
      {slip && <PayslipModal runId={r.id} employeeId={slip} onClose={() => setSlip(null)} />}
    </>
  );
}

function PayModal({ run, onClose, onPaid }: { run: PayrollRun; onClose: () => void; onPaid: () => void }) {
  const c = useCompany();
  const unpaid = run.payslips.filter((p) => !p.paid);
  const lastDay = (() => { const d = new Date(`${run.month}T00:00:00`); const e = new Date(d.getFullYear(), d.getMonth() + 1, 0);
    return `${e.getFullYear()}-${String(e.getMonth() + 1).padStart(2, "0")}-${String(e.getDate()).padStart(2, "0")}`; })();
  const [f, setF] = useState({ paymentDate: todayIso() > lastDay ? todayIso() : lastDay, paidFromAccountId: "", reference: "" });
  const [chosen, setChosen] = useState<string[]>(unpaid.map((p) => p.employeeId));
  const [key] = useState(newIdempotencyKey);
  const act = useAction();
  const total = unpaid.filter((p) => chosen.includes(p.employeeId)).reduce((a, p) => a + Math.round(p.net * 100), 0) / 100;
  const pay = () => {
    if (!f.paidFromAccountId || !chosen.length) { act.setError("Choose the bank ledger and at least one employee."); return; }
    void act.run(async () => {
      await api(`${c.base}/payroll-runs/${run.id}/payments`, { method: "POST", headers: { "Idempotency-Key": key },
        body: { ...f, reference: f.reference.trim() || null, employeeIds: chosen.length === unpaid.length ? null : chosen } });
      onPaid();
    });
  };
  return (
    <Modal title="Record salary payment" open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={pay}>Pay {money(total)}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Payment date" hint="On or after the last day of the payroll month."><input type="date" value={f.paymentDate} min={lastDay} onChange={(e) => setF({ ...f, paymentDate: e.target.value })} /></Field>
        <AccountSelect label="Paid from" value={f.paidFromAccountId} onChange={(v) => setF({ ...f, paidFromAccountId: v })}
          accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && (a.subtype === "Bank" || a.subtype === "Cash"))} />
        <Field label="Reference"><input value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} maxLength={100} /></Field>
      </div>
      <div className="table-wrap" style={{ marginTop: 12 }}><table>
        <thead><tr><th>Pay</th><th>Employee</th><th className="num">Net</th></tr></thead>
        <tbody>{unpaid.map((p) => (
          <tr key={p.id}><td><input type="checkbox" aria-label={`Pay ${p.employeeCode}`} checked={chosen.includes(p.employeeId)}
            onChange={(e) => setChosen(e.target.checked ? [...chosen, p.employeeId] : chosen.filter((x) => x !== p.employeeId))} /></td>
            <td>{p.employeeCode} · {p.employeeName}</td><td className="num">{money(p.net)}</td></tr>
        ))}</tbody>
      </table></div>
    </Modal>
  );
}

function PayslipModal({ runId, employeeId, onClose }: { runId: string; employeeId: string; onClose: () => void }) {
  const c = useCompany();
  const { data: p, error } = useApi<Payslip>(`${c.base}/payroll-runs/${runId}/payslips/${employeeId}`);
  const group = (kinds: string[]) => p?.lines.filter((l) => kinds.includes(l.kind)) ?? [];
  return (
    <Modal title={p ? `Payslip — ${p.employeeName}, ${monthLabel(p.month)}` : "Payslip"} open onClose={onClose} size="lg"
      footer={<><PdfButton variant="secondary" path={`${c.base}/payroll-runs/${runId}/payslips/${employeeId}/pdf`} name="payslip.pdf" />
        <Button onClick={() => window.print()}>Print</Button><Button onClick={onClose}>Close</Button></>}>
      <Alert>{error}</Alert>
      {!p ? <Loading /> : <>
        <dl className="meta-list">
          <dt>Employee</dt><dd>{p.employeeCode} · {p.employeeName}</dd>
          <dt>Designation</dt><dd>{p.designation ?? "—"}{p.department && ` · ${p.department}`}</dd>
          <dt>Branch</dt><dd>{p.branchName}</dd>
          <dt>Joined</dt><dd>{date(p.dateOfJoining)}</dd>
          {(p.pan || p.uan || p.bankAccount) && <><dt>PAN / UAN</dt><dd className="mono">{p.pan ?? "—"} / {p.uan ?? "—"}</dd><dt>Bank account</dt><dd className="mono">{p.bankAccount ?? "—"}</dd></>}
          <dt>Days</dt><dd>{p.payableDays} payable of {p.daysInMonth}{p.lopDays > 0 && `, ${p.lopDays} loss of pay`}</dd>
          {p.paidOn && <><dt>Paid on</dt><dd>{date(p.paidOn)}</dd></>}
        </dl>
        <div className="grid grid-2" style={{ marginTop: 12 }}>
          <div className="table-wrap"><table>
            <thead><tr><th>Earnings</th><th className="num">Full</th><th className="num">Paid</th></tr></thead>
            <tbody>{group(["Earning", "Reimbursement"]).map((l) => <tr key={l.kind + l.code}><td>{l.name}</td><td className="num">{money(l.fullAmount)}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td colSpan={2}>Total</td><td className="num">{money(p.gross + p.reimbursements)}</td></tr></tfoot>
          </table></div>
          <div className="table-wrap"><table>
            <thead><tr><th>Deductions</th><th className="num">Amount</th></tr></thead>
            <tbody>{group(["Deduction", "AdvanceRecovery"]).map((l) => <tr key={l.kind + l.code}><td>{l.name}<div className="muted small">{l.basis}</div></td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td>Total</td><td className="num">{money(p.deductions + p.advanceRecovery)}</td></tr></tfoot>
          </table></div>
        </div>
        <p style={{ fontSize: 18 }}><strong>Net pay: {money(p.net)}</strong></p>
        {group(["EmployerContribution"]).length > 0 && <p className="muted small">Employer contributions (not deducted): {group(["EmployerContribution"]).map((l) => `${l.name} ${money(l.amount)}`).join(", ")}</p>}
      </>}
    </Modal>
  );
}
