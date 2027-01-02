"use client";
import { useState } from "react";
import Link from "@/components/Link";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { dateTime } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type SavedReport = { id: string; name: string; dataSource: string };
type Schedule = {
  id: string; name: string; savedReportId: string; savedReportName: string; dataSource: string;
  frequency: string; runHourUtc: number; recipients: string[]; format: string; isActive: boolean;
  lastRunAt: string | null; nextRunAt: string; lastStatus: string | null; lastError: string | null;
};
type RunView = { id: string; scheduleId: string; runAt: string; status: string; rowCount: number; error: string | null };
type RunResult = { run: RunView; csvContent: string; fileName: string };
const RUN_LABEL: Record<string, string> = { Sent: "Sent", GeneratedOnly: "Generated, not sent", Failed: "Failed" };

export default function ScheduledReportsPage() {
  const tl = useT();
  const c = useCompany();
  const schedules = useApi<Schedule[]>(`${c.base}/reports/schedules`, { written: true });
  const savedReports = useApi<SavedReport[]>(`${c.base}/report-builder/saved`);
  const act = useAction();

  const [open, setOpen] = useState(false);
  const [name, setName] = useState("");
  const [savedReportId, setSavedReportId] = useState("");
  const [frequency, setFrequency] = useState("Weekly");
  const [runHourUtc, setRunHourUtc] = useState("6");
  const [recipientsText, setRecipientsText] = useState("");

  const [historyFor, setHistoryFor] = useState<Schedule | null>(null);
  const runs = useApi<RunView[]>(historyFor ? `${c.base}/reports/schedules/${historyFor.id}/runs` : null);

  const create = async () => {
    const recipients = recipientsText.split(/[\s,;]+/).map((x) => x.trim()).filter(Boolean);
    const res = await act.run(() => api<Schedule>(`${c.base}/reports/schedules`, {
      method: "POST",
      body: { name, savedReportId: savedReportId || savedReports.data?.[0]?.id, frequency, runHourUtc: Number(runHourUtc) || 0, recipients },
    }), tl("Scheduled report created."));
    if (res) { setOpen(false); setName(""); setRecipientsText(""); schedules.reload(); }
  };

  const toggle = async (s: Schedule) => {
    if (await act.run(() => api(`${c.base}/reports/schedules/${s.id}/toggle`, { method: "POST", body: { isActive: !s.isActive } }), tl("Schedule updated.")))
      schedules.reload();
  };

  const remove = async (s: Schedule) => {
    if (!confirm(tl("Delete scheduled report \"{name}\"?", { name: s.name }))) return;
    if (await act.run(() => api(`${c.base}/reports/schedules/${s.id}`, { method: "DELETE" }), tl("Schedule deleted.")))
      schedules.reload();
  };

  const runNow = async (s: Schedule) => {
    const res = await act.run(() => api<RunResult>(`${c.base}/reports/schedules/${s.id}/run`, { method: "POST" }), tl("Report generated."));
    if (res) {
      schedules.reload();
      if (historyFor?.id === s.id) runs.reload();
      const blob = new Blob([res.csvContent], { type: "text/csv;charset=utf-8" });
      const url = URL.createObjectURL(blob);
      const a = document.createElement("a");
      a.href = url; a.download = res.fileName; a.click();
      URL.revokeObjectURL(url);
    }
  };

  const savedList = savedReports.data ?? [];

  return (
    <div className="stack">
      <PageHeader title="Scheduled reports" subtitle="Recurring CSV exports of saved custom reports, emailed automatically when SMTP is configured or downloadable on demand."
        actions={
          <div className="row gap-sm">
            <Link href={`${c.path}/reports/builder`} className="btn btn-secondary">{tl("Report builder")}</Link>
            <Button variant="primary" disabled={savedList.length === 0} onClick={() => { setOpen(true); act.setError(null); }}>{tl("New schedule")}</Button>
          </div>
        } />
      <Alert>{schedules.error ?? (open ? null : act.error)}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {savedList.length === 0 && !savedReports.loading && (
        <Alert kind="info">{tl("Save at least one custom report in Report builder before creating a schedule.")}</Alert>
      )}
      {schedules.loading && !schedules.data ? <Loading /> : !(schedules.data?.length) ? (
        <Empty title="No scheduled reports">{tl("Create a schedule to run and e-mail any saved custom report daily, weekly or monthly.")}</Empty>
      ) : (
        <div className="card"><div className="table-wrap"><table className="table">
          <thead><tr><th>{tl("Name")}</th><th>{tl("Saved report")}</th><th>{tl("Frequency")}</th><th>{tl("Recipients")}</th><th>{tl("Next run")}</th><th>{tl("Last result")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {schedules.data.map((s) => (
              <tr key={s.id}>
                <td><strong>{s.name}</strong></td>
                <td className="small">{s.savedReportName} <span className="muted mono">({s.dataSource})</span></td>
                <td className="small">{tl(s.frequency)} · {String(s.runHourUtc).padStart(2, "0")}:00 UTC</td>
                <td className="small">{s.recipients.join(", ")}</td>
                <td className="small">{dateTime(s.nextRunAt)}</td>
                <td className="small">
                  {s.lastStatus ? <Badge tone={s.lastStatus === "Sent" ? "good" : s.lastStatus === "GeneratedOnly" ? "info" : "bad"}>{RUN_LABEL[s.lastStatus] ?? s.lastStatus}</Badge> : "—"}
                  {s.lastError && <div className="muted small">{s.lastError}</div>}
                </td>
                <td><Badge tone={s.isActive ? "good" : "neutral"}>{s.isActive ? tl("Active") : tl("Paused")}</Badge></td>
                <td className="actions">
                  <Button variant="primary" busy={act.busy} onClick={() => void runNow(s)}>{tl("Run now")}</Button>
                  <Button variant="ghost" onClick={() => setHistoryFor(s)}>{tl("History")}</Button>
                  <Button variant="ghost" onClick={() => void toggle(s)}>{s.isActive ? tl("Pause") : tl("Resume")}</Button>
                  <Button variant="danger" onClick={() => void remove(s)}>{tl("Delete")}</Button>
                </td>
              </tr>
            ))}
          </tbody>
        </table></div></div>
      )}

      <Modal title={tl("New scheduled report")} open={open} onClose={() => setOpen(false)}
        footer={<><Button onClick={() => setOpen(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!name.trim() || !recipientsText.trim()} onClick={() => void create()}>{tl("Save")}</Button></>}>
        <div className="stack">
          <Alert>{act.error}</Alert>
          <div className="grid grid-2">
            <Field label="Name" required><input value={name} maxLength={120} onChange={(e) => setName(e.target.value)} placeholder={tl("Weekly sales summary")} /></Field>
            <Field label="Saved report" required>
              <select value={savedReportId || savedList[0]?.id || ""} onChange={(e) => setSavedReportId(e.target.value)}>
                {savedList.map((r) => <option key={r.id} value={r.id}>{r.name} ({r.dataSource})</option>)}
              </select>
            </Field>
            <Field label="Frequency">
              <select value={frequency} onChange={(e) => setFrequency(e.target.value)}>
                <option value="Daily">{tl("Daily")}</option>
                <option value="Weekly">{tl("Weekly")}</option>
                <option value="Monthly">{tl("Monthly")}</option>
              </select>
            </Field>
            <Field label="Hour (UTC, 0–23)">
              <input type="number" min={0} max={23} value={runHourUtc} onChange={(e) => setRunHourUtc(e.target.value)} />
            </Field>
          </div>
          <Field label="Recipient e-mails (comma separated)" required>
            <input value={recipientsText} onChange={(e) => setRecipientsText(e.target.value)} placeholder="finance@company.com, ops@company.com" />
          </Field>
        </div>
      </Modal>

      <Modal title={historyFor ? tl("Run history: {name}", { name: historyFor.name }) : ""} open={historyFor !== null} onClose={() => setHistoryFor(null)}
        footer={<Button onClick={() => setHistoryFor(null)}>{tl("Close")}</Button>}>
        {runs.loading ? <Loading /> : !(runs.data?.length) ? <p className="muted">{tl("No runs recorded yet.")}</p> : (
          <div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Run time")}</th><th>{tl("Status")}</th><th className="num">{tl("Rows")}</th><th>{tl("Details")}</th></tr></thead>
            <tbody>{runs.data.map((r) => (
              <tr key={r.id}>
                <td className="small">{dateTime(r.runAt)}</td>
                <td><Badge tone={r.status === "Sent" ? "good" : r.status === "GeneratedOnly" ? "info" : "bad"}>{RUN_LABEL[r.status] ?? r.status}</Badge></td>
                <td className="num">{r.rowCount}</td>
                <td className="small muted">{r.error ?? "—"}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </Modal>
    </div>
  );
}
