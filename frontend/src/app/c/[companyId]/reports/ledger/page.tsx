"use client";
import Link from "@/components/Link";
import { Suspense, useEffect, useState } from "react";
import { useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, JOURNAL_SOURCE_LABEL, money, moneyOrBlank, words } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import { ACCOUNT_TYPES, type AccountLedger } from "@/lib/types";
import { Alert, Button, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";
import { useT } from "@/lib/i18n";

function Ledger() {
  const tl = useT();
  const c = useCompany();
  const p = useReportParams();
  const [account, setAccount] = useState(useSearchParams().get("account") ?? "");
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(500);
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  useEffect(() => { setPage(1); }, [account, query, pageSize]);
  const { data, error, loading } = useApi<AccountLedger>(account ? `${c.base}/reports/ledger/${account}${query}&page=${page}&pageSize=${pageSize}` : null);
  const last = !data || data.page >= data.totalPages;
  const ledgers = c.accounts.filter((a) => !a.isGroup);
  const balLabel = (n: number) => `${money(Math.abs(n))} ${n === 0 ? "" : (n > 0) === (data?.type === "Asset" || data?.type === "Expense") ? "Dr" : "Cr"}`;
  return (
    <>
      <PageHeader title="General ledger" subtitle={data ? tl("{company} · {from} to {to}", { company: `${data.code} · ${data.name}`, from: date(p.from), to: date(p.to) }) : tl("Choose an account")} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/ledger/${account}${query}&format=csv`} csvName="ledger.csv">
        <Field label="Account" broad>
          <select value={account} onChange={(e) => setAccount(e.target.value)}>
            <option value="">{tl("Select account…")}</option>
            {ACCOUNT_TYPES.map((t) => <optgroup key={t} label={tl(t)}>{ledgers.filter((a) => a.type === t).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</optgroup>)}
          </select>
        </Field>
        <Field label="Lines per page">
          <select value={pageSize} onChange={(e) => setPageSize(Number(e.target.value))}>
            {[100, 500, 1000, 5000].map((n) => <option key={n} value={n}>{n.toLocaleString("en-IN")}</option>)}
          </select>
        </Field>
      </ReportToolbar>
      <p className="muted small no-print">{tl("Downloads contain every line of the period, whatever page is shown: CSV and Excel up to 2,00,000 lines, PDF up to 20,000. A longer ledger is refused with a message (choose a shorter period), never cut short.")}</p>
      <Alert>{error}</Alert>
      <div className="card">
        {!account ? <Empty title="Select an account to see its ledger." /> : loading && !data ? <Loading /> : data && (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Date")}</th><th>{tl("Voucher")}</th><th>{tl("Narration")}</th><th>{tl("Source")}</th><th className="num">{tl("Debit")}</th><th className="num">{tl("Credit")}</th><th className="num">{tl("Balance")}</th></tr></thead>
            <tbody>
              {data.page === 1
                ? <tr className="group-row"><td>{date(data.from)}</td><td colSpan={5}>{tl("Opening balance")}</td><td className="num">{balLabel(data.openingBalance)}</td></tr>
                : <tr className="group-row"><td></td><td colSpan={5}>{tl("Brought forward from page")}{" "}{data.page - 1}</td><td className="num" data-testid="brought-forward">{balLabel(data.pageOpeningBalance)}</td></tr>}
              {data.entries.length === 0 && <tr><td colSpan={7} className="muted">{tl("No entries in this period.")}</td></tr>}
              {data.entries.map((e, i) => (
                <tr key={`${e.journalId}-${i}`}>
                  <td>{date(e.date)}</td>
                  <td className="mono"><Link href={`${c.path}/journals/${e.journalId}`}>{e.number}</Link></td>
                  <td>{e.narration}{e.description && <div className="muted small">{e.description}</div>}</td>
                  <td className="muted small">{tl(JOURNAL_SOURCE_LABEL[e.sourceType] ?? words(e.sourceType))}</td>
                  <td className="num">{moneyOrBlank(e.debit)}</td><td className="num">{moneyOrBlank(e.credit)}</td><td className="num">{balLabel(e.balance)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              {!last && <tr><td colSpan={6}>{tl("Carried forward to page")}{" "}{data.page + 1}</td><td className="num">{balLabel(data.pageClosingBalance)}</td></tr>}
              <tr><td colSpan={4}>{tl("Closing balance (whole period)")}</td><td className="num">{money(data.totalDebit)}</td><td className="num">{money(data.totalCredit)}</td><td className="num">{balLabel(data.closingBalance)}</td></tr>
            </tfoot>
          </table></div>
        )}
        {data && data.totalPages > 1 && (
          <div className="row gap-sm card-body no-print" role="navigation" aria-label={tl("Ledger pages")}>
            <Button disabled={page <= 1 || loading} onClick={() => setPage(page - 1)}>{tl("Previous page")}</Button>
            <span>{tl("Page {page} of {pages} · {lines} lines", { page: data.page, pages: data.totalPages, lines: data.totalLines.toLocaleString("en-IN") })}</span>
            <Button disabled={last || loading} onClick={() => setPage(page + 1)}>{tl("Next page")}</Button>
          </div>
        )}
      </div>
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Ledger /></Suspense>; }
