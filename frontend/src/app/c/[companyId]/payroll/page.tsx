"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useAuth } from "@/lib/auth";
import { useCompany } from "@/lib/company";
import { date, fyRange, money, parseAmount, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import {
  monthLabel, type Advance, type PayCalculation, type PayComponent, type PayComponentKind, type PayrollRun, type PayrollRunListItem,
  type PayrollSettings, type Reimbursement,
} from "@/lib/hrTypes";
import { CALC_LABEL, EmployeeSelect, KIND_LABEL, MonthField, previousMonthStart, useEmployees } from "@/components/hr";
import { AccountSelect, JournalLink, ReasonModal } from "@/components/purchasing";
import { Alert, Badge, Button, Empty, Field, Loading, Modal, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { ExportButtons } from "@/components/ExportButtons";
import { useT } from "@/lib/i18n";

type Tab = "runs" | "components" | "advances" | "claims" | "summary" | "settings";

export default function PayrollPage() {
  const c = useCompany();
  const [tab, setTab] = useState<Tab>("runs");
  const tabs: { id: Tab; label: string }[] = [
    { id: "runs", label: "Payroll runs" }, { id: "components", label: "Pay components" }, { id: "advances", label: "Advances" },
    { id: "claims", label: "Reimbursements" }, { id: "summary", label: "Summary" },
  ];
  if (c.has("payroll.manage")) tabs.push({ id: "settings", label: "Settings" });
  return (
    <>
      <PageHeader title="Payroll" subtitle="Monthly payroll from locked attendance and salary structures. Prepared by one person, approved by another, posted once." />
      <Tabs tabs={tabs} value={tab} onChange={setTab} />
      {tab === "runs" && <Runs />}
      {tab === "components" && <Components />}
      {tab === "advances" && <Advances />}
      {tab === "claims" && <Claims />}
      {tab === "summary" && <Summary />}
      {tab === "settings" && <Settings />}
    </>
  );
}

function Runs() {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error } = useApi<PayrollRunListItem[]>(`${c.base}/payroll-runs`);
  const [month, setMonth] = useState(previousMonthStart());
  const [key] = useState(newIdempotencyKey);
  const act = useAction();
  const create = () => void act.run(async () => {
    const r = await api<PayrollRun>(`${c.base}/payroll-runs`, { method: "POST", body: { month }, headers: { "Idempotency-Key": `${key}-${month}` } });
    router.push(`${c.path}/payroll/${r.id}`);
  });
  return (
    <>
      {c.has("payroll.manage") && <div className="filters">
        <MonthField value={month} onChange={setMonth} />
        <Button variant="primary" busy={act.busy} onClick={create}>{tl("Prepare payroll")}</Button>
      </div>}
      <Alert>{error ?? act.error}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.length === 0 ? <Empty title="No payroll runs yet.">{tl("Lock the month's attendance first, then prepare payroll.")}</Empty> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Month")}</th><th>{tl("Status")}</th><th className="num">{tl("Employees")}</th><th className="num">{tl("Gross")}</th><th className="num">{tl("Net pay")}</th></tr></thead>
            <tbody>{data.map((r) => (
              <tr key={r.id}><td><Link href={`${c.path}/payroll/${r.id}`}>{monthLabel(r.month)}</Link></td><td><StatusBadge status={r.status} /></td>
                <td className="num">{r.employees}</td><td className="num">{money(r.gross)}</td><td className="num">{money(r.net)}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
    </>
  );
}

type RateRow = { effectiveFrom: string; rate: string; baseCeiling: string; maxAmount: string; eligibleGrossLimit: string };
type SlabRow = { effectiveFrom: string; stateCode: string; minGross: string; maxGross: string; amount: string };
type CompForm = {
  code: string; name: string; kind: PayComponentKind; calculation: PayCalculation; prorate: boolean; roundToRupee: boolean; expenseAccountId: string;
  payableAccountId: string; displayOrder: string; isActive: boolean; baseComponentIds: string[]; rates: RateRow[]; slabs: SlabRow[];
};
const str = (n: number | null | undefined) => (n === null || n === undefined ? "" : String(n));

function Components() {
  const tl = useT();
  const c = useCompany();
  const { data, error, reload } = useApi<PayComponent[]>(`${c.base}/pay-components`);
  const [editing, setEditing] = useState<PayComponent | "new" | null>(null);
  const blank: CompForm = { code: "", name: "", kind: "Earning", calculation: "Fixed", prorate: true, roundToRupee: true, expenseAccountId: "", payableAccountId: "",
    displayOrder: "0", isActive: true, baseComponentIds: [], rates: [], slabs: [] };
  const [f, setF] = useState<CompForm>(blank);
  const act = useAction();
  const canManage = c.has("payroll.manage");
  const ledgers = (type: string) => c.accounts.filter((a) => !a.isGroup && a.isActive && a.type === type);
  const open = (x: PayComponent | "new") => {
    act.setError(null); setEditing(x);
    setF(x === "new" ? blank : {
      code: x.code, name: x.name, kind: x.kind, calculation: x.calculation, prorate: x.prorate, roundToRupee: x.roundToRupee, expenseAccountId: x.expenseAccountId ?? "",
      payableAccountId: x.payableAccountId ?? "", displayOrder: String(x.displayOrder), isActive: x.isActive, baseComponentIds: x.baseComponentIds,
      rates: x.rates.map((r) => ({ effectiveFrom: r.effectiveFrom, rate: str(r.rate), baseCeiling: str(r.baseCeiling), maxAmount: str(r.maxAmount), eligibleGrossLimit: str(r.eligibleGrossLimit) })),
      slabs: x.slabs.map((s) => ({ effectiveFrom: s.effectiveFrom, stateCode: s.stateCode ?? "", minGross: str(s.minGross), maxGross: str(s.maxGross), amount: str(s.amount) })),
    });
  };
  const num = (s: string) => (s.trim() === "" ? null : Number(s.replace(/,/g, "")));
  const save = () => {
    const body = {
      code: f.code.trim(), name: f.name.trim(), kind: f.kind, calculation: f.calculation, prorate: f.prorate, roundToRupee: f.roundToRupee,
      expenseAccountId: f.expenseAccountId || null, payableAccountId: f.payableAccountId || null, displayOrder: Number(f.displayOrder) || 0, isActive: f.isActive,
      baseComponentIds: f.calculation === "PercentOfBase" ? f.baseComponentIds : [],
      rates: f.calculation === "PercentOfBase" ? f.rates.map((r) => ({ effectiveFrom: r.effectiveFrom, rate: num(r.rate), baseCeiling: num(r.baseCeiling), maxAmount: num(r.maxAmount), eligibleGrossLimit: num(r.eligibleGrossLimit) })) : [],
      slabs: f.calculation === "Slab" ? f.slabs.map((s) => ({ effectiveFrom: s.effectiveFrom, stateCode: s.stateCode.trim() || null, minGross: num(s.minGross) ?? 0, maxGross: num(s.maxGross), amount: num(s.amount) ?? 0 })) : [],
    };
    if ([...body.rates.map((r) => r.rate), ...body.rates.flatMap((r) => [r.baseCeiling, r.maxAmount, r.eligibleGrossLimit]), ...body.slabs.flatMap((s) => [s.minGross, s.maxGross, s.amount])]
      .some((v) => v !== null && !Number.isFinite(v))) { act.setError(tl("Rates and amounts must be numbers.")); return; }
    void act.run(async () => {
      if (editing === "new") await api(`${c.base}/pay-components`, { method: "POST", body });
      else if (editing) await api(`${c.base}/pay-components/${editing.id}`, { method: "PUT", body });
      setEditing(null); await reload();
    });
  };
  const others = (data ?? []).filter((x) => editing === "new" || x.id !== (editing as PayComponent | null)?.id);
  return (
    <>
      <Alert kind="info">{tl("No statutory rates are built in. Enter each contribution or tax rate your company must apply, with the date it takes effect, and have it checked against the current rules.")}</Alert>
      <Alert>{error}</Alert>
      <div className="card">
        <div className="card-head"><h2>{tl("Pay components")}</h2>{canManage && <Button variant="primary" onClick={() => open("new")}>{tl("New component")}</Button>}</div>
        {!data ? <Loading /> : data.length === 0 ? <Empty title="No pay components yet." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Code")}</th><th>{tl("Name")}</th><th>{tl("Type")}</th><th>{tl("Calculation")}</th><th>{tl("Current setting")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{data.map((x) => {
              const rate = [...x.rates].sort((a, b) => b.effectiveFrom.localeCompare(a.effectiveFrom)).find((r) => r.effectiveFrom <= todayIso());
              return (
                <tr key={x.id}><td className="mono">{x.code}</td><td>{x.name}</td><td>{tl(KIND_LABEL[x.kind])}</td><td>{tl(CALC_LABEL[x.calculation])}</td>
                  <td>{x.calculation === "PercentOfBase" ? (rate ? tl("{rate}% from {effectiveFrom}", { rate: rate.rate, effectiveFrom: date(rate.effectiveFrom) }) : <span className="muted">{tl("No rate in force")}</span>)
                    : x.calculation === "Slab" ? tl("{length} slab(s)", { length: x.slabs.length }) : <span className="muted">{tl("Per employee")}</span>}</td>
                  <td>{x.isActive ? <Badge tone="good">{tl("Active")}</Badge> : <Badge>{tl("Inactive")}</Badge>}</td>
                  <td>{canManage && <Button variant="ghost" onClick={() => open(x)}>{tl("Edit")}</Button>}</td></tr>
              );
            })}</tbody>
          </table></div>
        )}
      </div>
      <Modal title={editing === "new" ? tl("New pay component") : tl("Edit pay component")} open={editing !== null} onClose={() => setEditing(null)} size="lg"
        footer={<><Button onClick={() => setEditing(null)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <Field label="Component code"><input value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} maxLength={20} /></Field>
          <Field label="Component name"><input value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} maxLength={200} /></Field>
          <Field label="Type"><select value={f.kind} onChange={(e) => setF({ ...f, kind: e.target.value as PayComponentKind })}>
            {(["Earning", "Deduction", "EmployerContribution"] as const).map((k) => <option key={k} value={k}>{tl(KIND_LABEL[k])}</option>)}</select></Field>
          <Field label="Calculation"><select value={f.calculation} onChange={(e) => setF({ ...f, calculation: e.target.value as PayCalculation })}>
            {(["Fixed", "PercentOfBase", "Slab"] as const).map((k) => <option key={k} value={k}>{tl(CALC_LABEL[k])}</option>)}</select></Field>
          {f.kind !== "Deduction" && <AccountSelect label={tl("Expense ledger")} value={f.expenseAccountId} onChange={(v) => setF({ ...f, expenseAccountId: v })} accounts={ledgers("Expense")} />}
          {f.kind !== "Earning" && <AccountSelect label={tl("Payable ledger")} value={f.payableAccountId} onChange={(v) => setF({ ...f, payableAccountId: v })} accounts={ledgers("Liability")} />}
          <Field label="Display order"><input value={f.displayOrder} onChange={(e) => setF({ ...f, displayOrder: e.target.value })} inputMode="numeric" /></Field>
          <label className="check"><input type="checkbox" checked={f.prorate} onChange={(e) => setF({ ...f, prorate: e.target.checked })} />{" "}{tl("Reduce for loss-of-pay days")}</label>
          <label className="check"><input type="checkbox" checked={f.roundToRupee} onChange={(e) => setF({ ...f, roundToRupee: e.target.checked })} />{" "}{tl("Round to the rupee")}</label>
          <label className="check"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{" "}{tl("Active")}</label>
        </div>
        {f.calculation === "PercentOfBase" && <>
          <h3>{tl("Percentage of")}</h3>
          <div className="row gap" style={{ flexWrap: "wrap" }}>{others.map((o) => (
            <label key={o.id} className="check"><input type="checkbox" checked={f.baseComponentIds.includes(o.id)}
              onChange={(e) => setF({ ...f, baseComponentIds: e.target.checked ? [...f.baseComponentIds, o.id] : f.baseComponentIds.filter((x) => x !== o.id) })} /> {o.code}</label>))}</div>
          <h3>{tl("Rates by effective date")}</h3>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("From")}</th><th>{tl("Rate %")}</th><th>{tl("Base ceiling")}</th><th>{tl("Maximum amount")}</th><th>{tl("Only if gross up to")}</th><th /></tr></thead>
            <tbody>{f.rates.map((r, i) => {
              const set = (k: keyof RateRow) => (e: React.ChangeEvent<HTMLInputElement>) => setF({ ...f, rates: f.rates.map((x, j) => j === i ? { ...x, [k]: e.target.value } : x) });
              return <tr key={i}>
                <td><input type="date" aria-label={tl("Rate {n} from", { n: i + 1 })} value={r.effectiveFrom} onChange={set("effectiveFrom")} /></td>
                <td><input aria-label={tl("Rate {n} percent", { n: i + 1 })} value={r.rate} onChange={set("rate")} inputMode="decimal" /></td>
                <td><input aria-label={tl("Rate {n} base ceiling", { n: i + 1 })} value={r.baseCeiling} onChange={set("baseCeiling")} inputMode="decimal" /></td>
                <td><input aria-label={tl("Rate {n} maximum", { n: i + 1 })} value={r.maxAmount} onChange={set("maxAmount")} inputMode="decimal" /></td>
                <td><input aria-label={tl("Rate {n} gross limit", { n: i + 1 })} value={r.eligibleGrossLimit} onChange={set("eligibleGrossLimit")} inputMode="decimal" /></td>
                <td><Button variant="ghost" onClick={() => setF({ ...f, rates: f.rates.filter((_, j) => j !== i) })}>{tl("Remove")}</Button></td></tr>;
            })}</tbody>
          </table></div>
          <Button onClick={() => setF({ ...f, rates: [...f.rates, { effectiveFrom: todayIso().slice(0, 8) + "01", rate: "", baseCeiling: "", maxAmount: "", eligibleGrossLimit: "" }] })}>{tl("Add rate")}</Button>
        </>}
        {f.calculation === "Slab" && <>
          <h3>{tl("Slabs by monthly gross")}</h3>
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("From")}</th><th>{tl("State code")}</th><th>{tl("Gross from")}</th><th>{tl("Gross up to")}</th><th>{tl("Amount")}</th><th /></tr></thead>
            <tbody>{f.slabs.map((s, i) => {
              const set = (k: keyof SlabRow) => (e: React.ChangeEvent<HTMLInputElement>) => setF({ ...f, slabs: f.slabs.map((x, j) => j === i ? { ...x, [k]: e.target.value } : x) });
              return <tr key={i}>
                <td><input type="date" aria-label={tl("Slab {n} from", { n: i + 1 })} value={s.effectiveFrom} onChange={set("effectiveFrom")} /></td>
                <td><input aria-label={tl("Slab {n} state", { n: i + 1 })} value={s.stateCode} onChange={set("stateCode")} maxLength={2} placeholder={tl("All")} /></td>
                <td><input aria-label={tl("Slab {n} gross from", { n: i + 1 })} value={s.minGross} onChange={set("minGross")} inputMode="decimal" /></td>
                <td><input aria-label={tl("Slab {n} gross to", { n: i + 1 })} value={s.maxGross} onChange={set("maxGross")} inputMode="decimal" placeholder={tl("No limit")} /></td>
                <td><input aria-label={tl("Slab {n} amount", { n: i + 1 })} value={s.amount} onChange={set("amount")} inputMode="decimal" /></td>
                <td><Button variant="ghost" onClick={() => setF({ ...f, slabs: f.slabs.filter((_, j) => j !== i) })}>{tl("Remove")}</Button></td></tr>;
            })}</tbody>
          </table></div>
          <Button onClick={() => setF({ ...f, slabs: [...f.slabs, { effectiveFrom: todayIso().slice(0, 8) + "01", stateCode: "", minGross: "0", maxGross: "", amount: "" }] })}>{tl("Add slab")}</Button>
        </>}
      </Modal>
    </>
  );
}

