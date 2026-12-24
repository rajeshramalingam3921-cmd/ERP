"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, monthLabel, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import {
  EXIT_REASONS, type Employee, type EmployeePayslipItem, type EmploymentEvent, type LeaveBalance, type LeaveType, type PayComponent,
  type SalaryPreview, type SalaryRevision } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { EmployeeFields, employeeBody, type EmployeeForm } from "@/components/EmployeeForm";
import { CALC_LABEL, EXIT_REASON_LABEL, KIND_LABEL, MonthField, thisMonthStart } from "@/components/hr";
import { Alert, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { PdfButton } from "@/components/ExportButtons";
import { CostRatesTab, TrainingRecords } from "@/components/Workforce";
import { useT } from "@/lib/i18n";

type Tab = "profile" | "leave" | "salary" | "payslips" | "history" | "training" | "costing";

export default function EmployeeDetail() {
  const tl = useT();
  const { id } = useParams<{ id: string }>();
  const c = useCompany();
  const { data: e, error, loading, setData } = useApi<Employee>(`${c.base}/employees/${id}`);
  const [tab, setTab] = useState<Tab>("profile");
  const [dialog, setDialog] = useState<null | "edit" | "personal" | "exit" | "reinstate">(null);
  const [notice, setNotice] = useState<string | null>(null);
  if (loading && !e) return <Loading />;
  if (error || !e) return <Alert>{error ?? tl("Employee not found.")}</Alert>;
  const canManage = c.has("hr.manage");
  const tabs: { id: Tab; label: string }[] = [{ id: "profile", label: "Profile" }, { id: "leave", label: "Leave" }];
  if (c.has("payroll.view")) tabs.push({ id: "salary", label: "Salary" }, { id: "payslips", label: "Payslips" });
  tabs.push({ id: "training", label: "Training" });
  if (c.has("payroll.view")) tabs.push({ id: "costing", label: "Costing rate" });
  tabs.push({ id: "history", label: "Employment history" });
  const done = (v: Employee, msg: string) => { setData(v); setDialog(null); setNotice(msg); };

  return (
    <>
      <PageHeader title={`${e.code} · ${e.name}`}
        subtitle={<><StatusBadge status={e.status} /> &nbsp;{e.designationName ?? tl("No designation")} · {c.branches.find((b) => b.id === e.branchId)?.name}{" "}· {tl("joined {dateOfJoining}", { dateOfJoining: date(e.dateOfJoining) })}
          {e.exitDate && <>{" "}· {tl("left {exitDate} ({exitReason})", { exitDate: date(e.exitDate), exitReason: tl(EXIT_REASON_LABEL[e.exitReason ?? ""] ?? e.exitReason) })}</>}</>}
        actions={<>
          <Link className="btn btn-ghost" href={`${c.path}/employees`}>{tl("All employees")}</Link>
          {canManage && e.status === "Active" && <><Button onClick={() => setDialog("edit")}>{tl("Edit")}</Button><Button variant="danger" onClick={() => setDialog("exit")}>{tl("Record exit")}</Button></>}
          {canManage && e.status === "Exited" && <Button onClick={() => setDialog("reinstate")}>{tl("Reinstate")}</Button>}
        </>} />
      <Alert kind="success">{notice}</Alert>
      <Tabs tabs={tabs} value={tab} onChange={setTab} />
      {tab === "profile" && <Profile e={e} onEditPersonal={() => setDialog("personal")} />}
      {tab === "leave" && <LeaveTab e={e} />}
      {tab === "salary" && <SalaryTab e={e} />}
      {tab === "payslips" && <PayslipsTab e={e} />}
      {tab === "history" && <HistoryTab e={e} />}
      {tab === "training" && <TrainingRecords employeeId={e.id} />}
      {tab === "costing" && <CostRatesTab employeeId={e.id} />}
      {dialog === "edit" && <EditModal e={e} onClose={() => setDialog(null)} onSaved={(v) => done(v, tl("Employee updated."))} />}
      {dialog === "personal" && <PersonalModal e={e} onClose={() => setDialog(null)} onSaved={(v) => done(v, tl("Personal details saved."))} />}
      {dialog === "exit" && <ExitModal e={e} onClose={() => setDialog(null)} onSaved={(v) => done(v, tl("Exit recorded."))} />}
      {dialog === "reinstate" && <ReinstateModal e={e} onClose={() => setDialog(null)} onSaved={(v) => done(v, tl("Employee reinstated."))} />}
    </>
  );
}

function Profile({ e, onEditPersonal }: { e: Employee; onEditPersonal: () => void }) {
  const tl = useT();
  const c = useCompany();
  const p = e.personal;
  return (
    <div className="grid grid-2">
      <div className="card"><div className="card-body">
        <h2>{tl("Employment")}</h2>
        <dl className="meta-list">
          <dt>{tl("Department")}</dt><dd>{e.departmentName ?? "—"}</dd>
          <dt>{tl("Reports to")}</dt><dd>{e.managerName ?? "—"}</dd>
          <dt>{tl("Employment type")}</dt><dd>{tl(e.employmentType)}</dd>
          <dt>{tl("Confirmation")}</dt><dd>{date(e.confirmationDate) || "—"}</dd>
          <dt>{tl("Work email")}</dt><dd>{e.workEmail ?? "—"}</dd>
          <dt>{tl("Work phone")}</dt><dd>{e.workPhone ?? "—"}</dd>
          <dt>{tl("Created")}</dt><dd className="small">{dateTime(e.createdAt)}</dd>
        </dl>
      </div></div>
      <div className="card"><div className="card-body">
        <div className="row" style={{ justifyContent: "space-between" }}>
          <h2>{tl("Personal, statutory and bank details")}</h2>
          {c.has("hr.personal") && c.has("hr.manage") && <Button variant="ghost" onClick={onEditPersonal}>{tl("Edit")}</Button>}
        </div>
        {!p ? <p className="muted">{tl("You do not have access to personal information.")}</p> : (
          <dl className="meta-list">
            <dt>{tl("Date of birth")}</dt><dd>{date(p.dateOfBirth) || "—"}</dd>
            <dt>{tl("Gender")}</dt><dd>{tl(p.gender ?? "—")}</dd>
            <dt>{tl("Personal email")}</dt><dd>{p.personalEmail ?? "—"}</dd>
            <dt>{tl("Personal phone")}</dt><dd>{p.personalPhone ?? "—"}</dd>
            <dt>{tl("Address")}</dt><dd>{p.address ?? "—"}</dd>
            <dt>{tl("Emergency contact")}</dt><dd>{p.emergencyContact ?? "—"}</dd>
            <dt>{tl("PAN")}</dt><dd className="mono">{p.pan ?? "—"}</dd>
            <dt>{tl("UAN")}</dt><dd className="mono">{p.uan ?? "—"}</dd>
            <dt>{tl("ESI number")}</dt><dd className="mono">{p.esiNumber ?? "—"}</dd>
            <dt>{tl("Bank")}</dt><dd>{p.bankName ?? "—"}</dd>
            <dt>{tl("Account number")}</dt><dd className="mono">{p.bankAccountNumber ?? "—"}</dd>
            <dt>{tl("IFSC")}</dt><dd className="mono">{p.bankIfsc ?? "—"}</dd>
          </dl>
        )}
      </div></div>
    </div>
  );
}

const toForm = (e: Employee): EmployeeForm => ({
  branchId: e.branchId, code: e.code, name: e.name, departmentId: e.departmentId ?? "", designationId: e.designationId ?? "", managerId: e.managerId ?? "",
  employmentType: e.employmentType, dateOfJoining: e.dateOfJoining, confirmationDate: e.confirmationDate ?? "", workEmail: e.workEmail ?? "", workPhone: e.workPhone ?? "",
});

function EditModal({ e, onClose, onSaved }: { e: Employee; onClose: () => void; onSaved: (v: Employee) => void }) {
  const tl = useT();
  const c = useCompany();
  const [f, setF] = useState(toForm(e));
  const [changeDate, setChangeDate] = useState(todayIso());
  const [notes, setNotes] = useState("");
  const { data: managers } = useApi<Paged<Employee>>(`${c.base}/employees?status=Active&pageSize=200`);
  const act = useAction();
  const save = () => void act.run(async () => onSaved(await api<Employee>(`${c.base}/employees/${e.id}`, {
    method: "PUT", body: { ...employeeBody(f), changeDate, changeNotes: notes.trim() || null },
  })));
  return (
    <Modal title="Edit employee" open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
      <Alert>{act.error}</Alert>
      <EmployeeFields f={f} setF={setF} managers={(managers?.items ?? []).filter((m) => m.id !== e.id)} />
      <div className="form-grid" style={{ marginTop: 14 }}>
        <Field label="Effective date of the change" hint="Recorded in the employment history for branch, department, designation or type changes.">
          <input type="date" value={changeDate} onChange={(ev) => setChangeDate(ev.target.value)} /></Field>
        <Field label="Change notes" wide><input value={notes} onChange={(ev) => setNotes(ev.target.value)} maxLength={500} /></Field>
      </div>
    </Modal>
  );
}

function PersonalModal({ e, onClose, onSaved }: { e: Employee; onClose: () => void; onSaved: (v: Employee) => void }) {
  const tl = useT();
  const c = useCompany();
  const p = e.personal;
  const [f, setF] = useState({
    dateOfBirth: p?.dateOfBirth ?? "", gender: p?.gender ?? "", personalEmail: p?.personalEmail ?? "", personalPhone: p?.personalPhone ?? "",
    address: p?.address ?? "", emergencyContact: p?.emergencyContact ?? "", pan: p?.pan ?? "", uan: p?.uan ?? "", esiNumber: p?.esiNumber ?? "",
    bankName: p?.bankName ?? "", bankAccountNumber: p?.bankAccountNumber ?? "", bankIfsc: p?.bankIfsc ?? "",
  });
  const act = useAction();
  const set = (k: keyof typeof f) => (ev: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) => setF({ ...f, [k]: ev.target.value });
  const save = () => void act.run(async () => {
    const personal = Object.fromEntries(Object.entries(f).map(([k, v]) => [k, v.trim() ? (["pan", "bankIfsc"].includes(k) ? v.trim().toUpperCase() : v.trim()) : null]));
    onSaved(await api<Employee>(`${c.base}/employees/${e.id}`, { method: "PUT", body: { ...employeeBody(toForm(e)), personal } }));
  });
  return (
    <Modal title="Personal, statutory and bank details" open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Date of birth"><input type="date" value={f.dateOfBirth} onChange={set("dateOfBirth")} /></Field>
        <Field label="Gender"><select value={f.gender} onChange={set("gender")}><option value="">—</option>{["Female", "Male", "Other", "Undisclosed"].map((g) => <option key={g} value={g}>{tl(g)}</option>)}</select></Field>
        <Field label="Personal email"><input type="email" value={f.personalEmail} onChange={set("personalEmail")} maxLength={254} /></Field>
        <Field label="Personal phone"><input value={f.personalPhone} onChange={set("personalPhone")} maxLength={30} /></Field>
        <Field label="Address" wide><textarea value={f.address} onChange={set("address")} maxLength={1000} /></Field>
        <Field label="Emergency contact"><input value={f.emergencyContact} onChange={set("emergencyContact")} maxLength={300} /></Field>
        <Field label="PAN"><input value={f.pan} onChange={set("pan")} maxLength={10} /></Field>
        <Field label="UAN"><input value={f.uan} onChange={set("uan")} maxLength={12} inputMode="numeric" /></Field>
        <Field label="ESI number"><input value={f.esiNumber} onChange={set("esiNumber")} maxLength={17} /></Field>
        <Field label="Bank name"><input value={f.bankName} onChange={set("bankName")} maxLength={100} /></Field>
        <Field label="Bank account number"><input value={f.bankAccountNumber} onChange={set("bankAccountNumber")} maxLength={20} /></Field>
        <Field label="IFSC"><input value={f.bankIfsc} onChange={set("bankIfsc")} maxLength={11} /></Field>
      </div>
    </Modal>
  );
}

function ExitModal({ e, onClose, onSaved }: { e: Employee; onClose: () => void; onSaved: (v: Employee) => void }) {
  const tl = useT();
  const c = useCompany();
  const [exitDate, setExitDate] = useState(todayIso());
  const [reason, setReason] = useState("Resignation");
  const [notes, setNotes] = useState("");
  const act = useAction();
  return (
    <Modal title="Record exit" open onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="danger" busy={act.busy} onClick={() => void act.run(async () =>
        onSaved(await api<Employee>(`${c.base}/employees/${e.id}/exit`, { method: "POST", body: { exitDate, reason, notes: notes.trim() || null } })))}>{tl("Record exit")}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Last working day"><input type="date" value={exitDate} min={e.dateOfJoining} onChange={(ev) => setExitDate(ev.target.value)} /></Field>
        <Field label="Exit reason"><select value={reason} onChange={(ev) => setReason(ev.target.value)}>{EXIT_REASONS.map((r) => <option key={r} value={r}>{tl(EXIT_REASON_LABEL[r])}</option>)}</select></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(ev) => setNotes(ev.target.value)} maxLength={500} /></Field>
      </div>
    </Modal>
  );
}

