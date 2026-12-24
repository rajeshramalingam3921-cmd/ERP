"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Gauge } from "@/lib/enterpriseP4Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const TONE = { Active: "good", OutOfCalibration: "bad", Retired: "neutral" } as const;
const LABEL = { Active: "In calibration", OutOfCalibration: "Out of calibration", Retired: "Retired" } as const;

export default function GaugesPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<Gauge[]>(`${c.base}/quality/gauges`);
  const [form, setForm] = useState<{ id: string | null; code: string; name: string; location: string; interval: string; retired: boolean } | null>(null);
  const [cal, setCal] = useState<{ gauge: Gauge; date: string; passed: string; cert: string; by: string; notes: string } | null>(null);
  const act = useAction();
  const can = c.has("quality.manage");
  const save = () => act.run(async () => {
    if (!form) return;
    await api(`${c.base}/quality/gauges${form.id ? `/${form.id}` : ""}`, { method: form.id ? "PUT" : "POST",
      body: { code: form.code, name: form.name, location: form.location || null, intervalDays: Number(form.interval), retired: form.retired } });
    setForm(null); await reload();
  }, tl("Gauge saved."));
  const calibrate = () => act.run(async () => {
    if (!cal) return;
    await api(`${c.base}/quality/gauges/${cal.gauge.id}/calibrations`, { method: "POST", body: { calibrationDate: cal.date, passed: cal.passed === "true",
      certificateNo: cal.cert || null, performedBy: cal.by || null, notes: cal.notes || null } });
    setCal(null); await reload();
  }, tl("Calibration recorded."));
  return (
    <>
      <PageHeader title="Gauges and calibration" subtitle="Measuring instruments, their calibration interval and history. A failed calibration takes a gauge out of use until it passes again."
        actions={can && <Button variant="primary" onClick={() => setForm({ id: null, code: "", name: "", location: "", interval: "365", retired: false })}>{tl("New gauge")}</Button>} />
      <Alert>{error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No gauges yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Location")}</th><th className="num">{tl("Interval (days)")}</th><th>{tl("Last calibrated")}</th><th>{tl("Next due")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((g) => (
            <tr key={g.id}><td className="mono">{g.code}</td><td>{g.name}</td><td>{g.location ?? ""}</td><td className="num">{g.intervalDays}</td>
              <td>{g.lastCalibrated ? date(g.lastCalibrated) : <span className="muted">{tl("Never")}</span>}</td>
              <td>{g.nextDue ? date(g.nextDue) : ""}{g.due && <> <Badge tone="warn">{tl("Due")}</Badge></>}</td>
              <td><Badge tone={TONE[g.status]}>{LABEL[g.status]}</Badge></td>
              <td className="row gap-sm">{can && g.status !== "Retired" && <Button variant="ghost" onClick={() => setCal({ gauge: g, date: todayIso(), passed: "true", cert: "", by: "", notes: "" })}>{tl("Record calibration")}</Button>}
                {can && <Button variant="ghost" onClick={() => setForm({ id: g.id, code: g.code, name: g.name, location: g.location ?? "", interval: String(g.intervalDays), retired: g.status === "Retired" })}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={form?.id ? tl("Edit gauge") : tl("New gauge")} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Code" required><input value={form.code} maxLength={20} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
          <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
          <Field label="Location"><input value={form.location} maxLength={100} onChange={(e) => setForm({ ...form, location: e.target.value })} /></Field>
          <Field label="Calibration interval (days)"><input inputMode="numeric" value={form.interval} onChange={(e) => setForm({ ...form, interval: e.target.value })} /></Field>
          {form.id && <label className="check"><input type="checkbox" checked={form.retired} onChange={(e) => setForm({ ...form, retired: e.target.checked })} />{" "}{tl("Retired")}</label>}
        </div>}
      </Modal>
      <Modal title={cal ? tl("Calibrate {code}", { code: cal.gauge.code }) : ""} open={cal !== null} onClose={() => setCal(null)}
        footer={<><Button onClick={() => setCal(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void calibrate()}>{tl("Record calibration")}</Button></>}>
        {cal && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Date"><input type="date" value={cal.date} onChange={(e) => setCal({ ...cal, date: e.target.value })} /></Field>
          <Field label="Result"><select aria-label={tl("Result")} value={cal.passed} onChange={(e) => setCal({ ...cal, passed: e.target.value })}><option value="true">{tl("Pass")}</option><option value="false">{tl("Fail")}</option></select></Field>
          <Field label="Certificate number"><input value={cal.cert} maxLength={60} onChange={(e) => setCal({ ...cal, cert: e.target.value })} /></Field>
          <Field label="Performed by"><input value={cal.by} maxLength={100} onChange={(e) => setCal({ ...cal, by: e.target.value })} /></Field>
          <Field label="Notes"><input value={cal.notes} maxLength={500} onChange={(e) => setCal({ ...cal, notes: e.target.value })} /></Field>
          {cal.gauge.history.length > 0 && <p className="small muted">{tl("Last: {calibrationDate} —", { calibrationDate: date(cal.gauge.history[0].calibrationDate) })}{" "}{cal.gauge.history[0].passed ? tl("pass") : tl("fail")}</p>}
        </div>}
      </Modal>
    </>
  );
}
