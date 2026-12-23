"use client";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import { EMPLOYMENT_TYPES, type Designation, type Employee } from "@/lib/hrTypes";
import type { Department } from "@/lib/types";
import { BranchSelect } from "./purchasing";
import { Field } from "./ui";
import { useT } from "@/lib/i18n";

export type EmployeeForm = {
  branchId: string; code: string; name: string; departmentId: string; designationId: string; managerId: string; employmentType: string;
  dateOfJoining: string; confirmationDate: string; workEmail: string; workPhone: string;
};

export function employeeBody(f: EmployeeForm) {
  return {
    branchId: f.branchId, code: f.code.trim(), name: f.name.trim(), departmentId: f.departmentId || null, designationId: f.designationId || null,
    managerId: f.managerId || null, employmentType: f.employmentType, dateOfJoining: f.dateOfJoining, confirmationDate: f.confirmationDate || null,
    workEmail: f.workEmail.trim() || null, workPhone: f.workPhone.trim() || null,
  };
}

/** Fields shared by the new-employee and edit-employee dialogs. */
export function EmployeeFields({ f, setF, managers, lockBranch }: { f: EmployeeForm; setF: (f: EmployeeForm) => void; managers: Employee[]; lockBranch?: boolean }) {
  const tl = useT();
  const c = useCompany();
  const { data: departments } = useApi<Department[]>(`${c.base}/departments`);
  const { data: designations } = useApi<Designation[]>(`${c.base}/designations`);
  return (
    <div className="form-grid">
      <Field label="Employee code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
      <Field label="Full name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
      <BranchSelect value={f.branchId} onChange={(branchId) => setF({ ...f, branchId })} disabled={lockBranch} />
      <Field label="Department">
        <select value={f.departmentId} onChange={(e) => setF({ ...f, departmentId: e.target.value })}>
          <option value="">{tl("None")}</option>
          {(departments ?? []).filter((d) => d.isActive || d.id === f.departmentId).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
        </select>
      </Field>
      <Field label="Designation">
        <select value={f.designationId} onChange={(e) => setF({ ...f, designationId: e.target.value })}>
          <option value="">{tl("None")}</option>
          {(designations ?? []).filter((d) => d.isActive || d.id === f.designationId).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
        </select>
      </Field>
      <Field label="Reports to">
        <select value={f.managerId} onChange={(e) => setF({ ...f, managerId: e.target.value })}>
          <option value="">{tl("No one")}</option>
          {managers.map((m) => <option key={m.id} value={m.id}>{m.code} · {m.name}</option>)}
        </select>
      </Field>
      <Field label="Employment type">
        <select value={f.employmentType} onChange={(e) => setF({ ...f, employmentType: e.target.value })}>
          {EMPLOYMENT_TYPES.map((t) => <option key={t} value={t}>{tl(t)}</option>)}
        </select>
      </Field>
      <Field label="Date of joining"><input type="date" value={f.dateOfJoining} onChange={(e) => setF({ ...f, dateOfJoining: e.target.value })} /></Field>
      <Field label="Confirmation date"><input type="date" value={f.confirmationDate} onChange={(e) => setF({ ...f, confirmationDate: e.target.value })} /></Field>
      <Field label="Work email"><input type="email" value={f.workEmail} onChange={(e) => setF({ ...f, workEmail: e.target.value })} maxLength={254} /></Field>
      <Field label="Work phone"><input value={f.workPhone} onChange={(e) => setF({ ...f, workPhone: e.target.value })} maxLength={30} /></Field>
    </div>
  );
}
