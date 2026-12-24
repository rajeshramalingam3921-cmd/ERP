"use client";
import Link from "@/components/Link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { api, newIdempotencyKey, qs } from "@/lib/api";
import { useCompany } from "@/lib/company";
import { date, money, parseAmount, parseDecimal, todayIso } from "@/lib/format";
import { useAction, useApi } from "@/lib/hooks";
import {
  PROVISION_KIND_LABEL, YEARS_BASIS_LABEL, type LeaveType, type PayComponent, type ProvisionKind, type ProvisionReport, type ProvisionRule,
  type ProvisionRun, type ProvisionRunListItem, type ServiceYearsBasis,
} from "@/lib/hrTypes";
import { AccountSelect } from "@/components/purchasing";
import { ExportButtons } from "@/components/ExportButtons";
import { ProvisionTable } from "@/components/provisions";
import { Alert, Badge, Button, Empty, Field, Loading, PageHeader, StatusBadge, Tabs } from "@/components/ui";
import { useT } from "@/lib/i18n";

export default function ProvisionsPage() {
  const tl = useT();
  const [kind, setKind] = useState<ProvisionKind>("Gratuity");
  const { data: rules, error, setData } = useApi<ProvisionRule[]>(`${useCompany().base}/provision-rules`, { written: true });
  const rule = rules?.find((r) => r.kind === kind) ?? null;
  return (
    <>
      <PageHeader title="Gratuity & leave-encashment provisions"
        subtitle="Liability worked out from your company's own rule, posted as the change since the last run (Dr expense / Cr provision)." />
      <Alert kind="warning"><strong>{tl("Needs professional review.")}</strong>{" "}{tl("No statutory rate, divisor, eligibility period or ceiling is built in. The figures follow the rule entered below; have the rule and the amounts reviewed by a qualified professional (actuary, accountant or labour-law adviser) before relying on them.")}</Alert>
      <Tabs tabs={[{ id: "Gratuity" as ProvisionKind, label: "Gratuity" }, { id: "LeaveEncashment" as ProvisionKind, label: "Leave encashment" }]} value={kind} onChange={setKind} />
      <Alert>{error}</Alert>
      {!rules ? <Loading /> : <>
        <RuleCard key={kind} kind={kind} rule={rule} onSaved={(r) => setData([...(rules.filter((x) => x.kind !== r.kind)), r])} />
        {rule && <Report kind={kind} />}
        {rule && <Runs kind={kind} />}
      </>}
    </>
  );
}

type RuleForm = {
  isActive: boolean; daysPerYear: string; divisor: string; eligibilityYears: string; provideBeforeEligibility: boolean; yearsBasis: ServiceYearsBasis;
  roundUpMonths: string; maxAmount: string; leaveTypeId: string; maxDays: string; expenseAccountId: string; provisionAccountId: string; componentIds: string[]; notes: string;
};

