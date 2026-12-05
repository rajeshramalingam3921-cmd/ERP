"use client";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, dateTime, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import { monthLabel, type AttendanceMonth, type Holiday, type HrSettings, type LeaveApplication, type LeaveType } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { EmployeeSelect, MonthField, previousMonthStart, useEmployees } from "@/components/hr";
import { ReasonModal } from "@/components/purchasing";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, Pagination, StatusBadge, Tabs } from "@/components/ui";

type Tab = "leave" | "attendance" | "calendar" | "types";
const DAYS = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

export default function AttendancePage() {
  const [tab, setTab] = useState<Tab>("leave");
  return (
    <>
      <PageHeader title="Leave & attendance" subtitle="Leave applications and balances, monthly attendance and locking for payroll, holidays and leave types." />
      <Tabs tabs={[{ id: "leave", label: "Leave applications" }, { id: "attendance", label: "Monthly attendance" }, { id: "calendar", label: "Holidays & week-offs" }, { id: "types", label: "Leave types" }]}
        value={tab} onChange={setTab} />
      {tab === "leave" && <LeaveApplications />}
      {tab === "attendance" && <MonthlyAttendance />}
      {tab === "calendar" && <Calendar />}
      {tab === "types" && <LeaveTypes />}
    </>
  );
}

function LeaveApplications() {
  const c = useCompany();
  const { me } = useAuth();
  const [status, setStatus] = useState("Pending");
  const [page, setPage] = useState(1);
  const { data, error, reload } = useApi<Paged<LeaveApplication>>(`${c.base}/leave-applications${qs({ status, page, pageSize: 25 })}`);
  const { data: types } = useApi<LeaveType[]>(`${c.base}/leave-types`);
  const employees = useEmployees();
  const [applying, setApplying] = useState(false);
  const [rejecting, setRejecting] = useState<LeaveApplication | null>(null);
  const [f, setF] = useState({ employeeId: "", leaveTypeId: "", fromDate: todayIso(), toDate: todayIso(), halfDayStart: false, halfDayEnd: false, reason: "" });
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const decide = (a: LeaveApplication, action: "approve" | "reject" | "cancel", note?: string) => void act.run(async () => {
    await api(`${c.base}/leave-applications/${a.id}/${action}`, { method: "POST", body: { note: note ?? null } });
    setRejecting(null); setNotice(`Leave ${action === "approve" ? "approved" : action === "reject" ? "rejected" : "cancelled"}.`); await reload();
  });
  const apply = () => {
    if (!f.employeeId || !f.leaveTypeId) { act.setError("Choose the employee and leave type."); return; }
    void act.run(async () => {
      await api(`${c.base}/leave-applications`, { method: "POST", body: { ...f, reason: f.reason.trim() || null } });
      setApplying(false); setNotice("Leave application recorded."); await reload();
    });
  };
  return (
    <>
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          {["Pending", "Approved", "Rejected", "Cancelled"].map((s) => <option key={s}>{s}</option>)}<option value="">All</option></select></Field>
        <div className="spacer" />
        {c.has("hr.attendance") && <Button variant="primary" onClick={() => { act.setError(null); setApplying(true); }}>Record leave</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? (applying ? null : act.error)}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.items.length === 0 ? <Empty title="No leave applications." /> : <>
          <div className="table-wrap"><table>
            <thead><tr><th>Employee</th><th>Leave</th><th>From</th><th>To</th><th className="num">Days</th><th>Reason</th><th>Status</th><th /></tr></thead>
            <tbody>{data.items.map((a) => (
              <tr key={a.id}>
                <td>{a.employeeCode} · {a.employeeName}</td>
                <td>{a.leaveTypeCode}{!a.isPaid && <> <Badge tone="warn">Unpaid</Badge></>}</td>
                <td>{date(a.fromDate)}{a.halfDayStart && " (½)"}</td><td>{date(a.toDate)}{a.halfDayEnd && " (½)"}</td>
                <td className="num">{a.days}</td><td>{a.reason}{a.decisionNote && <div className="muted small">{a.decisionNote}</div>}</td>
                <td><StatusBadge status={a.status} /></td>
                <td className="row gap-sm">
                  {a.status === "Pending" && c.has("hr.approve") && a.createdBy !== me?.user.id && <>
                    <Button variant="primary" busy={act.busy} onClick={() => decide(a, "approve")}>Approve</Button>
                    <Button variant="danger" onClick={() => setRejecting(a)}>Reject</Button></>}
                  {(a.status === "Pending" || a.status === "Approved") && (c.has("hr.attendance") || c.has("hr.approve")) &&
                    <Button variant="ghost" busy={act.busy} onClick={() => decide(a, "cancel")}>Cancel</Button>}
                </td>
              </tr>
            ))}</tbody>
          </table></div>
          <Pagination page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />
        </>}
      </div>
      <Modal title="Record leave" open={applying} onClose={() => setApplying(false)}
        footer={<><Button onClick={() => setApplying(false)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={apply}>Submit</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <EmployeeSelect value={f.employeeId} onChange={(employeeId) => setF({ ...f, employeeId })} employees={employees} />
          <Field label="Leave type"><select value={f.leaveTypeId} onChange={(e) => setF({ ...f, leaveTypeId: e.target.value })}><option value="">Select…</option>
            {(types ?? []).filter((t) => t.isActive).map((t) => <option key={t.id} value={t.id}>{t.code} · {t.name}</option>)}</select></Field>
          <Field label="From"><input type="date" value={f.fromDate} onChange={(e) => setF({ ...f, fromDate: e.target.value, toDate: e.target.value > f.toDate ? e.target.value : f.toDate })} /></Field>
          <Field label="To"><input type="date" value={f.toDate} min={f.fromDate} onChange={(e) => setF({ ...f, toDate: e.target.value })} /></Field>
          <label className="check"><input type="checkbox" checked={f.halfDayStart} onChange={(e) => setF({ ...f, halfDayStart: e.target.checked })} /> First day is a half day</label>
          <label className="check"><input type="checkbox" checked={f.halfDayEnd} onChange={(e) => setF({ ...f, halfDayEnd: e.target.checked })} /> Last day is a half day</label>
          <Field label="Reason" wide><input value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} maxLength={500} /></Field>
        </div>
      </Modal>
      <ReasonModal title="Reject leave" open={!!rejecting} onClose={() => setRejecting(null)} busy={act.busy} onConfirm={(r) => rejecting && decide(rejecting, "reject", r)} />
    </>
  );
}

