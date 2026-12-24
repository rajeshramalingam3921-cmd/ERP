"use client";
import { useState } from "react";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { useAction } from "@/lib/hooks";
import type { BulkImportResult } from "@/lib/phase10Types";
import { Alert, Badge, Button, Field, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

const ENTITIES = [
  { key: "items", label: "Items (Stock & Services)", perm: "items.manage" },
  { key: "customers", label: "Customers", perm: "customers.manage" },
  { key: "suppliers", label: "Suppliers", perm: "suppliers.manage" },
  { key: "accounts", label: "Chart of Accounts (Ledgers)", perm: "accounts.manage" },
] as const;

export default function BulkImportPage() {
  const tl = useT();
  const c = useCompany();
  const act = useAction();
  const available = ENTITIES.filter((e) => c.has(e.perm));
  const [entity, setEntity] = useState<string>(available[0]?.key ?? "items");
  const [csv, setCsv] = useState("");
  const [skipExisting, setSkipExisting] = useState(true);
  const [result, setResult] = useState<BulkImportResult | null>(null);

  const onFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0];
    if (!f) return;
    setCsv(await f.text());
    setResult(null);
  };

  const run = async (dryRun: boolean) => {
    const res = await act.run(() => api<BulkImportResult>(`${c.base}/import/${entity}`, {
      method: "POST",
      body: { csvContent: csv, dryRun, skipExisting },
    }), dryRun ? tl("Dry-run validation completed.") : undefined);
    if (res) {
      setResult(res);
      if (!dryRun && res.errors.length === 0 && entity === "accounts") void c.reloadMasters();
    }
  };

  return (
    <div className="stack">
      <PageHeader title="Bulk CSV import" subtitle="Migrate items, customers, suppliers and ledgers from Tally or Excel with dry-run validation"
        actions={<Button variant="secondary" onClick={() => void download(`${c.base}/import/${entity}/template`, `${entity}_template.csv`)}>{tl("Download CSV template")}</Button>} />
      {act.error && <Alert>{act.error}</Alert>}
      {act.notice && <Alert tone="good">{act.notice}</Alert>}

      <div className="card"><div className="card-body stack">
        <div className="grid grid-2">
          <Field label="Master to import">
            <select value={entity} onChange={(e) => { setEntity(e.target.value); setResult(null); }}>
              {available.map((e) => <option key={e.key} value={e.key}>{tl(e.label)}</option>)}
            </select>
          </Field>
          <Field label="Upload CSV file">
            <input type="file" accept=".csv,text/csv" onChange={(e) => void onFile(e)} />
          </Field>
        </div>
        <Field label="CSV content (or paste directly from Excel / Tally export)">
          <textarea rows={9} className="mono" value={csv} onChange={(e) => setCsv(e.target.value)} placeholder="code,name,..." />
        </Field>
        <div className="row wrap gap">
          <label className="row gap-sm"><input type="checkbox" checked={skipExisting} onChange={(e) => setSkipExisting(e.target.checked)} />{" "}{tl("Skip rows whose code already exists")}</label>
          <div className="spacer" />
          <Button variant="secondary" busy={act.busy} disabled={!csv.trim()} onClick={() => void run(true)}>{tl("Validate (Dry run)")}</Button>
          <Button variant="primary" busy={act.busy} disabled={!csv.trim()} onClick={() => void run(false)}>{tl("Import atomically")}</Button>
        </div>
      </div></div>

      {result && (
        <div className="card">
          <div className="card-head">
            <h2>{result.dryRun ? tl("Validation preview") : tl("Import summary")}</h2>
            <Badge tone={result.errors.length === 0 ? "good" : "bad"}>{result.errors.length === 0 ? tl("Ready / Imported") : tl("{length} error(s)", { length: result.errors.length })}</Badge>
          </div>
          <div className="card-body stack">
            <div className="grid grid-4">
              <div className="stat"><div className="stat-label">{tl("Total rows")}</div><div className="stat-value">{result.totalRows}</div></div>
              <div className="stat"><div className="stat-label">{tl("Valid rows")}</div><div className="stat-value">{result.validRows}</div></div>
              <div className="stat"><div className="stat-label">{tl("Imported")}</div><div className="stat-value">{result.importedCount}</div></div>
              <div className="stat"><div className="stat-label">{tl("Skipped duplicates")}</div><div className="stat-value">{result.skippedDuplicates}</div></div>
            </div>
            {result.errors.length > 0 && (
              <div className="table-wrap"><table className="table">
                <thead><tr><th>{tl("Row #")}</th><th>{tl("Code")}</th><th>{tl("Error")}</th></tr></thead>
                <tbody>{result.errors.map((err, i) => <tr key={i}><td className="mono">{err.rowNumber}</td><td className="mono">{err.code}</td><td className="text-bad">{err.message}</td></tr>)}</tbody>
              </table></div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