function RuleCard({ kind, rule, onSaved }: { kind: ProvisionKind; rule: ProvisionRule | null; onSaved: (r: ProvisionRule) => void }) {
  const tl = useT();
  const c = useCompany();
  const canManage = c.has("payroll.manage");
  const { data: components } = useApi<PayComponent[]>(`${c.base}/pay-components`);
  const { data: leaveTypes } = useApi<LeaveType[]>(kind === "LeaveEncashment" ? `${c.base}/leave-types` : null);
  const init = (): RuleForm => ({
    isActive: rule?.isActive ?? true, daysPerYear: rule ? String(rule.daysPerYear) : "", divisor: rule ? String(rule.divisor) : "",
    eligibilityYears: rule ? String(rule.eligibilityYears) : "0", provideBeforeEligibility: rule?.provideBeforeEligibility ?? false,
    yearsBasis: rule?.yearsBasis ?? "Completed", roundUpMonths: rule ? String(rule.roundUpMonths) : "0", maxAmount: rule?.maxAmount != null ? String(rule.maxAmount) : "",
    leaveTypeId: rule?.leaveTypeId ?? "", maxDays: rule?.maxDays != null ? String(rule.maxDays) : "", expenseAccountId: rule?.expenseAccountId ?? "",
    provisionAccountId: rule?.provisionAccountId ?? "", componentIds: rule?.componentIds ?? [], notes: rule?.notes ?? "",
  });
  const [f, setF] = useState<RuleForm>(init);
  const [editing, setEditing] = useState(!rule);
  const [notice, setNotice] = useState<string | null>(null);
  const act = useAction();
  const earnings = (components ?? []).filter((x) => x.kind === "Earning" && x.isActive);
  const ledgers = c.accounts.filter((a) => !a.isGroup && a.isActive && a.subtype === "None");
  const isGratuity = kind === "Gratuity";

  const save = () => {
    const divisor = parseDecimal(f.divisor, 4), daysPerYear = isGratuity ? parseDecimal(f.daysPerYear, 4) : 0, eligibility = parseDecimal(f.eligibilityYears || "0", 4);
    const roundUp = Number(f.roundUpMonths || "0"), maxAmount = f.maxAmount.trim() ? parseAmount(f.maxAmount) : null;
    const maxDays = f.maxDays.trim() ? parseDecimal(f.maxDays, 1) : null;
    if (divisor === null || daysPerYear === null || eligibility === null || (f.maxAmount.trim() && maxAmount === null) || (f.maxDays.trim() && maxDays === null) || !Number.isInteger(roundUp)) {
      act.setError(tl("Check the numbers: they must be plain decimals.")); return;
    }
    void act.run(async () => {
      const r = await api<ProvisionRule>(`${c.base}/provision-rules/${kind}`, { method: "PUT", body: {
        isActive: f.isActive, daysPerYear, divisor, eligibilityYears: eligibility, provideBeforeEligibility: f.provideBeforeEligibility, yearsBasis: f.yearsBasis,
        roundUpMonths: roundUp, maxAmount, leaveTypeId: isGratuity ? null : f.leaveTypeId || null, maxDays: isGratuity ? null : maxDays,
        expenseAccountId: f.expenseAccountId, provisionAccountId: f.provisionAccountId, componentIds: f.componentIds, notes: f.notes.trim() || null,
      } });
      onSaved(r); setEditing(false); setNotice(tl("Rule saved."));
    });
  };

  return (
    <div className="card" style={{ marginTop: 16 }}><div className="card-body stack">
      <div className="row" style={{ justifyContent: "space-between" }}>
        <h2 style={{ margin: 0 }}>{tl("{kind} rule", { kind: tl(PROVISION_KIND_LABEL[kind]) })}{" "}{rule && !rule.isActive && <Badge tone="warn">{tl("Inactive")}</Badge>}</h2>
        {rule && canManage && !editing && <Button onClick={() => { setF(init()); setEditing(true); setNotice(null); }}>{tl("Edit rule")}</Button>}
      </div>
      <Alert kind="success">{notice}</Alert>
      <Alert>{act.error}</Alert>
      {!editing && rule && <>
        <p data-testid="rule-summary">{rule.summary}</p>
        {rule.notes && <p className="muted small">{rule.notes}</p>}
      </>}
      {!editing && !rule && <Empty title="No rule yet.">{tl("A user with payroll.manage enters the company's rule here.")}</Empty>}
      {editing && !canManage && !rule && <Empty title="No rule yet.">{tl("A user with payroll.manage enters the company's rule here.")}</Empty>}
      {editing && canManage && <>
        <p className="muted small">
          {isGratuity ? tl("Amount = monthly wage of the chosen components × days per year ÷ divisor × years of service, capped at the maximum.")
            : tl("Amount = monthly wage of the chosen components ÷ divisor × leave balance in days (capped at the maximum days), capped at the maximum amount.")}
          {" "}{tl("Every value is your company's choice; none is pre-filled.")}
        </p>
        <div className="form-grid">
          {isGratuity && <Field label="Days per year of service"><input inputMode="decimal" value={f.daysPerYear} onChange={(e) => setF({ ...f, daysPerYear: e.target.value })} /></Field>}
          <Field label="Divisor (days in a month's wage)"><input inputMode="decimal" value={f.divisor} onChange={(e) => setF({ ...f, divisor: e.target.value })} /></Field>
          <Field label="Eligibility (years of service)" hint="0 for none."><input inputMode="decimal" value={f.eligibilityYears} onChange={(e) => setF({ ...f, eligibilityYears: e.target.value })} /></Field>
          <Field label="Years of service counted as">
            <select value={f.yearsBasis} onChange={(e) => setF({ ...f, yearsBasis: e.target.value as ServiceYearsBasis })}>
              {(Object.keys(YEARS_BASIS_LABEL) as ServiceYearsBasis[]).map((b) => <option key={b} value={b}>{tl(YEARS_BASIS_LABEL[b])}</option>)}
            </select>
          </Field>
          {f.yearsBasis === "RoundUpFromMonths" && <Field label="Round up from (months)"><input inputMode="numeric" value={f.roundUpMonths} onChange={(e) => setF({ ...f, roundUpMonths: e.target.value })} /></Field>}
          <Field label="Maximum amount (optional)"><input inputMode="decimal" value={f.maxAmount} onChange={(e) => setF({ ...f, maxAmount: e.target.value })} /></Field>
          {!isGratuity && <Field label="Leave type encashed">
            <select value={f.leaveTypeId} onChange={(e) => setF({ ...f, leaveTypeId: e.target.value })}>
              <option value="">{tl("Select leave type…")}</option>
              {(leaveTypes ?? []).filter((t) => t.isPaid).map((t) => <option key={t.id} value={t.id}>{t.code} · {t.name}</option>)}
            </select>
          </Field>}
          {!isGratuity && <Field label="Maximum days (optional)"><input inputMode="decimal" value={f.maxDays} onChange={(e) => setF({ ...f, maxDays: e.target.value })} /></Field>}
          <AccountSelect label={tl("Expense ledger (Dr)")} value={f.expenseAccountId} onChange={(v) => setF({ ...f, expenseAccountId: v })} accounts={ledgers.filter((a) => a.type === "Expense")} />
          <AccountSelect label={tl("Provision ledger (Cr)")} value={f.provisionAccountId} onChange={(v) => setF({ ...f, provisionAccountId: v })} accounts={ledgers.filter((a) => a.type === "Liability")} />
          <Field label="Status"><label className="row gap-sm"><input type="checkbox" checked={f.isActive} onChange={(e) => setF({ ...f, isActive: e.target.checked })} />{" "}{tl("Active")}</label></Field>
          <Field label="Before eligibility"><label className="row gap-sm"><input type="checkbox" checked={f.provideBeforeEligibility}
            onChange={(e) => setF({ ...f, provideBeforeEligibility: e.target.checked })} />{" "}{tl("Provide in advance (never paid before eligibility)")}</label></Field>
        </div>
        <Field label="Wage components" hint="Earning components whose full monthly amount makes up the wage.">
          <div className="row gap-sm" style={{ flexWrap: "wrap" }}>
            {earnings.map((x) => <label key={x.id} className="row gap-sm"><input type="checkbox" checked={f.componentIds.includes(x.id)}
              onChange={(e) => setF({ ...f, componentIds: e.target.checked ? [...f.componentIds, x.id] : f.componentIds.filter((i) => i !== x.id) })} /> {x.code} · {x.name}</label>)}
          </div>
        </Field>
        <Field label="Notes (source of the rule, reviewer)" wide><textarea value={f.notes} maxLength={1000} onChange={(e) => setF({ ...f, notes: e.target.value })} /></Field>
        <div className="row gap-sm" style={{ marginTop: 12 }}>
          <Button variant="primary" busy={act.busy} onClick={save}>{tl("Save rule")}</Button>
          {rule && <Button onClick={() => setEditing(false)}>{tl("Cancel")}</Button>}
        </div>
      </>}
    </div></div>
  );
}

