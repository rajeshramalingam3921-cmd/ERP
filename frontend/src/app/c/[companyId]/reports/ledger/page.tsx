"use client";
import Link from "next/link";
import { Suspense, useState } from "react";
import { useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import { ACCOUNT_TYPES, type AccountLedger } from "@/lib/types";
import { Alert, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";

function Ledger() {
  const c = useCompany();
  const p = useReportParams();
  const [account, setAccount] = useState(useSearchParams().get("account") ?? "");
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<AccountLedger>(account ? `${c.base}/reports/ledger/${account}${query}` : null);
  const ledgers = c.accounts.filter((a) => !a.isGroup);
  const balLabel = (n: number) => `${money(Math.abs(n))} ${n === 0 ? "" : (n > 0) === (data?.type === "Asset" || data?.type === "Expense") ? "Dr" : "Cr"}`;
  return (
    <>
      <PageHeader title="General ledger" subtitle={data ? `${data.code} · ${data.name} · ${date(p.from)} to ${date(p.to)}` : "Choose an account"} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/ledger/${account}${query}&format=csv`} csvName="ledger.csv">
        <Field label="Account">
          <select value={account} onChange={(e) => setAccount(e.target.value)} style={{ minWidth: 260 }}>
            <option value="">Select account…</option>
            {ACCOUNT_TYPES.map((t) => <optgroup key={t} label={t}>{ledgers.filter((a) => a.type === t).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</optgroup>)}
          </select>
        </Field>
      </ReportToolbar>
      <Alert>{error}</Alert>
      <div className="card">
        {!account ? <Empty title="Select an account to see its ledger." /> : loading && !data ? <Loading /> : data && (
          <div className="table-wrap"><table>
            <thead><tr><th>Date</th><th>Voucher</th><th>Narration</th><th>Source</th><th className="num">Debit</th><th className="num">Credit</th><th className="num">Balance</th></tr></thead>
            <tbody>
              <tr className="group-row"><td>{date(data.from)}</td><td colSpan={5}>Opening balance</td><td className="num">{balLabel(data.openingBalance)}</td></tr>
              {data.entries.length === 0 && <tr><td colSpan={7} className="muted">No entries in this period.</td></tr>}
              {data.entries.map((e, i) => (
                <tr key={`${e.journalId}-${i}`}>
                  <td>{date(e.date)}</td>
                  <td className="mono"><Link href={`${c.path}/journals/${e.journalId}`}>{e.number}</Link></td>
                  <td>{e.narration}{e.description && <div className="muted small">{e.description}</div>}</td>
                  <td className="muted small">{e.sourceType}</td>
                  <td className="num">{moneyOrBlank(e.debit)}</td><td className="num">{moneyOrBlank(e.credit)}</td><td className="num">{balLabel(e.balance)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot><tr><td colSpan={4}>Closing balance</td><td className="num">{money(data.totalDebit)}</td><td className="num">{money(data.totalCredit)}</td><td className="num">{balLabel(data.closingBalance)}</td></tr></tfoot>
          </table></div>
        )}
      </div>
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Ledger /></Suspense>; }