function Advances() {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const [status, setStatus] = useState("");
  const { data, error, reload } = useApi<Advance[]>(`${c.base}/employee-advances${qs({ status })}`);
  const employees = useEmployees();
  const [adding, setAdding] = useState(false);
  const [rejecting, setRejecting] = useState<Advance | null>(null);
  const [key, setKey] = useState(newIdempotencyKey);
  const [f, setF] = useState({ employeeId: "", advanceDate: todayIso(), amount: "", paidFromAccountId: "", monthlyRecovery: "", recoverFrom: todayIso().slice(0, 8) + "01", notes: "" });
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const banks = c.accounts.filter((a) => !a.isGroup && a.isActive && (a.subtype === "Bank" || a.subtype === "Cash"));
  const decide = (a: Advance, action: string, note?: string) => void act.run(async () => {
    await api(`${c.base}/employee-advances/${a.id}/${action}`, { method: "POST", body: { note: note ?? null } });
    setRejecting(null); setNotice(action === "approve" ? tl("Advance approved and posted.") : action === "reject" ? tl("Advance rejected.") : tl("Advance cancelled.")); await reload();
  });
  const save = () => {
    const amount = parseAmount(f.amount), monthly = parseAmount(f.monthlyRecovery);
    if (!f.employeeId || !f.paidFromAccountId || !amount || !monthly) { act.setError(tl("Fill in the employee, amount, recovery and the ledger it is paid from.")); return; }
    void act.run(async () => {
      await api(`${c.base}/employee-advances`, { method: "POST", headers: { "Idempotency-Key": key },
        body: { ...f, amount, monthlyRecovery: monthly, recoverFrom: f.recoverFrom.slice(0, 8) + "01", notes: f.notes.trim() || null } });
      setAdding(false); setKey(newIdempotencyKey()); setNotice(tl("Advance requested; another user approves it.")); await reload();
    });
  };
  return (
    <>
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {["Pending", "Approved", "Rejected", "Cancelled"].map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
        <div className="spacer" />
        {c.has("payroll.manage") && <Button variant="primary" onClick={() => { act.setError(null); setAdding(true); }}>{tl("New advance")}</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? (adding ? null : act.error)}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.length === 0 ? <Empty title="No advances." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Employee")}</th><th>{tl("Date")}</th><th className="num">{tl("Amount")}</th><th className="num">{tl("Monthly recovery")}</th><th className="num">{tl("Outstanding")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{data.map((a) => (
              <tr key={a.id}><td>{a.employeeCode} · {a.employeeName}</td><td>{date(a.advanceDate)}</td><td className="num">{money(a.amount)}</td>
                <td className="num">{money(a.monthlyRecovery)}<div className="muted small">{tl("from {recoverFrom}", { recoverFrom: monthLabel(a.recoverFrom) })}</div></td>
                <td className="num">{money(a.outstanding)}</td><td><StatusBadge status={a.status} /></td>
                <td className="row gap-sm">
                  {a.status === "Pending" && c.has("payroll.approve") && a.createdBy !== me?.user.id && <>
                    <Button variant="primary" busy={act.busy} onClick={() => decide(a, "approve")}>{tl("Approve")}</Button>
                    <Button variant="danger" onClick={() => setRejecting(a)}>{tl("Reject")}</Button></>}
                  {a.status === "Pending" && c.has("payroll.manage") && <Button variant="ghost" onClick={() => decide(a, "cancel")}>{tl("Cancel")}</Button>}
                  <JournalLink id={a.journalId} />
                </td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <Modal title="New salary advance" open={adding} onClose={() => setAdding(false)}
        footer={<><Button onClick={() => setAdding(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Request advance")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <EmployeeSelect value={f.employeeId} onChange={(employeeId) => setF({ ...f, employeeId })} employees={employees} />
          <Field label="Advance date"><input type="date" value={f.advanceDate} onChange={(e) => setF({ ...f, advanceDate: e.target.value })} /></Field>
          <Field label="Amount"><input value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} inputMode="decimal" /></Field>
          <AccountSelect label={tl("Paid from")} value={f.paidFromAccountId} onChange={(v) => setF({ ...f, paidFromAccountId: v })} accounts={banks} />
          <Field label="Recover each month"><input value={f.monthlyRecovery} onChange={(e) => setF({ ...f, monthlyRecovery: e.target.value })} inputMode="decimal" /></Field>
          <MonthField label={tl("Recover from")} value={f.recoverFrom} onChange={(recoverFrom) => setF({ ...f, recoverFrom })} />
          <Field label="Notes" wide><input value={f.notes} onChange={(e) => setF({ ...f, notes: e.target.value })} maxLength={500} /></Field>
        </div>
      </Modal>
      <ReasonModal title={tl("Reject advance")} open={!!rejecting} onClose={() => setRejecting(null)} busy={act.busy} onConfirm={(r) => rejecting && decide(rejecting, "reject", r)} />
    </>
  );
}

function Claims() {
  const tl = useT();
  const c = useCompany();
  const { me } = useAuth();
  const [status, setStatus] = useState("");
  const { data, error, reload } = useApi<Reimbursement[]>(`${c.base}/reimbursements${qs({ status })}`);
  const employees = useEmployees();
  const [adding, setAdding] = useState(false);
  const [rejecting, setRejecting] = useState<Reimbursement | null>(null);
  const [f, setF] = useState({ employeeId: "", claimDate: todayIso(), description: "", amount: "", expenseAccountId: "" });
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const decide = (r: Reimbursement, action: string, note?: string) => void act.run(async () => {
    await api(`${c.base}/reimbursements/${r.id}/${action}`, { method: "POST", body: { note: note ?? null } });
    setRejecting(null); setNotice(action === "approve" ? tl("Claim approved; it is paid with the next payroll.") : tl("Claim rejected.")); await reload();
  });
  const save = () => {
    const amount = parseAmount(f.amount);
    if (!f.employeeId || !f.expenseAccountId || !amount || !f.description.trim()) { act.setError(tl("Fill in every field.")); return; }
    void act.run(async () => {
      await api(`${c.base}/reimbursements`, { method: "POST", body: { ...f, amount, description: f.description.trim() } });
      setAdding(false); setNotice(tl("Claim recorded.")); await reload();
    });
  };
  return (
    <>
      <div className="filters">
        <Field label="Status"><select value={status} onChange={(e) => setStatus(e.target.value)}><option value="">{tl("All")}</option>
          {["Pending", "Approved", "Rejected"].map((s) => <option key={s} value={s}>{tl(s)}</option>)}</select></Field>
        <div className="spacer" />
        {c.has("payroll.manage") && <Button variant="primary" onClick={() => { act.setError(null); setAdding(true); }}>{tl("New claim")}</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{error ?? (adding ? null : act.error)}</Alert>
      <div className="card">
        {!data ? <Loading /> : data.length === 0 ? <Empty title="No reimbursement claims." /> : (
          <div className="table-wrap"><table>
            <thead><tr><th>{tl("Employee")}</th><th>{tl("Date")}</th><th>{tl("Description")}</th><th className="num">{tl("Amount")}</th><th>{tl("Status")}</th><th /></tr></thead>
            <tbody>{data.map((r) => (
              <tr key={r.id}><td>{r.employeeCode} · {r.employeeName}</td><td>{date(r.claimDate)}</td><td>{r.description}</td><td className="num">{money(r.amount)}</td>
                <td><StatusBadge status={r.status} />{r.payrollRunId && <div className="small"><Link href={`${c.path}/payroll/${r.payrollRunId}`}>{tl("In payroll")}</Link></div>}</td>
                <td className="row gap-sm">{r.status === "Pending" && c.has("payroll.approve") && r.createdBy !== me?.user.id && <>
                  <Button variant="primary" busy={act.busy} onClick={() => decide(r, "approve")}>{tl("Approve")}</Button>
                  <Button variant="danger" onClick={() => setRejecting(r)}>{tl("Reject")}</Button></>}</td></tr>
            ))}</tbody>
          </table></div>
        )}
      </div>
      <Modal title="New reimbursement claim" open={adding} onClose={() => setAdding(false)}
        footer={<><Button onClick={() => setAdding(false)}>{tl("Cancel")}</Button><Button variant="primary" busy={act.busy} onClick={save}>{tl("Save claim")}</Button></>}>
        <Alert>{act.error}</Alert>
        <div className="form-grid">
          <EmployeeSelect value={f.employeeId} onChange={(employeeId) => setF({ ...f, employeeId })} employees={employees} />
          <Field label="Claim date"><input type="date" value={f.claimDate} onChange={(e) => setF({ ...f, claimDate: e.target.value })} /></Field>
          <Field label="Description" wide><input value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} maxLength={300} /></Field>
          <Field label="Amount"><input value={f.amount} onChange={(e) => setF({ ...f, amount: e.target.value })} inputMode="decimal" /></Field>
          <AccountSelect label={tl("Expense ledger")} value={f.expenseAccountId} onChange={(v) => setF({ ...f, expenseAccountId: v })}
            accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && a.type === "Expense")} />
        </div>
      </Modal>
      <ReasonModal title={tl("Reject claim")} open={!!rejecting} onClose={() => setRejecting(null)} busy={act.busy} onConfirm={(r) => rejecting && decide(rejecting, "reject", r)} />
    </>
  );
}

function Summary() {
  const tl = useT();
  const c = useCompany();
  const fy = fyRange(c.company.financialYearStartMonth ?? 4);
  const [from, setFrom] = useState(fy.from);
  const [to, setTo] = useState(fy.to);
  const { data, error } = useApi<{
    runs: number; gross: number; deductions: number; advanceRecovery: number; reimbursements: number; net: number; employerContributions: number;
    rows: { month: string; kind: string; code: string; name: string; amount: number }[];
  }>(`${c.base}/reports/payroll-summary${qs({ from, to })}`);
  return (
    <>
      <div className="filters">
        <Field label="From"><input type="date" value={from} onChange={(e) => setFrom(e.target.value)} /></Field>
        <Field label="To"><input type="date" value={to} onChange={(e) => setTo(e.target.value)} /></Field>
        <ExportButtons path={`${c.base}/reports/payroll-summary${qs({ from, to })}`} name="payroll-summary" />
      </div>
      <Alert>{error}</Alert>
      {!data ? <Loading /> : <>
        <div className="grid grid-4">
          {([["Gross", data.gross], ["Deductions", data.deductions], ["Net pay", data.net], ["Employer contributions", data.employerContributions]] as const).map(([l, v]) => (
            <div key={l} className="card stat"><div className="stat-label">{tl(l)}</div><div className="stat-value">{money(v)}</div><div className="stat-sub">{tl("{runs} approved run(s)", { runs: data.runs })}</div></div>
          ))}
        </div>
        <div className="card" style={{ marginTop: 16 }}>
          {data.rows.length === 0 ? <Empty title="No approved payroll in this period." /> : (
            <div className="table-wrap"><table>
              <thead><tr><th>{tl("Month")}</th><th>{tl("Type")}</th><th>{tl("Component")}</th><th className="num">{tl("Amount")}</th></tr></thead>
              <tbody>{data.rows.map((r, i) => <tr key={i}><td>{monthLabel(r.month)}</td><td>{tl(KIND_LABEL[r.kind] ?? r.kind)}</td><td>{r.code} · {r.name}</td><td className="num">{money(r.amount)}</td></tr>)}</tbody>
            </table></div>
          )}
        </div>
      </>}
    </>
  );
}

function Settings() {
  const tl = useT();
  const c = useCompany();
  const { data, setData } = useApi<PayrollSettings>(`${c.base}/payroll-settings`);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  if (!data) return <Loading />;
  return (
    <div className="card"><div className="card-body">
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      <div className="form-grid">
        <AccountSelect label={tl("Salaries payable ledger")} value={data.salaryPayableAccountId ?? ""} onChange={(v) => setData({ ...data, salaryPayableAccountId: v })}
          accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && a.type === "Liability")} />
        <AccountSelect label={tl("Employee advances ledger")} value={data.employeeAdvanceAccountId ?? ""} onChange={(v) => setData({ ...data, employeeAdvanceAccountId: v })}
          accounts={c.accounts.filter((a) => !a.isGroup && a.isActive && a.type === "Asset")} />
      </div>
      <Button variant="primary" busy={act.busy} onClick={() => void act.run(async () => {
        setData(await api<PayrollSettings>(`${c.base}/payroll-settings`, { method: "PUT", body: data })); setNotice(tl("Payroll settings saved."));
      })}>{tl("Save payroll settings")}</Button>
    </div></div>
  );
}
