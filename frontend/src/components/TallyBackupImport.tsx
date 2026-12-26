"use client";
import { useEffect, useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, moneyOrBlank, rupees } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { TallyBackupPreview, TallyBalance, TallyImportStatus } from "@/lib/phase12Types";
import Link from "@/components/Link";
import { TallyImportUndo } from "@/components/TallyImportUndo";
import { Alert, Button, Field } from "@/components/ui";
import { useT } from "@/lib/i18n";

/** Everything the import enters needs its own permission. */
const NEEDS = ["accounts.manage", "customers.manage", "suppliers.manage", "items.manage", "journal.create", "journal.approve", "journal.post"];

/** Details of Tally that the ERP does not take as they are, and what happens to them. */
const NOTE_LABEL: Record<string, string> = {
  Gstin: "Not a valid GSTIN; left empty", SameGstin: "Another party has this GSTIN; left empty", Pan: "PAN does not fit; not used",
  State: "State differs from the GSTIN; the GSTIN decides", GstRate: "Unusual GST rate; please check",
};

/** Takes over a company from a Tally backup: check the file, compare its balances with Tally, import. */
export function TallyBackupImport() {
  const tl = useT();
  const c = useCompany();
  const allowed = NEEDS.every((p) => c.has(p));
  const url = `${c.base}/tally-xml/backup`;
  const [file, setFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<TallyBackupPreview | null>(null);
  const [agreed, setAgreed] = useState(false);
  const [job, setJob] = useState<TallyImportStatus | null>(null);
  const act = useAction();
  const running = job?.state === "Running";

  // An import that is still going on, perhaps started before this page was opened.
  useEffect(() => {
    if (!allowed) return;
    let left = false;
    api<TallyImportStatus>(`${url}/import`).then((s) => { if (!left && s.state === "Running") setJob(s); }).catch(() => undefined);
    return () => { left = true; };
  }, [allowed, url]);

  useEffect(() => {
    if (!running) return;
    let left = false;
    const timer = setInterval(() => {
      api<TallyImportStatus>(`${url}/import`).then((s) => {
        if (left) return;
        // The server keeps the state in memory: after a restart it knows nothing, and the unfinished import is undone.
        setJob(s.state === "None" ? { ...s, state: "Failed", error: tl("The server was restarted during the import. Nothing was imported; please start it again.") } : s);
      }).catch(() => undefined);
    }, 1500);
    return () => { left = true; clearInterval(timer); };
  }, [running, url, tl]);

  // The imported ledgers can be used on every page at once.
  const { reloadMasters } = c;
  useEffect(() => { if (job?.state === "Done") void reloadMasters(); }, [job?.state, reloadMasters]);

  if (!allowed) return null;

  const send = <T,>(to: string) => { const form = new FormData(); form.append("file", file!); return api<T>(`${url}/${to}`, { method: "POST", body: form }); };
  const choose = (f: File | null) => { setFile(f); setPreview(null); setAgreed(false); setJob(null); act.setError(null); };
  const check = () => act.run(async () => { setAgreed(false); setJob(null); setPreview(await send<TallyBackupPreview>("preview")); });
  const start = () => act.run(async () => setJob(await send<TallyImportStatus>("import")));
  const p = preview;

  return (
    <>
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-head"><h2>{tl("Import a Tally backup")}</h2></div>
      <div className="card-body">
        <p className="muted small">{tl("Takes over ledgers, customers, suppliers, items, opening balances and all vouchers from a TallyPrime backup into a new company. If the accounts do not agree, nothing is imported.")}</p>
        <Alert kind="error">{act.error}</Alert>
        {job?.state === "Failed" && <Alert kind="error">{job.error}</Alert>}
        {job?.state === "Done" && job.result && (
          <Alert kind="success">
            {tl("{vouchers} vouchers are in the books. The balances of all {ledgers} ledgers equal Tally's.", { vouchers: job.result.vouchers, ledgers: job.result.balancesCompared })}{" "}
            <Link href={`${c.path}/reports/trial-balance`}>{tl("Trial balance")}</Link>
          </Alert>
        )}
        {running ? (
          <div role="status">
            <progress value={job.entered} max={Math.max(1, job.total)} aria-label={tl("Progress")} style={{ width: "100%" }} />
            <p>{tl("Importing: {entered} of {total}. You can leave this page; the import goes on.", { entered: job.entered, total: job.total })}</p>
          </div>
        ) : job?.state !== "Done" && (
          <>
            <Field label="Tally backup file (.001, .zip or .rar)">
              <input type="file" accept=".001,.zip,.rar" onChange={(e) => choose(e.target.files?.[0] ?? null)} />
            </Field>
            <Button variant={p ? "ghost" : "primary"} busy={act.busy} disabled={!file} style={{ marginTop: 12 }} onClick={() => void check()}>{tl("Check the backup")}</Button>
          </>
        )}

        {p && !running && job?.state !== "Done" && (
          <>
            <hr />
            <h3>{p.companyName} · {tl("{from} to {to}", { from: date(p.from), to: date(p.to) })}</h3>
            {p.blocked && <Alert kind="warning">{p.blocked}</Alert>}
            <div className="kpi-row" style={{ margin: "12px 0" }}>
              <div><div className="stat-label">{tl("Ledgers")}</div><div className="stat-value">{p.accounts}</div></div>
              <div><div className="stat-label">{tl("Customers")}</div><div className="stat-value">{p.customers}</div></div>
              <div><div className="stat-label">{tl("Suppliers")}</div><div className="stat-value">{p.suppliers}</div></div>
              <div><div className="stat-label">{tl("Items")}</div><div className="stat-value">{p.items}</div></div>
              <div><div className="stat-label">{tl("Vouchers")}</div><div className="stat-value">{p.vouchers.reduce((n, v) => n + v.count, 0)}</div></div>
            </div>
            <div className="grid grid-2">
              <div>
                <h4>{tl("Trial balance")} · {date(p.to)}</h4>
                <Balances rows={p.openingDifference === 0 ? p.groups : [...p.groups, { name: tl("Difference in opening balances"), balance: -p.openingDifference }]} total />
              </div>
              <div>
                <h4>{tl("Cash and bank")}</h4>
                <Balances rows={p.cashAndBank} />
                <h4 style={{ marginTop: 16 }}>{tl("Vouchers")}</h4>
                <div className="table-wrap"><table>
                  <thead><tr><th>{tl("Type")}</th><th className="num">{tl("Count")}</th><th className="num">{tl("Amount")}</th></tr></thead>
                  <tbody>{p.vouchers.map((v) => <tr key={v.type}><td>{v.type}</td><td className="num">{v.count}</td><td className="num">{moneyOrBlank(v.amount)}</td></tr>)}</tbody>
                </table></div>
              </div>
            </div>

            <h4 style={{ marginTop: 16 }}>{tl("Notes")}</h4>
            <ul>
              <li>{tl("Vouchers are entered as journals. Bill-by-bill dues, stock quantities and GST documents are not taken over.")}</li>
              {p.openingDifference !== 0 && <li>{tl("Tally's opening balances differ by {amount}. The difference goes to Opening Balance Adjustment.", { amount: rupees(Math.abs(p.openingDifference)) })}</li>}
              {p.openingStock !== 0 && <li>{tl("Opening stock is not taken over. Its value in Tally: {amount}.", { amount: rupees(p.openingStock) })}</li>}
              {p.cancelledVouchers + p.vouchersOutsideBooks > 0 && <li>{tl("Left out: {cancelled} cancelled vouchers and {other} that are not in the accounts (orders, memos, optional).", { cancelled: p.cancelledVouchers, other: p.vouchersOutsideBooks })}</li>}
              {p.itemsWithoutGstRate + p.itemsWithoutHsn > 0 && <li>{tl("Items without a GST rate: {rate}; without an HSN code: {hsn}.", { rate: p.itemsWithoutGstRate, hsn: p.itemsWithoutHsn })}</li>}
              {p.partiesWithOtherBills > 0 && <li>{tl("Parties whose open bills do not add up to their opening balance: {count}.", { count: p.partiesWithOtherBills })}</li>}
            </ul>
            {p.notes.length > 0 && (
              <div className="table-wrap" style={{ marginBottom: 12 }}><table>
                <thead><tr><th>{tl("Name")}</th><th>{tl("In Tally")}</th><th>{tl("Note")}</th></tr></thead>
                <tbody>{p.notes.map((n, i) => <tr key={i}><td>{n.name}</td><td className="mono small">{n.value}</td><td>{tl(NOTE_LABEL[n.kind] ?? n.kind)}</td></tr>)}</tbody>
              </table></div>
            )}
            {!p.blocked && (
              <>
                <label style={{ display: "flex", gap: 8, alignItems: "center", marginBottom: 12 }}>
                  <input type="checkbox" checked={agreed} onChange={(e) => setAgreed(e.target.checked)} />
                  <span>{tl("I have compared these balances with Tally and they agree.")}</span>
                </label>
                <Button variant="primary" busy={act.busy} disabled={!agreed} onClick={() => void start()}>{tl("Import into {company}", { company: c.company.name })}</Button>
              </>
            )}
          </>
        )}
      </div>
    </div>
    <TallyImportUndo after={job?.state} onUndone={() => choose(null)} />
    </>
  );
}

function Balances({ rows, total }: { rows: TallyBalance[]; total?: boolean }) {
  const tl = useT();
  const sum = (side: 1 | -1) => rows.reduce((n, r) => n + Math.round(Math.max(0, side * r.balance) * 100), 0) / 100;
  return (
    <div className="table-wrap"><table>
      <thead><tr><th>{tl("Name")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th></tr></thead>
      <tbody>{rows.map((r) => <tr key={r.name}><td>{r.name}</td><td className="num">{moneyOrBlank(Math.max(0, r.balance))}</td><td className="num">{moneyOrBlank(Math.max(0, -r.balance))}</td></tr>)}</tbody>
      {total && <tfoot><tr><th>{tl("Total")}</th><th className="num">{moneyOrBlank(sum(1))}</th><th className="num">{moneyOrBlank(sum(-1))}</th></tr></tfoot>}
    </table></div>
  );
}
