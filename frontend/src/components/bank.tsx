"use client";
import Link from "@/components/Link";
import { useMemo, useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, dateTime, money, rupees, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type {
  BankReconciliationStatement, BookLineView, MatchSuggestion, ReconItem, ReconciliationWorkspace, StatementLineView, StatementMapping, StatementPreview, StatementSummary,
} from "@/lib/types";
import { Alert, Button, Empty, Field, Loading } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

const amountCell = (v: number) => <td className={`num ${v < 0 ? "neg" : ""}`}>{money(v)}</td>;

/** Reads a statement CSV: choose the columns from the file's own rows, preview, then import. */
export function StatementImport({ accountId, onImported }: { accountId: string; onImported: () => void }) {
  const tl = useT();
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
  const cols = Array.from({ length: width }, (_, i) => ({ i, label: m.hasHeader && header[i] ? `${i + 1}: ${header[i]}` : tl("Column {n}", { n: i + 1 }) }));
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
    setNotice(tl("Imported {lines} lines, {fromDate} to {toDate}.", { lines: s.lines, fromDate: date(s.fromDate), toDate: date(s.toDate) })); setCsv(""); setSample(null); setPreview(null); onImported();
  });
  const col = (label: string, value: number | null, set: (v: number | null) => void, optional = true) => (
    <Field label={label}>
      <select aria-label={label} value={value ?? ""} onChange={(e) => { set(e.target.value === "" ? null : Number(e.target.value)); setPreview(null); }}>
        {optional && <option value="">{tl("(none)")}</option>}
        {cols.map((x) => <option key={x.i} value={x.i}>{x.label}</option>)}
      </select>
    </Field>
  );

  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Import a statement")}</h2><span className="muted small">{tl("CSV downloaded from the bank; statements are added in date order")}</span></div>
      <div className="card-body stack">
        <Alert kind="success">{notice}</Alert>
        <Alert>{act.error}</Alert>
        <Field label="Statement file (CSV)"><input type="file" accept=".csv,text/csv" onChange={(e) => e.target.files?.[0] && load(e.target.files[0])} /></Field>
        {sample && (
          <>
            <div className="table-wrap"><table className="small">
              <tbody>{sample.sample.slice(0, 8).map((r, i) => <tr key={i}><td className="muted">{i + 1}</td>{r.map((x, j) => <td key={j}>{x}</td>)}</tr>)}</tbody>
            </table></div>
            <p className="small muted">{tl("{count} rows in the file.", { count: sample.totalRows })}{sample.previousTo && tl(" The previous statement ends on {previousTo} with {previousClosing}.", { previousTo: date(sample.previousTo), previousClosing: rupees(sample.previousClosing!) })}</p>
            <div className="form-grid">
              <Field label="Rows to skip before the header"><input type="number" min={0} max={50} value={m.skipRows} onChange={(e) => { setM({ ...m, skipRows: Number(e.target.value) || 0 }); setPreview(null); }} /></Field>
              <label className="check"><input type="checkbox" checked={m.hasHeader} onChange={(e) => { setM({ ...m, hasHeader: e.target.checked }); setPreview(null); }} />{" "}{tl("First row is a header")}</label>
              {col(tl("Date column"), m.dateColumn, (v) => setM({ ...m, dateColumn: v ?? 0 }), false)}
              <Field label="Date format">
                <select value={m.dateFormat} onChange={(e) => { setM({ ...m, dateFormat: e.target.value }); setPreview(null); }}>
                  {sample.dateFormats.map((f) => <option key={f}>{f}</option>)}
                </select>
              </Field>
              {col(tl("Description column"), m.descriptionColumn, (v) => setM({ ...m, descriptionColumn: v ?? 0 }), false)}
              {col(tl("Reference column"), m.referenceColumn, (v) => setM({ ...m, referenceColumn: v }))}
              <label className="check"><input type="checkbox" checked={split} onChange={(e) => { setSplit(e.target.checked); setPreview(null); }} />{" "}{tl("Separate withdrawal and deposit columns")}</label>
              {split ? <>
                {col(tl("Withdrawal column"), m.withdrawalColumn, (v) => setM({ ...m, withdrawalColumn: v }))}
                {col(tl("Deposit column"), m.depositColumn, (v) => setM({ ...m, depositColumn: v }))}
              </> : col(tl("Amount column (negative = withdrawal)"), m.amountColumn, (v) => setM({ ...m, amountColumn: v }))}
              {col(tl("Balance column"), m.balanceColumn, (v) => setM({ ...m, balanceColumn: v }))}
              {m.balanceColumn === null && <>
                <Field label="Opening balance"><input inputMode="decimal" value={opening} onChange={(e) => { setOpening(e.target.value); setPreview(null); }} /></Field>
                <Field label="Closing balance"><input inputMode="decimal" value={closing} onChange={(e) => { setClosing(e.target.value); setPreview(null); }} /></Field>
              </>}
            </div>
            <div className="row gap-sm">
              <Button busy={act.busy} onClick={doPreview}>{tl("Preview")}</Button>
              <Button variant="primary" busy={act.busy} disabled={!preview || preview.errors.length > 0 || preview.lineCount === 0} onClick={doImport}>{tl("Import statement")}</Button>
            </div>
          </>
        )}
        {preview && (
          <>
            {preview.errors.length > 0 && <Alert>{preview.errors.slice(0, 12).map((e) => <div key={e}>{e}</div>)}</Alert>}
            <p className="small">
              {tl("{count} transactions", { count: preview.lineCount })}{preview.from && `, ${tl("{from} to {to}", { from: date(preview.from), to: date(preview.to!) })}`}{" "}{tl("· deposits {deposits} · withdrawals {withdrawals}", { deposits: rupees(preview.deposits), withdrawals: rupees(preview.withdrawals) })}
              {preview.openingBalance !== null && tl(" · opening {openingBalance} · closing {closingBalance}", { openingBalance: rupees(preview.openingBalance), closingBalance: rupees(preview.closingBalance!) })}
              {preview.skippedRows > 0 && tl(" · {skippedRows} rows without a date or amount skipped", { skippedRows: preview.skippedRows })}{preview.reversed && tl(" · newest-first file put in date order")}
            </p>
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Date")}</th><th>{tl("Description")}</th><th>{tl("Reference")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Balance")}</th></tr></thead>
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
  const tl = useT();
  const c = useCompany();
  const { data, error } = useApi<StatementSummary[]>(`${c.base}/bank/accounts/${accountId}/statements${qs({ t: tick })}`);
  const act = useAction();
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Imported statements")}</h2></div>
      <Alert>{error ?? act.error}</Alert>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="No statements imported yet." /> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("Period")}</th><th className="num">{tl("Opening")}</th><th className="num">{tl("Closing")}</th><th className="num">{tl("Lines")}</th><th className="num">{tl("Matched")}</th><th>{tl("File")}</th><th>{tl("Imported")}</th><th /></tr></thead>
          <tbody>{data.map((s) => (
            <tr key={s.id}>
              <td>{tl("{from} to {to}", { from: date(s.fromDate), to: date(s.toDate) })}</td><td className="num">{money(s.openingBalance)}</td><td className="num">{money(s.closingBalance)}</td>
              <td className="num">{s.lines}</td><td className="num">{s.matchedLines}</td><td className="small">{s.fileName}</td>
              <td className="small">{dateTime(s.createdAt)}<div className="muted">{s.createdByName}</div></td>
              <td>{s.canDelete && c.has("bank.reconcile") && <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
                await api(`${c.base}/bank/statements/${s.id}`, { method: "DELETE" }); onChanged();
              })}>{tl("Remove")}</Button>}</td>
            </tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}

