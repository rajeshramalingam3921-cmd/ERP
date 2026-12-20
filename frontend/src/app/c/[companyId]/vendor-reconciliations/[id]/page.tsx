"use client";
import Link from "next/link";
import { useParams } from "next/navigation";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { VendorReconciliation } from "@/lib/types";
import { Alert, Badge, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";

const MATCH_LABEL = { Matched: "Matched", AmountDifference: "Amount differs", OnlyInStatement: "Not in our books" } as const;

export default function VendorReconciliationPage() {
  const c = useCompany();
  const { id } = useParams<{ id: string }>();
  const { data: r, error, loading, setData } = useApi<VendorReconciliation>(`${c.base}/vendor-reconciliations/${id}`);
  const act = useAction();
  if (loading && !r) return <Loading />;
  if (!r) return <Alert>{error}</Alert>;
  const open = r.status === "Open" && c.has("purchase.invoice");
  const base = `${c.base}/vendor-reconciliations/${r.id}`;
  const match = (lineId: string, journalLineId: string | null) =>
    void act.run(async () => setData(await api<VendorReconciliation>(`${base}/lines/${lineId}/match`, { method: "PUT", body: { journalLineId } })));
  const sideOk = (debit: number, e: { credit: number }) => (debit > 0) === (e.credit > 0);

  return (
    <>
      <PageHeader title={`Supplier reconciliation ${r.number}`}
        subtitle={<>{r.supplierCode} · {r.supplierName} · {date(r.fromDate)} – {date(r.toDate)} · <StatusBadge status={r.status} /></>}
        actions={open && <>
          <Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => setData(await api<VendorReconciliation>(`${base}/complete`, { method: "POST" })), "Reconciliation completed.")}>Complete</Button>
          <Button variant="danger" busy={act.busy} onClick={() => void act.run(async () => setData(await api<VendorReconciliation>(`${base}/cancel`, { method: "POST" })))}>Cancel</Button>
        </>} />
      <Alert kind="success">{act.notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="grid grid-4" data-testid="recon-summary">
        <div className="stat card"><div className="stat-label">Per supplier statement</div><div className="stat-value">{money(r.statementBalance)}</div></div>
        <div className="stat card"><div className="stat-label">Per our books</div><div className="stat-value">{money(r.ledgerClosing)}</div><div className="stat-sub">opening {money(r.ledgerOpening)}</div></div>
        <div className="stat card"><div className="stat-label">Difference</div><div className="stat-value" data-testid="difference">{money(r.difference)}</div></div>
        <div className="stat card"><div className="stat-label">Unexplained</div><div className={`stat-value ${r.unexplained ? "text-bad" : ""}`} data-testid="unexplained">{money(r.unexplained)}</div>
          {r.unexplained !== 0 && <div className="stat-sub">usually an opening-balance difference</div>}</div>
      </div>
      <div className="card"><div className="card-body small">
        Difference {money(r.difference)} = only in their statement {money(r.onlyInStatement)} − only in our books {money(r.onlyInLedger)} + amount differences {money(r.amountDifferences)} + unexplained {money(r.unexplained)}.
        Nothing is posted from here: correct our books with the normal bill, debit note or journal, then reconcile again.
      </div></div>

      <div className="card"><div className="card-body"><h3>Supplier&apos;s statement</h3></div><div className="table-wrap"><table data-testid="statement-lines">
        <thead><tr><th>Date</th><th>Reference</th><th>Description</th><th className="num">Debit</th><th className="num">Credit</th><th>Match</th><th>Our entry</th><th className="num">Difference</th></tr></thead>
        <tbody>{r.lines.map((l) => (
          <tr key={l.id}>
            <td>{date(l.date)}</td><td className="mono">{l.reference}</td><td>{l.description}</td>
            <td className="num">{l.debit ? money(l.debit) : ""}</td><td className="num">{l.credit ? money(l.credit) : ""}</td>
            <td><Badge tone={l.match === "Matched" ? "good" : l.match === "AmountDifference" ? "warn" : "bad"}>{MATCH_LABEL[l.match]}</Badge>{l.manualMatch && <span className="muted small"> (manual)</span>}</td>
            <td>{l.journalLineId ? <>{l.journalNumber} · {l.ledgerDate && date(l.ledgerDate)}{open && <> <Button variant="ghost" onClick={() => match(l.id, null)}>Unmatch</Button></>}</>
              : open && r.unmatchedLedger.some((e) => sideOk(l.debit, e)) ? (
                <select aria-label={`Match line ${l.lineNo}`} value="" onChange={(e) => e.target.value && match(l.id, e.target.value)}>
                  <option value="">Match to…</option>
                  {r.unmatchedLedger.filter((e) => sideOk(l.debit, e)).map((e) => <option key={e.journalLineId} value={e.journalLineId}>{date(e.date)} · {e.documentNumber ?? e.journalNumber} · {money(e.credit || e.debit)}</option>)}
                </select>) : null}</td>
            <td className={`num ${l.difference ? "text-bad" : ""}`}>{l.match === "Matched" ? "" : money(l.difference)}</td>
          </tr>))}</tbody>
      </table></div></div>

      <div className="card"><div className="card-body"><h3>In our books, not on their statement</h3></div><div className="table-wrap"><table data-testid="unmatched-ledger">
        <thead><tr><th>Date</th><th>Journal</th><th>Bill no.</th><th>Narration</th><th className="num">Debit</th><th className="num">Credit</th></tr></thead>
        <tbody>{r.unmatchedLedger.length === 0 ? <tr><td colSpan={6} className="muted">Everything in our books is on their statement.</td></tr> : r.unmatchedLedger.map((e) => (
          <tr key={e.journalLineId}><td>{date(e.date)}</td><td><Link className="mono" href={`${c.path}/journals/${e.journalId}`}>{e.journalNumber}</Link></td><td className="mono">{e.documentNumber}</td>
            <td>{e.narration}</td><td className="num">{e.debit ? money(e.debit) : ""}</td><td className="num">{e.credit ? money(e.credit) : ""}</td></tr>))}</tbody>
      </table></div></div>
    </>
  );
}
