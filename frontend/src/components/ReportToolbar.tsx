"use client";
import { useCompany } from "@/lib/company";
import { ExportButtons } from "./ExportButtons";
import { Button, Field } from "./ui";
import { useT } from "@/lib/i18n";

/** Shared report filters: date range (or as-of date), branch, CSV / Excel / PDF export and print. */
export function ReportToolbar({ from, to, asOf, branchId, onChange, csvPath, csvName, children }: {
  from?: string; to?: string; asOf?: string; branchId: string; onChange: (p: { from?: string; to?: string; asOf?: string; branchId?: string }) => void;
  csvPath: string; csvName: string; children?: React.ReactNode;
}) {
  const tl = useT();
  const c = useCompany();
  return (
    <>
      <div className="filters">
        {children}
        {asOf !== undefined ? (
          <Field label="As of"><input type="date" value={asOf} onChange={(e) => onChange({ asOf: e.target.value })} /></Field>
        ) : <>
          <Field label="From"><input type="date" value={from} onChange={(e) => onChange({ from: e.target.value })} /></Field>
          <Field label="To"><input type="date" value={to} onChange={(e) => onChange({ to: e.target.value })} /></Field>
        </>}
        <Field label="Branch">
          <select value={branchId} onChange={(e) => onChange({ branchId: e.target.value })}>
            <option value="">{c.membership.allBranches ? tl("All branches") : tl("My branches")}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
        <div className="row gap-sm">
          <ExportButtons path={csvPath} name={csvName} />
          <Button onClick={() => window.print()}>{tl("Print")}</Button>
        </div>
      </div>
    </>
  );
}