/** Two lists side by side: tick lines on both sides with equal totals and match them, or accept suggestions. */
export function MatchWorkspace({ accountId, from, to, tick, onChanged }: { accountId: string; from: string; to: string; tick: number; onChanged: () => void }) {
  const tl = useT();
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
        <div className="row wrap gap-sm">
          <Button busy={act.busy} onClick={() => void act.run(async () => {
            setSuggestions(await api<MatchSuggestion[]>(`${c.base}/bank/accounts/${accountId}/suggestions${qs({ from, to })}`)); setNotice(null);
          })}>{tl("Suggest matches")}</Button>
          <Button variant="primary" busy={act.busy} disabled={!balanced} onClick={() => void act.run(async () => {
            await api(`${c.base}/bank/matches`, { method: "POST", body: { bankAccountId: accountId, statementLineIds: [...sel.s], journalLineIds: [...sel.b] } });
            done(tl("Lines matched."));
          })}>{tl("Match selected")}</Button>
          <span className="small muted">{tl("Selected: statement {statement} · ledger {ledger}", { statement: rupees(sTotal), ledger: rupees(bTotal) })}{count > 0 && !balanced && tl(" · totals must be equal")}</span>
        </div>
      )}
      {suggestions && (
        <div className="card">
          <div className="card-head"><h2>{tl("Suggested matches (")}{suggestions.length})</h2>
            {suggestions.length > 0 && <Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => {
              const r = await api<{ matched: number }>(`${c.base}/bank/matches/accept`, { method: "POST", body: { bankAccountId: accountId, pairs: suggestions.map((s) => ({ statementLineId: s.statementLineId, journalLineId: s.journalLineId })) } });
              done(tl("{matched} suggested matches accepted.", { matched: r.matched }));
            })}>{tl("Accept all")}</Button>}</div>
          {suggestions.length === 0 ? <Empty title="No lines of the same amount within a week of each other." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Statement")}</th><th>{tl("Ledger")}</th><th className="num">{tl("Amount")}</th><th>{tl("Why")}</th></tr></thead>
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
          <div className="card-head"><h2>{tl("Bank statement · unmatched (")}{d.statementLines.length})</h2></div>
          {d.statementLines.length === 0 ? <Empty title="Every statement line in these dates is matched." /> : (
            <div className="table-wrap"><table>
              <thead><tr>{canMatch && <th />}<th>{tl("Date")}</th><th>{tl("Description")}</th><th className="num">{tl("Amount")}</th></tr></thead>
              <tbody>{d.statementLines.map((l) => (
                <tr key={l.id}>
                  {canMatch && <td><input type="checkbox" aria-label={tl("Statement {description} {amount}", { description: l.description, amount: l.amount })} checked={sel.s.has(l.id)} onChange={() => toggle("s", l.id)} /></td>}
                  <td>{date(l.date)}</td><td>{stmtLabel(l)}</td>{amountCell(l.amount)}
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
        <div className="card">
          <div className="card-head"><h2>{tl("Ledger · unmatched (")}{d.bookLines.length})</h2></div>
          {d.bookLines.length === 0 ? <Empty title="Every ledger line in these dates is matched." /> : (
            <div className="table-wrap"><table>
              <thead><tr>{canMatch && <th />}<th>{tl("Date")}</th><th>{tl("Entry")}</th><th className="num">{tl("Amount")}</th></tr></thead>
              <tbody>{d.bookLines.map((l) => (
                <tr key={l.journalLineId}>
                  {canMatch && <td><input type="checkbox" aria-label={tl("Ledger {number} {amount}", { number: l.number, amount: l.amount })} checked={sel.b.has(l.journalLineId)} onChange={() => toggle("b", l.journalLineId)} /></td>}
                  <td>{date(l.date)}</td><td>{bookLabel(l)} <span className="muted small">{l.branchCode}</span></td>{amountCell(l.amount)}
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
      </div>
      <div className="card">
        <div className="card-head"><h2>{tl("Matched (")}{d.matches.length})</h2></div>
        {d.matches.length === 0 ? <Empty title="Nothing matched in these dates yet." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Statement")}</th><th>{tl("Ledger")}</th><th className="num">{tl("Amount")}</th><th>{tl("Matched")}</th><th /></tr></thead>
            <tbody>{d.matches.map((m) => (
              <tr key={m.id}>
                <td>{m.statementLines.map((l) => <div key={l.id}>{date(l.date)} · {stmtLabel(l)}</div>)}</td>
                <td>{m.bookLines.map((l) => <div key={l.journalLineId}>{date(l.date)} · {bookLabel(l)}</div>)}</td>
                {amountCell(m.amount)}
                <td className="small">{dateTime(m.createdAt)}<div className="muted">{m.createdByName}{m.suggested && tl(" · suggested")}</div></td>
                <td>{canMatch && <Button variant="ghost" busy={act.busy} onClick={() => void act.run(async () => {
                  await api(`${c.base}/bank/matches/${m.id}`, { method: "DELETE" }); done(tl("Match removed."));
                })}>{tl("Unmatch")}</Button>}</td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </div>
  );
}

export function ReconciliationReport({ accountId, tick }: { accountId: string; tick: number }) {
  const tl = useT();
  const c = useCompany();
  const [asOf, setAsOf] = useState(todayIso());
  const { data, error, loading } = useApi<BankReconciliationStatement>(`${c.base}/bank/accounts/${accountId}/reconciliation${qs({ asOf, t: tick })}`, { written: true });
  const section = (title: string, items: ReconItem[], sign: "add" | "less") => (
    <>
      <tr className="group-row"><td colSpan={3}><strong>{sign === "add" ? tl("Add") : tl("Less")}: {title}</strong></td></tr>
      {items.length === 0 ? <tr><td colSpan={3} className="muted">{tl("None")}</td></tr> : items.map((i, k) => (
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
          <ExportButtons path={`${c.base}/bank/accounts/${accountId}/reconciliation${qs({ asOf })}`} name="bank-reconciliation" />
          <Button onClick={() => window.print()}>{tl("Print")}</Button>
        </div>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <>
          {data.difference === null ? <Alert kind="warning">{tl("No statement covers this date yet; import the bank statement to reconcile.")}</Alert>
            : data.difference === 0 ? <Alert kind="success">{tl("Reconciled: the ledger and the bank statement agree once the items below are taken into account.")}</Alert>
            : <Alert>{tl("Unexplained difference of {amount}. Match the remaining lines or record the missing entries.", { amount: rupees(data.difference) })}</Alert>}
          {data.statementsTo && data.asOf > data.statementsTo && <Alert kind="info">{tl("Statements are imported up to {date}.", { date: date(data.statementsTo) })}</Alert>}
          <div className="card"><div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("{account} · as of {date}", { account: `${data.code} · ${data.name}`, date: date(data.asOf) })}</th><th className="num">{tl("Amount")}</th></tr></thead>
            <tbody>
              <tr><td /><td><strong>{tl("Balance per books")}</strong></td><td className="num"><strong>{money(data.bookBalance)}</strong></td></tr>
              {section(tl("payments not yet presented to the bank"), data.paymentsNotPresented, "add")}
              {section(tl("deposits not yet credited by the bank"), data.depositsNotCredited, "less")}
              {section(tl("bank credits not yet in the books"), data.bankCreditsNotInBooks, "add")}
              {section(tl("bank debits not yet in the books"), data.bankDebitsNotInBooks, "less")}
              {data.openingDifference !== 0 && <tr><td /><td>{tl("Less: difference at the first statement not yet cleared")}</td><td className="num">{money(data.openingDifference)}</td></tr>}
            </tbody>
            <tfoot>
              <tr><td /><td>{tl("Calculated balance per bank")}</td><td className="num">{money(data.calculatedBankBalance)}</td></tr>
              <tr><td /><td>{tl("Balance per bank statement")}</td><td className="num">{data.statementBalance === null ? "—" : money(data.statementBalance)}</td></tr>
              <tr><td /><td>{tl("Difference")}</td><td className={`num ${data.difference ? "neg" : ""}`}>{data.difference === null ? "—" : money(data.difference)}</td></tr>
            </tfoot>
          </table></div></div>
          <p className="small muted">{data.basis}</p>
        </>
      )}
    </div>
  );
}
