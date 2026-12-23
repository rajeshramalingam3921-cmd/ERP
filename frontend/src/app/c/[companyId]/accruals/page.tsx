"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { AutoReversalRow, AutoReversalRun } from "@/lib/types";
import { Alert, Button, Field, Loading, PageHeader } from "@/components/ui";
import { rich, useT } from "@/lib/i18n";

export default function AccrualsPage() {
  const tl = useT();
  const c = useCompany();
  const [asOf, setAsOf] = useState(todayIso());
  const { data, error, loading, reload } = useApi<AutoReversalRow[]>(`${c.base}/journals/auto-reversals${qs({ asOf })}`);
  const act = useAction();
  const [result, setResult] = useState<AutoReversalRun | null>(null);
  const due = data?.filter((r) => r.due) ?? [];
  const canRun = c.has("journal.reverse");

  const runDue = () => void act.run(async () => {
    const r = await api<AutoReversalRun>(`${c.base}/journals/auto-reversals/run`, { method: "POST", body: { asOf } });
    setResult(r);
    reload();
  });

  return (
    <>
      <PageHeader title="Accruals" subtitle="Journals set to reverse automatically on a date"
        actions={canRun && <Button variant="primary" busy={act.busy} disabled={due.length === 0} onClick={runDue}>{tl("Post due reversals (")}{due.length})</Button>} />
      <p className="muted small">
        {rich(tl("Fill in {field} when entering a journal voucher (for example a month-end rent or salary accrual reversed on the 1st)."), { field: <strong>{tl("Auto-reverse on")}</strong> })}{" "}
        {tl("Once that journal is posted, its reversal is posted here — dated on its own reversal date — when someone with reversal rights runs due reversals. Nothing is posted in the background. An accrual whose reversal date falls in a closed period is reported and stays pending.")}
      </p>
      <div className="card"><div className="card-body">
        <Field label="Due as of"><input type="date" aria-label={tl("Due as of")} value={asOf} max={todayIso()} onChange={(e) => setAsOf(e.target.value)} /></Field>
      </div></div>
      <Alert>{error ?? act.error}</Alert>
      {result && (
        <div data-testid="run-result">
          <Alert kind={result.failed.length ? "warning" : "success"}>
            {result.failed.length ? tl("{done} reversal(s) posted, {failed} could not be posted.", { done: result.reversed.length, failed: result.failed.length }) : tl("{done} reversal(s) posted.", { done: result.reversed.length })}
          </Alert>
          {result.failed.map((f) => <Alert key={f.journalId} kind="error">{f.number}: {f.message}</Alert>)}
        </div>
      )}
      {loading && !data ? <Loading /> : data && (
        <div className="card"><div className="table-wrap"><table data-testid="accruals">
          <thead><tr><th>{tl("Journal")}</th><th>{tl("Date")}</th><th>{tl("Narration")}</th><th className="num">{tl("Amount")}</th><th>{tl("Reverses on")}</th><th>{tl("Status")}</th></tr></thead>
          <tbody>
            {data.length === 0 ? <tr><td colSpan={6} className="muted">{tl("No posted accruals awaiting reversal.")}</td></tr> : data.map((r) => (
              <tr key={r.journalId}>
                <td><Link className="mono" href={`${c.path}/journals/${r.journalId}`}>{r.number}</Link></td>
                <td>{date(r.journalDate)}</td><td>{r.narration}</td><td className="num">{money(r.amount)}</td><td>{date(r.autoReverseOn)}</td>
                <td>{r.due ? <span className="badge badge-pending">{tl("Due")}</span> : <span className="badge">{tl("Scheduled")}</span>}</td>
              </tr>))}
          </tbody>
        </table></div></div>
      )}
    </>
  );
}
