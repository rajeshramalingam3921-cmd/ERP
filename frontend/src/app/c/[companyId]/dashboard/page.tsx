"use client";
import Link from "next/link";
import { useMemo, useState } from "react";
import { qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { fyRange, money, date, rupees } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { Dashboard } from "@/lib/types";
import { Alert, Empty, Field, Loading, PageHeader, StatusBadge } from "@/components/ui";
import { TrendChart } from "@/components/TrendChart";

export default function DashboardPage() {
  const c = useCompany();
  const fy = useMemo(() => fyRange(c.company.financialYearStartMonth), [c.company.financialYearStartMonth]);
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const [branchId, setBranchId] = useState("");
  const { data, error, loading } = useApi<Dashboard>(c.has("reports.view") ? `${c.base}/reports/dashboard${qs({ from, to, branchId })}` : null);

  if (!c.has("reports.view")) return <><PageHeader title="Dashboard" /><Alert kind="info">Your role does not include financial reports.</Alert></>;

  const ledger = (code?: string) => {
    const a = c.accounts.find((x) => x.code === code);
    return a ? `${c.path}/reports/ledger?account=${a.id}&from=${from}&to=${to}` : undefined;
  };
  const Tile = ({ label, value, sub, href }: { label: string; value: number; sub?: string; href?: string }) => (
    <div className="card stat">
      <div className="stat-label">{label}</div>
      <div className="stat-value">{href ? <Link href={href} style={{ color: "inherit" }}>{rupees(value)}</Link> : <>{rupees(value)}</>}</div>
      {sub && <div className="stat-sub">{sub}</div>}
    </div>
  );

  return (
    <>
      <PageHeader title="Dashboard" subtitle={`${c.company.name} · figures from posted ledger entries`} />
      <div className="filters">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{c.membership.allBranches ? "All branches" : "My branches"}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && (
        <div className="stack">
          <div className="grid grid-3">
            <div className="card stat">
              <div className="stat-label">Net profit for the period</div>
              <div className={`hero ${data.netProfit < 0 ? "neg" : ""}`}>{rupees(data.netProfit)}</div>
              <div className="stat-sub">Income ₹{money(data.income)} − expenses ₹{money(data.expenses)} · <Link href={`${c.path}/reports/profit-and-loss?from=${from}&to=${to}`}>Profit &amp; loss</Link></div>
            </div>
            <div className="card stat">
              <div className="stat-label">Needs attention</div>
              <div className="row gap-lg" style={{ marginTop: 8 }}>
                <Link href={`${c.path}/journals?status=PendingApproval`}><div className="stat-value">{data.pendingApprovals}</div><div className="stat-sub">Pending approval</div></Link>
                <Link href={`${c.path}/journals?status=Draft`}><div className="stat-value">{data.drafts}</div><div className="stat-sub">Draft journals</div></Link>
              </div>
            </div>
          </div>
          <div className="grid grid-4">
            <Tile label="Cash in hand" value={data.cashBalance} sub={`As of ${date(to)}`} href={ledger("1110")} />
            <Tile label="Bank balances" value={data.bankBalance} sub={`As of ${date(to)}`} />
            <Tile label="Receivables" value={data.receivables} sub="Trade debtors" href={c.has("sales.view") ? `${c.path}/reports/customer-aging` : ledger("1130")} />
            <Tile label="Payables" value={data.payables} sub="Trade creditors" href={c.has("purchase.view") ? `${c.path}/reports/supplier-aging` : ledger("2110")} />
          </div>
          <div className="grid grid-3">
            <div className="card">
              <div className="card-head"><h2>Income and expenses by month</h2></div>
              <div className="card-body">
                {data.trend.every((t) => t.income === 0 && t.expenses === 0)
                  ? <Empty title="No income or expense postings in this period." />
                  : <TrendChart data={data.trend} />}
              </div>
            </div>
            <div className="card">
              <div className="card-head"><h2>Largest expenses</h2></div>
              {data.topExpenses.length === 0 ? <Empty title="No expenses posted." /> : (
                <table><tbody>
                  {data.topExpenses.map((e) => (
                    <tr key={e.accountId}><td><Link href={`${c.path}/reports/ledger?account=${e.accountId}&from=${from}&to=${to}`}>{e.name}</Link></td><td className="num">₹{money(e.amount)}</td></tr>
                  ))}
                </tbody></table>
              )}
            </div>
          </div>
          <div className="card">
            <div className="card-head"><h2>Recent journals</h2><Link href={`${c.path}/journals`}>View all</Link></div>
            {data.recent.length === 0 ? <Empty title="No journals yet." /> : (
              <div className="table-wrap"><table>
                <thead><tr><th>Date</th><th>Number</th><th>Narration</th><th>Status</th><th className="num">Amount</th></tr></thead>
                <tbody>{data.recent.map((j) => (
                  <tr key={j.id}><td>{date(j.date)}</td><td className="mono"><Link href={`${c.path}/journals/${j.id}`}>{j.number ?? "(draft)"}</Link></td><td>{j.narration}</td><td><StatusBadge status={j.status} /></td><td className="num">{money(j.amount)}</td></tr>
                ))}</tbody>
              </table></div>
            )}
          </div>
        </div>
      )}
    </>
  );
}
