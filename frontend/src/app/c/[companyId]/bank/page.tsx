"use client";
import Link from "next/link";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { BankAccountSummary, BankingProviderStatus } from "@/lib/types";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";

export default function BankPage() {
  const c = useCompany();
  const { data, error, loading } = useApi<BankAccountSummary[]>(`${c.base}/bank/accounts`);
  const provider = useApi<BankingProviderStatus>(`${c.base}/bank/provider`);
  return (
    <>
      <PageHeader title="Bank reconciliation" subtitle="Import statements from the bank, match them with the bank ledgers and reconcile the balances." />
      <Alert>{error}</Alert>
      {provider.data && !provider.data.isConfigured && <Alert kind="info">{provider.data.message}</Alert>}
      {loading && !data ? <Loading /> : data && (
        <div className="card">
          {data.length === 0 ? <Empty title="No bank ledgers. Mark a ledger's function as Bank in the chart of accounts." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>Bank ledger</th><th className="num">Balance per books</th><th className="num">Balance per last statement</th><th>Statements</th>
                <th className="num">Unmatched statement lines</th><th className="num">Unmatched ledger lines</th></tr></thead>
              <tbody>{data.map((a) => (
                <tr key={a.id}>
                  <td><Link href={`${c.path}/bank/${a.id}`}>{a.code} · {a.name}</Link>{!a.isActive && <span className="muted small"> · inactive</span>}</td>
                  <td className="num">{money(a.bookBalance)}</td>
                  <td className="num">{a.statementBalance === null ? "—" : money(a.statementBalance)}</td>
                  <td>{a.statements === 0 ? <span className="muted">None imported</span> : `${a.statements} · ${date(a.statementsFrom!)} to ${date(a.statementsTo!)}`}</td>
                  <td className="num">{a.unmatchedStatementLines}</td>
                  <td className="num">{a.unmatchedBookLines}</td>
                </tr>
              ))}</tbody>
            </table></div>
          )}
        </div>
      )}
    </>
  );
}
