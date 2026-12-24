"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { TRAINING_TONE, type CostRate, type Course, type TrainingRecord } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Costing rates of one employee (payroll.view to see, payroll.manage to add). Rates never change; a new rate starts from a date. */
export function CostRatesTab({ employeeId }: { employeeId: string }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, setData } = useApi<CostRate[]>(`${c.base}/workforce/employees/${employeeId}/cost-rates`);
  const [form, setForm] = useState<{ from: string; rate: string } | null>(null);
  const act = useAction();
  const add = () => act.run(async () => {
    if (!form) return;
    const rate = parseDecimal(form.rate, 2);
    if (rate === null) { act.setError(tl("Enter the rate with at most 2 decimals.")); return; }
    setData(await api<CostRate[]>(`${c.base}/workforce/employees/${employeeId}/cost-rates`, { method: "POST", body: { effectiveFrom: form.from, ratePerHour: rate } }));
    setForm(null);
  }, tl("Rate added."));
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Costing rate")}</h2>{c.has("payroll.manage") && <Button onClick={() => setForm({ from: todayIso(), rate: "" })}>{tl("Add rate")}</Button>}</div>
      <p className="small muted">{tl("Used to cost approved timesheet hours on projects. It is not salary and posts no journal.")}</p>
      <Alert>{error}</Alert><Alert kind="success">{act.notice}</Alert>
      {loading && !data ? <Loading /> : !data?.length ? <Empty title="No costing rate yet." /> : <div className="table-wrap"><table>
        <thead><tr><th>{tl("From")}</th><th className="num">{tl("Rate per hour")}</th></tr></thead>
        <tbody>{data.map((r) => <tr key={r.id}><td>{date(r.effectiveFrom)}</td><td className="num">{money(r.ratePerHour)}</td></tr>)}</tbody>
      </table></div>}
      <Modal title="Add costing rate" open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void add()}>{tl("Add")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Effective from"><input type="date" value={form.from} onChange={(e) => setForm({ ...form, from: e.target.value })} /></Field>
          <Field label="Rate per hour" required><input inputMode="decimal" value={form.rate} onChange={(e) => setForm({ ...form, rate: e.target.value })} /></Field>
        </div>}
      </Modal>
    </div>
  );
}

/** Training records of one employee, or of everyone when no employee is given. */
export function TrainingRecords({ employeeId, expiringBy }: { employeeId?: string; expiringBy?: string }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<TrainingRecord[]>(`${c.base}/workforce/training${qs({ employeeId, expiringBy })}`);
  const courses = useApi<Course[]>(`${c.base}/workforce/courses`);
  const [form, setForm] = useState<{ employeeId: string; courseId: string; date: string; passed: string; trainer: string; cert: string } | null>(null);
  const [voiding, setVoiding] = useState<{ rec: TrainingRecord; reason: string } | null>(null);
  // The first one unless another is chosen: the courses can arrive after the form opens, and what the form shows is what it saves.
  const courseId = form?.courseId || courses.data?.find((x) => x.isActive)?.id || "";
  const act = useAction();
  const can = c.has("hr.manage");
  const add = () => act.run(async () => {
    if (!form) return;
    await api(`${c.base}/workforce/training`, { method: "POST", body: { employeeId: form.employeeId, courseId, completedOn: form.date,
      passed: form.passed === "true", trainer: form.trainer || null, certificateNo: form.cert || null } });
    setForm(null); await reload();
  }, tl("Training recorded."));
  const doVoid = () => act.run(async () => {
    if (!voiding) return;
    await api(`${c.base}/workforce/training/${voiding.rec.id}/void`, { method: "POST", body: { reason: voiding.reason } });
    setVoiding(null); await reload();
  }, tl("Record voided."));
  return (
    <div className="card">
      <div className="card-head"><h2>{expiringBy ? tl("Expired or expiring certificates") : tl("Training records")}</h2>
        {can && employeeId && <Button onClick={() => setForm({ employeeId, courseId: "", date: todayIso(), passed: "true", trainer: "", cert: "" })}>{tl("Record training")}</Button>}</div>
      <Alert>{error}</Alert><Alert kind="success">{act.notice}</Alert>
      {loading && !data ? <Loading /> : !data?.length ? <Empty title={expiringBy ? tl("Nothing expires in the next 30 days.") : tl("No training recorded.")} /> : <div className="table-wrap"><table>
        <thead><tr>{!employeeId && <th>{tl("Employee")}</th>}<th>{tl("Course")}</th><th>{tl("Completed")}</th><th>{tl("Result")}</th><th>{tl("Expires")}</th><th>{tl("Certificate")}</th><th>{tl("Status")}</th><th /></tr></thead>
        <tbody>{data.map((r) => (
          <tr key={r.id}>{!employeeId && <td>{r.employeeCode} · {r.employeeName}</td>}<td>{r.courseCode} · {r.courseName}</td><td>{date(r.completedOn)}</td>
            <td>{r.passed ? tl("Passed") : tl("Failed")}</td><td>{r.expiresOn ? date(r.expiresOn) : "—"}</td><td>{r.certificateNo ?? ""}</td>
            <td><Badge tone={TRAINING_TONE[r.state]}>{r.state}</Badge>{r.voidReason && <div className="small muted">{r.voidReason}</div>}</td>
            <td>{can && !r.isVoided && <Button variant="ghost" onClick={() => setVoiding({ rec: r, reason: "" })}>{tl("Void")}</Button>}</td></tr>
        ))}</tbody>
      </table></div>}
      <Modal title="Record training" open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!courseId} onClick={() => void add()}>{tl("Save")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Course" required><select aria-label={tl("Course")} value={courseId} onChange={(e) => setForm({ ...form, courseId: e.target.value })}>
            {(courses.data ?? []).filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></Field>
          <Field label="Completed on"><input type="date" value={form.date} onChange={(e) => setForm({ ...form, date: e.target.value })} /></Field>
          <Field label="Result"><select aria-label={tl("Result")} value={form.passed} onChange={(e) => setForm({ ...form, passed: e.target.value })}><option value="true">{tl("Passed")}</option><option value="false">{tl("Failed")}</option></select></Field>
          <Field label="Trainer"><input value={form.trainer} maxLength={100} onChange={(e) => setForm({ ...form, trainer: e.target.value })} /></Field>
          <Field label="Certificate number"><input value={form.cert} maxLength={60} onChange={(e) => setForm({ ...form, cert: e.target.value })} /></Field>
        </div>}
      </Modal>
      <Modal title="Void training record" open={voiding !== null} onClose={() => setVoiding(null)}
        footer={<><Button onClick={() => setVoiding(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void doVoid()}>{tl("Void")}</Button></>}>
        {voiding && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Reason" required><input value={voiding.reason} maxLength={500} onChange={(e) => setVoiding({ ...voiding, reason: e.target.value })} /></Field></div>}
      </Modal>
    </div>
  );
}
