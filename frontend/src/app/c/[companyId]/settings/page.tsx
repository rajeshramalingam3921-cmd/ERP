"use client";
import { useState } from "react";
import { api } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import type { Branch, Company, CostCentre, Department, FinancialYear, Period } from "@/lib/types";
import { Alert, Badge, Button, Field, Loading, Modal, PageHeader, Tabs } from "@/components/ui";
import { CompanySecurityTab } from "@/components/security";
import { useT, rich } from "@/lib/i18n";

type Tab = "company" | "branches" | "departments" | "cost-centres" | "years" | "security";

export default function SettingsPage() {
  const tl = useT();
  const [tab, setTab] = useState<Tab>("company");
  return (
    <>
      <PageHeader title="Company setup" />
      <Tabs value={tab} onChange={setTab} tabs={[
        { id: "company", label: "Company" }, { id: "branches", label: "Branches" }, { id: "departments", label: "Departments" },
        { id: "cost-centres", label: "Cost centres" }, { id: "years", label: "Financial years & periods" }, { id: "security", label: "Security" },
      ]} />
      {tab === "company" && <CompanyTab />}
      {tab === "branches" && <BranchesTab />}
      {tab === "departments" && <SimpleTab<Department> kind="departments" perm="company.manage" title={tl("Departments")} />}
      {tab === "cost-centres" && <SimpleTab<CostCentre> kind="cost-centres" perm="accounts.manage" title={tl("Cost centres and profit centres")} profit />}
      {tab === "years" && <YearsTab />}
      {tab === "security" && <CompanySecurityTab />}
    </>
  );
}