function MonthlyAttendance() {
  const c = useCompany();
  const [month, setMonth] = useState(previousMonthStart());
  const [branchId, setBranchId] = useState("");
  const { data, error, reload, setData } = useApi<AttendanceMonth>(`${c.base}/attendance/summary${qs({ month, branchId })}`);
  const employees = useEmployees();
  const [marking, setMarking] = useState(false);
  const [unlocking, setUnlocking] = useState(false);
  const [m, setM] = useState({ employeeId: "", from: month, to: month, status: "Absent", notes: "" });
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const lock = () => void act.run(async () => { setData(await api<AttendanceMonth>(`${c.base}/attendance/months/${month}/lock`, { method: "POST" })); setNotice(`${monthLabel(month)} locked for payroll.`); });
  const unlock = (reason: string) => void act.run(async () => {
    setData(await api<AttendanceMonth>(`${c.base}/attendance/months/${month}/unlock`, { method: "POST", body: { reason } }));
    setUnlocking(false); setNotice(`${monthLabel(month)} unlocked.`);
  });
  const mark = () => {
    if (!m.employeeId || !m.from || m.to < m.from) { act.setError("Choose the employee and a valid date range."); return; }
    const marks: { employeeId: string; date: string; status: string | null; notes: string | null }[] = [];
    for (let d = new Date(`${m.from}T00:00:00`); d <= new Date(`${m.to}T00:00:00`); d.setDate(d.getDate() + 1)) {
      const iso = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
      marks.push({ employeeId: m.employeeId, date: iso, status: m.status || null, notes: m.notes.trim() || null });
      if (marks.length > 62) break;
    }
    void act.run(async () => {
      const r = await api<{ changed: number }>(`${c.base}/attendance`, { method: "POST", body: { marks } });
      setMarking(false); setNotice(`${r.changed} day(s) updated.`); await reload();
    });
  };
  return (
    <>
      <div className="filters">
        <MonthField value={month} onChange={setMonth} />
        <Field label="Branch"><select value={branchId} onChange={(e) => setBranchId(e.target.value)}><option value="">All branches</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
        <div className="spacer" />
        {c.has("hr.attendance") && !data?.isLocked && <Button onClick={() => { act.setError(null); setM({ ...m, from: month, to: month }); setMarking(true); }}>Mark attendance</Button>}
        {c.has("hr.approve") && data && !data.isLocked && !branchId && <Button variant="primary" busy={act.busy} onClick={lock}>Lock month</Button>}
        {c.has("hr.approve") && data?.isLocked && <Button onClick={() => setUnlocking(true)}>Unlock month</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? (marking ? null : act.error)}</Alert>
      {data && <p className="muted">{data.isLocked ? <>Locked {dateTime(data.lockedAt)} — payroll uses these figures.</> : <>Open. Days not marked count as <strong>{data.unmarkedAttendance.toLowerCase()}</strong>. Lock the month before running payroll.</>}</p>}
      <div className="card">
        {!data ? <Loading /> : data.rows.length === 0 ? <Empty title="No employees in this month." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Employee</th><th className="num">Employed</th><th className="num">Working</th><th className="num">Present</th><th className="num">Paid leave</th>
              <th className="num">Unpaid leave</th><th className="num">Absent</th><th className="num">Unmarked</th><th className="num">Loss of pay</th><th className="num">Payable days</th></tr></thead>
            <tbody>{data.rows.map((r) => (
              <tr key={r.employeeId}><td>{r.code} · {r.name}</td><td className="num">{r.employedDays}</td><td className="num">{r.workingDays}</td><td className="num">{r.presentDays}</td>
                <td className="num">{r.paidLeaveDays}</td><td className="num">{r.unpaidLeaveDays}</td><td className="num">{r.absentDays}</td><td className="num">{r.unmarkedDays}</td>
                <td className="num">{r.lopDays}</td><td className="num"><strong>{r.payableDays}</strong></td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <Modal title="Mark attendance" open={marking} onClose={() => setMarking(false)}
        footer={<><Button onClick={() => setMarking(false)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={mark}>Save</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <EmployeeSelect value={m.employeeId} onChange={(employeeId) => setM({ ...m, employeeId })} employees={employees} />
          <Field label="Status"><select value={m.status} onChange={(e) => setM({ ...m, status: e.target.value })}>
            <option value="Present">Present</option><option value="Absent">Absent</option><option value="HalfDay">Half day</option><option value="OnDuty">On duty</option>
            <option value="">Clear mark</option></select></Field>
          <Field label="From date"><input type="date" value={m.from} onChange={(e) => setM({ ...m, from: e.target.value, to: e.target.value > m.to ? e.target.value : m.to })} /></Field>
          <Field label="To date"><input type="date" value={m.to} min={m.from} onChange={(e) => setM({ ...m, to: e.target.value })} /></Field>
          <Field label="Notes" wide><input value={m.notes} onChange={(e) => setM({ ...m, notes: e.target.value })} maxLength={200} /></Field>
        </div>
        <p className="muted small">Leave is recorded through leave applications, not here.</p>
      </Modal>
      <ReasonModal title="Unlock attendance month" action="Unlock" open={unlocking} onClose={() => setUnlocking(false)} busy={act.busy} onConfirm={unlock}
        note="Unlocking is refused once payroll has been prepared for the month." />
    </>
  );
}

function Calendar() {
  const c = useCompany();
  const [year, setYear] = useState(new Date().getFullYear());
  const { data: holidays, reload } = useApi<Holiday[]>(`${c.base}/holidays${qs({ year })}`);
  const { data: settings, setData } = useApi<HrSettings>(`${c.base}/hr-settings`);
  const [h, setH] = useState({ date: todayIso(), name: "", branchId: "" });
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const canManage = c.has("hr.manage");
  const toggleDay = (d: string) => settings && setData({ ...settings, weeklyOffDays: settings.weeklyOffDays.includes(d) ? settings.weeklyOffDays.filter((x) => x !== d) : [...settings.weeklyOffDays, d] });
  return (
    <>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>Holidays</h2>
            <Field label="Year"><input type="number" value={year} onChange={(e) => setYear(Number(e.target.value) || year)} style={{ width: 100 }} /></Field></div>
          {canManage && <div className="card-body row gap-sm" style={{ alignItems: "flex-end", flexWrap: "wrap" }}>
            <Field label="Holiday date"><input type="date" value={h.date} onChange={(e) => setH({ ...h, date: e.target.value })} /></Field>
            <Field label="Holiday name"><input value={h.name} onChange={(e) => setH({ ...h, name: e.target.value })} maxLength={200} /></Field>
            <Field label="Applies to"><select value={h.branchId} onChange={(e) => setH({ ...h, branchId: e.target.value })}><option value="">All branches</option>
              {c.branches.map((b) => <option key={b.id} value={b.id}>{b.name}</option>)}</select></Field>
            <Button variant="primary" busy={act.busy} disabled={!h.name.trim()} onClick={() => void act.run(async () => {
              await api(`${c.base}/holidays`, { method: "POST", body: { date: h.date, name: h.name.trim(), branchId: h.branchId || null } });
              setH({ ...h, name: "" }); setNotice("Holiday added."); await reload();
            })}>Add holiday</Button>
          </div>}
          {!holidays ? <Loading /> : holidays.length === 0 ? <Empty title={`No holidays in ${year}.`} /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>Date</th><th>Holiday</th><th>Branch</th><th /></tr></thead>
              <tbody>{holidays.map((x) => (
                <tr key={x.id}><td>{date(x.date)}</td><td>{x.name}</td><td>{x.branchName ?? "All"}</td>
                  <td>{canManage && <Button variant="ghost" onClick={() => void act.run(async () => { await api(`${c.base}/holidays/${x.id}`, { method: "DELETE" }); await reload(); })}>Remove</Button>}</td></tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
        <div className="card"><div className="card-body">
          <h2>Weekly offs and unmarked days</h2>
          {!settings ? <Loading /> : <>
            {DAYS.map((d) => <label key={d} className="check"><input type="checkbox" disabled={!canManage} checked={settings.weeklyOffDays.includes(d)} onChange={() => toggleDay(d)} /> {d}</label>)}
            <Field label="Days not marked count as">
              <select disabled={!canManage} value={settings.unmarkedAttendance} onChange={(e) => setData({ ...settings, unmarkedAttendance: e.target.value as HrSettings["unmarkedAttendance"] })}>
                <option value="Present">Present</option><option value="Absent">Absent</option></select></Field>
            {canManage && <Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => {
              setData(await api<HrSettings>(`${c.base}/hr-settings`, { method: "PUT", body: settings })); setNotice("Attendance settings saved.");
            })}>Save settings</Button>}
          </>}
        </div></div>
      </div>
    </>
  );
}

function LeaveTypes() {
  const c = useCompany();
  const { data, reload } = useApi<LeaveType[]>(`${c.base}/leave-types`);
  const blank = { code: "", name: "", isPaid: true, allowHalfDay: true, countNonWorkingDays: false, allowNegativeBalance: false, isActive: true };
  const [editing, setEditing] = useState<LeaveType | "new" | null>(null);
  const [f, setF] = useState(blank);
  const act = useAction();
  const canManage = c.has("hr.manage");
  const save = () => void act.run(async () => {
    const body = { ...f, code: f.code.trim(), name: f.name.trim() };
    if (editing === "new") await api(`${c.base}/leave-types`, { method: "POST", body });
    else if (editing) await api(`${c.base}/leave-types/${editing.id}`, { method: "PUT", body });
    setEditing(null); await reload();
  });
  const yes = (b: boolean) => (b ? "Yes" : "No");
  return (
    <div className="card">
      <div className="card-head"><h2>Leave types</h2>{canManage && <Button variant="primary" onClick={() => { setF(blank); act.setError(null); setEditing("new"); }}>New leave type</Button>}</div>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="No leave types yet." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>Code</th><th>Name</th><th>Paid</th><th>Half days</th><th>Counts week-offs</th><th>Negative balance</th><th>Status</th><th /></tr></thead>
          <tbody>{data.map((t) => (
            <tr key={t.id}><td className="mono">{t.code}</td><td>{t.name}</td><td>{yes(t.isPaid)}</td><td>{yes(t.allowHalfDay)}</td><td>{yes(t.countNonWorkingDays)}</td>
              <td>{yes(t.allowNegativeBalance)}</td><td>{t.isActive ? <Badge tone="good">Active</Badge> : <Badge>Inactive</Badge>}</td>
              <td>{canManage && <Button variant="ghost" onClick={() => { setF({ ...t }); act.setError(null); setEditing(t); }}>Edit</Button>}</td></tr>
          ))}</tbody>
        </table></div>
      )}
      <Modal title={editing === "new" ? "New leave type" : "Edit leave type"} open={editing !== null} onClose={() => setEditing(null)}
        footer={<><Button onClick={() => setEditing(null)}>Cancel</Button><Button variant="primary" busy={act.busy} onClick={save}>Save</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Leave code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
          <Field label="Leave name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <label className="check"><input type="checkbox" checked={f.isPaid} onChange={(e) => setF({ ...f, isPaid: e.target.checked })} /> Paid leave</label>
          <label className="check"><input type="checkbox" checked={f.allowHalfDay} onChange={(e) => setF({ ...f, allowHalfDay: e.target.checked })} /> Half days allowed</label>
          <label className="check"><input type="checkbox" checked={f.countNonWorkingDays} onChange={(e) => setF({ ...f, countNonWorkingDays: e.target.checked })} /> Week-offs and holidays inside the leave count as leave</label>
          <label className="check"><input type="checkbox" checked={f.allowNegativeBalance} onChange={(e) => setF({ ...f, allowNegativeBalance: e.target.checked })} /> May go below zero</label>
          <label className="check"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} /> Active</label>
        </div>
      </Modal>
    </div>
  );
}
