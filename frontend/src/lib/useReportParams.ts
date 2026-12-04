"use client";
import { useMemo, useState } from "react";
import { useSearchParams } from "next/navigation";
import { useCompany } from "./company";
import { fyRange, todayIso } from "./format";

/** Report filter state, seeded from the URL (so drill-down links work) and defaulting to the current financial year. */
export function useReportParams() {
  const c = useCompany();
  const sp = useSearchParams();
  const fy = useMemo(() => fyRange(c.company.financialYearStartMonth), [c.company.financialYearStartMonth]);
  const [p, setP] = useState({
    from: sp.get("from") ?? fy.from, to: sp.get("to") ?? fy.to,
    asOf: sp.get("asOf") ?? (todayIso() > fy.to ? fy.to : todayIso()), branchId: sp.get("branchId") ?? "",
  });
  return { ...p, set: (patch: Partial<typeof p>) => setP((x) => ({ ...x, ...patch })) };
}