function CompanyTab() {
  const tl = useT();
  const c = useCompany();
  const { reload } = useAuth();
  const [f, setF] = useState({ name: c.company.name, legalName: c.company.legalName ?? "", gstin: c.company.gstin ?? "", pan: c.company.pan ?? "",
    stateCode: c.company.stateCode ?? "", address: c.company.address ?? "", requireJournalApproval: c.company.requireJournalApproval,
    requirePurchaseApproval: c.company.requirePurchaseApproval, requirePaymentApproval: c.company.requirePaymentApproval, requireSalesOrderApproval: c.company.requireSalesOrderApproval,
    purchasePriceTolerancePercent: String(c.company.purchasePriceTolerancePercent ?? 0),
    inventoryValuationMethod: c.company.inventoryValuationMethod, requireStockAdjustmentApproval: c.company.requireStockAdjustmentApproval,
    hardStockReservations: !!c.company.hardStockReservations });
  const act = useAction();
  const [saved, setSaved] = useState(false);
  const can = c.has("company.manage");
  const save = () => {
    const tol = Number(f.purchasePriceTolerancePercent);
    if (!/^\d{1,3}(\.\d{1,2})?$/.test(f.purchasePriceTolerancePercent.trim()) || tol > 100) { act.setError(tl("Price tolerance must be 0–100 with at most 2 decimals.")); return; }
    return act.run(async () => {
    await api<Company>(c.base, { method: "PUT", body: { ...f, purchasePriceTolerancePercent: tol, legalName: f.legalName || null, gstin: f.gstin || null, pan: f.pan || null, stateCode: f.stateCode || null, address: f.address || null } });
    await Promise.all([c.reloadMasters(), reload()]);
    setSaved(true);
  });
  };
  return (
    <div className="card"><div className="card-body stack">
      <Alert>{act.error}</Alert>
      <Alert kind="success">{saved && tl("Company settings saved.")}</Alert>
      <fieldset disabled={!can} style={{ border: 0, padding: 0, margin: 0 }}>
        <div className="form-grid">
          <Field label="Code" hint="Cannot be changed"><input value={c.company.code} disabled /></Field>
          <Field label="Display name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} /></Field>
          <Field label="Legal name"><input value={f.legalName} onChange={(e) => setF({ ...f, legalName: e.target.value })} /></Field>
          <Field label="GSTIN"><input value={f.gstin} maxLength={15} onChange={(e) => setF({ ...f, gstin: e.target.value.toUpperCase() })} /></Field>
          <Field label="PAN"><input value={f.pan} maxLength={10} onChange={(e) => setF({ ...f, pan: e.target.value.toUpperCase() })} /></Field>
          <Field label="GST state code"><input value={f.stateCode} maxLength={2} onChange={(e) => setF({ ...f, stateCode: e.target.value })} /></Field>
          <Field label="Base currency"><input value={c.company.baseCurrency} disabled /></Field>
          <Field label="Address" wide><textarea value={f.address} onChange={(e) => setF({ ...f, address: e.target.value })} /></Field>
          <label className="check field wide"><input type="checkbox" checked={f.requireJournalApproval} onChange={(e) => setF({ ...f, requireJournalApproval: e.target.checked })} />{" "}{tl("Require maker-checker approval for journals")}</label>
          <label className="check field wide"><input type="checkbox" checked={f.requirePurchaseApproval} onChange={(e) => setF({ ...f, requirePurchaseApproval: e.target.checked })} />{" "}{tl("Require approval for purchase requisitions and orders")}</label>
          <label className="check field wide"><input type="checkbox" checked={f.requirePaymentApproval} onChange={(e) => setF({ ...f, requirePaymentApproval: e.target.checked })} />{" "}{tl("Require approval for supplier payments")}</label>
          <label className="check field wide"><input type="checkbox" checked={f.requireSalesOrderApproval} onChange={(e) => setF({ ...f, requireSalesOrderApproval: e.target.checked })} />{" "}{tl("Require approval for every sales order (orders over a customer's credit limit always need approval)")}</label>
          <Field label="Invoice price tolerance (%)" hint="Invoice rates within this % of the PO rate match automatically; others need approval.">
            <input inputMode="decimal" value={f.purchasePriceTolerancePercent} onChange={(e) => setF({ ...f, purchasePriceTolerancePercent: e.target.value })} />
          </Field>
          <Field label="Inventory valuation" hint="Fixed once any stock has moved, so that past costs stay consistent.">
            <select value={f.inventoryValuationMethod} onChange={(e) => setF({ ...f, inventoryValuationMethod: e.target.value as typeof f.inventoryValuationMethod })}>
              <option value="WeightedAverage">{tl("Weighted average cost")}</option><option value="Fifo">{tl("FIFO (first in, first out)")}</option>
            </select>
          </Field>
          <label className="check field wide"><input type="checkbox" checked={f.requireStockAdjustmentApproval} onChange={(e) => setF({ ...f, requireStockAdjustmentApproval: e.target.checked })} />{" "}{tl("Require a second person to approve stock adjustments (opening stock, counts, write-offs)")}</label>
          <label className="check field wide"><input type="checkbox" aria-label={tl("Hard stock reservations")} checked={f.hardStockReservations} onChange={(e) => setF({ ...f, hardStockReservations: e.target.checked })} />{" "}{tl("Hard stock reservations: approving a sales order reserves free stock in its branch, and other orders cannot dispatch it (switching off releases all reservations)")}</label>
        </div>
      </fieldset>
      {can && <div><Button variant="primary" busy={act.busy} onClick={() => void save()}>{tl("Save settings")}</Button></div>}
    </div></div>
  );
}

