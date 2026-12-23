"use client";
import Link from "@/components/Link";
import { useParams } from "next/navigation";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { VendorReconciliation } from "@/lib/types";
import { Alert, Badge, Button, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { useT } from "@/lib/i18n";

const MATCH_LABEL = { Matched: "Matched", AmountDifference: "Amount differs", OnlyInStatement: "Not in our books" } as const;

export default function VendorReconciliationPage() {
  const tl = useT();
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
      <PageHeader title={tl("Supplier reconciliation {number}", { number: r.number })}
        subtitle={<>{r.supplierCode} · {r.supplierName} · {date(r.fromDate)} – {date(r.toDate)} · <StatusBadge status={r.status} /></>}
        actions={open && <>
          <Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => setData(await api<VendorReconciliation>(`${base}/complete`, { method: "POST" })), tl("Reconciliation completed."))}>{tl("Complete")}</Button>
          <Button variant="danger" busy={act.busy} onClick={() => void act.run(async () => setData(await api<VendorReconciliation>(`${base}/cancel`, { method: "POST" })))}>{tl("Cancel")}</Button>
        </>} />
      <Alert kind="success">{act.notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="grid grid-4" data-testid="recon-summary">
        <div className="stat card"><div className="stat-label">{tl("Per supplier statement")}</div><div className="stat-value">{money(r.statementBalance)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Per our books")}</div><div className="stat-value">{money(r.ledgerClosing)}</div><div className="stat-sub">{tl("opening")}{" "}{money(r.ledgerOpening)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Difference")}</div><div className="stat-value" data-testid="difference">{money(r.difference)}</div></div>
        <div className="stat card"><div className="stat-label">{tl("Unexplained")}</div><div className={`stat-value ${r.unexplained ? "text-bad" : ""}`} data-testid="unexplained">{money(r.unexplained)}</div>
          {r.unexplained !== 0 && <div className="stat-sub">{tl("usually an opening-balance difference")}</div>}</div>
      </div>
      <div className="card"><div className="card-body small">
        {tl("Difference {difference} = only in their statement {statement} − only in our books {books} + amount differences {amounts} + unexplained {unexplained}.", { difference: money(r.difference), statement: money(r.onlyInStatement), books: money(r.onlyInLedger), amounts: money(r.amountDifferences), unexplained: money(r.unexplained) })}{" "}{tl("Nothing is posted from here: correct our books with the normal bill, debit note or journal, then reconcile again.")}
      </div></div>

      <div className="card"><div className="card-body"><h3>{tl("Supplier's statement")}</h3></div><div className="table-wrap"><table data-testid="statement-lines">
        <thead><tr><th>{tl("Date")}</th><th>{tl("Reference")}</th><th>{tl("Description")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th><th>{tl("Match")}</th><th>{tl("Our entry")}</th><th className="num">{tl("Difference")}</th></tr></thead>
        <tbody>{r.lines.map((l) => (
          <tr key={l.id}>
            <td>{date(l.date)}</td><td className="mono">{l.reference}</td><td>{l.description}</td>
            <td className="num">{l.debit ? money(l.debit) : ""}</td><td className="num">{l.credit ? money(l.credit) : ""}</td>
            <td><Badge tone={l.match === "Matched" ? "good" : l.match === "AmountDifference" ? "warn" : "bad"}>{MATCH_LABEL[l.match]}</Badge>{l.manualMatch && <span className="muted small">{" "}{tl("(manual)")}</span>}</td>
            <td>{l.journalLineId ? <>{l.journalNumber} · {l.ledgerDate && date(l.ledgerDate)}{open && <> <Button variant="ghost" onClick={() => match(l.id, null)}>{tl("Unmatch")}</Button></>}</>
              : open && r.unmatchedLedger.some((e) => sideOk(l.debit, e)) ? (
                <select aria-label={tl("Match line {n}", { n: l.lineNo })} value="" onChange={(e) => e.target.value && match(l.id, e.target.value)}>
                  <option value="">{tl("Match to…")}</option>
                  {r.unmatchedLedger.filter((e) => sideOk(l.debit, e)).map((e) => <option key={e.journalLineId} value={e.journalLineId}>{date(e.date)} · {e.documentNumber ?? e.journalNumber} · {money(e.credit || e.debit)}</option>)}
                </select>) : null}</td>
            <td className={`num ${l.difference ? "text-bad" : ""}`}>{l.match === "Matched" ? "" : money(l.difference)}</td>
          </tr>))}</tbody>
      </table></div></div>

      <div className="card"><div className="card-body"><h3>{tl("In our books, not on their statement")}</h3></div><div className="table-wrap"><table data-testid="unmatched-ledger">
        <thead><tr><th>{tl("Date")}</th><th>{tl("Journal")}</th><th>{tl("Bill no.")}</th><th>{tl("Narration")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th></tr></thead>
        <tbody>{r.unmatchedLedger.length === 0 ? <tr><td colSpan={6} className="muted">{tl("Everything in our books is on their statement.")}</td></tr> : r.unmatchedLedger.map((e) => (
          <tr key={e.journalLineId}><td>{date(e.date)}</td><td><Link className="mono" href={`${c.path}/journals/${e.journalId}`}>{e.journalNumber}</Link></td><td className="mono">{e.documentNumber}</td>
            <td>{e.narration}</td><td className="num">{e.debit ? money(e.debit) : ""}</td><td className="num">{e.credit ? money(e.credit) : ""}</td></tr>))}</tbody>
      </table></div></div>
    </>
  );
}
