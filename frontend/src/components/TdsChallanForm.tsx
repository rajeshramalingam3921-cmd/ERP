"use client";
import { useEffect, useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { money, parseAmount, sumPaise, todayIso } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { TdsChallan, TdsPendingRow } from "@/lib/types";
import { Alert, Button, Field, Loading } from "./ui";
import { BranchSelect, defaultBranchId } from "./purchasing";
import { useT } from "@/lib/i18n";

/** First day of the month before `iso` — deposits are normally for the previous month's deductions. */
export function previousMonth(iso = todayIso()) {
  const [y, m] = iso.split("-").map(Number);
  const d = new Date(y, m - 2, 1);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}`;
}

/**
 * Records a TDS deposit made at the bank (challan details as printed on the receipt). Amounts default to what is pending
 * for the chosen month; the server refuses more than is pending, so a deposit cannot exceed the tax actually deducted.
 */
export function TdsChallanForm({ existing, onSaved }: { existing?: TdsChallan; onSaved: (id: string) => void }) {
  const tl = useT();
  const c = useCompany();
  const banks = c.accounts.filter((a) => (a.subtype === "Bank" || a.subtype === "Cash") && !a.isGroup && a.isActive);
  const [branchId, setBranchId] = useState(existing?.branchId ?? defaultBranchId(c.branches));
  const [month, setMonth] = useState(existing ? existing.periodMonth.slice(0, 7) : previousMonth());
  const [challanDate, setChallanDate] = useState(existing?.challanDate ?? todayIso());
  const [paidFrom, setPaidFrom] = useState(existing?.paidFromAccountId ?? banks.find((a) => a.subtype === "Bank")?.id ?? banks[0]?.id ?? "");
  const [bsr, setBsr] = useState(existing?.bsrCode ?? "");
  const [serial, setSerial] = useState(existing?.challanSerial ?? "");
  const [notes, setNotes] = useState(existing?.notes ?? "");
  const [amounts, setAmounts] = useState<Record<string, string>>(() => Object.fromEntries((existing?.lines ?? []).map((l) => [l.tdsSectionId, String(l.amount)])));
  // Pending figures are tagged with the month they belong to, so a reply for an earlier month is never used for the current one.
  const [fetched, setFetched] = useState<{ month: string; rows: TdsPendingRow[] } | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  useEffect(() => {
    if (!/^\d{4}-\d{2}$/.test(month)) return;
    let live = true;
    setLoadError(null);
    api<TdsPendingRow[]>(`${c.base}/tds-challans/pending/${month}-01`)
      .then((rows) => { if (live) setFetched({ month, rows }); })
      .catch((e) => { if (live) setLoadError(e instanceof Error ? e.message : tl("Could not load pending TDS.")); });
    return () => { live = false; };
  }, [c.base, month, tl]);
  const pending = fetched?.month === month ? fetched.rows : null;
  const seededFor = useRef<string | null>(existing ? month : null);
  const act = useAction();
  const key = useRef(newIdempotencyKey());

  // For a new challan, propose the pending amounts each time a month's figures arrive; an existing draft keeps its own amounts.
  useEffect(() => {
    if (existing || !pending || seededFor.current === month) return;
    seededFor.current = month;
    setAmounts(Object.fromEntries(pending.filter((p) => p.pending > 0).map((p) => [p.tdsSectionId, String(p.pending)])));
  }, [existing, pending, month]);

  // Sections listed: those with deductions up to the month, plus any already on this draft.
  const rows = [...(pending ?? [])];
  for (const l of existing?.lines ?? []) if (!rows.some((r) => r.tdsSectionId === l.tdsSectionId)) rows.push({ tdsSectionId: l.tdsSectionId, code: l.sectionCode, name: "", deducted: 0, deposited: 0, pending: 0 });
  const parsed = rows.map((r) => ({ r, v: parseAmount(amounts[r.tdsSectionId] ?? "") }));
  const total = sumPaise(parsed.map((x) => x.v ?? 0));

  const save = () => {
    if (!paidFrom) return act.setError(tl("Choose the bank account the tax was paid from."));
    if (bsr && !/^\d{7}$/.test(bsr)) return act.setError(tl("BSR code is 7 digits."));
    if (serial && !/^\d{5}$/.test(serial)) return act.setError(tl("Challan serial number is 5 digits."));
    for (const { r, v } of parsed) if (v === null) return act.setError(tl("{code}: invalid amount.", { code: r.code }));
    const lines = parsed.filter((x) => (x.v ?? 0) > 0).map((x) => ({ tdsSectionId: x.r.tdsSectionId, amount: x.v }));
    if (!lines.length) return act.setError(tl("Enter the amount deposited for at least one section."));
    void act.run(async () => {
      const body = { branchId, challanDate, paidFromAccountId: paidFrom, periodMonth: `${month}-01`, bsrCode: bsr || null, challanSerial: serial || null, notes: notes || null, lines };
      const r = existing
        ? await api<TdsChallan>(`${c.base}/tds-challans/${existing.id}`, { method: "PUT", body })
        : await api<TdsChallan>(`${c.base}/tds-challans`, { method: "POST", body, headers: { "Idempotency-Key": key.current } });
      onSaved(r.id);
    });
  };

  return (
    <div className="stack">
      <Alert>{act.error}</Alert>
      <div className="card"><div className="card-body"><div className="form-grid">
        <BranchSelect value={branchId} onChange={setBranchId} disabled={!!existing} />
        <Field label="Deductions for month" hint="TDS deducted up to the end of this month is shown as pending."><input type="month" value={month} onChange={(e) => setMonth(e.target.value)} /></Field>
        <Field label="Challan (deposit) date"><input type="date" value={challanDate} onChange={(e) => setChallanDate(e.target.value)} /></Field>
        <Field label="Paid from">
          <select value={paidFrom} onChange={(e) => setPaidFrom(e.target.value)}>{banks.map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</select>
        </Field>
        <Field label="BSR code" hint="7 digits, from the bank's receipt."><input value={bsr} inputMode="numeric" maxLength={7} onChange={(e) => setBsr(e.target.value.replace(/\D/g, ""))} /></Field>
        <Field label="Challan serial number" hint="5 digits."><input value={serial} inputMode="numeric" maxLength={5} onChange={(e) => setSerial(e.target.value.replace(/\D/g, ""))} /></Field>
        <Field label="Notes" wide><textarea value={notes} maxLength={1000} onChange={(e) => setNotes(e.target.value)} /></Field>
      </div></div></div>
      <div className="card">
        <div className="card-head"><h2>{tl("Amount by section")}</h2></div>
        <Alert>{loadError}</Alert>
        {!pending ? (loadError ? null : <Loading />) : rows.length === 0 ? <div className="card-body muted">{tl("No TDS deducted up to this month.")}</div> : (
          <div className="table-wrap"><table className="lines-table">
            <thead><tr><th>{tl("Section")}</th><th className="num">{tl("Deducted")}</th><th className="num">{tl("Deposited / awaiting approval")}</th><th className="num">{tl("Pending")}</th><th className="num" style={{ width: 160 }}>{tl("Deposit now")}</th></tr></thead>
            <tbody>{parsed.map(({ r, v }) => (
              <tr key={r.tdsSectionId}><td><span className="mono">{r.code}</span> <span className="muted small">{r.name}</span></td>
                <td className="num">{money(r.deducted)}</td><td className="num">{money(r.deposited)}</td><td className="num">{money(r.pending)}</td>
                <td className="amount"><input aria-label={tl("Deposit {code}", { code: r.code })} inputMode="decimal" value={amounts[r.tdsSectionId] ?? ""} aria-invalid={v === null}
                  onChange={(e) => setAmounts({ ...amounts, [r.tdsSectionId]: e.target.value })} /></td></tr>
            ))}</tbody>
            <tfoot><tr><td colSpan={4}>{tl("Challan total")}</td><td className="num"><strong>{money(total)}</strong></td></tr></tfoot>
          </table></div>
        )}
      </div>
      <div className="row gap-sm"><Button variant="primary" busy={act.busy} onClick={save}>{existing ? tl("Save changes") : tl("Save draft")}</Button>
        <span className="muted small">{tl("Record a challan only after the bank has accepted the payment. This does not pay or file anything with the tax department.")}</span></div>
    </div>
  );
}
