"use client";
import { useMemo, useRef, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { GlClearing, GlClearingSuggestion, GlOpenItemsReport } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

const OWN_RECON = ["Payable", "Receivable", "Bank"];

/** Open-item reconciliation of balance-sheet ledgers: clear entries that net to zero; what stays open explains the balance. */
export default function AccountClearingPage() {
  const tl = useT();
  const c = useCompany();
  const ledgers = c.accounts.filter((a) => !a.isGroup && ["Asset", "Liability", "Equity"].includes(a.type) && !OWN_RECON.includes(a.subtype));
  const [accountId, setAccountId] = useState("");
  const [asOf, setAsOf] = useState(todayIso());
  const [clearingDate, setClearingDate] = useState(todayIso());
  const [notes, setNotes] = useState("");
  const [picked, setPicked] = useState<Set<string>>(new Set());
  const [undo, setUndo] = useState<{ id: string; reason: string } | null>(null);
  const query = qs({ accountId, asOf });
  const report = useApi<GlOpenItemsReport>(accountId ? `${c.base}/gl-clearings/open-items${query}` : null);
  const suggestions = useApi<GlClearingSuggestion[]>(accountId ? `${c.base}/gl-clearings/suggestions${query}` : null);
  const history = useApi<GlClearing[]>(accountId ? `${c.base}/gl-clearings${qs({ accountId })}` : null);
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const canClear = c.has("journal.post");

  const items = useMemo(() => report.data?.items ?? [], [report.data]);
  const sel = items.filter((i) => picked.has(i.journalLineId));
  const net = Math.round(sel.reduce((s, i) => s + i.debit - i.credit, 0) * 100) / 100;
  const toggle = (id: string) => setPicked((p) => { const n = new Set(p); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const refresh = async () => { setPicked(new Set()); await Promise.all([report.reload(), suggestions.reload(), history.reload()]); };

  const clear = (ids: string[]) => void act.run(async () => {
    const latest = items.filter((i) => ids.includes(i.journalLineId)).map((i) => i.date).sort().at(-1) ?? clearingDate;
    const on = clearingDate < latest ? latest : clearingDate;
    const r = await api<GlClearing>(`${c.base}/gl-clearings`, { method: "POST", body: { accountId, clearingDate: on, journalLineIds: ids, notes: notes || null },
      headers: { "Idempotency-Key": key.current } });
    key.current = newIdempotencyKey();
    setNotes("");
    await refresh();
    return r;
  }, tl("Items cleared."));
  const reverse = () => undo && void act.run(async () => {
    await api(`${c.base}/gl-clearings/${undo.id}/reverse`, { method: "POST", body: { reason: undo.reason } });
    setUndo(null);
    await refresh();
  }, tl("Clearing undone; its items are open again."));

  return (
    <>
      <PageHeader title="Account reconciliation" subtitle="Open items of suspense, clearing, advance and deposit ledgers" />
      <p className="muted small">
        {tl("Tick entries on the account that settle each other (they must net to zero) and clear them. The entries left open always add up to the account balance, so they explain it. Nothing is posted: to settle a difference, post a journal first and clear it with the items it corrects. Supplier, customer and bank ledgers have their own reconciliations.")}
      </p>
      <div className="toolbar">
        <Field label="Account"><select aria-label={tl("Account")} value={accountId} onChange={(e) => { setAccountId(e.target.value); setPicked(new Set()); }}>
          <option value="">{tl("Choose…")}</option>{ledgers.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select></Field>
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => { setAsOf(e.target.value); setClearingDate(e.target.value); }} /></Field>
        {accountId && <ExportButtons path={`${c.base}/gl-clearings/open-items${query}&format=csv`} name="open-items.csv" />}
      </div>
      <Alert>{report.error ?? suggestions.error}</Alert>
      <Alert>{act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>
      {!accountId ? <p className="muted">{tl("Choose an account.")}</p> : report.loading && !report.data ? <Loading /> : report.data && (
        <>
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">{tl("Balance (Dr − Cr)")}</div><div className="stat-value" data-testid="balance">{money(report.data.balance)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Open items")}</div><div className="stat-value" data-testid="open-count">{items.length}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Open debit / credit")}</div><div className="stat-value">{money(report.data.openDebit)} / {money(report.data.openCredit)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Clearings")}</div><div className="stat-value">{report.data.clearedCount}</div></div>
          </div>
          <div className="card"><div className="table-wrap"><table>
            <thead><tr>{report.data.ageing.map((b) => <th key={b.label} className="num">{b.label}</th>)}</tr></thead>
            <tbody><tr>{report.data.ageing.map((b) => <td key={b.label} className="num">{b.count ? `${money(b.amount)} (${b.count})` : "—"}</td>)}</tr></tbody>
          </table></div></div>

          {canClear && (suggestions.data ?? []).length > 0 && (
            <div className="card"><div className="card-body">
              <h3>{tl("Suggested clearings")}</h3>
              <table data-testid="suggestions"><tbody>{(suggestions.data ?? []).map((s) => (
                <tr key={s.journalLineIds.join()}>
                  <td>{s.basis === "Reference" ? tl("Same reference “{label}”", { label: s.label }) : tl("Same amount {label}", { label: s.label })}</td><td className="num">{money(s.amount)}</td>
                  <td className="num">{s.journalLineIds.length}{" "}{tl("items")}</td>
                  <td className="actions"><Button variant="secondary" busy={act.busy} onClick={() => clear(s.journalLineIds)}>{tl("Clear")}</Button></td>
                </tr>))}</tbody></table>
            </div></div>
          )}

          <div className="card"><div className="table-wrap"><table data-testid="open-items">
            <thead><tr>{canClear && <th></th>}<th>{tl("Date")}</th><th>{tl("Journal")}</th><th>{tl("Narration")}</th><th>{tl("Reference")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th><th className="num">{tl("Age")}</th></tr></thead>
            <tbody>{items.length === 0 ? <tr><td colSpan={8} className="muted">{tl("No open items: every entry on this account is cleared.")}</td></tr> : items.map((i) => (
              <tr key={i.journalLineId}>
                {canClear && <td><input type="checkbox" aria-label={tl("Select {journalNumber} {value}", { journalNumber: i.journalNumber ?? i.date, value: i.debit || i.credit })} checked={picked.has(i.journalLineId)} onChange={() => toggle(i.journalLineId)} /></td>}
                <td>{date(i.date)}</td><td className="mono">{i.journalNumber ?? "—"}</td><td>{i.narration}{i.description ? <div className="muted small">{i.description}</div> : null}</td>
                <td>{i.reference ?? ""}</td><td className="num">{i.debit ? money(i.debit) : ""}</td><td className="num">{i.credit ? money(i.credit) : ""}</td>
                <td className="num">{i.ageDays}</td>
              </tr>))}</tbody>
          </table></div>
          {report.data.truncated && <p className="muted small">{tl("Only the oldest 5,000 open items are listed.")}</p>}
          </div>
          {canClear && (
            <div className="card"><div className="card-body">
              <div className="form-grid">
                <Field label="Selected net"><div data-testid="selected-net" className={net === 0 ? "" : "text-bad"}>{money(net)} ({sel.length}{" "}{tl("items)")}</div></Field>
                <Field label="Clearing date" hint="Defaults to the as-of date; not before the latest item"><input type="date" value={clearingDate} onChange={(e) => setClearingDate(e.target.value)} /></Field>
                <Field label="Notes"><input aria-label={tl("Notes")} value={notes} maxLength={1000} onChange={(e) => setNotes(e.target.value)} /></Field>
              </div>
              <Button variant="primary" busy={act.busy} disabled={sel.length < 2 || net !== 0} onClick={() => clear(sel.map((i) => i.journalLineId))}>{tl("Clear selected")}</Button>
            </div></div>
          )}

          <div className="card"><div className="table-wrap"><table data-testid="clearings">
            <thead><tr><th>{tl("Number")}</th><th>{tl("Date")}</th><th className="num">{tl("Amount")}</th><th>{tl("Items")}</th><th>{tl("Notes")}</th><th>{tl("Status")}</th><th></th></tr></thead>
            <tbody>{(history.data ?? []).length === 0 ? <tr><td colSpan={7} className="muted">{tl("No clearings yet.")}</td></tr> : (history.data ?? []).map((h) => (
              <tr key={h.id}>
                <td className="mono">{h.number}</td><td>{date(h.clearingDate)}</td><td className="num">{money(h.amount)}</td>
                <td className="small">{h.lines.map((l) => l.journalNumber ?? date(l.date)).join(", ")}</td>
                <td>{h.notes ?? ""}{h.reversalReason && <div className="muted small">{tl("Undone:")}{" "}{h.reversalReason}</div>}</td>
                <td><StatusBadge status={h.status} /></td>
                <td className="actions">{canClear && h.status === "Active" && (undo?.id === h.id ? (
                  <>
                    <input aria-label={tl("Reason for undoing")} value={undo.reason} maxLength={500} onChange={(e) => setUndo({ id: h.id, reason: e.target.value })} />
                    <Button variant="danger" busy={act.busy} disabled={!undo.reason.trim()} onClick={reverse}>{tl("Undo")}</Button>
                  </>
                ) : <Button variant="ghost" onClick={() => setUndo({ id: h.id, reason: "" })}>{tl("Undo…")}</Button>)}</td>
              </tr>))}</tbody>
          </table></div></div>
        </>
      )}
    </>
  );
}
