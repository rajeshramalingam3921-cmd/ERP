"use client";
import { useEffect, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Employee } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { addDays, mondayOf, TS_TONE, type BookableProject, type Timesheet } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Line = { workDate: string; projectId: string; wbsElementId: string; hours: string; description: string };
type Editor = { employeeId: string; lines: Line[] };

export default function TimesheetsPage() {
  const tl = useT();
  const c = useCompany();
  const [week, setWeek] = useState(() => mondayOf(todayIso()));
  const { data, error, loading, reload } = useApi<Timesheet[]>(`${c.base}/workforce/timesheets${qs({ weekStart: week })}`);
  const emps = useApi<Paged<Employee>>(c.has("hr.attendance") ? `${c.base}/employees?status=Active&pageSize=200` : null);
  const projects = useApi<BookableProject[]>(c.has("hr.attendance") ? `${c.base}/workforce/bookable-projects` : null);
  const [edit, setEdit] = useState<Editor | null>(null);
  const [reject, setReject] = useState<{ ts: Timesheet; reason: string } | null>(null);
  const act = useAction();
  const days = Array.from({ length: 7 }, (_, i) => addDays(week, i));
  const blank = (): Line => ({ workDate: week, projectId: "", wbsElementId: "", hours: "", description: "" });
  const open = (ts?: Timesheet) => setEdit({ employeeId: ts?.employeeId ?? emps.data?.items[0]?.id ?? "",
    lines: ts?.entries.length ? ts.entries.map((x) => ({ workDate: x.workDate, projectId: x.projectId ?? "", wbsElementId: x.wbsElementId ?? "", hours: String(x.hours), description: x.description ?? "" })) : [blank()] });
  // The employee list can arrive after the editor opens; fill the empty choice then, so the form never shows a person it will not save.
  const firstEmployee = emps.data?.items[0]?.id;
  useEffect(() => { if (firstEmployee) setEdit((e) => (e && !e.employeeId ? { ...e, employeeId: firstEmployee } : e)); }, [firstEmployee, edit?.employeeId]);
  const setLine = (i: number, p: Partial<Line>) => edit && setEdit({ ...edit, lines: edit.lines.map((l, j) => (j === i ? { ...l, ...p } : l)) });
  const save = (submit: boolean) => act.run(async () => {
    if (!edit) return;
    const entries = [];
    for (const l of edit.lines.filter((l) => l.hours.trim())) {
      const hours = parseDecimal(l.hours, 2);
      if (hours === null) { act.setError(tl("Hours are numbers with at most 2 decimals.")); return; }
      entries.push({ workDate: l.workDate, projectId: l.projectId || null, wbsElementId: l.wbsElementId || null, hours, description: l.description || null });
    }
    const ts = await api<Timesheet>(`${c.base}/workforce/timesheets`, { method: "PUT", body: { employeeId: edit.employeeId, weekStart: week, entries } });
    if (submit) await api(`${c.base}/workforce/timesheets/${ts.id}/submit`, { method: "POST" });
    setEdit(null); await reload();
  }, submit ? tl("Timesheet submitted.") : tl("Timesheet saved."));
  const approve = (ts: Timesheet) => act.run(async () => { await api(`${c.base}/workforce/timesheets/${ts.id}/approve`, { method: "POST", body: {} }); await reload(); }, tl("Timesheet approved."));
  const doReject = () => act.run(async () => {
    if (!reject) return;
    await api(`${c.base}/workforce/timesheets/${reject.ts.id}/reject`, { method: "POST", body: { reason: reject.reason } });
    setReject(null); await reload();
  }, tl("Timesheet rejected."));
  return (
    <>
      <PageHeader title="Timesheets" subtitle="Weekly hours per employee, booked to projects and WBS elements. Someone other than the submitter approves."
        actions={c.has("hr.attendance") && <Button variant="primary" onClick={() => open()}>{tl("Enter timesheet")}</Button>} />
      <div className="filters">
        <Field label="Week starting (Monday)"><input type="date" value={week} onChange={(e) => e.target.value && setWeek(mondayOf(e.target.value))} /></Field>
      </div>
      <Alert>{error ?? (edit || reject ? null : act.error)}</Alert><Alert kind="success">{act.notice}</Alert>
      <div className="card">
        {loading && !data ? <Loading /> : !data?.length ? <Empty title={tl("No timesheets for the week of {week}.", { week: date(week) })} /> : <div className="table-wrap"><table>
          <thead><tr><th>{tl("Employee")}</th><th className="num">{tl("Hours")}</th><th className="num">{tl("On projects")}</th><th>{tl("Bookings")}</th><th>{tl("Status")}</th><th /></tr></thead>
          <tbody>{data.map((t) => (
            <tr key={t.id}><td>{t.employeeCode} · {t.employeeName}</td><td className="num">{t.totalHours}</td><td className="num">{t.projectHours}</td>
              <td className="small">{t.entries.map((x) => `${date(x.workDate)} ${x.hours}h ${x.projectCode ?? tl("general")}${x.wbsCode ? `/${x.wbsCode}` : ""}`).join(" · ")}</td>
              <td><Badge tone={TS_TONE[t.status]}>{t.status}</Badge>{t.decisionNote && <div className="small muted">{t.decisionNote}</div>}</td>
              <td className="row gap-sm">
                {c.has("hr.attendance") && (t.status === "Draft" || t.status === "Rejected") && <Button variant="ghost" onClick={() => open(t)}>{tl("Edit")}</Button>}
                {c.has("hr.approve") && t.status === "Submitted" && <><Button variant="ghost" busy={act.busy} onClick={() => void approve(t)}>{tl("Approve")}</Button>
                  <Button variant="ghost" onClick={() => setReject({ ts: t, reason: "" })}>{tl("Reject")}</Button></>}</td></tr>
          ))}</tbody>
        </table></div>}
      </div>
      <Modal title={tl("Timesheet · week of {week}", { week: date(week) })} open={edit !== null} onClose={() => setEdit(null)} size="lg"
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button busy={act.busy} onClick={() => void save(false)}>{tl("Save draft")}</Button>
          <Button variant="primary" busy={act.busy} onClick={() => void save(true)}>{tl("Save and submit")}</Button></>}>
        {edit && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Employee" required><select aria-label={tl("Employee")} value={edit.employeeId} onChange={(e) => setEdit({ ...edit, employeeId: e.target.value })}>
            <option value="" disabled>{emps.loading ? tl("Loading employees…") : tl("Choose an employee")}</option>
            {(emps.data?.items ?? []).map((e) => <option key={e.id} value={e.id}>{e.code} · {e.name}</option>)}</select></Field>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Day")}</th><th>{tl("Project")}</th><th>{tl("WBS")}</th><th className="num">{tl("Hours")}</th><th>{tl("Note")}</th><th /></tr></thead>
            <tbody>{edit.lines.map((l, i) => {
              const p = projects.data?.find((x) => x.id === l.projectId);
              return (
                <tr key={i}>
                  <td><select aria-label={tl("Day {n}", { n: i + 1 })} value={l.workDate} onChange={(e) => setLine(i, { workDate: e.target.value })}>
                    {days.map((d) => <option key={d} value={d}>{new Date(`${d}T00:00:00Z`).toLocaleDateString("en-IN", { weekday: "short", day: "numeric", month: "short", timeZone: "UTC" })}</option>)}</select></td>
                  <td><select aria-label={tl("Project {n}", { n: i + 1 })} value={l.projectId} onChange={(e) => setLine(i, { projectId: e.target.value, wbsElementId: "" })}>
                    <option value="">{tl("General (no project)")}</option>{(projects.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}</select></td>
                  <td><select aria-label={tl("WBS {n}", { n: i + 1 })} value={l.wbsElementId} disabled={!p} onChange={(e) => setLine(i, { wbsElementId: e.target.value })}>
                    <option value="">—</option>{(p?.wbs ?? []).map((w) => <option key={w.id} value={w.id}>{w.code} · {w.name}</option>)}</select></td>
                  <td><input aria-label={tl("Hours {n}", { n: i + 1 })} inputMode="decimal" className="num" style={{ width: 70 }} value={l.hours} onChange={(e) => setLine(i, { hours: e.target.value })} /></td>
                  <td><input aria-label={tl("Note {n}", { n: i + 1 })} value={l.description} maxLength={300} onChange={(e) => setLine(i, { description: e.target.value })} /></td>
                  <td><Button variant="ghost" onClick={() => setEdit({ ...edit, lines: edit.lines.filter((_, j) => j !== i) })}>{tl("Remove")}</Button></td>
                </tr>);
            })}</tbody>
          </table></div>
          <div><Button onClick={() => setEdit({ ...edit, lines: [...edit.lines, { ...blank(), workDate: edit.lines.at(-1)?.workDate ?? week }] })}>{tl("Add line")}</Button></div>
        </div>}
      </Modal>
      <Modal title="Reject timesheet" open={reject !== null} onClose={() => setReject(null)}
        footer={<><Button onClick={() => setReject(null)}>{tl("Back")}</Button><Button variant="danger" busy={act.busy} onClick={() => void doReject()}>{tl("Reject")}</Button></>}>
        {reject && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Reason" required><input value={reject.reason} maxLength={500} onChange={(e) => setReject({ ...reject, reason: e.target.value })} /></Field></div>}
      </Modal>
    </>
  );
}
