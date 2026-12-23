"use client";
import { useState } from "react";
import { useCompany } from "@/lib/company";
import { money, todayIso } from "@/lib/format";
import { useApi } from "@/lib/hooks";
import type { CostCentrePnlReport } from "@/lib/phase10Types";
import { ExportButtons } from "@/components/ExportButtons";
import { Alert, Badge, Field, Loading, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

function fyStart() {
  const d = new Date();
  const y = d.getMonth() >= 3 ? d.getFullYear() : d.getFullYear() - 1;
  return `${y}-04-01`;
}

export default function CostCentrePnlPage() {
  const tl = useT();
  const c = useCompany();
  const [from, setFrom] = useState(fyStart);
  const [to, setTo] = useState(todayIso);
  const [branchId, setBranchId] = useState("");
  const [costCentreId, setCostCentreId] = useState("");
  const qs = `from=${from}&to=${to}${branchId ? `&branchId=${branchId}` : ""}${costCentreId ? `&costCentreId=${costCentreId}` : ""}`;
  const path = `${c.base}/reports/cost-centres/profit-and-loss?${qs}`;
  const { data, loading, error } = useApi<CostCentrePnlReport>(path);

  return (
    <div className="stack">
      <PageHeader title="Cost centre & profit centre P&L" subtitle="SAP CO-style profitability analysis across cost and profit centres"
        actions={<ExportButtons path={path} name={`cost-centre-pnl_${from}_${to}`} />} />

      <div className="card"><div className="card-body row wrap gap">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <Field label="Branch">
          <select value={branchId} onChange={(e) => setBranchId(e.target.value)}>
            <option value="">{tl("All branches")}</option>
            {c.branches.map((b) => <option key={b.id} value={b.id}>{b.code} · {b.name}</option>)}
          </select>
        </Field>
        <Field label="Cost centre">
          <select value={costCentreId} onChange={(e) => setCostCentreId(e.target.value)}>
            <option value="">{tl("All cost centres")}</option>
            {c.costCentres.map((cc) => <option key={cc.id} value={cc.id}>{cc.code} · {cc.name}</option>)}
          </select>
        </Field>
      </div></div>

      {error && <Alert>{error}</Alert>}
      {loading ? <Loading /> : data && (
        <div className="stack">
          <div className="grid grid-4">
            <div className="stat card"><div className="stat-label">{tl("Total income")}</div><div className="stat-value">{money(data.totalIncome)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Total expenses")}</div><div className="stat-value">{money(data.totalExpense)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Net profit")}</div><div className="stat-value">{money(data.netProfit)}</div></div>
            <div className="stat card"><div className="stat-label">{tl("Centres with postings")}</div><div className="stat-value">{data.costCentres.length}</div></div>
          </div>

          <div className="card"><div className="table-wrap"><table className="table">
            <thead><tr><th>{tl("Code")}</th><th>{tl("Cost / Profit centre")}</th><th>{tl("Type")}</th><th className="num">{tl("Income")}</th><th className="num">{tl("Expense")}</th><th className="num">{tl("Net profit")}</th><th className="num">{tl("Margin %")}</th></tr></thead>
            <tbody>
              {data.costCentres.length === 0 ? <tr><td colSpan={7} className="muted">{tl("No posted income/expense entries in this period.")}</td></tr> : data.costCentres.map((cc) => (
                <tr key={cc.code}>
                  <td className="mono">{cc.code}</td>
                  <td>
                    <strong>{cc.code === "UNALLOC" ? tl(cc.name) : cc.name}</strong>
                    <div className="small muted">{cc.lines.map((l) => `${l.accountCode} ${l.accountName}: ${money(l.amount)}`).join(" · ")}</div>
                  </td>
                  <td><Badge tone={cc.isProfitCentre ? "good" : "neutral"}>{cc.isProfitCentre ? tl("Profit centre") : tl("Cost centre")}</Badge></td>
                  <td className="num">{money(cc.income)}</td>
                  <td className="num">{money(cc.expense)}</td>
                  <td className="num"><strong>{money(cc.netProfit)}</strong></td>
                  <td className="num">{cc.marginPercent !== null ? `${cc.marginPercent.toFixed(1)}%` : "—"}</td>
                </tr>
              ))}
            </tbody>
          </table></div></div>
        </div>
      )}
    </div>
  );
}
