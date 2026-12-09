"use client";
import { useCompany } from "@/lib/company";
import { todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { FinancialYear } from "@/lib/types";
import { Field } from "./ui";

/** Financial years of the company, and the one containing today (or the latest). */
export function useYears() {
  const c = useCompany();
  const { data } = useApi<FinancialYear[]>(`${c.base}/financial-years`);
  const years = [...(data ?? [])].sort((a, b) => b.startDate.localeCompare(a.startDate));
  const t = todayIso();
  const current = years.find((y) => y.startDate <= t && y.endDate >= t) ?? years[0];
  return { years, current, loaded: data !== null && data !== undefined };
}

export function YearSelect({ value, onChange, years }: { value: string; onChange: (id: string) => void; years: FinancialYear[] }) {
  return (
    <Field label="Financial year">
      <select value={value} onChange={(e) => onChange(e.target.value)}>
        {years.map((y) => <option key={y.id} value={y.id}>{y.code}</option>)}
      </select>
    </Field>
  );
}

/** "Apr 26" style label for a month start (yyyy-mm-01). */
export const shortMonth = (iso: string) =>
  new Date(`${iso}T00:00:00`).toLocaleDateString("en-IN", { month: "short", year: "2-digit" });
