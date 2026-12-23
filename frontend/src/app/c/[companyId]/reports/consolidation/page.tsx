"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { fyRange, money } from "@/lib/format";
import { useAction } from "@/lib/hooks";
import type { ConsolidationReport } from "@/lib/phase12Types";
import { Alert, Button, Field, PageHeader } from "@/components/ui";
import { useT } from "@/lib/i18n";

type ElimRow = { accountCode: string; amount: string; description: string };

export default function ConsolidationPage() {
  const tl = useT();
  const { me } = useAuth();
  const c = useCompany();
  const def = fyRange(c.company.financialYearStartMonth);
  const eligible = (me?.companies ?? []).filter((co) => co.permissions.includes("reports.view"));

  const [selected, setSelected] = useState<string[]>(eligible.map((co) => co.id));
  const [reportType, setReportType] = useState<"ProfitAndLoss" | "BalanceSheet" | "TrialBalance">("ProfitAndLoss");
  const [from, setFrom] = useState(def.from);
  const [to, setTo] = useState(def.to);
  const [elims, setElims] = useState<ElimRow[]>([]);
  const [report, setReport] = useState<ConsolidationReport | null>(null);
  const act = useAction();

  const toggleCompany = (id: string) =>
    setSelected((prev) => (prev.includes(id) ? prev.filter((x) => x !== id) : [...prev, id]));

  const run = () => act.run(async () => {
    const r = await api<ConsolidationReport>("/api/v1/consolidation", {
      method: "POST",
      body: {
        companyIds: selected, reportType, from, to,
        eliminations: elims.filter((e) => e.accountCode.trim() && Number(e.amount) !== 0)
          .map((e) => ({ accountCode: e.accountCode.trim(), amount: Number(e.amount), description: e.description || null })),
      },
    });
    setReport(r);
  });

  return (
    <>
      <PageHeader title="Multi-Company Consolidation" subtitle="SAP Group Reporting · Consolidated Financial Statements with Inter-Company Eliminations" />
      <Alert kind="error">{act.error}</Alert>

      <div className="card" style={{ marginBottom: 16 }}>
        <div className="card-body">
          <div className="grid grid-4">
            <Field label="Statement">
              <select value={reportType} onChange={(e) => setReportType(e.target.value as "ProfitAndLoss" | "BalanceSheet" | "TrialBalance")}>
                <option value="ProfitAndLoss">{tl("Consolidated Profit & Loss")}</option>
                <option value="BalanceSheet">{tl("Consolidated Balance Sheet")}</option>
                <option value="TrialBalance">{tl("Consolidated Trial Balance")}</option>
              </select>
            </Field>
            <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
            <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
            <div style={{ alignSelf: "end" }}>
              <Button variant="primary" busy={act.busy} disabled={selected.length === 0} onClick={() => void run()}>
                {tl("Run Consolidation (")}{selected.length})
              </Button>
            </div>
          </div>

          <div style={{ marginTop: 12 }}>
            <div className="muted small" style={{ marginBottom: 6 }}>{tl("Companies included (requires reports.view access):")}</div>
            <div style={{ display: "flex", flexWrap: "wrap", gap: 12 }}>
              {eligible.map((co) => (
                <label key={co.id} style={{ display: "flex", gap: 6, alignItems: "center" }}>
                  <input type="checkbox" checked={selected.includes(co.id)} onChange={() => toggleCompany(co.id)} />
                  <span><strong>{co.code}</strong> · {co.name}</span>
                </label>
              ))}
            </div>
          </div>

          <div style={{ marginTop: 14 }}>
            <div className="btn-row" style={{ marginBottom: 8 }}>
              <strong className="small">{tl("Inter-Company Eliminations (optional)")}</strong>
              <Button variant="ghost" onClick={() => setElims((p) => [...p, { accountCode: "", amount: "0", description: "" }])}>
                {tl("+ Add Elimination")}
              </Button>
            </div>
            {elims.map((e, i) => (
              <div key={i} className="grid grid-4" style={{ marginBottom: 6 }}>
                <input placeholder={tl("Account code (e.g. 4100)")} value={e.accountCode}
                  onChange={(ev) => setElims((p) => p.map((x, idx) => idx === i ? { ...x, accountCode: ev.target.value } : x))} />
                <input type="number" step="0.01" placeholder={tl("Adjustment (e.g. -25000)")} value={e.amount}
                  onChange={(ev) => setElims((p) => p.map((x, idx) => idx === i ? { ...x, amount: ev.target.value } : x))} />
                <input placeholder={tl("Description")} value={e.description}
                  onChange={(ev) => setElims((p) => p.map((x, idx) => idx === i ? { ...x, description: ev.target.value } : x))} />
                <Button variant="ghost" onClick={() => setElims((p) => p.filter((_, idx) => idx !== i))}>{tl("Remove")}</Button>
              </div>
            ))}
          </div>
        </div>
      </div>

      {report && (
        <>
          <div className="grid grid-3" style={{ marginBottom: 16 }}>
            {report.reportType === "BalanceSheet" ? (
              <>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Consolidated Assets")}</div><strong>{money(report.totalAssets)}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Consolidated Liab + Equity")}</div><strong>{money(report.totalLiabilitiesAndEquity)}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Current Period Profit")}</div><strong>{money(report.netProfit)}</strong></div></div>
              </>
            ) : (
              <>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Consolidated Income")}</div><strong>{money(report.totalIncome)}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Consolidated Expense")}</div><strong>{money(report.totalExpense)}</strong></div></div>
                <div className="card"><div className="card-body"><div className="muted small">{tl("Consolidated Net Profit")}</div><strong>{money(report.netProfit)}</strong></div></div>
              </>
            )}
          </div>

          <div className="card"><div className="table-wrap"><table>
            <thead>
              <tr>
                <th>{tl("Code")}</th><th>{tl("Account")}</th><th>{tl("Type")}</th>
                {report.companies.map((co) => <th key={co.id} className="num">{co.code}</th>)}
                <th className="num">{tl("Combined")}</th><th className="num">{tl("Elimination")}</th><th className="num">{tl("Consolidated Net")}</th>
              </tr>
            </thead>
            <tbody>
              {report.rows.map((r) => (
                <tr key={r.accountCode}>
                  <td className="mono">{r.accountCode}</td><td>{r.accountName}</td><td>{tl(r.type)}</td>
                  {report.companies.map((co) => <td key={co.id} className="num">{money(r.byCompany[co.id] ?? 0)}</td>)}
                  <td className="num">{money(r.combinedTotal)}</td>
                  <td className="num">{r.elimination !== 0 ? money(r.elimination) : "—"}</td>
                  <td className="num"><strong>{money(r.consolidatedNet)}</strong></td>
                </tr>
              ))}
              {report.rows.length === 0 && <tr><td colSpan={report.companies.length + 6} className="muted">{tl("No posted activity in the selected period.")}</td></tr>}
            </tbody>
          </table></div></div>
        </>
      )}
    </>
  );
}
