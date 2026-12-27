"use client";
import { useState } from "react";
import { api, download } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, fyRange } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { TallyXmlImportResult } from "@/lib/phase12Types";
import { TallyBackupImport } from "@/components/TallyBackupImport";
import { Alert, Button, Field, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Record names of the Tally file, in words. */
const KIND_LABEL: Record<string, string> = { LEDGER: "Ledger", STOCKITEM: "Stock item" };

const SAMPLE_XML = `<ENVELOPE>
  <BODY>
    <IMPORTDATA>
      <REQUESTDATA>
        <TALLYMESSAGE>
          <LEDGER NAME="Sample Tally Customer" ACTION="Create">
            <PARENT>Sundry Debtors</PARENT>
            <LEDSTATENAME>33</LEDSTATENAME>
          </LEDGER>
        </TALLYMESSAGE>
      </REQUESTDATA>
    </IMPORTDATA>
  </BODY>
</ENVELOPE>`;

export default function TallyXmlPage() {
  const tl = useT();
  const c = useCompany();
  const def = fyRange(c.company.financialYearStartMonth);
  const [from, setFrom] = useState(def.from);
  const [to, setTo] = useState(def.to);
  const [xmlContent, setXmlContent] = useState("");
  const [skipExisting, setSkipExisting] = useState(true);
  const [result, setResult] = useState<TallyXmlImportResult | null>(null);
  const act = useAction();

  const onFile = async (file: File | null) => {
    if (!file) return;
    setXmlContent(await file.text());
  };

  const exportFile = (file: "masters" | "vouchers") => void act.run(() =>
    download(`${c.base}/tally-xml/export/${file}?from=${from}&to=${to}`, `tally-${file}_${c.company.code}_${from}_${to}.xml`));

  const runImport = (dryRun: boolean) => act.run(async () => {
    const r = await api<TallyXmlImportResult>(`${c.base}/tally-xml/import/masters`, {
      method: "POST",
      body: { xmlContent, dryRun, skipExisting },
    });
    setResult(r);
  }, dryRun ? tl("Tally XML dry-run completed.") : tl("Tally XML masters imported."));

  return (
    <>
      <PageHeader title="Tally import & export" subtitle="Take over a Tally backup, or exchange Masters and Vouchers as TallyPrime / Tally.ERP 9 XML" />
      <TallyBackupImport />
      <Alert kind="error">{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      <div className="grid grid-2">
        <div className="card">
          <div className="card-head"><h2>{tl("Export to TallyPrime XML")}</h2></div>
          <div className="card-body">
            <p className="muted small">{tl("For an auditor who works in Tally: two files with all ledgers, customers, suppliers, opening balances and vouchers of the period.")}</p>
            <div className="grid grid-2">
              <Field label="From"><input type="date" required value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
              <Field label="To"><input type="date" required value={to} onChange={(e) => setTo(e.target.value)} /></Field>
            </div>
            <div style={{ display: "flex", gap: 8, flexWrap: "wrap", margin: "12px 0 20px" }}>
              <Button variant="primary" busy={act.busy} disabled={!from || !to} onClick={() => exportFile("masters")}>{tl("1. Download masters")}</Button>
              <Button variant="primary" busy={act.busy} disabled={!from || !to} onClick={() => exportFile("vouchers")}>{tl("2. Download vouchers")}</Button>
            </div>
            <h3>{tl("How to open them in Tally")}</h3>
            <ol className="small" style={{ paddingLeft: 20 }}>
              <li>{tl("Create a new, empty company with financial year and books beginning from {date}. Do not use a company that already has entries.", { date: from ? date(from) : "…" })}</li>
              <li>{tl("Press Alt+O (Import), choose Masters and the first file. For masters that already exist, choose “Modify with new data”.")}</li>
              <li>{tl("Press Alt+O (Import) again, choose Transactions and the second file.")}</li>
              <li>{tl("Compare the trial balance in Tally with the one here as of {date}: every ledger must have the same balance. Customers stand together under Sundry Debtors, suppliers under Sundry Creditors.", { date: to ? date(to) : "…" })}</li>
            </ol>
            <p className="muted small">{tl("Not in the files: item lines and stock quantities, bill-by-bill dues and cost centres.")}</p>
          </div>
        </div>

        <div className="card">
          <div className="card-head">
            <h2>{tl("Import Masters from Tally XML")}</h2>
            <Button variant="ghost" onClick={() => setXmlContent(SAMPLE_XML)}>{tl("Load sample")}</Button>
          </div>
          <div className="card-body">
            <Field label="Upload Tally .xml file">
              <input type="file" accept=".xml,text/xml,application/xml" onChange={(e) => void onFile(e.target.files?.[0] ?? null)} />
            </Field>
            <Field label="Tally XML content">
              <textarea rows={8} className="mono small" value={xmlContent} onChange={(e) => setXmlContent(e.target.value)}
                placeholder={tl("Paste <ENVELOPE>…</ENVELOPE> exported from TallyPrime")} />
            </Field>
            <label style={{ display: "flex", gap: 8, alignItems: "center", marginBottom: 12 }}>
              <input type="checkbox" checked={skipExisting} onChange={(e) => setSkipExisting(e.target.checked)} />
              <span>{tl("Skip duplicate codes / ledger names")}</span>
            </label>
            <div className="btn-row">
              <Button variant="ghost" busy={act.busy} disabled={!xmlContent.trim()} onClick={() => void runImport(true)}>{tl("Validate (Dry Run)")}</Button>
              <Button variant="primary" busy={act.busy} disabled={!xmlContent.trim()} onClick={() => void runImport(false)}>{tl("Import Masters")}</Button>
            </div>
          </div>
        </div>
      </div>

      {result && (
        <div className="card" style={{ marginTop: 16 }}>
          <div className="card-head"><h2>{result.dryRun ? tl("Dry-Run Validation Result") : tl("Import Summary")}</h2></div>
          <div className="card-body">
            <div className="grid grid-3" style={{ marginBottom: 12 }}>
              <div><div className="muted small">{tl("Accounts")}</div><strong>{result.accountsImported}</strong></div>
              <div><div className="muted small">{tl("Customers (Debtors)")}</div><strong>{result.customersImported}</strong></div>
              <div><div className="muted small">{tl("Suppliers (Creditors)")}</div><strong>{result.suppliersImported}</strong></div>
              <div><div className="muted small">{tl("Stock Items")}</div><strong>{result.itemsImported}</strong></div>
              <div><div className="muted small">{tl("Skipped Duplicates")}</div><strong>{result.skippedDuplicates}</strong></div>
              <div><div className="muted small">{tl("Errors")}</div><strong>{result.errors.length}</strong></div>
            </div>
            {result.errors.length > 0 && (
              <div className="table-wrap"><table>
                <thead><tr><th>#</th><th>{tl("Type")}</th><th>{tl("Name")}</th><th>{tl("Error")}</th></tr></thead>
                <tbody>{result.errors.map((e, i) => (
                  <tr key={i}><td>{e.index}</td><td>{tl(KIND_LABEL[e.kind] ?? e.kind)}</td><td>{e.name}</td><td>{e.message}</td></tr>
                ))}</tbody>
              </table></div>
            )}
          </div>
        </div>
      )}
    </>
  );
}
