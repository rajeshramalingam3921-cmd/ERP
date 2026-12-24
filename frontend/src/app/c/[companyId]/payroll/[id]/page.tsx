"use client";
import Link from "@/components/Link";
import { useParams, useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, monthLabel, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { type PayrollRun, type Payslip, type SalaryPayment } from "@/lib/hrTypes";
import { KIND_LABEL } from "@/components/hr";
import { PdfButton } from "@/components/ExportButtons";
import { BankTransferPanel, PayslipEmailPanel } from "@/components/payrollDistribution";
import { AccountSelect, JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function PayrollRunPage() {
  return <Suspense fallback={<Loading />}><RunPage /></Suspense>;
}

function RunPage() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const search = useSearchParams();
  const c = useCompany();
  const { me } = useAuth();
  const { data: r, error, loading, setData, reload } = useApi<PayrollRun>(`${c.base}/payroll-runs/${id}`, { written: true });
  const [dialog, setDialog] = useState<null | "reject" | "cancel" | "pay">(null);
  const [cancelPayment, setCancelPayment] = useState<SalaryPayment | null>(null);
  const [slip, setSlip] = useState<string | null>(search.get("employee"));
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (error || !r) return <Alert>{error ?? tl("Payroll run not found.")}</Alert>;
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
      <PageHeader title={tl("Payroll — {month}", { month: monthLabel(r.month) })}
        subtitle={<><StatusBadge status={r.status} />&nbsp;{tl("{count} employee(s)", { count: r.payslips.length })}{" "}· {tl("net {net}", { net: money(r.net) })}{r.status === "Approved" && <>{" "}· {tl("paid {paid}", { paid: money(r.paid) })}</>}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/payroll`}>{tl("All payroll")}</Link>
          {r.status === "Draft" && canManage && <>
            <Button busy={act.busy} onClick={() => void call("recalculate", {}, tl("Recalculated from current attendance and salaries."))}>{tl("Recalculate")}</Button>
            <Button variant="primary" busy={act.busy} disabled={!r.payslips.length} onClick={() => void call("submit", {}, tl("Submitted for approval."))}>{tl("Submit for approval")}</Button>
          </>}
          {r.status === "PendingApproval" && canApprove && !isPreparer && <>
            <Button variant="primary" busy={act.busy} onClick={() => void call("approve", {}, tl("Approved and posted to the ledger."))}>{tl("Approve & post")}</Button>
            <Button variant="danger" onClick={() => setDialog("reject")}>{tl("Return")}</Button>
          </>}
          {r.status === "Approved" && canManage && unpaid.length > 0 && <Button variant="primary" onClick={() => { act.setError(null); setDialog("pay"); }}>{tl("Record payment")}</Button>}
          {r.status !== "Cancelled" && ((r.status === "Approved" && canApprove) || (r.status !== "Approved" && (canManage || canApprove))) &&
            <Button variant="ghost" onClick={() => setDialog("cancel")}>{tl("Cancel payroll")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {r.status === "PendingApproval" && isPreparer && <Alert kind="info">{tl("Awaiting approval by another user.")}</Alert>}
      {r.rejectionReason && r.status === "Draft" && <Alert kind="warning">{tl("Returned by approver: {rejectionReason}", { rejectionReason: r.rejectionReason })}</Alert>}
      {r.cancelReason && <Alert kind="warning">{tl("Cancelled: {cancelReason}", { cancelReason: r.cancelReason })}</Alert>}
      {r.skipped.length > 0 && <Alert kind="warning">{tl("Not included:")}{" "}{r.skipped.map((s) => `${s.code} (${tl(s.reason)})`).join("; ")}</Alert>}

      <div className="grid grid-4">
        {([["Gross", r.gross], ["Deductions", r.deductions], ["Advance recovery", r.advanceRecovery], ["Net pay", r.net]] as const).map(([l, v]) => (
          <div key={l} className="card stat"><div className="stat-label">{tl(l)}</div><div className="stat-value">{money(v)}</div></div>
        ))}
      </div>

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-head"><h2>{tl("Payslips")}</h2></div>
        {r.payslips.length === 0 ? <Empty title="No payslips." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Employee")}</th><th>{tl("Branch")}</th><th className="num">{tl("Payable days")}</th><th className="num">{tl("Gross")}</th><th className="num">{tl("Deductions")}</th>
              <th className="num">{tl("Advance")}</th><th className="num">{tl("Claims")}</th><th className="num">{tl("Net")}</th><th>{tl("Paid")}</th><th /></tr></thead>
            <tbody>{r.payslips.map((p) => (
              <tr key={p.id}><td>{p.employeeCode} · {p.employeeName}</td><td>{branch(p.branchId)}</td>
                <td className="num">{p.payableDays}{p.lopDays > 0 && <div className="muted small">{tl("{lopDays} LOP", { lopDays: p.lopDays })}</div>}</td>
                <td className="num">{money(p.gross)}</td><td className="num">{money(p.deductions)}</td><td className="num">{money(p.advanceRecovery)}</td>
                <td className="num">{money(p.reimbursements)}</td><td className="num"><strong>{money(p.net)}</strong></td><td>{p.paid ? tl("Yes") : tl("No")}</td>
                <td><Button variant="ghost" onClick={() => setSlip(p.employeeId)}>{tl("Payslip")}</Button></td></tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={3}>{tl("Total")}</td><td className="num">{money(r.gross)}</td><td className="num">{money(r.deductions)}</td><td className="num">{money(r.advanceRecovery)}</td>
              <td className="num">{money(r.reimbursements)}</td><td className="num"><strong>{money(r.net)}</strong></td><td colSpan={2} /></tr></tfoot>
          </table></div>
        )}
      </div>

      <div className="grid grid-2" style={{ marginTop: 16 }}>
        <div className="card">
          <div className="card-head"><h2>{tl("By component")}</h2></div>
          <div className="table-wrap"><table>
            <tbody>{r.componentTotals.map((t) => <tr key={`${t.kind}-${t.code}`}><td>{t.code} · {t.name}</td><td>{tl(KIND_LABEL[t.kind] ?? t.kind)}</td><td className="num">{money(t.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td colSpan={2}>{tl("Employer contributions")}</td><td className="num">{money(r.employerContributions)}</td></tr></tfoot>
          </table></div>
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Workflow and ledger")}</h2>
          <dl className="meta-list">
            <dt>{tl("Prepared")}</dt><dd className="small">{dateTime(r.createdAt)}</dd>
            {r.submittedAt && <><dt>{tl("Submitted")}</dt><dd className="small">{dateTime(r.submittedAt)}</dd></>}
            {r.approvedAt && <><dt>{tl("Approved")}</dt><dd className="small">{dateTime(r.approvedAt)}</dd></>}
          </dl>
          {r.journalIds.length > 0 && <p>{tl("Accrual journals:")}{" "}{r.journalIds.map((j, i) => <span key={j}>{i > 0 && " · "}<JournalLink id={j}>{tl("Journal {n}", { n: i + 1 })}</JournalLink></span>)}</p>}
          <h3>{tl("Payments")}</h3>
          {r.payments.length === 0 ? <p className="muted">{tl("None yet.")}</p> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Date")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Employees")}</th><th>{tl("Status")}</th><th /></tr></thead>
              <tbody>{r.payments.map((p) => (
                <tr key={p.id}><td>{date(p.paymentDate)}{p.reference && <div className="muted small">{p.reference}</div>}</td><td className="num">{money(p.amount)}</td>
                  <td className="num">{p.employees}</td><td><StatusBadge status={p.status} /></td>
                  <td className="row gap-sm">{p.journalIds.map((j) => <JournalLink key={j} id={j}>{tl("Journal")}</JournalLink>)}
                    {p.status === "Posted" && (canManage || canApprove) && <Button variant="ghost" onClick={() => setCancelPayment(p)}>{tl("Cancel")}</Button>}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div></div>
      </div>

      {r.status === "Approved" && c.has("hr.personal") && <BankTransferPanel runId={r.id} month={r.month} />}
      {r.status === "Approved" && <PayslipEmailPanel runId={r.id} />}

      <ReasonModal title={tl("Return payroll to the preparer")} action="Return" open={dialog === "reject"} onClose={() => setDialog(null)} busy={act.busy}
        onConfirm={(reason) => void call("reject", { reason }, tl("Returned as a draft."))} />
      <ReasonModal title={tl("Cancel payroll")} action="Cancel payroll" open={dialog === "cancel"} onClose={() => setDialog(null)} busy={act.busy}
        note={r.status === "Approved" ? tl("The accrual journals are reversed. Cancel any salary payments first.") : undefined}
        onConfirm={(reason) => void call("cancel", { reason }, tl("Payroll cancelled."))} />
      <ReasonModal title={tl("Cancel salary payment")} action="Cancel payment" open={!!cancelPayment} onClose={() => setCancelPayment(null)} busy={act.busy}
        note={tl("The payment journals are reversed and the payslips become unpaid.")}
        onConfirm={(reason) => void act.run(async () => {
          await api(`${c.base}/salary-payments/${cancelPayment!.id}/cancel`, { method: "POST", body: { reason } });
          setCancelPayment(null); setNotice(tl("Payment cancelled.")); await reload();
        })} />
      {dialog === "pay" && <PayModal run={r} onClose={() => setDialog(null)} onPaid={() => { setDialog(null); setNotice(tl("Salary payment posted.")); void reload(); }} />}
      {slip && <PayslipModal runId={r.id} employeeId={slip} onClose={() => setSlip(null)} />}
    </>
  );
}

function PayModal({ run, onClose, onPaid }: { run: PayrollRun; onClose: () => void; onPaid: () => void }) {
  const tl = useT();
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
    if (!f.paidFromAccountId || !chosen.length) { act.setError(tl("Choose the bank ledger and at least one employee.")); return; }
    void act.run(async () => {
      await api(`${c.base}/payroll-runs/${run.id}/payments`, { method: "POST", headers: { "Idempotency-Key": key },
        body: { ...f, reference: f.reference.trim() || null, employeeIds: chosen.length === unpaid.length ? null : chosen } });
      onPaid();
    });
  };
  return (
    <Modal title="Record salary payment" open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={pay}>{tl("Pay {total}", { total: money(total) })}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Payment date" hint="On or after the last day of the payroll month."><input type="date" value={f.paymentDate} min={lastDay} onChange={(e) => setF({ ...f, paymentDate: e.target.value })} /></Field>
        <AccountSelect label={tl("Paid from")} value={f.paidFromAccountId} onChange={(v) => setF({ ...f, paidFromAccountId: v })}
          accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && (a.subtype === "Bank" || a.subtype === "Cash"))} />
        <Field label="Reference"><input value={f.reference} onChange={(e) => setF({ ...f, reference: e.target.value })} maxLength={100} /></Field>
      </div>
      <div className="table-wrap" style={{ marginTop: 12 }}><table>
        <thead><tr><th>{tl("Pay")}</th><th>{tl("Employee")}</th><th className="num">{tl("Net")}</th></tr></thead>
        <tbody>{unpaid.map((p) => (
          <tr key={p.id}><td><input type="checkbox" aria-label={tl("Pay {employeeCode}", { employeeCode: p.employeeCode })} checked={chosen.includes(p.employeeId)}
            onChange={(e) => setChosen(e.target.checked ? [...chosen, p.employeeId] : chosen.filter((x) => x !== p.employeeId))} /></td>
            <td>{p.employeeCode} · {p.employeeName}</td><td className="num">{money(p.net)}</td></tr>
        ))}</tbody>
      </table></div>
    </Modal>
  );
}

function PayslipModal({ runId, employeeId, onClose }: { runId: string; employeeId: string; onClose: () => void }) {
  const tl = useT();
  const c = useCompany();
  const { data: p, error } = useApi<Payslip>(`${c.base}/payroll-runs/${runId}/payslips/${employeeId}`, { written: true });
  const group = (kinds: string[]) => p?.lines.filter((l) => kinds.includes(l.kind)) ?? [];
  return (
    <Modal title={p ? tl("Payslip — {employeeName}, {month}", { employeeName: p.employeeName, month: monthLabel(p.month) }) : tl("Payslip")} open onClose={onClose} size="lg"
      footer={<><PdfButton variant="secondary" path={`${c.base}/payroll-runs/${runId}/payslips/${employeeId}/pdf`} name="payslip.pdf" />
        <Button onClick={() => window.print()}>{tl("Print")}</Button><Button onClick={onClose}>{tl("Close")}</Button></>}>
      <Alert>{error}</Alert>
      {!p ? <Loading /> : <>
        <dl className="meta-list">
          <dt>{tl("Employee")}</dt><dd>{p.employeeCode} · {p.employeeName}</dd>
          <dt>{tl("Designation")}</dt><dd>{p.designation ?? "—"}{p.department && ` · ${p.department}`}</dd>
          <dt>{tl("Branch")}</dt><dd>{p.branchName}</dd>
          <dt>{tl("Joined")}</dt><dd>{date(p.dateOfJoining)}</dd>
          {(p.pan || p.uan || p.bankAccount) && <><dt>{tl("PAN / UAN")}</dt><dd className="mono">{p.pan ?? "—"} / {p.uan ?? "—"}</dd><dt>{tl("Bank account")}</dt><dd className="mono">{p.bankAccount ?? "—"}</dd></>}
          <dt>{tl("Days")}</dt><dd>{tl("{payableDays} payable of {daysInMonth}", { payableDays: p.payableDays, daysInMonth: p.daysInMonth })}{p.lopDays > 0 && tl(", {lopDays} loss of pay", { lopDays: p.lopDays })}</dd>
          {p.paidOn && <><dt>{tl("Paid on")}</dt><dd>{date(p.paidOn)}</dd></>}
        </dl>
        <div className="grid grid-2" style={{ marginTop: 12 }}>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Earnings")}</th><th className="num">{tl("Full")}</th><th className="num">{tl("Paid")}</th></tr></thead>
            <tbody>{group(["Earning", "Reimbursement"]).map((l) => <tr key={l.kind + l.code}><td>{l.name}</td><td className="num">{money(l.fullAmount)}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td colSpan={2}>{tl("Total")}</td><td className="num">{money(p.gross + p.reimbursements)}</td></tr></tfoot>
          </table></div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Deductions")}</th><th className="num">{tl("Amount")}</th></tr></thead>
            <tbody>{group(["Deduction", "AdvanceRecovery"]).map((l) => <tr key={l.kind + l.code}><td>{l.name}<div className="muted small">{l.basis}</div></td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
            <tfoot><tr><td>{tl("Total")}</td><td className="num">{money(p.deductions + p.advanceRecovery)}</td></tr></tfoot>
          </table></div>
        </div>
        <p style={{ fontSize: 18 }}><strong>{tl("Net pay: {net}", { net: money(p.net) })}</strong></p>
        {group(["EmployerContribution"]).length > 0 && <p className="muted small">{tl("Employer contributions (not deducted):")}{" "}{group(["EmployerContribution"]).map((l) => `${l.name} ${money(l.amount)}`).join(", ")}</p>}
      </>}
    </Modal>
  );
}