function Report({ kind }: { kind: ProvisionKind }) {
  const tl = useT();
  const c = useCompany();
  const [asOf, setAsOf] = useState(todayIso());
  const path = `${c.base}/reports/provisions${qs({ kind, asOf })}`;
  const { data, error, loading } = useApi<ProvisionReport>(asOf ? path : null, { written: true });
  return (
    <div className="card" style={{ marginTop: 16 }}>
      <div className="card-head"><h2>{tl("Per-employee liability")}</h2></div>
      <div className="filters">
        <Field label="As of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <ExportButtons path={path} name={`${kind === "Gratuity" ? "gratuity" : "leave-encashment"}-provision`} disabled={!asOf} />
      </div>
      <Alert>{error}</Alert>
      {loading && !data ? <Loading /> : data && <ProvisionTable lines={data.lines} required={data.required} previous={data.previous} change={data.change} />}
      {data && <p className="muted small">{tl("{ruleSummary}. “Provision held” is the provision ledger balance for the employee; “Change” is what a run would post.", { ruleSummary: data.ruleSummary })}</p>}
    </div>
  );
}

function Runs({ kind }: { kind: ProvisionKind }) {
  const tl = useT();
  const c = useCompany();
  const router = useRouter();
  const { data, error } = useApi<ProvisionRunListItem[]>(`${c.base}/provision-runs${qs({ kind })}`);
  const [asOf, setAsOf] = useState(todayIso());
  const [key, setKey] = useState(newIdempotencyKey);
  useEffect(() => setKey(newIdempotencyKey()), [asOf]);
  const act = useAction();
  const create = () => void act.run(async () => {
    const r = await api<ProvisionRun>(`${c.base}/provision-runs`, { method: "POST", headers: { "Idempotency-Key": key }, body: { kind, asOf } });
    router.push(`${c.path}/provisions/${r.id}`);
  });
  return (
    <div className="card" style={{ marginTop: 16 }}>
      <div className="card-head"><h2>{tl("Provision runs")}</h2></div>
      {c.has("payroll.manage") && <div className="filters">
        <Field label="Run as of"><input type="date" value={asOf} onChange={(e) => setAsOf(e.target.value)} /></Field>
        <Button variant="primary" busy={act.busy} disabled={!asOf} onClick={create}>{tl("Prepare provision run")}</Button>
      </div>}
      <Alert>{error ?? act.error}</Alert>
      {!data ? <Loading /> : data.length === 0 ? <Empty title="No runs yet.">{tl("Prepare a run monthly or whenever needed; it posts only the change in the liability.")}</Empty> : (
        <div className="table-wrap"><table>
          <thead><tr><th>{tl("As of")}</th><th>{tl("Status")}</th><th className="num">{tl("Employees")}</th><th className="num">{tl("Required")}</th><th className="num">{tl("Change posted")}</th></tr></thead>
          <tbody>{data.map((r) => (
            <tr key={r.id}><td><Link href={`${c.path}/provisions/${r.id}`}>{date(r.asOf)}</Link></td><td><StatusBadge status={r.status} /></td>
              <td className="num">{r.employees}</td><td className="num">{money(r.required)}</td><td className="num">{money(r.change)}</td></tr>
          ))}</tbody>
        </table></div>
      )}
    </div>
  );
}
