"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { addDays, hhmm, type Roster } from "@/lib/enterpriseP5Types";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type ShiftForm = { id: string | null; code: string; name: string; start: string; end: string; breakMin: string; isActive: boolean };
type AssignForm = { employeeId: string; shiftId: string; from: string; to: string };
const monthStart = () => `${todayIso().slice(0, 8)}01`;

export default function ShiftsPage() {
  const tl = useT();
  const c = useCompany();
  const [from, setFrom] = useState(monthStart);
  const to = addDays(addDays(from, 31).slice(0, 8) + "01", -1);
  const { data, error, loading, reload } = useApi<Roster>(`${c.base}/workforce/roster?from=${from}&to=${to}`);
  const [shift, setShift] = useState<ShiftForm | null>(null);
  const [assign, setAssign] = useState<AssignForm | null>(null);
  // The first ones unless others are chosen: the roster can arrive after the form opens, and what the form shows is what it saves.
  const employeeId = assign?.employeeId || data?.employees[0]?.employeeId || "";
  const shiftId = assign?.shiftId || data?.shifts.find((s) => s.isActive)?.id || "";
  const act = useAction();
  const can = c.has("hr.manage");
  const saveShift = () => act.run(async () => {
    if (!shift) return;
    await api(`${c.base}/workforce/shifts${shift.id ? `/${shift.id}` : ""}`, { method: shift.id ? "PUT" : "POST",
      body: { code: shift.code, name: shift.name, startTime: `${shift.start}:00`, endTime: `${shift.end}:00`, breakMinutes: Number(shift.breakMin) || 0, isActive: shift.isActive } });
    setShift(null); await reload();
  }, tl("Shift saved."));
  const saveAssign = () => act.run(async () => {
    if (!assign) return;
    await api(`${c.base}/workforce/shift-assignments`, { method: "POST", body: { employeeId, shiftId, fromDate: assign.from, toDate: assign.to || null } });
    setAssign(null); await reload();
  }, tl("Shift assigned."));
  return (
    <>
      <PageHeader title="Shifts and roster" subtitle="Shift timings and who works which shift. A new assignment ends the employee's open assignment the day before."
        actions={can && <div className="row gap-sm">
          <Button onClick={() => setShift({ id: null, code: "", name: "", start: "09:00", end: "18:00", breakMin: "60", isActive: true })}>{tl("New shift")}</Button>
          <Button variant="primary" onClick={() => setAssign({ employeeId: "", shiftId: "", from: todayIso(), to: "" })}>{tl("Assign shift")}</Button>
        </div>} />
      <Alert>{error}</Alert><Alert kind="success">{act.notice}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="card">
          <div className="card-head"><h2>{tl("Shifts")}</h2></div>
          {!data.shifts.length ? <Empty title="No shifts yet." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Timing")}</th><th className="num">{tl("Break (min)")}</th><th className="num">{tl("Paid hours")}</th><th /></tr></thead>
            <tbody>{data.shifts.map((s) => (
              <tr key={s.id}><td className="mono">{s.code}</td><td>{s.name}{!s.isActive && <> <Badge>{tl("Inactive")}</Badge></>}</td>
                <td>{hhmm(s.startTime)}–{hhmm(s.endTime)}{s.overnight && <> <Badge tone="info">{tl("Overnight")}</Badge></>}</td><td className="num">{s.breakMinutes}</td><td className="num">{s.paidHours}</td>
                <td>{can && <Button variant="ghost" onClick={() => setShift({ id: s.id, code: s.code, name: s.name, start: hhmm(s.startTime), end: hhmm(s.endTime), breakMin: String(s.breakMinutes), isActive: s.isActive })}>{tl("Edit")}</Button>}</td></tr>
            ))}</tbody>
          </table></div>}
        </div>
        <div className="card">
          <div className="card-head"><h2>{tl("Roster")}</h2><Field label="Month"><input type="month" value={from.slice(0, 7)} onChange={(e) => e.target.value && setFrom(`${e.target.value}-01`)} /></Field></div>
          {!data.employees.length ? <Empty title="No employees in this month." /> : <div className="table-wrap"><table>
            <thead><tr><th>{tl("Employee")}</th><th>{tl("Shifts in {from} – {to}", { from: date(from), to: date(to) })}</th></tr></thead>
            <tbody>{data.employees.map((e) => (
              <tr key={e.employeeId}><td>{e.code} · {e.name}</td>
                <td>{e.assignments.length ? e.assignments.map((a) => <span key={a.id} className="row gap-sm"><Badge tone="info">{a.shiftCode}</Badge> {date(a.fromDate)} → {a.toDate ? date(a.toDate) : tl("open")} </span>)
                  : <span className="muted">{tl("No shift")}</span>}</td></tr>
            ))}</tbody>
          </table></div>}
        </div>
      </>}
      <Modal title={shift?.id ? tl("Edit shift") : tl("New shift")} open={shift !== null} onClose={() => setShift(null)}
        footer={<><Button onClick={() => setShift(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void saveShift()}>{tl("Save")}</Button></>}>
        {shift && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Code" required><input value={shift.code} maxLength={20} onChange={(e) => setShift({ ...shift, code: e.target.value })} /></Field>
          <Field label="Name" required><input value={shift.name} maxLength={100} onChange={(e) => setShift({ ...shift, name: e.target.value })} /></Field>
          <Field label="Starts"><input type="time" value={shift.start} onChange={(e) => setShift({ ...shift, start: e.target.value })} /></Field>
          <Field label="Ends" hint="Earlier than the start means the shift ends the next day."><input type="time" value={shift.end} onChange={(e) => setShift({ ...shift, end: e.target.value })} /></Field>
          <Field label="Break (minutes)"><input inputMode="numeric" value={shift.breakMin} onChange={(e) => setShift({ ...shift, breakMin: e.target.value })} /></Field>
          {shift.id && <label className="check"><input type="checkbox" checked={shift.isActive} onChange={(e) => setShift({ ...shift, isActive: e.target.checked })} />{" "}{tl("Active")}</label>}
        </div>}
      </Modal>
      <Modal title="Assign shift" open={assign !== null} onClose={() => setAssign(null)}
        footer={<><Button onClick={() => setAssign(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!employeeId || !shiftId} onClick={() => void saveAssign()}>{tl("Assign")}</Button></>}>
        {assign && data && <div className="stack"><Alert>{act.error}</Alert>
          <Field label="Employee" required><select aria-label={tl("Employee")} value={employeeId} onChange={(e) => setAssign({ ...assign, employeeId: e.target.value })}>
            {data.employees.map((e) => <option key={e.employeeId} value={e.employeeId}>{e.code} · {e.name}</option>)}</select></Field>
          <Field label="Shift" required><select aria-label={tl("Shift")} value={shiftId} onChange={(e) => setAssign({ ...assign, shiftId: e.target.value })}>
            {data.shifts.filter((s) => s.isActive).map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}</select></Field>
          <Field label="From"><input type="date" value={assign.from} onChange={(e) => setAssign({ ...assign, from: e.target.value })} /></Field>
          <Field label="To" hint="Blank: until changed."><input type="date" value={assign.to} onChange={(e) => setAssign({ ...assign, to: e.target.value })} /></Field>
        </div>}
      </Modal>
    </>
  );
}