function BranchesTab() {
  const tl = useT();
  const c = useCompany();
  const [edit, setEdit] = useState<{ id: string | null; code: string; name: string; gstin: string; stateCode: string; address: string; isActive: boolean } | null>(null);
  const act = useAction();
  const can = c.has("company.manage");
  const save = () => edit && act.run(async () => {
    const body = { code: edit.code, name: edit.name, gstin: edit.gstin || null, stateCode: edit.stateCode || null, address: edit.address || null, isActive: edit.isActive };
    await api<Branch>(edit.id ? `${c.base}/branches/${edit.id}` : `${c.base}/branches`, { method: edit.id ? "PUT" : "POST", body });
    await c.reloadMasters(); setEdit(null);
  });
  return (
    <div className="card">
      <div className="card-head"><h2>{tl("Branches and locations")}</h2>{can && <Button variant="primary" onClick={() => { act.setError(null); setEdit({ id: null, code: "", name: "", gstin: "", stateCode: "", address: "", isActive: true }); }}>{tl("New branch")}</Button>}</div>
      <div className="table-wrap"><table>
        <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("GSTIN")}</th><th>{tl("State")}</th><th>{tl("Status")}</th><th /></tr></thead>
        <tbody>{c.branches.map((b) => (
          <tr key={b.id}><td className="mono">{b.code}</td><td>{b.name} {b.isHeadOffice && <Badge tone="info">{tl("Head office")}</Badge>}</td><td className="mono">{b.gstin}</td><td>{b.stateCode}</td>
            <td>{b.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge tone="bad">{tl("Inactive")}</Badge>}</td>
            <td className="num">{can && <Button variant="ghost" onClick={() => { act.setError(null); setEdit({ id: b.id, code: b.code, name: b.name, gstin: b.gstin ?? "", stateCode: b.stateCode ?? "", address: b.address ?? "", isActive: b.isActive }); }}>{tl("Edit")}</Button>}</td></tr>
        ))}</tbody>
      </table></div>
      <p className="muted small card-body">{tl("Each branch has its own document numbering, e.g. JV/HO/2026-27/000001.")}</p>
      <Modal title={edit?.id ? tl("Edit branch") : tl("New branch")} open={!!edit} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!edit?.code || !edit?.name} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {edit && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Code" hint="Up to 10 characters; used in document numbers"><input value={edit.code} maxLength={10} onChange={(e) => setEdit({ ...edit, code: e.target.value.toUpperCase() })} /></Field>
          <Field label="Name"><input value={edit.name} onChange={(e) => setEdit({ ...edit, name: e.target.value })} /></Field>
          <Field label="GSTIN"><input value={edit.gstin} maxLength={15} onChange={(e) => setEdit({ ...edit, gstin: e.target.value.toUpperCase() })} /></Field>
          <Field label="GST state code"><input value={edit.stateCode} maxLength={2} onChange={(e) => setEdit({ ...edit, stateCode: e.target.value })} /></Field>
          <Field label="Address" wide><textarea value={edit.address} onChange={(e) => setEdit({ ...edit, address: e.target.value })} /></Field>
          <label className="check"><input type="checkbox" checked={edit.isActive} onChange={(e) => setEdit({ ...edit, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div></>}
      </Modal>
    </div>
  );
}

function SimpleTab<T extends { id: string; code: string; name: string; isActive: boolean; isProfitCentre?: boolean; profitCentreId?: string | null }>({ kind, perm, title, profit }: { kind: string; perm: string; title: string; profit?: boolean }) {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<T[]>(`${c.base}/${kind}`);
  const [edit, setEdit] = useState<{ id: string | null; code: string; name: string; isActive: boolean; isProfitCentre: boolean; profitCentreId: string } | null>(null);
  const { data: pcs } = useApi<{ id: string; code: string; name: string; isActive: boolean }[]>(profit ? `${c.base}/profit-centres` : null);
  const pcName = (id?: string | null) => pcs?.find((p) => p.id === id)?.code ?? "—";
  const act = useAction();
  const can = c.has(perm);
  const save = () => edit && act.run(async () => {
    await api(edit.id ? `${c.base}/${kind}/${edit.id}` : `${c.base}/${kind}`, { method: edit.id ? "PUT" : "POST", body: { code: edit.code, name: edit.name, isActive: edit.isActive, isProfitCentre: edit.isProfitCentre, ...(profit ? { profitCentreId: edit.profitCentreId || null } : {}) } });
    await reload(); if (profit) await c.reloadMasters(); setEdit(null);
  });
  return (
    <div className="card">
      <div className="card-head"><h2>{title}</h2>{can && <Button variant="primary" onClick={() => { act.setError(null); setEdit({ id: null, code: "", name: "", isActive: true, isProfitCentre: false, profitCentreId: "" }); }}>{tl("Add")}</Button>}</div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : (
        <table>
          <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th>{profit && <><th>{tl("Kind")}</th><th>{tl("Profit centre")}</th></>}<th>{tl("Status")}</th><th /></tr></thead>
          <tbody>
            {data?.length === 0 && <tr><td colSpan={6} className="muted">{tl("None yet.")}</td></tr>}
            {data?.map((x) => (
              <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}</td>{profit && <><td>{x.isProfitCentre ? tl("Profit centre") : tl("Cost centre")}</td><td className="mono">{pcName(x.profitCentreId)}</td></>}
                <td>{x.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge tone="bad">{tl("Inactive")}</Badge>}</td>
                <td className="num">{can && <Button variant="ghost" onClick={() => { act.setError(null); setEdit({ id: x.id, code: x.code, name: x.name, isActive: x.isActive, isProfitCentre: !!x.isProfitCentre, profitCentreId: x.profitCentreId ?? "" }); }}>{tl("Edit")}</Button>}</td></tr>
            ))}
          </tbody>
        </table>
      )}
      <Modal title={edit?.id ? tl("Edit") : tl("Add")} open={!!edit} onClose={() => setEdit(null)}
        footer={<><Button onClick={() => setEdit(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} disabled={!edit?.code || !edit?.name} onClick={() => void save()}>{tl("Save")}</Button></>}>
        {edit && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Code"><input value={edit.code} maxLength={20} onChange={(e) => setEdit({ ...edit, code: e.target.value.toUpperCase() })} /></Field>
          <Field label="Name"><input value={edit.name} onChange={(e) => setEdit({ ...edit, name: e.target.value })} /></Field>
          {profit && <Field label="Reports to profit centre" hint="Profit centre P&L groups postings by this assignment.">
            <select value={edit.profitCentreId} onChange={(e) => setEdit({ ...edit, profitCentreId: e.target.value })}>
              <option value="">{tl("— none —")}</option>{pcs?.filter((p) => p.isActive || p.id === edit.profitCentreId).map((p) => <option key={p.id} value={p.id}>{p.code} · {p.name}</option>)}
            </select></Field>}
          {profit && <label className="check"><input type="checkbox" checked={edit.isProfitCentre} onChange={(e) => setEdit({ ...edit, isProfitCentre: e.target.checked })} />{" "}{tl("Profit centre")}</label>}
          <label className="check"><input type="checkbox" checked={edit.isActive} onChange={(e) => setEdit({ ...edit, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div></>}
      </Modal>
    </div>
  );
}

function YearsTab() {
  const tl = useT();
  const c = useCompany();
  const { data, error, loading, reload } = useApi<FinancialYear[]>(`${c.base}/financial-years`);
  const [create, setCreate] = useState<{ startDate: string; endDate: string } | null>(null);
  const [confirm, setConfirm] = useState<{ kind: "close" | "reopen" | "closeYear"; period?: Period; year?: FinancialYear } | null>(null);
  const act = useAction();

  const nextYear = () => {
    const last = data?.[0];
    if (!last) return { startDate: "", endDate: "" };
    const s = new Date(`${last.endDate}T00:00:00`); s.setDate(s.getDate() + 1);
    const e = new Date(s); e.setFullYear(e.getFullYear() + 1); e.setDate(e.getDate() - 1);
    const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
    return { startDate: iso(s), endDate: iso(e) };
  };
  const doConfirm = () => confirm && act.run(async () => {
    if (confirm.kind === "closeYear") await api(`${c.base}/financial-years/${confirm.year!.id}/close`, { method: "POST", body: {} });
    else await api(`${c.base}/periods/${confirm.period!.id}/${confirm.kind}`, { method: "POST", body: {} });
    await reload(); setConfirm(null);
  });

  return (
    <div className="stack">
      <Alert>{error}</Alert>
      {c.has("fy.manage") && <div><Button variant="primary" onClick={() => { act.setError(null); setCreate(nextYear()); }}>{tl("New financial year")}</Button></div>}
      {loading && !data ? <Loading /> : data?.map((fy) => (
        <div className="card" key={fy.id}>
          <div className="card-head">
            <h2>{tl("FY {code}", { code: fy.code })}{" "}<span className="muted small">({date(fy.startDate)} – {date(fy.endDate)})</span></h2>
            <div className="row gap-sm">{fy.status === "Open" ? <Badge tone="good">{tl("Open")}</Badge> : <Badge tone="bad">{tl("Closed")}</Badge>}
              {fy.status === "Open" && c.has("period.close") && c.has("fy.manage") && <Button variant="ghost" onClick={() => { act.setError(null); setConfirm({ kind: "closeYear", year: fy }); }}>{tl("Close year")}</Button>}</div>
          </div>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Period")}</th><th>{tl("From")}</th><th>{tl("To")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{fy.periods.map((p) => (
              <tr key={p.id}><td>{p.name}</td><td>{date(p.startDate)}</td><td>{date(p.endDate)}</td>
                <td>{p.status === "Open" ? <Badge tone="good">{tl("Open")}</Badge> : <Badge tone="neutral">{tl("🔒 Closed")}</Badge>}</td>
                <td className="num">{c.has("period.close") && fy.status === "Open" && (p.status === "Open"
                  ? <Button variant="ghost" onClick={() => { act.setError(null); setConfirm({ kind: "close", period: p }); }}>{tl("Close")}</Button>
                  : <Button variant="ghost" onClick={() => { act.setError(null); setConfirm({ kind: "reopen", period: p }); }}>{tl("Reopen")}</Button>)}</td></tr>
            ))}</tbody>
          </table></div>
        </div>
      ))}
      <Modal title="New financial year" open={!!create} onClose={() => setCreate(null)}
        footer={<><Button onClick={() => setCreate(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => {
          await api(`${c.base}/financial-years`, { method: "POST", body: create }); await reload(); setCreate(null);
        })}>{tl("Create")}</Button></>}>
        {create && <><Alert>{act.error}</Alert><div className="form-grid">
          <Field label="Start date"><input type="date" value={create.startDate} onChange={(e) => setCreate({ ...create, startDate: e.target.value })} /></Field>
          <Field label="End date"><input type="date" value={create.endDate} onChange={(e) => setCreate({ ...create, endDate: e.target.value })} /></Field>
        </div><p className="muted small">{tl("Monthly accounting periods are created automatically.")}</p></>}
      </Modal>
      <Modal title={confirm?.kind === "closeYear" ? tl("Close financial year") : confirm?.kind === "close" ? tl("Close period") : tl("Reopen period")} open={!!confirm} onClose={() => setConfirm(null)}
        footer={<><Button onClick={() => setConfirm(null)}>{tl("Cancel")}</Button><Button variant={confirm?.kind === "reopen" ? "primary" : "danger"} busy={act.busy} onClick={() => void doConfirm()}>{tl("Confirm")}</Button></>}>
        <Alert>{act.error}</Alert>
        {confirm?.kind === "close" && <p>{rich(tl("No journals can be posted into {name} after it is closed. It can be reopened by an authorised user while the year is open."), { name: <strong>{confirm.period?.name}</strong> })}</p>}
        {confirm?.kind === "reopen" && <p>{rich(tl("Reopening {name} allows postings into it again. This is recorded in the audit log."), { name: <strong>{confirm.period?.name}</strong> })}</p>}
        {confirm?.kind === "closeYear" && <p>{rich(tl("Closing FY {code} is permanent through the application. All periods must already be closed."), { code: <strong>{confirm.year?.code}</strong> })}</p>}
      </Modal>
    </div>
  );
}
