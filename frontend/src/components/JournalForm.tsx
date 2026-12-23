"use client";
import { useEffect, useMemo, useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, parseAmount, sumPaise, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { InternalOrder } from "@/lib/enterpriseP3Types";
import { ACCOUNT_TYPES, type Journal } from "@/lib/types";
import { Alert, Button, Field } from "./ui";
import { useSuppliers } from "./purchasing";
import { useCustomers } from "./sales";
import { useT } from "@/lib/i18n";

type Row = { key: number; accountId: string; debit: string; credit: string; description: string; costCentreId: string; partyId: string; internalOrderId: string };
let rowKey = 0;
const blank = (): Row => ({ key: ++rowKey, accountId: "", debit: "", credit: "", description: "", costCentreId: "", partyId: "", internalOrderId: "" });

export function JournalForm({ existing, onSaved }: { existing?: Journal; onSaved: (j: Journal) => void }) {
  const tl = useT();
  const c = useCompany();
  const defaultBranch = c.branches.find((b) => b.isHeadOffice && b.isActive) ?? c.branches.find((b) => b.isActive);
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranch?.id ?? "");
  const [journalDate, setDate] = useState(existing?.journalDate ?? todayIso());
  const [type, setType] = useState<"Manual" | "Opening">(existing?.type === "Opening" ? "Opening" : "Manual");
  const [narration, setNarration] = useState(existing?.narration ?? "");
  const [reference, setReference] = useState(existing?.reference ?? "");
  const [autoReverseOn, setAutoReverseOn] = useState(existing?.autoReverseOn ?? "");
  const [rows, setRows] = useState<Row[]>(existing
    ? existing.lines.map((l) => ({ key: ++rowKey, accountId: l.accountId, debit: l.debit ? String(l.debit) : "", credit: l.credit ? String(l.credit) : "", description: l.description ?? "", costCentreId: l.costCentreId ?? "", partyId: l.partyId ?? "", internalOrderId: l.internalOrderId ?? "" }))
    : [blank(), blank()]);
  const { busy, error, setError, run } = useAction();
  const { suppliers } = useSuppliers(true);
  const { customers } = useCustomers(true);
  // Released internal orders collect income and expense lines (the server re-checks status and account type).
  const { data: orders } = useApi<InternalOrder[]>(c.has("accounts.view") ? `${c.base}/internal-orders?status=Released` : null);
  const isPnl = (accountId: string) => { const t = c.accounts.find((a) => a.id === accountId)?.type; return t === "Income" || t === "Expense"; };
  const showOrders = (orders?.length ?? 0) > 0 || rows.some((r) => r.internalOrderId);
  const subtypeOf = (accountId: string) => c.accounts.find((a) => a.id === accountId)?.subtype;
  const isPayable = (accountId: string) => subtypeOf(accountId) === "Payable";
  const isReceivable = (accountId: string) => subtypeOf(accountId) === "Receivable";
  // One key per form instance: double clicks and retries cannot create duplicate journals.
  const idemKey = useRef(newIdempotencyKey());

  const ledgerAccounts = useMemo(() => c.accounts.filter((a) => !a.isGroup && (a.isActive || rows.some((r) => r.accountId === a.id))), [c.accounts, rows]);
  const parsed = rows.map((r) => ({ dr: parseAmount(r.debit), cr: parseAmount(r.credit) }));
  const invalidAmount = parsed.some((p) => p.dr === null || p.cr === null);
  const totalDr = sumPaise(parsed.map((p) => p.dr ?? 0));
  const totalCr = sumPaise(parsed.map((p) => p.cr ?? 0));
  const diff = sumPaise([totalDr, -totalCr]);
  const used = rows.filter((r, i) => r.accountId || (parsed[i].dr ?? 0) || (parsed[i].cr ?? 0));

  const update = (key: number, patch: Partial<Row>) => setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...patch } : r)));

  const validate = (): string | null => {
    if (!branchId) return tl("Choose a branch.");
    if (!narration.trim()) return tl("Narration is required.");
    if (autoReverseOn && type !== "Manual") return tl("Only a journal voucher can reverse automatically.");
    if (autoReverseOn && autoReverseOn <= journalDate) return tl("The auto-reversal date must be after the journal date.");
    if (invalidAmount) return tl("Amounts must be positive numbers with at most 2 decimal places.");
    if (used.length < 2) return tl("Enter at least two lines.");
    for (const [i, r] of rows.entries()) {
      const dr = parsed[i].dr ?? 0, cr = parsed[i].cr ?? 0;
      if (!r.accountId && !dr && !cr) continue;
      if (!r.accountId) return tl("Line {n}: choose an account.", { n: i + 1 });
      if ((dr > 0) === (cr > 0)) return tl("Line {n}: enter either a debit or a credit.", { n: i + 1 });
      if (isPayable(r.accountId) && !r.partyId) return tl("Line {n}: choose the supplier for this payables line.", { n: i + 1 });
      if (isReceivable(r.accountId) && !r.partyId) return tl("Line {n}: choose the customer for this receivables line.", { n: i + 1 });
    }
    if (diff !== 0) return tl("Debits and credits differ by {value}.", { value: money(Math.abs(diff)) });
    return null;
  };

  const save = () => {
    const v = validate();
    if (v) { setError(v); return; }
    void run(async () => {
      const body = {
        branchId, journalDate, type, narration, reference: reference || null, autoReverseOn: type === "Manual" && autoReverseOn ? autoReverseOn : null,
        lines: rows.map((r, i) => ({ r, p: parsed[i] })).filter(({ r, p }) => r.accountId || p.dr || p.cr)
          .map(({ r, p }) => ({ accountId: r.accountId, debit: p.dr ?? 0, credit: p.cr ?? 0, description: r.description || null, costCentreId: r.costCentreId || null,
            internalOrderId: r.internalOrderId && isPnl(r.accountId) ? r.internalOrderId : null,
            ...(isPayable(r.accountId) && r.partyId ? { partyType: "Supplier", partyId: r.partyId } : {}),
            ...(isReceivable(r.accountId) && r.partyId ? { partyType: "Customer", partyId: r.partyId } : {}) })),
      };
      const j = existing
        ? await api<Journal>(`${c.base}/journals/${existing.id}`, { method: "PUT", body })
        : await api<Journal>(`${c.base}/journals`, { method: "POST", body, headers: { "Idempotency-Key": idemKey.current } });
      onSaved(j);
    });
  };

  const saveRef = useRef(save);
  saveRef.current = save;
  useEffect(() => {
    const h = (e: KeyboardEvent) => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "s") { e.preventDefault(); saveRef.current(); } };
    window.addEventListener("keydown", h);
    return () => window.removeEventListener("keydown", h);
  }, []);

  return (
    <div className="stack">
      <Alert>{error}</Alert>
      <div className="card"><div className="card-body">
        <div className="form-grid">
          <Field label="Date"><input type="date" value={journalDate} onChange={(e) => setDate(e.target.value)} required /></Field>
          <Field label="Branch">
            <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
              {c.branches.filter((b) => b.isActive).map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
            </select>
          </Field>
          <Field label="Type">
            <select value={type} onChange={(e) => setType(e.target.value as "Manual" | "Opening")}>
              <option value="Manual">{tl("Journal voucher")}</option><option value="Opening">{tl("Opening balance")}</option>
            </select>
          </Field>
          <Field label="Reference" hint="Optional: bill no., cheque no., etc."><input value={reference} onChange={(e) => setReference(e.target.value)} maxLength={200} /></Field>
          {type === "Manual" && (
            <Field label="Auto-reverse on" hint="Accruals: the reversal is posted on this date when an accountant runs due reversals (Accruals page).">
              <input type="date" value={autoReverseOn} onChange={(e) => setAutoReverseOn(e.target.value)} />
            </Field>)}
          <Field label="Narration" wide><textarea value={narration} onChange={(e) => setNarration(e.target.value)} maxLength={1000} placeholder={tl("What is this entry for?")} /></Field>
        </div>
      </div></div>

      <div className="card">
        <div className="table-wrap">
          <table className="lines-table">
            <thead><tr><th style={{ width: 36 }}>#</th><th style={{ minWidth: 240 }}>{tl("Account")}</th><th style={{ minWidth: 180 }}>{tl("Party / line note")}</th>
              {c.costCentres.length > 0 && <th>{tl("Cost centre")}</th>}{showOrders && <th>{tl("Internal order")}</th>}<th className="num" style={{ width: 150 }}>{tl("Debit")}</th><th className="num" style={{ width: 150 }}>{tl("Credit")}</th><th style={{ width: 40 }} /></tr></thead>
            <tbody>
              {rows.map((r, i) => (
                <tr key={r.key}>
                  <td className="muted">{i + 1}</td>
                  <td>
                    <select aria-label={tl("Line {n} account", { n: i + 1 })} value={r.accountId} onChange={(e) => update(r.key, { accountId: e.target.value, partyId: subtypeOf(e.target.value) === subtypeOf(r.accountId) ? r.partyId : "" })}>
                      <option value="">{tl("Select account…")}</option>
                      {ACCOUNT_TYPES.map((t) => (
                        <optgroup key={t} label={tl(t)}>
                          {ledgerAccounts.filter((a) => a.type === t).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}{a.isActive ? "" : tl(" (inactive)")}</option>)}
                        </optgroup>
                      ))}
                    </select>
                  </td>
                  <td>
                    {isPayable(r.accountId) && (
                      <select aria-label={tl("Line {n} supplier", { n: i + 1 })} value={r.partyId} onChange={(e) => update(r.key, { partyId: e.target.value })} style={{ marginBottom: 4 }}>
                        <option value="">{tl("Supplier (required)…")}</option>
                        {suppliers.map((s) => <option key={s.id} value={s.id}>{s.code} · {s.name}</option>)}
                      </select>
                    )}
                    {isReceivable(r.accountId) && (
                      <select aria-label={tl("Line {n} customer", { n: i + 1 })} value={r.partyId} onChange={(e) => update(r.key, { partyId: e.target.value })} style={{ marginBottom: 4 }}>
                        <option value="">{tl("Customer (required)…")}</option>
                        {customers.map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
                      </select>
                    )}
                    <input aria-label={tl("Line {n} note", { n: i + 1 })} value={r.description} onChange={(e) => update(r.key, { description: e.target.value })} maxLength={500} />
                  </td>
                  {c.costCentres.length > 0 && (
                    <td><select aria-label={tl("Line {n} cost centre", { n: i + 1 })} value={r.costCentreId} onChange={(e) => update(r.key, { costCentreId: e.target.value })}>
                      <option value="">—</option>{c.costCentres.filter((x) => x.isActive).map((x) => <option key={x.id} value={x.id}>{x.code}</option>)}
                    </select></td>
                  )}
                  {showOrders && (
                    <td>{isPnl(r.accountId) || r.internalOrderId ? <select aria-label={tl("Line {n} internal order", { n: i + 1 })} value={r.internalOrderId} onChange={(e) => update(r.key, { internalOrderId: e.target.value })}>
                      <option value="">—</option>{orders?.map((o) => <option key={o.id} value={o.id}>{o.code}</option>)}
                      {r.internalOrderId && !orders?.some((o) => o.id === r.internalOrderId) && <option value={r.internalOrderId}>{tl("(not released)")}</option>}
                    </select> : null}</td>
                  )}
                  <td className="amount"><input aria-label={tl("Line {n} debit", { n: i + 1 })} inputMode="decimal" value={r.debit} aria-invalid={parsed[i].dr === null}
                    onChange={(e) => update(r.key, { debit: e.target.value, ...(e.target.value ? { credit: "" } : {}) })} /></td>
                  <td className="amount"><input aria-label={tl("Line {n} credit", { n: i + 1 })} inputMode="decimal" value={r.credit} aria-invalid={parsed[i].cr === null}
                    onChange={(e) => update(r.key, { credit: e.target.value, ...(e.target.value ? { debit: "" } : {}) })} /></td>
                  <td><button className="icon-btn" aria-label={tl("Remove line {n}", { n: i + 1 })} disabled={rows.length <= 2} onClick={() => setRows(rows.filter((x) => x.key !== r.key))}>✕</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="row wrap gap" style={{ padding: "10px 16px" }}>
          <Button variant="ghost" onClick={() => setRows([...rows, blank()])}>{tl("+ Add line")}</Button>
          {diff !== 0 && !invalidAmount && (
            <Button variant="ghost" onClick={() => {
              const amt = Math.abs(diff).toFixed(2);
              // Fill the last line that has no amount yet (typically: account chosen, amount pending).
              const target = [...rows].reverse().find((r) => !r.debit.trim() && !r.credit.trim()) ?? null;
              const patch = diff > 0 ? { credit: amt, debit: "" } : { debit: amt, credit: "" };
              if (target) update(target.key, patch); else setRows([...rows, { ...blank(), ...patch }]);
            }}>{tl("Balance the entry")}</Button>
          )}
          <div className="spacer" />
          <div className="totals" style={{ padding: 0 }}>
            <span>{tl("Debit")}{" "}<strong className="num">{money(totalDr)}</strong></span>
            <span>{tl("Credit")}{" "}<strong className="num">{money(totalCr)}</strong></span>
            <span className={diff === 0 ? "pos" : "neg"}>{diff === 0 ? tl("✓ Balanced") : tl("Difference {value}", { value: money(Math.abs(diff)) })}</span>
          </div>
        </div>
      </div>
      <div className="row gap-sm">
        <Button variant="primary" busy={busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button>
        <span className="muted small">{tl("Ctrl+S to save. Saved journals stay as drafts until submitted or posted.")}</span>
      </div>
    </div>
  );
}
