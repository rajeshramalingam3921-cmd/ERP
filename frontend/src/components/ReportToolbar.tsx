"use client";
import { useState } from "react";
import { download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { Alert, Button, Field } from "./ui";

/** Shared report filters: date range (or as-of date), branch, CSV export and print. */
export function ReportToolbar({ from, to, asOf, branchId, onChange, csvPath, csvName, children }: {
  from?: string; to?: string; asOf?: string; branchId: string; onChange: (p: { from?: string; to?: string; asOf?: string; branchId?: string }) => void;
  csvPath: string; csvName: string; children?: React.ReactNode;
}) {
  const c = useCompany();
  const [err, setErr] = useState<string | null>(null);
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
            <option value="">{c.membership.allBranches ? "All branches" : "My branches"}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
        <div className="row gap-sm">
          <Button onClick={() => download(csvPath, csvName).catch((e) => setErr(e.message))}>Export CSV</Button>
          <Button onClick={() => window.print()}>Print / PDF</Button>
        </div>
      </div>
      <Alert>{err}</Alert>
    </>
  );
}
