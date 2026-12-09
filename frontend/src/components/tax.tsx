"use client";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { TdsSection } from "@/lib/types";

export const SUPPLIER_TREATMENT_LABEL: Record<string, string> = {
  Registered: "Registered (regular)", Unregistered: "Unregistered", Composition: "Composition taxpayer", Overseas: "Overseas (import)",
};
export const CUSTOMER_TREATMENT_LABEL: Record<string, string> = {
  Registered: "Registered (B2B)", Unregistered: "Unregistered (B2C)", Sez: "SEZ unit / developer", Overseas: "Overseas (export)",
};
export const DEDUCTEE_LABEL: Record<string, string> = { IndividualOrHuf: "Individual / HUF", Other: "Company / firm / other" };
export const THRESHOLD_MODE_LABEL: Record<string, string> = {
  FullAmountOnceExceeded: "Deduct on the full amount once a threshold is crossed",
  ExcessOverThreshold: "Deduct only on the amount above the threshold",
};
export const PORTAL_OPERATION_LABEL: Record<string, string> = {
  GenerateIrn: "Generate IRN", CancelIrn: "Cancel IRN", GenerateEwayBill: "Generate e-way bill", CancelEwayBill: "Cancel e-way bill",
};

/** TDS sections configured for the company (readable with purchase, supplier, sales or tax view). */
export function useTdsSections(activeOnly = true) {
  const c = useCompany();
  const allowed = ["tax.view", "suppliers.view", "purchase.view", "sales.view"].some((p) => c.has(p));
  const { data, error, reload } = useApi<TdsSection[]>(allowed ? `${c.base}/tds-sections` : null);
  const sections = (data ?? []).filter((s) => !activeOnly || s.isActive);
  return { sections, error, reload };
}

/** Parses a percentage with up to 3 decimals (0–100); null when invalid. */
export function parsePercent(s: string): number | null {
  const t = s.trim();
  if (!/^\d{1,3}(\.\d{1,3})?$/.test(t)) return null;
  const n = Number(t);
  return n > 100 ? null : n;
}