function ReinstateModal({ e, onClose, onSaved }: { e: Employee; onClose: () => void; onSaved: (v: Employee) => void }) {
  const tl = useT();
  const c = useCompany();
  const [effectiveDate, setDate] = useState(todayIso());
  const [notes, setNotes] = useState("");
  const act = useAction();
  return (
    <Modal title="Reinstate employee" open onClose={onClose}
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void act.run(async () =>
        onSaved(await api<Employee>(`${c.base}/employees/${e.id}/reinstate`, { method: "POST", body: { effectiveDate, notes: notes.trim() || null } })))}>{tl("Reinstate")}</Button></>}>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <Field label="Effective date"><input type="date" value={effectiveDate} onChange={(ev) => setDate(ev.target.value)} /></Field>
        <Field label="Notes" wide><textarea value={notes} onChange={(ev) => setNotes(ev.target.value)} maxLength={500} /></Field>
      </div>
    </Modal>
  );
}

function LeaveTab({ e }: { e: Employee }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, reload } = useApi<LeaveBalance[]>(`${c.base}/employees/${e.id}/leave-balances`);
  const { data: types } = useApi<LeaveType[]>(`${c.base}/leave-types`);
  const [credit, setCredit] = useState(false);
  const [f, setF] = useState({ leaveTypeId: "", date: todayIso(), kind: "Allocation", days: "", notes: "" });
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const save = () => {
    const days = Number(f.days);
    if (!f.leaveTypeId || !Number.isFinite(days) || days === 0 || Math.round(days * 2) !== days * 2) { act.setError(tl("Choose a leave type and enter days in steps of 0.5.")); return; }
    void act.run(async () => {
      await api(`${c.base}/leave-credits`, { method: "POST", body: { employeeId: e.id, leaveTypeId: f.leaveTypeId, date: f.date, kind: f.kind, days, notes: f.notes.trim() || null } });
      setCredit(false); setNotice(tl("Leave balance updated.")); await reload();
    });
  };
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Leave balances")}</h2>
        {c.has("hr.attendance") && <Button onClick={() => { act.setError(null); setCredit(true); }}>{tl("Allocate or adjust leave")}</Button>}</div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error}</Alert>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="No leave types yet." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Leave type")}</th><th className="num">{tl("Credited")}</th><th className="num">{tl("Taken")}</th><th className="num">{tl("Balance")}</th><th className="num">{tl("Pending")}</th><th className="num">{tl("Available")}</th></tr></thead>
          <tbody>{data.map((b) => (
            <tr key={b.leaveTypeId}><td>{b.code} · {b.name}</td><td className="num">{b.credited}</td><td className="num">{b.taken}</td><td className="num">{b.balance}</td>
              <td className="num">{b.pending}</td><td className="num"><strong>{b.available}</strong></td></tr>
          ))}</tbody>
        </table></div>
      )}
      <Modal title="Allocate or adjust leave" open={credit} onClose={() => setCredit(false)}
        footer={<><Button onClick={() => setCredit(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Leave type"><select value={f.leaveTypeId} onChange={(ev) => setF({ ...f, leaveTypeId: ev.target.value })}><option value="">{tl("Select…")}</option>
            {(types ?? []).filter((t) => t.isActive).map((t) => <option key={t.id} value={t.id}>{t.code} · {t.name}</option>)}</select></Field>
          <Field label="Entry"><select value={f.kind} onChange={(ev) => setF({ ...f, kind: ev.target.value })}><option value="Allocation">{tl("Allocation")}</option><option value="Adjustment">{tl("Adjustment (+/−)")}</option></select></Field>
          <Field label="Days" hint="Negative only for adjustments."><input value={f.days} onChange={(ev) => setF({ ...f, days: ev.target.value })} inputMode="decimal" /></Field>
          <Field label="Date"><input type="date" value={f.date} onChange={(ev) => setF({ ...f, date: ev.target.value })} /></Field>
          <Field label="Notes" wide><input value={f.notes} onChange={(ev) => setF({ ...f, notes: ev.target.value })} maxLength={500} /></Field>
        </div>
      </Modal>
    </div>
  );
}

function SalaryTab({ e }: { e: Employee }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, reload } = useApi<SalaryRevision[]>(`${c.base}/employees/${e.id}/salary`);
  const { data: components } = useApi<PayComponent[]>(`${c.base}/pay-components`);
  const [month, setMonth] = useState(thisMonthStart());
  const { data: preview, error: previewError } = useApi<SalaryPreview>(data && data.length ? `${c.base}/employees/${e.id}/salary/preview${qs({ month })}` : null, { written: true });
  const [adding, setAdding] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const canManage = c.has("payroll.manage");
  const remove = (r: SalaryRevision) => void act.run(async () => {
    await api(`${c.base}/employees/${e.id}/salary/${r.id}`, { method: "DELETE" });
    setNotice(tl("Revision deleted.")); await reload();
  });
  return (
    <>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? act.error}</Alert>
      <div className="grid grid-3">
        <div className="card">
          <div className="card-head"><h2>{tl("Salary structure")}</h2>{canManage && e.status === "Active" && <Button variant="primary" onClick={() => setAdding(true)}>{tl("New revision")}</Button>}</div>
          {!data ? <Loading /> : data.length === 0 ? <Empty title="No salary structure yet." /> : data.map((r) => (
            <div key={r.id} className="card-body" style={{ borderTop: "1px solid var(--border)" }}>
              <div className="row" style={{ justifyContent: "space-between" }}>
                <strong>{tl("From {effectiveFrom}", { effectiveFrom: date(r.effectiveFrom) })}</strong>
                {canManage && <Button variant="ghost" busy={act.busy} onClick={() => remove(r)}>{tl("Delete")}</Button>}
              </div>
              {r.notes && <p className="muted small">{r.notes}</p>}
              <div className="table-wrap"><table>
                <thead><tr><th>{tl("Component")}</th><th>{tl("Type")}</th><th className="num">{tl("Monthly amount")}</th></tr></thead>
                <tbody>{r.lines.map((l) => (
                  <tr key={l.componentId}><td>{l.code} · {l.name}</td><td>{tl(KIND_LABEL[l.kind])}</td>
                    <td className="num">{l.amount === null ? <span className="muted">{tl(CALC_LABEL[l.calculation])}</span> : money(l.amount)}</td></tr>
                ))}</tbody>
              </table></div>
            </div>
          ))}
        </div>
        <div className="card"><div className="card-body">
          <h2>{tl("Pay for a month")}</h2>
          <MonthField value={month} onChange={setMonth} />
          <p className="muted small">{tl("Full month, before attendance; the payroll run applies payable days.")}</p>
          <Alert>{previewError}</Alert>
          {preview && (
            <div className="table-wrap"><table>
              <tbody>{preview.lines.map((l) => <tr key={l.componentId}><td>{l.code}<div className="muted small">{l.basis}</div></td><td>{tl(KIND_LABEL[l.kind])}</td><td className="num">{money(l.amount)}</td></tr>)}</tbody>
              <tfoot>
                <tr><td colSpan={2}>{tl("Gross")}</td><td className="num">{money(preview.gross)}</td></tr>
                <tr><td colSpan={2}>{tl("Deductions")}</td><td className="num">{money(preview.deductions)}</td></tr>
                <tr><td colSpan={2}><strong>{tl("Net pay")}</strong></td><td className="num"><strong>{money(preview.net)}</strong></td></tr>
                <tr><td colSpan={2}>{tl("Cost to company")}</td><td className="num">{money(preview.costToCompany)}</td></tr>
              </tfoot>
            </table></div>
          )}
        </div></div>
      </div>
      {adding && components && <RevisionModal e={e} components={components} previous={data?.[0]} onClose={() => setAdding(false)}
        onSaved={() => { setAdding(false); setNotice(tl("Salary revision saved.")); void reload(); }} />}
    </>
  );
}

