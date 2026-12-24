"use client";
import Link from "@/components/Link";
import { useCompany } from "@/lib/company";
import { date, money } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { BankAccountSummary, BankingProviderStatus } from "@/lib/types";
import { Alert, Empty, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function BankPage() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading } = useApi<BankAccountSummary[]>(`${c.base}/bank/accounts`);
  const provider = useApi<BankingProviderStatus>(`${c.base}/bank/provider`, { written: true });
  return (
    <>
      <PageHeader title="Bank reconciliation" subtitle="Import statements from the bank, match them with the bank ledgers and reconcile the balances." />
      <Alert>{error}</Alert>
      {provider.data && !provider.data.isConfigured && <Alert kind="info">{provider.data.message}</Alert>}
      {loading && !data ? <Loading /> : data && (
        <div className="card">
          {data.length === 0 ? <Empty title="No bank ledgers. Mark a ledger's function as Bank in the chart of accounts." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Bank ledger")}</th><th className="num">{tl("Balance per books")}</th><th className="num">{tl("Balance per last statement")}</th><th>{tl("Statements")}</th>
                <th className="num">{tl("Unmatched statement lines")}</th><th className="num">{tl("Unmatched ledger lines")}</th></tr></thead>
              <tbody>{data.map((a) => (
                <tr key={a.id}>
                  <td><Link href={`${c.path}/bank/${a.id}`}>{a.code} · {a.name}</Link>{!a.isActive && <span className="muted small">{" "}{tl("· inactive")}</span>}</td>
                  <td className="num">{money(a.bookBalance)}</td>
                  <td className="num">{a.statementBalance === null ? "—" : money(a.statementBalance)}</td>
                  <td>{a.statements === 0 ? <span className="muted">{tl("None imported")}</span> : tl("{statements} · {statementsFrom} to {statementsTo}", { statements: a.statements, statementsFrom: date(a.statementsFrom!), statementsTo: date(a.statementsTo!) })}</td>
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
