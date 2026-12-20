"use client";
import Link from "next/link";
import { Suspense, useState } from "react";
import { useSearchParams } from "next/navigation";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, moneyOrBlank } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import { useReportParams } from "@/lib/useReportParams";
import type { CashBook } from "@/lib/types";
import { Alert, Empty, Field, Loading, PageHeader } from "@/components/ui";
import { ReportToolbar } from "@/components/ReportToolbar";

const bal = (n: number) => `${money(Math.abs(n))} ${n === 0 ? "" : n > 0 ? "Dr" : "Cr"}`;

function Book() {
  const c = useCompany();
  const p = useReportParams();
  const books = c.accounts.filter((a) => !a.isGroup && (a.subtype === "Cash" || a.subtype === "Bank"));
  const [account, setAccount] = useState(useSearchParams().get("account") ?? "");
  const query = qs({ from: p.from, to: p.to, branchId: p.branchId });
  const { data, error, loading } = useApi<CashBook>(account ? `${c.base}/reports/cash-book/${account}${query}` : null);
  const kind = data?.subtype === "Bank" ? "Bank" : "Cash";
  return (
    <>
      <PageHeader title="Cash and bank book" subtitle={data ? `${kind} book · ${data.code} · ${data.name} · ${date(p.from)} to ${date(p.to)}` : "Day-wise receipts, payments and running balance"} />
      <ReportToolbar from={p.from} to={p.to} branchId={p.branchId} onChange={p.set} csvPath={`${c.base}/reports/cash-book/${account}${query}&format=csv`} csvName="cash-book.csv">
        <Field label="Cash or bank account">
          <select value={account} onChange={(e) => setAccount(e.target.value)} style={{ minWidth: 260 }} aria-label="Cash or bank account">
            <option value="">Select account…</option>
            {["Cash", "Bank"].map((t) => <optgroup key={t} label={t}>{books.filter((a) => a.subtype === t).map((a) => <option key={a.id} value={a.id}>{a.code} · {a.name}</option>)}</optgroup>)}
          </select>
        </Field>
      </ReportToolbar>
      <p className="muted small no-print">Up to a year at a time. Receipts are debits to the account, payments are credits; particulars name the other accounts of each voucher.</p>
      <Alert>{error}</Alert>
      {data && data.negativeDays.length > 0 && (
        <Alert kind="warning">Cash went negative at the end of {data.negativeDays.length === 1 ? "one day" : `${data.negativeDays.length} days`}: {data.negativeDays.map(date).join(", ")}. Cash in hand cannot be below zero; check for missing receipts or wrongly posted payments.</Alert>
      )}
      <div className="card">
        {!account ? <Empty title="Select a cash or bank account to see its book." /> : loading && !data ? <Loading /> : data && (
          <div className="table-wrap"><table data-testid="cash-book">
            <thead><tr><th>Date</th><th>Voucher</th><th>Particulars</th><th>Narration</th><th className="num">Receipt</th><th className="num">Payment</th><th className="num">Balance</th></tr></thead>
            <tbody>
              <tr className="group-row"><td>{date(data.from)}</td><td colSpan={5}>Opening balance</td><td className="num">{bal(data.openingBalance)}</td></tr>
              {data.days.length === 0 && <tr><td colSpan={7} className="muted">No entries in this period.</td></tr>}
              {data.days.flatMap((d) => [
                ...d.entries.map((e, i) => (
                  <tr key={`${d.date}-${e.journalId}-${i}`}>
                    <td>{i === 0 ? date(d.date) : ""}</td>
                    <td className="mono">{e.number ? <Link href={`${c.path}/journals/${e.journalId}`}>{e.number}</Link> : "—"}</td>
                    <td>{e.particulars}</td>
                    <td className="muted small">{e.narration}</td>
                    <td className="num">{moneyOrBlank(e.receipt)}</td><td className="num">{moneyOrBlank(e.payment)}</td><td className="num">{bal(e.balance)}</td>
                  </tr>
                )),
                <tr key={`${d.date}-total`} className={`subtotal-row${d.closing < 0 && data.subtype === "Cash" ? " text-danger" : ""}`} data-testid={`day-${d.date}`}>
                  <td></td><td colSpan={3}>Day total · {date(d.date)}</td>
                  <td className="num">{money(d.receipts)}</td><td className="num">{money(d.payments)}</td><td className="num">{bal(d.closing)}</td>
                </tr>,
              ])}
            </tbody>
            <tfoot>
              <tr><td colSpan={4}>Closing balance</td><td className="num">{money(data.totalReceipts)}</td><td className="num">{money(data.totalPayments)}</td><td className="num" data-testid="closing">{bal(data.closingBalance)}</td></tr>
            </tfoot>
          </table></div>
        )}
      </div>
    </>
  );
}
export default function Page() { return <Suspense fallback={<Loading />}><Book /></Suspense>; }
