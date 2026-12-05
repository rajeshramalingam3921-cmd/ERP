"use client";
import Link from "next/link";
import { useMemo, useState } from "react";
import { api, download, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, rupees, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type {
  BankReconciliationStatement, BookLineView, MatchSuggestion, ReconItem, ReconciliationWorkspace, StatementLineView, StatementMapping, StatementPreview, StatementSummary,
} from "@/lib/types";
import { Alert, Button, Empty, Field, Loading } from "@/components/ui";

const amountCell = (v: number) => <td className={`num ${v < 0 ? "neg" : ""}`}>{money(v)}</td>;

/** Reads a statement CSV: choose the columns from the file's own rows, preview, then import. */
export function StatementImport({ accountId, onImported }: { accountId: string; onImported: () => void }) {
  const c = useCompany();
  const [fileName, setFileName] = useState("");
  const [csv, setCsv] = useState("");
  const [sample, setSample] = useState<StatementPreview | null>(null);
  const [preview, setPreview] = useState<StatementPreview | null>(null);
  const [split, setSplit] = useState(true);
  const [m, setM] = useState<StatementMapping>({ dateColumn: 0, descriptionColumn: 1, referenceColumn: null, withdrawalColumn: null, depositColumn: null,
    amountColumn: null, balanceColumn: null, dateFormat: "dd/MM/yyyy", hasHeader: true, skipRows: 0 });
  const [opening, setOpening] = useState("");
  const [closing, setClosing] = useState("");
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();

  const header = sample ? sample.sample[m.skipRows] ?? [] : [];
  const width = sample ? Math.max(0, ...sample.sample.map((r) => r.length)) : 0;
  const cols = Array.from({ length: width }, (_, i) => ({ i, label: m.hasHeader && header[i] ? `${i + 1}: ${header[i]}` : `Column ${i + 1}` }));
  const mapping = (): StatementMapping => split ? { ...m, amountColumn: null } : { ...m, withdrawalColumn: null, depositColumn: null };
  const num = (s: string) => (s.trim() === "" ? null : Number(s.replace(/,/g, "")));
  const body = () => ({ bankAccountId: accountId, fileName, csv, mapping: mapping(), openingBalance: num(opening), closingBalance: num(closing) });

  const load = (f: File) => void act.run(async () => {
    const text = await f.text();
    setFileName(f.name); setCsv(text); setPreview(null); setNotice(null);
    setSample(await api<StatementPreview>(`${c.base}/bank/statements/preview`, { method: "POST", body: { bankAccountId: accountId, csv: text } }));
  });
  const doPreview = () => void act.run(async () => setPreview(await api<StatementPreview>(`${c.base}/bank/statements/preview`, { method: "POST", body: body() })));
  const doImport = () => void act.run(async () => {
    const s = await api<StatementSummary>(`${c.base}/bank/statements`, { method: "POST", body: body() });
    setNotice(`Imported ${s.lines} lines, ${date(s.fromDate)} to ${date(s.toDate)}.`); setCsv(""); setSample(null); setPreview(null); onImported();
  });
  const col = (label: string, value: number | null, set: (v: number | null) => void, optional = true) => (
    <Field label={label}>
      <select aria-label={label} value={value ?? ""} onChange={(e) => { set(e.target.value === "" ? null : Number(e.target.value)); setPreview(null); }}>
        {optional && <option value="">(none)</option>}
        {cols.map((x) => <option key={x.i} value={x.i}>{x.label}</option>)}
      </select>
    </Field>
  );

  return (
    <div className="card">
      <div className="card-head"><h2>Import a statement</h2><span className="muted small">CSV downloaded from the bank; statements are added in date order</span></div>
      <div className="card-body stack">
        <Alert kind="success">{notice}</Alert>
        <Alert>{act.error}</Alert>
        <Field label="Statement file (CSV)"><input type="file" accept=".csv,text/csv" onChange={(e) => e.target.files?.[0] && load(e.target.files[0])} /></Field>
        {sample && (
          <>
            <div className="table-wrap"><table className="small">
              <tbody>{sample.sample.slice(0, 8).map((r, i) => <tr key={i}><td className="muted">{i + 1}</td>{r.map((x, j) => <td key={j}>{x}</td>)}</tr>)}</tbody>
            </table></div>
            <p className="small muted">{sample.totalRows} rows in the file.{sample.previousTo && ` The previous statement ends on ${date(sample.previousTo)} with ${rupees(sample.previousClosing!)}.`}</p>
            <div className="form-grid">
              <Field label="Rows to skip before the header"><input type="number" min={0} max={50} value={m.skipRows} onChange={(e) => { setM({ ...m, skipRows: Number(e.target.value) || 0 }); setPreview(null); }} /></Field>
              <label className="check"><input type="checkbox" checked={m.hasHeader} onChange={(e) => { setM({ ...m, hasHeader: e.target.checked }); setPreview(null); }} /> First row is a header</label>
              {col("Date column", m.dateColumn, (v) => setM({ ...m, dateColumn: v ?? 0 }), false)}
              <Field label="Date format">
                <select value={m.dateFormat} onChange={(e) => { setM({ ...m, dateFormat: e.target.value }); setPreview(null); }}>
                  {sample.dateFormats.map((f) => <option key={f}>{f}</option>)}
                </select>
              </Field>
              {col("Description column", m.descriptionColumn, (v) => setM({ ...m, descriptionColumn: v ?? 0 }), false)}
              {col("Reference column", m.referenceColumn, (v) => setM({ ...m, referenceColumn: v }))}
              <label className="check"><input type="checkbox" checked={split} onChange={(e) => { setSplit(e.target.checked); setPreview(null); }} /> Separate withdrawal and deposit columns</label>
              {split ? <>
                {col("Withdrawal column", m.withdrawalColumn, (v) => setM({ ...m, withdrawalColumn: v }))}
                {col("Deposit column", m.depositColumn, (v) => setM({ ...m, depositColumn: v }))}
              </> : col("Amount column (negative = withdrawal)", m.amountColumn, (v) => setM({ ...m, amountColumn: v }))}
              {col("Balance column", m.balanceColumn, (v) => setM({ ...m, balanceColumn: v }))}
              {m.balanceColumn === null && <>
                <Field label="Opening balance"><input inputMode="decimal" value={opening} onChange={(e) => { setOpening(e.target.value); setPreview(null); }} /></Field>
                <Field label="Closing balance"><input inputMode="decimal" value={closing} onChange={(e) => { setClosing(e.target.value); setPreview(null); }} /></Field>
              </>}
            </div>
            <div className="row gap-sm">
              <Button busy={act.busy} onClick={doPreview}>Preview</Button>
              <Button variant="primary" busy={act.busy} disabled={!preview || preview.errors.length > 0 || preview.lineCount === 0} onClick={doImport}>Import statement</Button>
            </div>
          </>
        )}
        {preview && (
          <>
            {preview.errors.length > 0 && <Alert>{preview.errors.slice(0, 12).map((e) => <div key={e}>{e}</div>)}</Alert>}
            <p className="small">
              {preview.lineCount} transactions{preview.from && `, ${date(preview.from)} to ${date(preview.to!)}`} · deposits {rupees(preview.deposits)} · withdrawals {rupees(preview.withdrawals)}
              {preview.openingBalance !== null && ` · opening ${rupees(preview.openingBalance)} · closing ${rupees(preview.closingBalance!)}`}
              {preview.skippedRows > 0 && ` · ${preview.skippedRows} rows without a date or amount skipped`}{preview.reversed && " · newest-first file put in date order"}
            </p>
            <div className="table-wrap"><table>
              <thead><tr><th>Date</th><th>Description</th><th>Reference</th><th className="num">Amount</th><th className="num">Balance</th></tr></thead>
              <tbody>{preview.lines.slice(0, 50).map((l) => (
                <tr key={l.row}><td>{date(l.date)}</td><td>{l.description}</td><td>{l.reference}</td>{amountCell(l.amount)}<td className="num">{l.balance === null ? "" : money(l.balance)}</td></tr>
              ))}</tbody>
            </table></div>
          </>
        )}
      </div>
    </div>
  );
}

export function StatementList({ accountId, tick, onChanged }: { accountId: string; tick: number; onChanged: () => void }) {
  const c = useCompany();
  const { data, error } = useApi<StatementSummary[]>(`${c.base}/bank/accounts/${accountId}/statements${qs({ t: tick })}`);
  const act = useAction();
  return (
    <div className="card">
      <div className="card-head"><h2>Imported statements</h2></div>
      <Alert>{error ?? act.error}</Alert>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="No statements imported yet." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>Period</th><th className="num">Opening</th><th className="num">Closing</th><th className="num">Lines</th><th className="num">Matched</th><th>File</th><th>Imported</th><th /></tr></thead>
          <tbody>{data.map((s) => (
            <tr key={s.id}>
              <td>{date(s.fromDate)} to {date(s.toDate)}</td><td className="num">{money(s.openingBalance)}</td><td className="num">{money(s.closingBalance)}</td>
              <td className="num">{s.lines}</td><td className="num">{s.matchedLines}</td><td className="small">{s.fileName}</td>
              <td className="small">{dateTime(s.createdAt)}<div className="muted">{s.createdByName}</div></td>
              <td>{s.canDelete && c.has("bank.reconcile") && <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
                await api(`${c.base}/bank/statements/${s.id}`, { method: "DELETE" }); onChanged();
              })}>Remove</Button>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}

/** Two lists side by side: tick lines on both sides with equal totals and match them, or accept suggestions. */
export function MatchWorkspace({ accountId, from, to, tick, onChanged }: { accountId: string; from: string; to: string; tick: number; onChanged: () => void }) {
  const c = useCompany();
  const range = qs({ from, to, t: tick });
  const ws = useApi<ReconciliationWorkspace>(`${c.base}/bank/accounts/${accountId}/workspace${range}`);
  const [sel, setSel] = useState<{ s: Set<string>; b: Set<string> }>({ s: new Set(), b: new Set() });
  const [suggestions, setSuggestions] = useState<MatchSuggestion[] | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const canMatch = c.has("bank.reconcile");
  const d = ws.data;
  const sTotal = useMemo(() => (d?.statementLines ?? []).filter((l) => sel.s.has(l.id)).reduce((t, l) => t + l.amount, 0), [d, sel]);
  const bTotal = useMemo(() => (d?.bookLines ?? []).filter((l) => sel.b.has(l.journalLineId)).reduce((t, l) => t + l.amount, 0), [d, sel]);
  const count = sel.s.size + sel.b.size;
  const balanced = Math.round(sTotal * 100) === Math.round(bTotal * 100) && count >= 2 && ((sel.s.size > 0 && sel.b.size > 0) || Math.round(sTotal * 100) === 0);
  const toggle = (side: "s" | "b", id: string) => {
    const next = new Set(sel[side]); if (next.has(id)) next.delete(id); else next.add(id);
    setSel({ ...sel, [side]: next });
  };
  const done = (msg: string) => { setNotice(msg); setSel({ s: new Set(), b: new Set() }); setSuggestions(null); onChanged(); };
  const sLine = (id: string) => d?.statementLines.find((l) => l.id === id);
  const bLine = (id: string) => d?.bookLines.find((l) => l.journalLineId === id);
  const bookLabel = (l: BookLineView) => <><Link href={`${c.path}/journals/${l.journalId}`}>{l.number}</Link> {l.narration}{l.description && <span className="muted"> · {l.description}</span>}</>;
  const stmtLabel = (l: StatementLineView) => <>{l.description}{l.reference && <span className="muted"> · {l.reference}</span>}</>;

  if (!d) return ws.loading ? <Loading /> : <Alert>{ws.error}</Alert>;
  return (
    <div className="stack">
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error ?? ws.error}</Alert>
      {canMatch && (
        <div className="row gap-sm">
          <Button busy={act.busy} onClick={() => void act.run(async () => {
            setSuggestions(await api<MatchSuggestion[]>(`${c.base}/bank/accounts/${accountId}/suggestions${qs({ from, to })}`)); setNotice(null);
          })}>Suggest matches</Button>
          <Button variant="primary" busy={act.busy} disabled={!balanced} onClick={() => void act.run(async () => {
            await api(`${c.base}/bank/matches`, { method: "POST", body: { bankAccountId: accountId, statementLineIds: [...sel.s], journalLineIds: [...sel.b] } });
            done("Lines matched.");
          })}>Match selected</Button>
          <span className="small muted">Selected: statement {rupees(sTotal)} · ledger {rupees(bTotal)}{count > 0 && !balanced && " · totals must be equal"}</span>
        </div>
      )}
      {suggestions && (
        <div className="card">
          <div className="card-head"><h2>Suggested matches ({suggestions.length})</h2>
            {suggestions.length > 0 && <Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => {
              const r = await api<{ matched: number }>(`${c.base}/bank/matches/accept`, { method: "POST", body: { bankAccountId: accountId, pairs: suggestions.map((s) => ({ statementLineId: s.statementLineId, journalLineId: s.journalLineId })) } });
              done(`${r.matched} suggested matches accepted.`);
            })}>Accept all</Button>}</div>
          {suggestions.length === 0 ? <Empty title="No lines of the same amount within a week of each other." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>Statement</th><th>Ledger</th><th className="num">Amount</th><th>Why</th></tr></thead>
              <tbody>{suggestions.map((s) => {
                const a = sLine(s.statementLineId), b = bLine(s.journalLineId);
                return (
                  <tr key={s.statementLineId}>
                    <td>{a && <>{date(a.date)} · {stmtLabel(a)}</>}</td><td>{b && <>{date(b.date)} · {bookLabel(b)}</>}</td>{amountCell(a?.amount ?? 0)}<td className="small">{s.reason}</td>
                  </tr>
                );
              })}</tbody>
            </table></div>
          )}
        </div>
      )}
      <div className="grid grid-2">
        <div className="card">
          <div className="card-head"><h2>Bank statement · unmatched ({d.statementLines.length})</h2></div>
          {d.statementLines.length === 0 ? <Empty title="Every statement line in these dates is matched." /> : (
            <div className="table-wrap"><table>
              <thead><tr>{canMatch && <th />}<th>Date</th><th>Description</th><th className="num">Amount</th></tr></thead>
              <tbody>{d.statementLines.map((l) => (
                <tr key={l.id}>
                  {canMatch && <td><input type="checkbox" aria-label={`Statement ${l.description} ${l.amount}`} checked={sel.s.has(l.id)} onChange={() => toggle("s", l.id)} /></td>}
                  <td>{date(l.date)}</td><td>{stmtLabel(l)}</td>{amountCell(l.amount)}
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
        <div className="card">
          <div className="card-head"><h2>Ledger · unmatched ({d.bookLines.length})</h2></div>
          {d.bookLines.length === 0 ? <Empty title="Every ledger line in these dates is matched." /> : (
            <div className="table-wrap"><table>
              <thead><tr>{canMatch && <th />}<th>Date</th><th>Entry</th><th className="num">Amount</th></tr></thead>
              <tbody>{d.bookLines.map((l) => (
                <tr key={l.journalLineId}>
                  {canMatch && <td><input type="checkbox" aria-label={`Ledger ${l.number} ${l.amount}`} checked={sel.b.has(l.journalLineId)} onChange={() => toggle("b", l.journalLineId)} /></td>}
                  <td>{date(l.date)}</td><td>{bookLabel(l)} <span className="muted small">{l.branchCode}</span></td>{amountCell(l.amount)}
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
      </div>
      <div className="card">
        <div className="card-head"><h2>Matched ({d.matches.length})</h2></div>
        {d.matches.length === 0 ? <Empty title="Nothing matched in these dates yet." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>Statement</th><th>Ledger</th><th className="num">Amount</th><th>Matched</th><th /></tr></thead>
            <tbody>{d.matches.map((m) => (
              <tr key={m.id}>
                <td>{m.statementLines.map((l) => <div key={l.id}>{date(l.date)} · {stmtLabel(l)}</div>)}</td>
                <td>{m.bookLines.map((l) => <div key={l.journalLineId}>{date(l.date)} · {bookLabel(l)}</div>)}</td>
                {amountCell(m.amount)}
                <td className="small">{dateTime(m.createdAt)}<div className="muted">{m.createdByName}{m.suggested && " · suggested"}</div></td>
                <td>{canMatch && <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
                  await api(`${c.base}/bank/matches/${m.id}`, { method: "DELETE" }); done("Match removed.");
                })}>Unmatch</Button>}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </div>
  );
}

export function ReconciliationReport({ accountId, tick }: { accountId: string; tick: number }) {
  const c = useCompany();
  const [asOf, setAsOf] = useState(todayIso());
  const [err, setErr] = useState<string | null>(null);
  const { data, error, loading } = useApi<BankReconciliationStatement>(`${c.base}/bank/accounts/${accountId}/reconciliation${qs({ asOf, t: tick })}`);
  const section = (title: string, items: ReconItem[], sign: "add" | "less") => (
    <>
      <tr className="group-row"><td colSpan={3}><strong>{sign === "add" ? "Add" : "Less"}: {title}</strong></td></tr>
      {items.length === 0 ? <tr><td colSpan={3} className="muted">None</td></tr> : items.map((i, k) => (
        <tr key={k}><td>{date(i.date)}</td>
          <td>{i.journalId ? <Link href={`${c.path}/journals/${i.journalId}`}>{i.description}</Link> : i.description}{i.reference && <span className="muted"> · {i.reference}</span>}</td>
          <td className="num">{money(Math.abs(i.amount))}</td></tr>
      ))}
    </>
  );
  return (
    <div className="stack">
      <div className="filters">
        <Field label="Reconcile as of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <div className="row gap-sm">
          <Button onClick={() => download(`${c.base}/bank/accounts/${accountId}/reconciliation${qs({ asOf })}&format=csv`, "bank-reconciliation.csv").catch((e) => setErr(e.message))}>Export CSV</Button>
          <Button onClick={() => window.print()}>Print / PDF</Button>
        </div>
      </div>
      <Alert>{error ?? err}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          {data.difference === null ? <Alert kind="warning">No statement covers this date yet; import the bank statement to reconcile.</Alert>
            : data.difference === 0 ? <Alert kind="success">Reconciled: the ledger and the bank statement agree once the items below are taken into account.</Alert>
            : <Alert>Unexplained difference of {rupees(data.difference)}. Match the remaining lines or record the missing entries.</Alert>}
          {data.statementsTo && data.asOf > data.statementsTo && <Alert kind="info">Statements are imported up to {date(data.statementsTo)}.</Alert>}
          <div className="card"><div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>{data.code} · {data.name} · as of {date(data.asOf)}</th><th className="num">Amount</th></tr></thead>
            <tbody>
              <tr><td /><td><strong>Balance per books</strong></td><td className="num"><strong>{money(data.bookBalance)}</strong></td></tr>
              {section("payments not yet presented to the bank", data.paymentsNotPresented, "add")}
              {section("deposits not yet credited by the bank", data.depositsNotCredited, "less")}
              {section("bank credits not yet in the books", data.bankCreditsNotInBooks, "add")}
              {section("bank debits not yet in the books", data.bankDebitsNotInBooks, "less")}
              {data.openingDifference !== 0 && <tr><td /><td>Less: difference at the first statement not yet cleared</td><td className="num">{money(data.openingDifference)}</td></tr>}
            </tbody>
            <tfoot>
              <tr><td /><td>Calculated balance per bank</td><td className="num">{money(data.calculatedBankBalance)}</td></tr>
              <tr><td /><td>Balance per bank statement</td><td className="num">{data.statementBalance === null ? "—" : money(data.statementBalance)}</td></tr>
              <tr><td /><td>Difference</td><td className={`num ${data.difference ? "neg" : ""}`}>{data.difference === null ? "—" : money(data.difference)}</td></tr>
            </tfoot>
          </table></div></div>
          <p className="small muted">{data.basis}</p>
        </>
      )}
    </div>
  );
}
