"use client";
import Link from "@/components/Link";
import { useState } from "react";
import { api } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, fyRange, money } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { ProjectProfitabilityReport, ProjectStatus, ProjectView } from "@/lib/phase12Types";
import type { Customer, Paged } from "@/lib/types";
import { Alert, Button, Field, Loading, Modal, PageHeader, StatusBadge } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

const today = () => new Date().toISOString().slice(0, 10);

export default function ProjectsPage() {
  const tl = useT();
  const c = useCompany();
  const def = fyRange(c.company.financialYearStartMonth);
  const [tab, setTab] = useState<"list" | "profitability">("list");
  const [from, setFrom] = useState(def.from);
  const [to, setTo] = useState(def.to);
  const { data: projects, loading, error, reload } = useApi<ProjectView[]>(`${c.base}/projects`);
  const { data: prof, reload: reloadProf } = useApi<ProjectProfitabilityReport>(
    tab === "profitability" ? `${c.base}/projects/profitability?from=${from}&to=${to}` : null
  );
  const { data: customers } = useApi<Paged<Customer>>(`${c.base}/customers?pageSize=200`);

  const [showNew, setShowNew] = useState(false);
  const [code, setCode] = useState("");
  const [name, setName] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [costCentreId, setCostCentreId] = useState("");
  const [status, setStatus] = useState<ProjectStatus>("Active");
  const [startDate, setStartDate] = useState(today());
  const [targetEndDate, setTargetEndDate] = useState("");
  const [contractValue, setContractValue] = useState("0");
  const [budgetCost, setBudgetCost] = useState("0");
  const [notes, setNotes] = useState("");

  const [msProject, setMsProject] = useState<ProjectView | null>(null);
  const [msTitle, setMsTitle] = useState("");
  const [msDue, setMsDue] = useState(today());
  const [msAmt, setMsAmt] = useState("0");
  const act = useAction();

  const saveProject = () => act.run(async () => {
    await api(`${c.base}/projects`, {
      method: "POST",
      body: {
        code: code || null, name, customerId: customerId || null, costCentreId: costCentreId || null,
        status, startDate, targetEndDate: targetEndDate || null,
        contractValue: Number(contractValue), budgetCost: Number(budgetCost), notes: notes || null,
      },
    });
    setShowNew(false); setCode(""); setName("");
    await reload();
  }, tl("Project created."));

  const addMilestone = () => act.run(async () => {
    if (!msProject) return;
    await api(`${c.base}/projects/${msProject.id}/milestones`, {
      method: "POST",
      body: { title: msTitle, dueDate: msDue, billingAmount: Number(msAmt), isCompleted: false },
    });
    setMsTitle(""); setMsAmt("0"); setMsProject(null);
    await reload();
    if (tab === "profitability") await reloadProf();
  }, tl("Milestone added."));

  const toggleMs = (projectId: string, milestoneId: string, isCompleted: boolean) => act.run(async () => {
    await api(`${c.base}/projects/${projectId}/milestones/${milestoneId}/toggle`, {
      method: "POST",
      body: { isCompleted },
    });
    await reload();
  });

  return (
    <>
      <PageHeader title="Projects & Job Costing" subtitle="Track turnkey projects, milestones, and live GL Cost-Centre profitability"
        actions={<>
          <Button variant={tab === "list" ? "primary" : "ghost"} onClick={() => setTab("list")}>{tl("Projects")}</Button>
          <Button variant={tab === "profitability" ? "primary" : "ghost"} onClick={() => setTab("profitability")}>{tl("Profitability P&L")}</Button>
          {c.has("company.manage") && <Button variant="primary" onClick={() => setShowNew(true)}>{tl("New Project")}</Button>}
        </>} />
      <Alert kind="error">{error ?? act.error}</Alert>
      <Alert kind="success">{act.notice}</Alert>

      {tab === "list" ? (
        loading && !projects ? <Loading /> : (
          <div className="card"><div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Project")}</th><th>{tl("Customer")}</th><th>{tl("Cost Centre")}</th><th>{tl("Start")}</th>
              <th className="num">{tl("Contract")}</th><th className="num">{tl("Budget")}</th><th>{tl("Milestones")}</th><th>{tl("Status")}</th><th></th></tr></thead>
            <tbody>
              {(projects ?? []).map((p) => (
                <tr key={p.id}>
                  <td className="mono">{p.code}</td>
                  <td>
                    <strong>{p.name}</strong>
                    {p.milestones.length > 0 && (
                      <div className="small muted" style={{ marginTop: 4 }}>
                        {p.milestones.map((m) => (
                          <div key={m.id}>
                            <label style={{ cursor: "pointer" }}>
                              <input type="checkbox" checked={m.isCompleted}
                                onChange={(e) => void toggleMs(p.id, m.id, e.target.checked)} />{" "}
                              {m.title} ({date(m.dueDate)} · {money(m.billingAmount)})
                            </label>
                          </div>
                        ))}
                      </div>
                    )}
                  </td>
                  <td>{p.customerName ?? "—"}</td>
                  <td className="mono">{p.costCentreCode ?? "—"}</td>
                  <td>{date(p.startDate)}</td>
                  <td className="num">{money(p.contractValue)}</td>
                  <td className="num">{money(p.budgetCost)}</td>
                  <td>{p.milestones.filter((m) => m.isCompleted).length}/{p.milestones.length}</td>
                  <td><StatusBadge status={p.status} /></td>
                  <td>
                    <Link className="btn btn-ghost" href={`${c.path}/projects/${p.id}`}>{tl("Workspace")}</Link>
                    <Link className="btn btn-ghost" href={`${c.path}/projects/${p.id}/wbs`}>{tl("WBS")}</Link>
                    {c.has("company.manage") && <Button variant="ghost" onClick={() => setMsProject(p)}>{tl("+ Milestone")}</Button>}
                  </td>
                </tr>
              ))}
              {(projects ?? []).length === 0 && <tr><td colSpan={10} className="muted">{tl("No projects yet.")}</td></tr>}
            </tbody>
          </table></div></div>
        )
      ) : (
        <>
          <div className="card" style={{ marginBottom: 16 }}><div className="card-body">
            <div className="grid grid-3" style={{ alignItems: "end" }}>
              <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
              <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
              <div><ExportButtons path={`${c.base}/projects/profitability?from=${from}&to=${to}`} name={`project-profitability_${from}_${to}`} /></div>
            </div>
          </div></div>
          {prof && (
            <div className="card"><div className="table-wrap"><table>
              <thead><tr><th>{tl("Code")}</th><th>{tl("Project")}</th><th>{tl("Cost Centre")}</th><th className="num">{tl("Contract")}</th><th className="num">{tl("Budget")}</th>
                <th className="num">{tl("Actual Rev")}</th><th className="num">{tl("Actual Cost")}</th><th className="num">{tl("Gross Margin")}</th>
                <th className="num">{tl("Margin %")}</th><th className="num">{tl("Budget Var")}</th></tr></thead>
              <tbody>
                {prof.rows.map((r) => (
                  <tr key={r.projectId}>
                    <td className="mono">{r.code}</td><td>{r.name}</td><td className="mono">{r.costCentreCode ?? "—"}</td>
                    <td className="num">{money(r.contractValue)}</td><td className="num">{money(r.budgetCost)}</td>
                    <td className="num">{money(r.actualRevenue)}</td><td className="num">{money(r.actualCost)}</td>
                    <td className="num"><strong>{money(r.grossMargin)}</strong></td>
                    <td className="num">{r.marginPercent != null ? `${r.marginPercent.toFixed(1)}%` : "—"}</td>
                    <td className="num">{money(r.budgetVariance)}</td>
                  </tr>
                ))}
                {prof.rows.length > 0 && (
                  <tr style={{ fontWeight: 700 }}>
                    <td colSpan={3}>{tl("TOTAL")}</td>
                    <td className="num">{money(prof.totalContractValue)}</td><td className="num">{money(prof.totalBudgetCost)}</td>
                    <td className="num">{money(prof.totalActualRevenue)}</td><td className="num">{money(prof.totalActualCost)}</td>
                    <td className="num">{money(prof.totalGrossMargin)}</td><td colSpan={2}></td>
                  </tr>
                )}
              </tbody>
            </table></div></div>
          )}
        </>
      )}

      <Modal open={showNew} title="New Project / Job" onClose={() => setShowNew(false)}>
        <div className="grid grid-2">
          <Field label="Project Code"><input value={code} onChange={(e) => setCode(e.target.value)} placeholder={tl("Auto if blank")} /></Field>
          <Field label="Project Name" required><input value={name} onChange={(e) => setName(e.target.value)} /></Field>
          <Field label="Customer">
            <select value={customerId} onChange={(e) => setCustomerId(e.target.value)}>
              <option value="">{tl("None (internal project)")}</option>
              {(customers?.items ?? []).map((x) => <option key={x.id} value={x.id}>{x.code} · {x.name}</option>)}
            </select>
          </Field>
          <Field label="Linked Cost Centre (for GL P&L)">
            <select value={costCentreId} onChange={(e) => setCostCentreId(e.target.value)}>
              <option value="">{tl("Select cost centre…")}</option>
              {c.costCentres.map((cc) => <option key={cc.id} value={cc.id}>{cc.code} · {cc.name}</option>)}
            </select>
          </Field>
          <Field label="Start Date"><input type="date" value={startDate} onChange={(e) => setStartDate(e.target.value)} /></Field>
          <Field label="Target End Date"><input type="date" value={targetEndDate} onChange={(e) => setTargetEndDate(e.target.value)} /></Field>
          <Field label="Contract Value (₹)"><input type="number" step="0.01" value={contractValue} onChange={(e) => setContractValue(e.target.value)} /></Field>
          <Field label="Budget Cost (₹)"><input type="number" step="0.01" value={budgetCost} onChange={(e) => setBudgetCost(e.target.value)} /></Field>
          <Field label="Status">
            <select value={status} onChange={(e) => setStatus(e.target.value as ProjectStatus)}>
              <option value="Planned">{tl("Planned")}</option><option value="Active">{tl("Active")}</option>
              <option value="OnHold">{tl("On Hold")}</option><option value="Completed">{tl("Completed")}</option>
            </select>
          </Field>
        </div>
        <Field label="Notes"><input value={notes} onChange={(e) => setNotes(e.target.value)} /></Field>
        <div className="btn-row" style={{ marginTop: 12 }}>
          <Button variant="primary" busy={act.busy} disabled={!name.trim()} onClick={() => void saveProject()}>{tl("Save Project")}</Button>
          <Button variant="ghost" onClick={() => setShowNew(false)}>{tl("Cancel")}</Button>
        </div>
      </Modal>

      <Modal open={!!msProject} title={tl("Add Milestone · {code}", { code: msProject?.code ?? "" })} onClose={() => setMsProject(null)}>
        <Field label="Milestone Title" required><input value={msTitle} onChange={(e) => setMsTitle(e.target.value)} /></Field>
        <div className="grid grid-2">
          <Field label="Due Date"><input type="date" value={msDue} onChange={(e) => setMsDue(e.target.value)} /></Field>
          <Field label="Billing Amount (₹)"><input type="number" step="0.01" value={msAmt} onChange={(e) => setMsAmt(e.target.value)} /></Field>
        </div>
        <div className="btn-row" style={{ marginTop: 12 }}>
          <Button variant="primary" busy={act.busy} disabled={!msTitle.trim()} onClick={() => void addMilestone()}>{tl("Add Milestone")}</Button>
          <Button variant="ghost" onClick={() => setMsProject(null)}>{tl("Cancel")}</Button>
        </div>
      </Modal>
    </>
  );
}
