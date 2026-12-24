"use client";
import { useState } from "react";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { EMAIL_STATE_LABEL, type BankTransfer, type PayslipEmailStatus } from "@/lib/hrTypes";
import { Alert, Badge, Button, Empty, Loading } from "./ui";
import { useT } from "@/lib/i18n";

/** Generic salary-transfer CSV for an approved run. Shown only with hr.personal; the server enforces the same rule. */
export function BankTransferPanel({ runId, month }: { runId: string; month: string }) {
  const tl = useT();
  const c = useCompany();
  const [unpaidOnly, setUnpaidOnly] = useState(true);
  const path = `${c.base}/payroll-runs/${runId}/bank-transfer?unpaidOnly=${unpaidOnly}`;
  const { data, error } = useApi<BankTransfer>(path, { written: true });
  const act = useAction();
  return (
    <div className="card" style={{ marginTop: 16 }} data-testid="bank-transfer">
      <div className="card-head">
        <h2>{tl("Bank salary-transfer file")}</h2>
        <div className="row gap-sm">
          <label className="row gap-sm"><input type="checkbox" checked={unpaidOnly} onChange={(e) => setUnpaidOnly(e.target.checked)} />{" "}{tl("Only payslips not yet paid")}</label>
          <Button busy={act.busy} disabled={!data?.rows.length}
            onClick={() => void act.run(() => download(`${path}&format=csv`, `salary-transfer_${month.slice(0, 7).replace("-", "")}.csv`))}>{tl("Download CSV")}</Button>
        </div>
      </div>
      <div className="card-body">
        <Alert>{error ?? act.error}</Alert>
        {!data ? (!error && <Loading />) : <>
          <p className="muted small">{tl(data.notice)}</p>
          {data.rows.length === 0 ? <Empty title="No payslips to transfer." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Employee")}</th><th>{tl("Bank")}</th><th>{tl("Account")}</th><th>{tl("IFSC")}</th><th>{tl("Reference")}</th><th className="num">{tl("Amount")}</th></tr></thead>
              <tbody>{data.rows.map((r) => (
                <tr key={r.employeeId}><td>{r.employeeCode} · {r.employeeName}</td><td>{r.bankName}</td><td className="mono">{r.accountNumber}</td>
                  <td className="mono">{r.ifsc}</td><td className="mono">{r.reference}</td><td className="num">{money(r.amount)}</td></tr>
              ))}</tbody>
              <tfoot><tr><td colSpan={5}>{tl("Total")}</td><td className="num">{money(data.total)}</td></tr></tfoot>
            </table></div>
          )}
          {data.missing.length > 0 && <Alert kind="warning">{tl("Left out of the file (pay these separately or fix the bank details):")}{" "}
            {data.missing.map((m) => `${m.employeeCode} ${m.employeeName} ${money(m.amount)} (${tl(m.reason)})`).join("; ")}</Alert>}
        </>}
      </div>
    </div>
  );
}

/** Payslip PDFs by e-mail through the outbox; one message per payslip, never re-sent by a retry. */
export function PayslipEmailPanel({ runId }: { runId: string }) {
  const tl = useT();
  const c = useCompany();
  const path = `${c.base}/payroll-runs/${runId}/payslip-emails`;
  const { data, error, setData } = useApi<PayslipEmailStatus>(path);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const canManage = c.has("payroll.manage");
  const tone = (s: string) => (s === "Sent" ? "good" : s === "Failed" || s === "NoAddress" ? "bad" : s === "Queued" ? "info" : "neutral");
  return (
    <div className="card" style={{ marginTop: 16 }} data-testid="payslip-emails">
      <div className="card-head">
        <h2>{tl("Payslip e-mail")}</h2>
        {data && canManage && <div className="row gap-sm">
          <Button variant="primary" busy={act.busy} disabled={data.notQueued === 0}
            onClick={() => void act.run(async () => { const d = await api<PayslipEmailStatus>(path, { method: "POST", body: {} }); setData(d); setNotice(tl("Payslips queued for e-mail.")); })}>
            {tl("Send by e-mail")}</Button>
          {data.failed > 0 && <Button busy={act.busy}
            onClick={() => void act.run(async () => { setData(await api<PayslipEmailStatus>(`${path}/retry-failed`, { method: "POST", body: {} })); setNotice(tl("Failed messages queued again.")); })}>
            {tl("Retry failed")}</Button>}
        </div>}
      </div>
      <div className="card-body">
        <Alert kind="success">{notice}</Alert>
        <Alert>{error ?? act.error}</Alert>
        {!data ? (!error && <Loading />) : <>
          {!data.channelConfigured && <Alert kind="warning">{tl("No e-mail provider is configured, so queued payslips stay queued and nothing is delivered until an administrator sets one up.")}</Alert>}
          <p className="muted small">{tl("Queued {queued}", { queued: data.queued })}{" "}· {tl("sent {sent}", { sent: data.sent })}{" "}· {tl("failed {failed}", { failed: data.failed })}{" "}· {tl("no address {noAddress}", { noAddress: data.noAddress })}{" "}· {tl("not queued {notQueued}. “Sent” means the e-mail provider accepted the message; it does not confirm the employee received it.", { notQueued: data.notQueued })}</p>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Employee")}</th><th>{tl("Address")}</th><th>{tl("Status")}</th><th>{tl("Queued")}</th><th>{tl("Sent")}</th><th>{tl("Last error")}</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.employeeId} data-testid={`email-${r.employeeCode}`}><td>{r.employeeCode} · {r.employeeName}</td><td className="mono small">{r.address}</td>
                <td><Badge tone={tone(r.state)}>{EMAIL_STATE_LABEL[r.state]}</Badge></td><td className="small">{dateTime(r.queuedAt)}</td>
                <td className="small">{dateTime(r.sentAt)}</td><td className="small muted">{r.lastError}</td></tr>
            ))}</tbody>
          </table></div>
        </>}
      </div>
    </div>
  );
}
