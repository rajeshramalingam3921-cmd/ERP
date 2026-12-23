"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction, useApi } from "@/lib/hooks";
import { addDays, type Course } from "@/lib/enterpriseP5Types";
import { todayIso } from "@/lib/format";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { TrainingRecords } from "@/components/Workforce";
import { useT } from "@/lib/i18n";

type Form = { id: string | null; code: string; name: string; validity: string; notes: string; isActive: boolean; isSafety: boolean };

export default function TrainingPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<Course[]>(`${c.base}/workforce/courses`);
  const [form, setForm] = useState<Form | null>(null);
  const act = useAction();
  const can = c.has("hr.manage");
  const save = () => act.run(async () => {
    if (!form) return;
    await api(`${c.base}/workforce/courses${form.id ? `/${form.id}` : ""}`, { method: form.id ? "PUT" : "POST",
      body: { code: form.code, name: form.name, validityMonths: form.validity ? Number(form.validity) : null, notes: form.notes || null, isActive: form.isActive, isSafety: form.isSafety } });
    setForm(null); await reload();
  }, tl("Course saved."));
  return (
    <>
      <PageHeader title="Training" subtitle="Courses and certificate expiry. Record each employee's training on their employee page."
        actions={can && <Button variant="primary" onClick={() => setForm({ id: null, code: "", name: "", validity: "", notes: "", isActive: true, isSafety: false })}>{tl("New course")}</Button>} />
      <Alert>{error}</Alert><Alert kind="success">{act.notice}</Alert>
      <div className="card">
        <div className="card-head"><h2>{tl("Courses")}</h2></div>
        {loading && !data ? <Loading /> : !data?.length ? <Empty title="No courses yet." /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Valid for")}</th><th className="num">{tl("People trained")}</th><th /></tr></thead>
          <tbody>{data.map((x) => (
            <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}{x.isSafety && <> <Badge tone="warn">{tl("Safety")}</Badge></>}{!x.isActive && <> <Badge>{tl("Inactive")}</Badge></>}</td>
              <td>{x.validityMonths ? tl("{validityMonths} months", { validityMonths: x.validityMonths }) : tl("No expiry")}</td><td className="num">{x.trained}</td>
              <td>{can && <Button variant="ghost" onClick={() => setForm({ id: x.id, code: x.code, name: x.name, validity: x.validityMonths ? String(x.validityMonths) : "",
                notes: x.notes ?? "", isActive: x.isActive, isSafety: x.isSafety })}>{tl("Edit")}</Button>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <TrainingRecords expiringBy={addDays(todayIso(), 30)} />
      <Modal title={form?.id ? tl("Edit course") : tl("New course")} open={form !== null} onClose={() => setForm(null)}
        footer={<><Button onClick={() => setForm(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {form && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Code" required><input value={form.code} maxLength={20} onChange={(e) => setForm({ ...form, code: e.target.value })} /></Field>
          <Field label="Name" required><input value={form.name} maxLength={200} onChange={(e) => setForm({ ...form, name: e.target.value })} /></Field>
          <Field label="Valid for (months)" hint="Blank: the course does not expire."><input inputMode="numeric" value={form.validity} onChange={(e) => setForm({ ...form, validity: e.target.value })} /></Field>
          <Field label="Notes"><input value={form.notes} maxLength={1000} onChange={(e) => setForm({ ...form, notes: e.target.value })} /></Field>
          <label className="check"><input type="checkbox" checked={form.isSafety} onChange={(e) => setForm({ ...form, isSafety: e.target.checked })} />{" "}{tl("Safety course (counts in EHS safety-training compliance)")}</label>
          {form.id && <label className="check"><input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />{" "}{tl("Active")}</label>}
        </div>}
      </Modal>
    </>
  );
}
