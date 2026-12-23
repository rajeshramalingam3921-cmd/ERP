"use client";
import { useParams } from "next/navigation";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { fyRange, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { BankAccountSummary } from "@/lib/types";
import { MatchWorkspace, ReconciliationReport, StatementImport, StatementList } from "@/components/bank";
import { Alert, Field, Loading, PageHeader, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

type Tab = "match" | "statements" | "reconciliation";

export default function BankAccountPage() {
  const tl = useT();
  const { accountId } = useParams<{ accountId: string }>();
  const c = useCompany();
  const [tab, setTab] = useState<Tab>("match");
  const [tick, setTick] = useState(0);
  const fy = fyRange(c.company.financialYearStartMonth);
  const [range, setRange] = useState({ from: fy.from, to: fy.to });
  const { data, error } = useApi<BankAccountSummary[]>(`${c.base}/bank/accounts?t=${tick}`);
  const acc = data?.find((a) => a.id === accountId);
  const changed = () => setTick((t) => t + 1);
  if (!data) return error ? <Alert>{error}</Alert> : <Loading />;
  if (!acc) return <Alert>{tl("Bank ledger not found.")}</Alert>;
  return (
    <>
      <PageHeader title={`${acc.code} · ${acc.name}`}
        subtitle={tl("Balance per books {book} · per last statement {statement} · {statementLines} statement and {bookLines} ledger lines unmatched", { book: money(acc.bookBalance), statement: acc.statementBalance === null ? "—" : money(acc.statementBalance), statementLines: acc.unmatchedStatementLines, bookLines: acc.unmatchedBookLines })} />
      <Tabs<Tab> value={tab} onChange={setTab} tabs={[{ id: "match", label: "Match" }, { id: "statements", label: "Statements" }, { id: "reconciliation", label: "Reconciliation statement" }]} />
      {tab === "match" && (
        <div className="stack">
          <div className="filters">
            <Field label="From"><input type="date" value={range.from} onChange={(e) => setRange({ ...range, from: e.target.value })} /></Field>
            <Field label="To"><input type="date" value={range.to} onChange={(e) => setRange({ ...range, to: e.target.value })} /></Field>
          </div>
          <MatchWorkspace accountId={accountId} from={range.from} to={range.to} tick={tick} onChanged={changed} />
        </div>
      )}
      {tab === "statements" && (
        <div className="stack">
          {c.has("bank.reconcile") && <StatementImport accountId={accountId} onImported={changed} />}
          <StatementList accountId={accountId} tick={tick} onChanged={changed} />
        </div>
      )}
      {tab === "reconciliation" && <ReconciliationReport accountId={accountId} tick={tick} />}
    </>
  );
}
