"use client";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { ProfitCentreReport } from "@/lib/enterpriseP3Types";
import { ExportButtons } from "@/components/ExportButtons";
import { Alert, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

function fyStart() {
  const d = new Date();
  const y = d.getMonth() >= 3 ? d.getFullYear() : d.getFullYear() - 1;
  return `${y}-04-01`;
}

export default function ProfitCentrePnlPage() {
  const tl = useT();
  const c = useCompany();
  const [from, setFrom] = useState(fyStart);
  const [to, setTo] = useState(todayIso);
  const [branchId, setBranchId] = useState("");
  const path = `${c.base}/reports/profit-centres?from=${from}&to=${to}${branchId ? `&branchId=${branchId}` : ""}`;
  const { data, loading, error } = useApi<ProfitCentreReport>(path);
  return (
    <div className="stack">
      <PageHeader title="Profit centre P&L" subtitle="Income and expenses by profit centre, derived from the cost centre on each posting."
        actions={<ExportButtons path={path} name={`profit-centre-pnl_${from}_${to}`} />} />
      <div className="card"><div className="card-body row wrap gap">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch"><select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
          <option value="">{tl("All branches")}</option>{c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}</select></Field>
      </div></div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <>
        <div className="grid grid-3">
          <div className="stat card"><div className="stat-label">{tl("Income")}</div><div className="stat-value">{money(data.totalIncome)}</div></div>
          <div className="stat card"><div className="stat-label">{tl("Expenses")}</div><div className="stat-value">{money(data.totalExpense)}</div></div>
          <div className="stat card"><div className="stat-label">{tl("Net profit")}</div><div className="stat-value">{money(data.netProfit)}</div></div>
        </div>
        <div className="card"><div className="table-wrap"><table>
          <thead><tr><th>{tl("Profit centre")}</th><th>{tl("Cost centres")}</th><th className="num">{tl("Income")}</th><th className="num">{tl("Expense")}</th><th className="num">{tl("Net profit")}</th><th className="num">{tl("Margin %")}</th></tr></thead>
          <tbody>{data.profitCentres.length === 0 ? <tr><td colSpan={6} className="muted">{tl("No posted income or expense in this period.")}</td></tr> : data.profitCentres.map((p) => (
            <tr key={p.code}><td><span className="mono">{p.code}</span> · <strong>{p.code === "UNASSIGNED" ? tl(p.name) : p.name}</strong>
              <div className="small muted">{p.lines.map((l) => `${l.accountCode} ${l.accountName}: ${money(l.amount)}`).join(" · ")}</div></td>
              <td className="mono small">{p.costCentres.join(", ") || "—"}</td>
              <td className="num">{money(p.income)}</td><td className="num">{money(p.expense)}</td><td className="num"><strong>{money(p.netProfit)}</strong></td>
              <td className="num">{p.marginPercent === null ? "—" : `${p.marginPercent.toFixed(2)}%`}</td></tr>
          ))}</tbody>
          <tfoot><tr><td colSpan={2}>{tl("Total (agrees with the profit and loss statement)")}</td><td className="num">{money(data.totalIncome)}</td><td className="num">{money(data.totalExpense)}</td><td className="num"><strong>{money(data.netProfit)}</strong></td><td /></tr></tfoot>
        </table></div></div>
        <p className="muted small">{tl(data.method)}</p>
      </>}
    </div>
  );
}
