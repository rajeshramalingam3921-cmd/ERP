"use client";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { useApi } from "@/lib/hooks";
import type { EhsAction } from "@/lib/ehsTypes";
import { EhsActionTable } from "@/components/EhsActions";
import { Alert, Loading, PageHeader, Tabs } from "@/components/ui";

type View = "open" | "overdue" | "all";

/** Every EHS corrective action, whatever raised it: incidents, failed inspection items and environmental exceedances. */
export default function EhsActionsPage() {
  const c = useCompany();
  const [view, setView] = useState<View>("open");
  const q = view === "open" ? "?status=Open" : view === "overdue" ? "?overdue=true" : "";
  const { data, error, loading, reload } = useApi<EhsAction[]>(`${c.base}/ehs/actions${q}`);
  return (
    <>
      <PageHeader title="EHS actions" subtitle="Corrective actions from incidents, inspections and environmental exceedances" />
      <Tabs tabs={[{ id: "open", label: "Open" }, { id: "overdue", label: "Overdue" }, { id: "all", label: "All" }]} value={view} onChange={setView} />
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : <div className="card"><EhsActionTable actions={data ?? []} onChanged={reload} showSource /></div>}
    </>
  );
}
