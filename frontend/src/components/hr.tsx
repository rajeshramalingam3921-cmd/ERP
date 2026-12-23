"use client";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { Employee } from "@/lib/hrTypes";
import type { Paged } from "@/lib/types";
import { Field } from "./ui";
import { useT } from "@/lib/i18n";

/** Active employees for pickers (first 200 by code; the server applies the user's branch scope). */
export function useEmployees(enabled = true) {
  const c = useCompany();
  const { data } = useApi<Paged<Employee>>(enabled ? `${c.base}/employees?status=Active&pageSize=200` : null);
  return data?.items ?? [];
}

export function EmployeeSelect({ value, onChange, employees, label = "Employee", optional }: {
  value: string; onChange: (id: string) => void; employees: Employee[]; label?: string; optional?: string;
}) {
  const tl = useT();
  return (
    <Field label={label}>
      <select value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">{optional ?? tl("Select employee…")}</option>
        {employees.map((e) => <option key={e.id} value={e.id}>{e.code} · {e.name}</option>)}
      </select>
    </Field>
  );
}

/** A yyyy-mm month picker that reports the first day of the month. */
export function MonthField({ label = "Month", value, onChange }: { label?: string; value: string; onChange: (firstDay: string) => void }) {
  return <Field label={label}><input type="month" value={value.slice(0, 7)} onChange={(e) => e.target.value && onChange(`${e.target.value}-01`)} /></Field>;
}

export const thisMonthStart = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-01`;
};
export const previousMonthStart = () => {
  const d = new Date();
  d.setDate(1); d.setMonth(d.getMonth() - 1);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-01`;
};

export const EXIT_REASON_LABEL: Record<string, string> = {
  Resignation: "Resignation", Termination: "Termination", Retirement: "Retirement", ContractEnd: "Contract ended", Death: "Death", Other: "Other",
};
export const KIND_LABEL: Record<string, string> = {
  Earning: "Earning", Deduction: "Deduction", EmployerContribution: "Employer contribution", AdvanceRecovery: "Advance recovery", Reimbursement: "Reimbursement",
};
export const CALC_LABEL: Record<string, string> = { Fixed: "Fixed amount", PercentOfBase: "% of other components", Slab: "Slab by gross" };