function RevisionModal({ e, components, previous, onClose, onSaved }: { e: Employee; components: PayComponent[]; previous?: SalaryRevision; onClose: () => void; onSaved: () => void }) {
  const tl = useT();
  const c = useCompany();
  const active = components.filter((x) => x.isActive).sort((a, b) => a.displayOrder - b.displayOrder || a.code.localeCompare(b.code));
  const prev = new Map((previous?.lines ?? []).map((l) => [l.componentId, l]));
  const [effectiveFrom, setFrom] = useState(thisMonthStart());
  const [notes, setNotes] = useState("");
  const [rows, setRows] = useState(active.map((x) => ({ id: x.id, on: prev.has(x.id), amount: prev.get(x.id)?.amount?.toString() ?? "" })));
  const act = useAction();
  const save = () => {
    const lines: { componentId: string; amount: number | null }[] = [];
    for (const r of rows.filter((r) => r.on)) {
      const comp = active.find((x) => x.id === r.id)!;
      if (comp.calculation !== "Fixed") { lines.push({ componentId: r.id, amount: null }); continue; }
      const amount = parseAmount(r.amount);
      if (amount === null || amount <= 0) { act.setError(tl("Enter a monthly amount for {code}.", { code: comp.code })); return; }
      lines.push({ componentId: r.id, amount });
    }
    if (!lines.length) { act.setError(tl("Choose at least one component.")); return; }
    void act.run(async () => {
      await api(`${c.base}/employees/${e.id}/salary`, { method: "POST", body: { effectiveFrom, notes: notes.trim() || null, lines } });
      onSaved();
    });
  };
  return (
    <Modal title="New salary revision" open onClose={onClose} size="lg"
      footer={<><Button onClick={onClose}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save revision")}</Button></>}>
      <Alert>{act.error}</Alert>
      {active.length === 0 ? <Empty title="No pay components yet.">{tl("Set them up under Payroll → Pay components.")}</Empty> : <>
        <div className="form-grid">
          <MonthField label={tl("Effective from")} value={effectiveFrom} onChange={setFrom} />
          <Field label="Notes" wide><input value={notes} onChange={(ev) => setNotes(ev.target.value)} maxLength={500} /></Field>
        </div>
        <div className="table-wrap" style={{ marginTop: 12 }}><table>
          <thead><tr><th>{tl("Include")}</th><th>{tl("Component")}</th><th>{tl("Calculation")}</th><th className="num">{tl("Monthly amount")}</th></tr></thead>
          <tbody>{rows.map((r, i) => {
            const comp = active[i];
            return (
              <tr key={r.id}>
                <td><input type="checkbox" aria-label={tl("Include {code}", { code: comp.code })} checked={r.on} onChange={(ev) => setRows(rows.map((x, j) => j === i ? { ...x, on: ev.target.checked } : x))} /></td>
                <td>{comp.code} · {comp.name}<div className="muted small">{tl(KIND_LABEL[comp.kind])}</div></td>
                <td>{tl(CALC_LABEL[comp.calculation])}</td>
                <td className="num">{comp.calculation === "Fixed"
                  ? <input aria-label={tl("{code} amount", { code: comp.code })} value={r.amount} disabled={!r.on} inputMode="decimal" style={{ maxWidth: 140 }}
                    onChange={(ev) => setRows(rows.map((x, j) => j === i ? { ...x, amount: ev.target.value } : x))} />
                  : <span className="muted">{tl("Calculated")}</span>}</td>
              </tr>
            );
          })}</tbody>
        </table></div>
      </>}
    </Modal>
  );
}

function PayslipsTab({ e }: { e: Employee }) {
  const tl = useT();
  const c = useCompany();
  const { data, error } = useApi<EmployeePayslipItem[]>(`${c.base}/employees/${e.id}/payslips`);
  return (
    <div className="card">
      <Alert>{error}</Alert>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="No approved payslips yet." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Month")}</th><th className="num">{tl("Payable days")}</th><th className="num">{tl("Gross")}</th><th className="num">{tl("Deductions")}</th><th className="num">{tl("Net")}</th><th>{tl("Paid")}</th><th></th></tr></thead>
          <tbody>{data.map((p) => (
            <tr key={p.id}>
              <td><Link href={`${c.path}/payroll/${p.payrollRunId}?employee=${e.id}`}>{monthLabel(p.month)}</Link></td>
              <td className="num">{p.payableDays}</td><td className="num">{money(p.gross)}</td><td className="num">{money(p.deductions)}</td>
              <td className="num"><strong>{money(p.net)}</strong></td><td>{p.paid ? tl("Yes") : tl("No")}</td>
              <td><PdfButton path={`${c.base}/payroll-runs/${p.payrollRunId}/payslips/${e.id}/pdf`} name={`payslip_${e.code}.pdf`} label={tl("PDF")} /></td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}

function HistoryTab({ e }: { e: Employee }) {
  const tl = useT();
  const c = useCompany();
  const { data, error } = useApi<EmploymentEvent[]>(`${c.base}/employees/${e.id}/history`);
  return (
    <div className="card">
      <Alert>{error}</Alert>
      {!data ? <Loading /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Effective")}</th><th>{tl("Event")}</th><th>{tl("Details")}</th><th>{tl("Notes")}</th><th>{tl("Recorded")}</th></tr></thead>
          <tbody>{data.map((h) => (
            <tr key={h.id}><td>{date(h.effectiveDate)}</td><td>{tl(h.type)}</td><td>{h.details}</td><td>{h.notes ?? ""}</td><td className="small muted">{dateTime(h.at)}</td></tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}
