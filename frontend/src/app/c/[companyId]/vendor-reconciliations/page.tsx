"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useRef, useState } from "react";
import { api, newIdempotencyKey } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { VendorReconciliation, VendorReconciliationRow } from "@/lib/types";
import { SupplierSelect, useSuppliers } from "@/components/purchasing";
import { Alert, Button, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Parsed = { date: string; reference: string | null; description: string | null; debit: number; credit: number };

/** Parses pasted statement rows: date, reference, description, debit, credit — comma or tab separated; dates as YYYY-MM-DD or DD/MM/YYYY. */
function parseStatement(text: string, tl: ReturnType<typeof useT>): { lines: Parsed[]; error: string | null } {
  const lines: Parsed[] = [];
  const rows = text.split(/\r?\n/).map((r) => r.trim()).filter(Boolean);
  for (const [i, row] of rows.entries()) {
    const cells = row.split(row.includes("\t") ? "\t" : ",").map((c) => c.trim());
    if (i === 0 && /date/i.test(cells[0] ?? "")) continue;   // header row
    if (cells.length < 5) return { lines, error: tl("Row {n}: expected date, reference, description, debit, credit.", { n: i + 1 }) };
    const m = /^(\d{1,2})[/-](\d{1,2})[/-](\d{4})$/.exec(cells[0]);
    const d = m ? `${m[3]}-${m[2].padStart(2, "0")}-${m[1].padStart(2, "0")}` : cells[0];
    if (!/^\d{4}-\d{2}-\d{2}$/.test(d)) return { lines, error: tl("Row {n}: date “{text}” is not understood.", { n: i + 1, text: cells[0] }) };
    const debit = cells[3] ? parseAmount(cells[3].replace(/,/g, "")) : 0;
    const credit = cells[4] ? parseAmount(cells[4].replace(/,/g, "")) : 0;
    if (debit === null || credit === null || (debit > 0) === (credit > 0)) return { lines, error: tl("Row {n}: enter either a debit or a credit amount.", { n: i + 1 }) };
    lines.push({ date: d, reference: cells[1] || null, description: cells[2] || null, debit, credit });
  }
  return { lines, error: rows.length === 0 ? tl("Paste the statement rows.") : null };
}

export default function VendorReconciliationsPage() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error, loading } = useApi<VendorReconciliationRow[]>(`${c.base}/vendor-reconciliations`);
  const { suppliers } = useSuppliers(true);
  const [supplierId, setSupplierId] = useState("");
  const [fromDate, setFrom] = useState(`${todayIso().slice(0, 7)}-01`);
  const [toDate, setTo] = useState(todayIso());
  const [balance, setBalance] = useState("");
  const [text, setText] = useState("");
  const act = useAction();
  const key = useRef(newIdempotencyKey());
  const canEdit = c.has("purchase.invoice");

  const create = () => void act.run(async () => {
    if (!supplierId) throw new Error(tl("Choose the supplier."));
    const bal = parseAmount(balance.replace(/^-/, ""));
    if (bal === null || balance.trim() === "") throw new Error(tl("Enter the closing balance shown on the supplier's statement."));
    const { lines, error: e } = parseStatement(text, tl);
    if (e) throw new Error(e);
    const r = await api<VendorReconciliation>(`${c.base}/vendor-reconciliations`, {
      method: "POST", headers: { "Idempotency-Key": key.current },
      body: { supplierId, fromDate, toDate, statementBalance: balance.trim().startsWith("-") ? -bal : bal, lines },
    });
    router.push(`${c.path}/vendor-reconciliations/${r.id}`);
  });

  return (
    <>
      <PageHeader title="Supplier reconciliation" subtitle="Match a supplier's statement of account to our books" />
      {canEdit && (
        <div className="card"><div className="card-body">
          <div className="form-grid">
            <SupplierSelect value={supplierId} onChange={setSupplierId} suppliers={suppliers} />
            <Field label="From"><input type="date" value={fromDate} onChange={(e) => setFrom(e.target.value)} /></Field>
            <Field label="To"><input type="date" value={toDate} onChange={(e) => setTo(e.target.value)} /></Field>
            <Field label="Closing balance per statement" hint="What the supplier says we owe them (negative if they owe us)"><input inputMode="decimal" value={balance} onChange={(e) => setBalance(e.target.value)} /></Field>
            <Field label="Statement rows" wide hint="Paste from the supplier's statement: date, reference, description, debit (their bills), credit (our payments / their credit notes)">
              <textarea aria-label={tl("Statement rows")} rows={6} value={text} onChange={(e) => setText(e.target.value)} placeholder={"05/05/2026, INV-0002, Invoice, 1180, \n21/05/2026, RCPT 88, Payment received, , 1180"} />
            </Field>
          </div>
          <Alert>{act.error}</Alert>
          <Button variant="primary" busy={act.busy} onClick={create}>{tl("Reconcile")}</Button>
        </div></div>
      )}
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <div className="card"><div className="table-wrap"><table data-testid="reconciliations">
          <thead><tr><th>{tl("Number")}</th><th>{tl("Supplier")}</th><th>{tl("Period")}</th><th className="num">{tl("Statement balance")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>{(data ?? []).length === 0 ? <tr><td colSpan={5} className="muted">{tl("No reconciliations yet.")}</td></tr> : (data ?? []).map((r) => (
            <tr key={r.id}><td><Link className="mono" href={`${c.path}/vendor-reconciliations/${r.id}`}>{r.number}</Link></td><td>{r.supplierName}</td>
              <td>{date(r.fromDate)} – {date(r.toDate)}</td><td className="num">{money(r.statementBalance)}</td><td><StatusBadge status={r.status} /></td></tr>))}</tbody>
        </table></div></div>
      )}
    </>
  );
}
